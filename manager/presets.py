"""Oyuncu modeli, hazır dünya paketleri ve dünya olayı planı."""

import json
import math
import random
from dataclasses import dataclass, field
from pathlib import Path

GOALS = ("Aggressive", "Cautious", "Collector")
METHODS = ("Straight", "Ambusher", "Shadow", "HitAndRun")
SKILL_TIERS = {"Novice": (0.08, 0.30), "Mid": (0.30, 0.70), "Pro": (0.70, 0.95)}
EVENT_DESCRIPTIONS = {
    "bad_matchmaking": "Eşleştirme dengesiz takımlar kuruyor",
    "server_bug": "Sunucu hatası maç deneyimini bozuyor",
    "patch_shock": "Büyük yama alışılmış oyun düzenini değiştirdi",
}


@dataclass
class Player:
    player_id: str
    skill: float
    patience: float
    focus: float
    competitiveness: float
    normal_daily_matches: float
    motivation: float
    goal: str
    method: str
    joined_day: int = 1
    # Simülasyon durumu
    start_motivation: float = field(init=False)
    churned: bool = False
    churned_day: int | None = None
    life_busy: bool = False
    break_days_left: int = 0
    losing_streak: int = 0
    early_kd: list[float] = field(default_factory=list)
    matches_history: dict[int, int] = field(default_factory=dict)

    def __post_init__(self):
        self.start_motivation = self.motivation


@dataclass(frozen=True)
class Preset:
    name: str
    initial_mix: tuple[tuple[tuple[float, float], float], ...]
    replacement_mix: tuple[tuple[tuple[float, float], float], ...]
    events_per_60_days: tuple[int, int]
    event_kinds: tuple[str, ...]
    event_severity: tuple[float, float]
    event_duration_days: int
    matchmaking_severity: float  # olay yokken de geçerli olan taban sertlik


_BALANCED = ((SKILL_TIERS["Novice"], 0.30), (SKILL_TIERS["Mid"], 0.45), (SKILL_TIERS["Pro"], 0.25))

PRESETS = {
    "dengeli": Preset(
        "dengeli", _BALANCED, _BALANCED, (1, 2), ("bad_matchmaking", "server_bug"), (0.25, 0.45), 2, 0.0,
    ),
    "sert_ortam": Preset(
        "sert_ortam",
        ((SKILL_TIERS["Novice"], 0.20), (SKILL_TIERS["Mid"], 0.35), (SKILL_TIERS["Pro"], 0.45)),
        (((0.10, 0.48), 1.0),),
        (2, 3), ("bad_matchmaking", "server_bug", "patch_shock"), (0.45, 0.75), 3, 0.25,
    ),
}
# Elle yüklenen havuz: yedekler dengeli dağılımdan gelir, dünya olayı yoktur.
PRESETS["custom"] = Preset("custom", _BALANCED, _BALANCED, (0, 0), (), (0.0, 0.0), 0, 0.0)


def _pick_range(rng, mix):
    return rng.choices([r for r, _ in mix], weights=[w for _, w in mix])[0]


def make_player(rng: random.Random, player_id: str, skill_range, joined_day: int = 1) -> Player:
    return Player(
        player_id=player_id,
        skill=round(rng.uniform(*skill_range), 4),
        patience=round(rng.uniform(0.10, 0.95), 4),
        focus=round(rng.uniform(0.10, 0.95), 4),
        competitiveness=round(rng.uniform(0.10, 0.95), 4),
        normal_daily_matches=round(rng.uniform(2.0, 4.5), 4),
        motivation=round(rng.uniform(0.78, 0.95), 4),
        goal=rng.choice(GOALS),
        method=rng.choice(METHODS),
        joined_day=joined_day,
    )


def build_pool(preset: Preset, rng: random.Random, size: int, world_id: str) -> list[Player]:
    """Başlangıç havuzu; beceri katmanları orana göre paylaştırılır (küçük havuzda şans sapması olmaz)."""
    ranges = []
    cumulative = 0.0
    for skill_range, weight in preset.initial_mix:
        cumulative += weight
        ranges += [skill_range] * (round(cumulative * size) - len(ranges))
    rng.shuffle(ranges)
    return [make_player(rng, f"{world_id}_p{i:03d}", r) for i, r in enumerate(ranges, start=1)]


def make_replacement(preset: Preset, rng: random.Random, player_id: str, joined_day: int) -> Player:
    return make_player(rng, player_id, _pick_range(rng, preset.replacement_mix), joined_day)


def plan_world_events(preset: Preset, days: int, rng: random.Random) -> list[dict]:
    """Çakışmayan dünya olayları; ilk hafta olaysızdır."""
    duration = preset.event_duration_days
    low, high = preset.events_per_60_days
    if high == 0 or days < 8 + duration:
        return []
    count = max(1, round(rng.randint(low, high) * days / 60))
    taken, events = set(), []
    starts = list(range(8, days - duration + 2))
    rng.shuffle(starts)
    for start in starts:
        if len(events) == count:
            break
        span = set(range(start, start + duration))
        if span & taken:
            continue
        taken |= span
        kind = rng.choice(preset.event_kinds)
        events.append({
            "sim_day": start, "duration_days": duration, "kind": kind,
            "severity": round(rng.uniform(*preset.event_severity), 3),
            "description": EVENT_DESCRIPTIONS[kind],
        })
    return sorted(events, key=lambda event: event["sim_day"])


def load_custom_pool(json_path) -> list[Player]:
    """JSON listesi (veya `{"players": [...]}`); `player_id` ve `skill` zorunlu, diğerleri isteğe bağlı."""
    data = json.loads(Path(json_path).read_text(encoding="utf-8-sig"))
    rows = data.get("players") if isinstance(data, dict) else data
    if not isinstance(rows, list) or not rows:
        raise ValueError("custom pool must be a non-empty list of players")
    players, seen = [], set()
    for row in rows:
        if not isinstance(row, dict) or not isinstance(row.get("player_id"), str) or not row["player_id"]:
            raise ValueError("every player needs a non-empty player_id")
        player_id = row["player_id"]
        if player_id in seen:
            raise ValueError(f"duplicate player_id: {player_id}")
        seen.add(player_id)
        values = {"patience": 0.5, "focus": 0.5, "competitiveness": 0.5, "motivation": 0.85,
                  "normal_daily_matches": 3.0, **row}
        if "skill" not in values:
            raise ValueError(f"{player_id}: skill is required")
        for name in ("skill", "patience", "focus", "competitiveness", "motivation", "normal_daily_matches"):
            value = float(values[name])
            limit = 20.0 if name == "normal_daily_matches" else 1.0
            if not math.isfinite(value) or not 0.0 <= value <= limit:
                raise ValueError(f"{player_id}: {name} must be between 0 and {limit:g}")
            values[name] = value
        goal, method = values.get("goal", GOALS[0]), values.get("method", METHODS[0])
        if goal not in GOALS or method not in METHODS:
            raise ValueError(f"{player_id}: unknown goal or method")
        players.append(Player(
            player_id=player_id, skill=values["skill"], patience=values["patience"], focus=values["focus"],
            competitiveness=values["competitiveness"], motivation=values["motivation"],
            normal_daily_matches=values["normal_daily_matches"], goal=goal, method=method,
        ))
    return players
