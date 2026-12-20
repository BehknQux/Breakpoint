"""Gün gün ilerleyen dünya simülasyonu: oturumlar, maçlar, heves ve bırakma."""

import json
import math
import random
import re
import uuid
from dataclasses import dataclass
from pathlib import Path
from time import perf_counter

from .matchmaking import LOBBY_SIZE, TEAM_SIZE, TEAMS, SemiSkillMatchmaker
from .presets import PRESETS, Player, build_pool, load_custom_pool, make_replacement, plan_world_events
from .unity_worker import UnityWorkerError, UnityWorkerPool

_SAFE_WORLD_ID = re.compile(r"[A-Za-z0-9_\-][A-Za-z0-9._\-]*")

# Heves dengesi (bırakma oranını belirleyen ayar düğmeleri).
# Gece toparlanması: başlangıç hevesine doğru; DISCOURAGED altına düşen oyuncu toparlanmaz.
RECOVERY_BASE = 0.18
RECOVERY_PATIENCE = 0.24
DISCOURAGED = 0.28

BREAK_CHANCE = 0.06
EARLY_MATCHES_FOR_KD = 8
FILL_MOTIVATION = 0.35


@dataclass
class WorldConfig:
    world_id: str
    preset: str = "dengeli"
    days: int = 45
    players: int = 48
    seed: int = 42
    split: str = "train"
    custom_pool: str | None = None
    worlds_dir: str = "worlds"
    dry_run: bool = False
    no_kafka: bool = False
    exe: str = "Builds/Headless/Breakpoint.exe"
    time_scale: float = 1.0
    capture_dt: float | None = None
    match_duration_s: float = 180.0
    tower_countdown_s: float = 45.0
    enable_objective: bool = True
    position_hz: float = 2.0
    parallel_workers: int = 2
    kafka_bootstrap: str = "localhost:9092"
    kafka_topic: str = "game-events"

    @classmethod
    def from_params(cls, params_path=None, **overrides):
        """`sim_params.json` varsayılanları + None olmayan geçersiz kılmalar. Dosya yoksa sınıf varsayılanları."""
        values = {}
        if params_path and Path(params_path).is_file():
            values = params_values(json.loads(Path(params_path).read_text(encoding="utf-8-sig")))
        values.update({key: value for key, value in overrides.items() if value is not None})
        return cls(**values)


def params_values(params: dict) -> dict:
    """sim_params.json'daki yürütme ayarlarını (iç içe veya düz) WorldConfig alanlarına çevirir."""
    flat = {**params, **params.get("timing", {}), **params.get("match", {})}
    world = params.get("world", {})
    flat.update({
        "exe": flat.get("unity_exe", flat.get("exe")),
        "players": world.get("players_per_world"),
        "days": world.get("days_per_world"),
    })
    names = (
        "exe", "time_scale", "capture_dt", "match_duration_s", "tower_countdown_s", "enable_objective",
        "position_hz", "parallel_workers", "kafka_bootstrap", "kafka_topic", "players", "days",
    )
    return {name: flat[name] for name in names if flat.get(name) is not None}


def synthetic_match(spec: dict) -> dict:
    """Unity yerine geçen hızlı maç: beceri, heves ve odaktan skor ve K/D üretir."""
    rng = random.Random(spec["seed"])
    roster = spec["players"]
    power = [p["skill"] - 0.15 * (1.0 - p["motivation"]) * (1.0 - p["focus"]) for p in roster]
    mean_power = sum(power) / len(power)
    teams = [0.0] * TEAMS
    for player, value in zip(roster, power):
        teams[player["team_id"]] += (value - mean_power) / TEAM_SIZE
    scores = [max(0, round(900 * math.exp(1.8 * strength + rng.gauss(0, 0.35)))) for strength in teams]
    best = max(scores)
    winner = scores.index(best) if scores.count(best) == 1 else -1
    towers = [int(team != winner and rng.random() < 0.10) for team in range(TEAMS)]
    players = []
    for player, value in zip(roster, power):
        edge = value - mean_power
        players.append({
            "player_id": player["player_id"], "team_id": player["team_id"],
            "kills": max(0, round(rng.gauss(5 * math.exp(1.4 * edge), 1.5))),
            "deaths": max(0, round(rng.gauss(5 * math.exp(-1.1 * edge), 1.5))),
            "damage_dealt": 0, "cores_deposited": 0,
            "towers_lost_late": towers[player["team_id"]],
        })
    return {
        "match_id": spec["match_id"], "world_id": spec["world_id"], "sim_day": spec["sim_day"],
        "winner_team": winner, "scores": scores, "players": players,
    }


class WorldSimulator:
    def __init__(self, config: WorldConfig, *, producer=None, pool=None, matchmaker=None):
        if not _SAFE_WORLD_ID.fullmatch(config.world_id):
            raise ValueError(f"invalid world_id: {config.world_id!r}")
        if config.preset not in PRESETS:
            raise ValueError(f"unknown preset: {config.preset!r}")
        if config.days < 1:
            raise ValueError("days must be at least 1")
        self.config = config
        self.preset = PRESETS[config.preset]
        self.rng = random.Random(config.seed)
        self.matchmaker = matchmaker or SemiSkillMatchmaker()
        self.producer = producer
        self.pool = pool
        self.world_dir = Path(config.worlds_dir) / config.world_id
        if config.preset == "custom":
            if not config.custom_pool:
                raise ValueError("preset 'custom' requires custom_pool")
            self.players = load_custom_pool(config.custom_pool)
        else:
            if config.players < LOBBY_SIZE:
                raise ValueError(f"players must be at least {LOBBY_SIZE}")
            self.players = build_pool(self.preset, self.rng, config.players, config.world_id)
        if len(self.players) < LOBBY_SIZE:
            raise ValueError(f"the pool needs at least {LOBBY_SIZE} players")
        self.pool_size = len(self.players)
        self.world_events = plan_world_events(self.preset, config.days, self.rng)
        self.total_matches = 0
        self.total_churned = 0
        self.total_players_ever = 0
        self._used_ids = {player.player_id for player in self.players}
        self._pending = []
        self._truth = None
        self._sends = []

    # ---- çıktı ----

    def _emit(self, event_type, sim_day, *, session_id="", player_id="", **fields):
        if self.producer is None:
            return
        event = {
            "event_id": str(uuid.uuid4()), "event_type": event_type, "schema_version": 2,
            "world_id": self.config.world_id, "sim_day": sim_day, "match_id": "",
            "session_id": session_id, "player_id": player_id, "team_id": -1, "sim_time": 0.0,
            **fields,
        }
        self._sends.append(self.producer.send(self.config.kafka_topic, value=event))

    def _record(self, row):
        self._truth.write(json.dumps(row, ensure_ascii=False) + "\n")

    def _register(self, player: Player):
        self.total_players_ever += 1
        self._record({
            "record_type": "profile", "world_id": self.config.world_id, "player_id": player.player_id,
            "joined_day": player.joined_day, "normal_daily_matches": player.normal_daily_matches,
            "skill": player.skill, "goal": player.goal, "method": player.method,
            "patience": player.patience, "focus": player.focus,
            "competitiveness": player.competitiveness,
        })

    # ---- günlük döngü ----

    def _plan_day(self, player: Player, day: int) -> int:
        """life_busy durumunu günceller ve o günün hedef maç sayısını döndürür."""
        joining = day == player.joined_day
        player.life_busy = False
        if not joining:
            if player.motivation >= DISCOURAGED:
                rate = RECOVERY_BASE + RECOVERY_PATIENCE * player.patience
                player.motivation += rate * max(0.0, player.start_motivation - player.motivation)
            if player.break_days_left == 0 and self.rng.random() < BREAK_CHANCE:
                player.break_days_left = self.rng.randint(2, 4)
            if player.break_days_left > 0:
                player.break_days_left -= 1
                player.life_busy = True
                return 0
            if player.motivation < 0.22 and self.rng.random() < 0.85:
                return 0
        expected = player.motivation * player.normal_daily_matches + self.rng.gauss(0, 0.35)
        return max(1 if joining else 0, round(expected))

    def _update_motivation(self, player, team, stats, result, event_severity) -> tuple[float, bool]:
        """Maç sonucunu hevese işler; (düşüş miktarı, kaybetti mi) döndürür."""
        scores = result["scores"]
        won = result["winner_team"] == team
        lost = not won and result["winner_team"] != -1
        own, leader = scores[team], max(s for i, s in enumerate(scores) if i != team)
        kills, deaths = stats["kills"], stats["deaths"]
        kd = kills / max(deaths, 1)
        expected_kd = (sum(player.early_kd) / len(player.early_kd)
                       if len(player.early_kd) >= 3 else 0.5 + player.skill)
        if len(player.early_kd) < EARLY_MATCHES_FOR_KD:
            player.early_kd.append(kd)
        impatience = 1.2 - 0.6 * player.patience

        delta = 0.0
        if won:
            delta += 0.045 * (0.5 + player.competitiveness)
            player.losing_streak = 0
        elif lost:
            delta -= 0.040 * (0.5 + player.competitiveness)
            player.losing_streak += 1
            if player.losing_streak >= 2:
                delta -= 0.025 * min(player.losing_streak, 5) * (1.2 - 0.7 * player.patience)
            if own < 0.5 * leader and leader - own >= 500:
                delta -= 0.045 * (0.6 + 0.8 * player.competitiveness) * impatience
        if deaths >= 2 and kd < 0.6 * expected_kd:
            delta -= 0.030 * impatience
        late = stats.get("towers_lost_late", 0)
        if late > 0:
            delta -= 0.045 * late * (1.3 - 0.7 * player.patience)
        delta -= 0.04 * event_severity * impatience
        if won or kd >= max(1.0, expected_kd):
            delta += 0.020
        delta += self.rng.gauss(0, 0.015)

        before = player.motivation
        player.motivation = min(1.0, max(0.03, before + delta))
        return before - player.motivation, lost

    def _next_wave(self, day, active, remaining, played, exited, severity):
        """Sıradaki dalganın lobilerini döndürür; kurulacak maç kalmadıysa boş liste."""
        pending = [p for p in active if remaining[p.player_id] > 0]
        if not pending:
            return []

        def priority(p):
            mandatory = p.joined_day == day and not played[p.player_id]
            return (mandatory, not played[p.player_id], remaining[p.player_id], self.rng.random())

        if len(pending) >= LOBBY_SIZE:
            pending.sort(key=priority, reverse=True)
            chosen = pending[:len(pending) // LOBBY_SIZE * LOBBY_SIZE]
        else:
            chosen = self._fill(day, active, pending, played, exited)
        return self.matchmaker.form_matches(chosen, self.rng, severity)

    def _fill(self, day, active, pending, played, exited):
        """Artık oyuncuları 12'ye tamamlar; gönüllü yoksa artık bırakılır (boş liste)."""
        need = LOBBY_SIZE - len(pending)
        taken = {p.player_id for p in pending}
        others = [p for p in active if p.player_id not in taken]
        self.rng.shuffle(others)

        def free(p):
            return not p.life_busy and p.player_id not in exited

        # Bugün oynamış ve hâlâ istekli olanlar.
        fillers = [p for p in others if free(p) and played[p.player_id] and p.motivation >= FILL_MOTIVATION]
        mandatory = any(p.joined_day == day and not played[p.player_id] for p in pending)
        if len(fillers) < need and (mandatory or any(not played[p.player_id] for p in pending)):
            fillers += [p for p in others
                        if free(p) and p.motivation >= FILL_MOTIVATION and p not in fillers]
        if len(fillers) < need and mandatory:
            # Katılım günü garantisi: gerekirse herkes çağrılır (molası biter).
            fillers += sorted((p for p in others if p not in fillers),
                              key=lambda p: (not p.life_busy, p.player_id not in exited), reverse=True)
        if len(fillers) < need:
            return []
        for player in fillers[:need]:
            player.life_busy = False
        return pending + fillers[:need]

    def _spec(self, day, order, lobby, sessions):
        config = self.config
        match_id = f"{config.world_id}_d{day:03d}_m{order:03d}"
        return {
            "world_id": config.world_id, "sim_day": day, "match_order": order, "match_id": match_id,
            "seed": (config.seed * 1_000_003 + day * 1009 + order) % 2_147_483_647,
            "match_duration_s": config.match_duration_s,
            "tower_countdown_s": config.tower_countdown_s,
            "enable_objective": config.enable_objective,
            "position_hz": config.position_hz,
            "players": [{
                "player_id": p.player_id, "session_id": sessions[p.player_id],
                "team_id": index // TEAM_SIZE, "skill": p.skill, "goal": p.goal, "method": p.method,
                "motivation": round(p.motivation, 4), "patience": p.patience, "focus": p.focus,
                "competitiveness": p.competitiveness,
            } for index, p in enumerate(lobby)],
        }

    def _play(self, specs):
        if self.config.dry_run:
            return [synthetic_match(spec) for spec in specs]
        return self.pool.run_matches(specs)

    def _run_day(self, day):
        for player in self._pending:
            self.players.append(player)
            self._register(player)
        self._pending = []

        events = [e for e in self.world_events
                  if e["sim_day"] <= day < e["sim_day"] + e["duration_days"]]
        for event in events:
            self._emit("world_event", day, kind=event["kind"], severity=event["severity"],
                       description=event["description"])
        event_severity = max((e["severity"] for e in events), default=0.0)
        matchmaking_severity = min(1.0, self.preset.matchmaking_severity + max(
            (e["severity"] for e in events if e["kind"] == "bad_matchmaking"), default=0.0))

        active = list(self.players)
        by_id = {p.player_id: p for p in active}
        remaining = {p.player_id: self._plan_day(p, day) for p in active}
        played = dict.fromkeys(by_id, 0)
        sessions, exited = {}, set()
        order = 0
        while lobbies := self._next_wave(day, active, remaining, played, exited, matchmaking_severity):
            specs = []
            for lobby in lobbies:
                for player in lobby:
                    if player.player_id not in sessions:
                        session_id = f"s_{player.player_id}_d{day:03d}_1"
                        sessions[player.player_id] = session_id
                        self._emit("session_start", day, session_id=session_id,
                                   player_id=player.player_id, session_index=1)
                order += 1
                specs.append(self._spec(day, order, lobby, sessions))
            results = self._play(specs)
            for spec, result in zip(specs, results, strict=True):
                stats = {row["player_id"]: row for row in result["players"]}
                for entry in spec["players"]:
                    player_id = entry["player_id"]
                    player = by_id[player_id]
                    played[player_id] += 1
                    remaining[player_id] = max(0, remaining[player_id] - 1)
                    drop, lost = self._update_motivation(
                        player, entry["team_id"], stats[player_id], result, event_severity)
                    if drop >= 0.09 or (lost and player.motivation < 0.30):
                        exited.add(player_id)
                        remaining[player_id] = 0
        self.total_matches += order

        for player_id in sessions:
            self._emit("session_end", day, session_id=sessions[player_id], player_id=player_id,
                       matches_in_session=played[player_id], early_exit=player_id in exited)
        for player in active:
            self._close_day(player, day, played[player.player_id])
        self.players = [p for p in self.players if not p.churned]
        return len(active), order

    def _close_day(self, player, day, matches):
        """contracts_v2.md Bölüm 3 bırakma kuralı, günlük cevap anahtarı ve yedek oyuncu."""
        player.matches_history[day] = matches
        history, joined = player.matches_history, player.joined_day
        if day - joined + 1 >= 21:
            baseline = sum(history.get(d, 0) for d in range(joined, joined + 7))
            if baseline >= 3:
                recent14 = sum(history.get(d, 0) for d in range(day - 13, day + 1)) / 14.0
                if recent14 < 0.25 * (baseline / 7.0):
                    player.churned, player.churned_day = True, day
        self._record({
            "record_type": "daily_state", "world_id": self.config.world_id, "sim_day": day,
            "player_id": player.player_id, "joined_day": joined,
            "motivation": round(player.motivation, 4), "life_busy": player.life_busy,
            "matches_played": matches, "churned": player.churned, "churned_day": player.churned_day,
        })
        if not player.churned:
            return
        self.total_churned += 1
        if day < self.config.days:
            number = self.total_players_ever + len(self._pending) + 1
            while (player_id := f"{self.config.world_id}_p{number:03d}") in self._used_ids:
                number += 1
            self._used_ids.add(player_id)
            self._pending.append(make_replacement(self.preset, self.rng, player_id, day + 1))

    # ---- çalıştırma ----

    def _flush(self):
        if self.pool is not None and not self.config.dry_run:
            acks = self.pool.flush_all()
            if not self.config.no_kafka and any(a.get("failed") or a.get("dropped") for a in acks):
                raise UnityWorkerError(f"Unity reported lost Kafka events: {acks}")
        if self.producer is not None:
            self.producer.flush()
            for future in self._sends:
                if future is not None and hasattr(future, "get"):
                    future.get(timeout=30)  # teslim edilemeyen olay varsa hata fırlatır
            self._sends = []

    def run(self) -> dict:
        """Dünyayı baştan sona oynatır ve `world_meta.json` içeriğini döndürür (tek kullanımlık)."""
        config = self.config
        own_producer = own_pool = False
        started = perf_counter()
        try:
            if config.no_kafka:
                # Enjekte edilen (test) üreticisi korunur; gerçek Kafka açılmaz.
                pass
            elif self.producer is None:
                from kafka import KafkaProducer
                self.producer = KafkaProducer(
                    bootstrap_servers=config.kafka_bootstrap, acks="all", retries=5,
                    value_serializer=lambda value: json.dumps(value, ensure_ascii=False).encode("utf-8"),
                )
                own_producer = True
            if not config.dry_run and self.pool is None:
                self.pool = UnityWorkerPool(
                    config.parallel_workers, config.exe, time_scale=config.time_scale,
                    capture_dt=config.capture_dt, kafka=config.kafka_bootstrap,
                    topic=config.kafka_topic, no_kafka=config.no_kafka,
                )
                own_pool = True
            self.world_dir.mkdir(parents=True, exist_ok=True)
            with open(self.world_dir / "ground_truth.jsonl", "w", encoding="utf-8", newline="\n") as truth:
                self._truth = truth
                for player in self.players:
                    self._register(player)
                for day in range(1, config.days + 1):
                    active, matches = self._run_day(day)
                    if day % 5 == 0 or day == config.days:
                        print(f"[{config.world_id}] gün {day}/{config.days}: aktif {active}, "
                              f"maç {matches}, bırakan {self.total_churned}, "
                              f"{perf_counter() - started:.0f} sn", flush=True)
            self._flush()
        finally:
            if own_pool:
                self.pool.close_all()
                self.pool = None
            if own_producer:
                self.producer.close()
                self.producer = None

        meta = {
            "world_id": config.world_id, "preset": config.preset, "split": config.split,
            "seed": config.seed, "days": config.days, "players_per_world": self.pool_size,
            "total_matches": self.total_matches, "total_players_ever": self.total_players_ever,
            "total_churned": self.total_churned,
            "churn_rate": self.total_churned / self.total_players_ever,
            "world_events": self.world_events,
        }
        (self.world_dir / "world_meta.json").write_text(
            json.dumps(meta, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        return meta
