"""Arayüzün okuma katmanı: JSON/Parquet dosyalarını `mtime` imzasıyla önbelleğe alır.

Hiçbir dosyaya yazmaz. Eksik veya yarım yazılmış dosya boş yapı olarak döner;
yarım okuma önbelleğe alınmaz, sonraki istekte yeniden denenir.
"""

import json
import re
import socket
import threading
from pathlib import Path

import numpy as np
import pandas as pd

SAFE_ID = re.compile(r"[A-Za-z0-9_][A-Za-z0-9._\-]*")
TEAMS = (0, 1, 2, 3)
PRESETS = ("dengeli", "sert_ortam")
TIERS = ("Novice", "Mid", "Pro")
AXES = ("patience", "focus", "competitiveness")
PROFILE_FIELDS = ("skill", "goal", "method", "patience", "focus", "competitiveness", "normal_daily_matches")
SIGNALS = ("activity_ratio_7d_vs_base", "kd_ratio_vs_base", "accuracy_ratio_vs_base",
           "early_exit_rate_7d", "losing_streak_recent")
RULE = "rule_3d_absent"
RETAINED_MIN = 3
GROUP_LIMIT = 25


def ratio(numerator, denominator):
    """Payda 0/boşsa None."""
    if denominator is None or pd.isna(denominator) or denominator == 0 or pd.isna(numerator):
        return None
    return float(numerator) / float(denominator)


def mean(values):
    values = [v for v in values if v is not None and not pd.isna(v)]
    return float(sum(values)) / len(values) if values else None


def tier_of(skill):
    if skill is None:
        return None
    return "Novice" if skill < 0.30 else "Mid" if skill < 0.70 else "Pro"


def level_of(value):
    return "Düşük" if value < 0.33 else "Yüksek" if value > 0.66 else "Orta"


def records(frame):
    return frame.to_dict(orient="records") if len(frame) else []


def column_sum(frame, column):
    return float(frame[column].sum()) if column in frame else 0.0


class DataStore:
    def __init__(self, root="."):
        self.root = Path(root).resolve()
        self.parquet_dir = self.root / "data" / "parquet"
        self.worlds_dir = self.root / "worlds"
        self.reports_dir = self.root / "reports"
        self.config_path = self.root / "config" / "sim_params.json"
        self._lock = threading.RLock()
        self._files = {}
        self._views = {}
        self.load_errors = {}

    # ---- önbellek ----

    def clear(self):
        with self._lock:
            self._files.clear()
            self._views.clear()
            self.load_errors.clear()

    @staticmethod
    def _stat(path):
        try:
            info = path.stat()
        except OSError:
            return (str(path), None, None)
        return (str(path), info.st_mtime_ns, info.st_size)

    def _signature(self):
        paths = [self.worlds_dir / "manifest.json", self.parquet_dir / "inferred_churn_days.json",
                 self.reports_dir / "model_results.json", self.reports_dir / "test_predictions.parquet"]
        paths += sorted(self.parquet_dir.glob("*/*.parquet"))
        paths += sorted(self.worlds_dir.glob("*/world_meta.json"))
        paths += sorted(self.worlds_dir.glob("*/ground_truth.jsonl"))
        return tuple(self._stat(p) for p in paths)

    def _view(self, key, builder):
        with self._lock:
            signature = self._signature()
            cached = self._views.get(key)
            if cached and cached[0] == signature:
                return cached[1]
            self.load_errors.clear()
            value = builder()
            if not self.load_errors:
                self._views[key] = (signature, value)
            return value

    def _load(self, path, signature, reader, default):
        with self._lock:
            key = str(path)
            cached = self._files.get(key)
            if cached and cached[0] == signature:
                return cached[1]
            if all(item[1] is None for item in signature):
                return default
            try:
                value = reader()
            except Exception as exc:  # yarım yazılmış/bozuk dosya arayüzü düşürmemeli
                self.load_errors[key] = f"{type(exc).__name__}: {exc}"
                return default
            self._files[key] = (signature, value)
            return value

    def _json(self, path, default):
        return self._load(path, (self._stat(path),),
                          lambda: json.loads(path.read_text(encoding="utf-8-sig")), default)

    def _table(self, name):
        directory = self.parquet_dir / name
        signature = tuple(self._stat(p) for p in sorted(directory.glob("*.parquet")))
        return self._load(directory, signature, lambda: pd.read_parquet(directory), pd.DataFrame())

    def _predictions(self):
        path = self.reports_dir / "test_predictions.parquet"
        return self._load(path, (self._stat(path),), lambda: pd.read_parquet(path), pd.DataFrame())

    def _results(self):
        return self._json(self.reports_dir / "model_results.json", {})

    def _truth(self, world_id):
        """{"profiles": {pid: {...}}, "daily": DataFrame}; churned_day profile'a işlenir."""
        path = self.worlds_dir / world_id / "ground_truth.jsonl"

        def read():
            profiles, daily = {}, []
            with open(path, encoding="utf-8-sig") as handle:
                for line in handle:
                    if not line.strip():
                        continue
                    row = json.loads(line)
                    profile = profiles.setdefault(row["player_id"], {
                        "player_id": row["player_id"], "joined_day": row.get("joined_day"), "churned_day": None})
                    if row.get("record_type") == "profile":
                        profile.update({k: row.get(k) for k in PROFILE_FIELDS})
                    elif row.get("record_type") == "daily_state":
                        daily.append(row)
                        if row.get("churned_day") is not None and profile["churned_day"] is None:
                            profile["churned_day"] = row["churned_day"]
            return {"profiles": profiles, "daily": pd.DataFrame(daily)}

        return self._load(path, (self._stat(path),), read, {"profiles": {}, "daily": pd.DataFrame()})

    # ---- ortak yardımcılar ----

    def _world_ids(self):
        if not self.worlds_dir.is_dir():
            return []
        return sorted(
            p.name for p in self.worlds_dir.iterdir()
            if p.is_dir() and SAFE_ID.fullmatch(p.name)
            and ((p / "world_meta.json").is_file() or (p / "ground_truth.jsonl").is_file()))

    def _meta(self, world_id):
        meta = self._json(self.worlds_dir / world_id / "world_meta.json", {})
        return {**meta, "world_id": world_id, "complete": bool(meta)}

    def _world_frame(self, name, world_id):
        frame = self._table(name)
        if "world_id" not in frame:
            return pd.DataFrame()
        return frame[frame["world_id"] == world_id]

    @staticmethod
    def _matches(card):
        """Maç başına bir satır: kazanan, toplam puan/öldürme/hasar/çekirdek."""
        if not len(card):
            return pd.DataFrame(columns=["winner_team", "total_score", "kills", "damage", "cores"])
        teams = card[card["team_id"] >= 0].groupby(["world_id", "match_id", "team_id"])["team_score"].first()
        matches = card.groupby(["world_id", "match_id"]).agg(
            winner_team=("winner_team", "first"), kills=("kills", "sum"),
            damage=("damage_dealt", "sum"), cores=("cores_deposited", "sum"))
        matches["total_score"] = teams.groupby(level=[0, 1]).sum(min_count=1)
        return matches

    def _balance(self, card):
        matches = self._matches(card)
        decided = matches["winner_team"].dropna()
        scores = matches["total_score"].dropna()
        return {
            "matches": int(len(matches)),
            "team_win_rates": [ratio((decided == team).sum(), len(decided)) for team in TEAMS],
            "draw_rate": ratio((decided == -1).sum(), len(decided)),
            "zero_score_rate": ratio((scores == 0).sum(), len(scores)),
            "blowout_rate": mean(card["blowout_loss"]) if len(card) else None,
            "avg_kills_per_match": mean(matches["kills"]),
            "avg_damage_per_match": mean(matches["damage"]),
            "avg_cores_per_match": mean(matches["cores"]),
        }

    def _player_rows(self, world_id):
        """Dünyadaki her oyuncu için tek satır (gözlenen özet + gizli profil)."""
        truth = self._truth(world_id)
        card = self._world_frame("match_player_card", world_id)
        daily = self._world_frame("daily_player_summary", world_id)
        preds = self._predictions()
        best = self._results().get("best_model")
        column = f"{best}_probability"

        cards = card.groupby("player_id").agg(
            matches_total=("match_id", "count"), kills=("kills", "sum"), deaths=("deaths", "sum"),
            hit=("shots_hit", "sum"), fired=("shots_fired", "sum"), avg_damage=("damage_dealt", "mean"),
            cores_deposited=("cores_deposited", "sum")).to_dict("index") if len(card) else {}
        days = daily.groupby("player_id").agg(
            baseline=("baseline_matches_7d", "max"), early_exits=("early_exits_count", "sum"),
            sessions=("sessions_count", "sum"), joined_day=("joined_day", "min")).to_dict("index") \
            if len(daily) else {}
        risk = {}
        if column in preds:
            risk = preds[preds["world_id"] == world_id].groupby("player_id")[column].max().to_dict()
        busy, motivation = {}, {}
        states = truth["daily"]
        if len(states):
            busy = states.groupby("player_id")["life_busy"].sum().to_dict()
            motivation = states.sort_values("sim_day").groupby("player_id")["motivation"].last().to_dict()

        rows = []
        for player_id in sorted(set(truth["profiles"]) | set(cards) | set(days)):
            profile = truth["profiles"].get(player_id, {})
            c, d = cards.get(player_id, {}), days.get(player_id, {})
            baseline = d.get("baseline")
            rows.append({
                "world_id": world_id, "player_id": player_id,
                "joined_day": profile.get("joined_day", d.get("joined_day")),
                "matches_total": c.get("matches_total", 0),
                "baseline_matches_7d": baseline,
                "retained_baseline": None if baseline is None else bool(baseline >= RETAINED_MIN),
                "avg_kd": ratio(c.get("kills"), c.get("deaths")),
                "avg_accuracy": ratio(c.get("hit"), c.get("fired")),
                "avg_damage": c.get("avg_damage"),
                "cores_deposited": c.get("cores_deposited", 0),
                "early_exits": d.get("early_exits", 0),
                "sessions": d.get("sessions", 0),
                "busy_days": busy.get(player_id, 0),
                "churned_day": profile.get("churned_day"),
                "max_risk": risk.get(player_id),
                "last_motivation": motivation.get(player_id),
                "tier": tier_of(profile.get("skill")),
                **{k: profile.get(k) for k in PROFILE_FIELDS},
            })
        return rows

    # ---- genel ----

    def _validation(self):
        def build():
            empty = {"ok": None, "forbidden_column_count": None, "mismatch_count": None,
                     "players_checked": 0, "labels_checked": 0, "error": None}
            if not (self.parquet_dir / "inferred_churn_days.json").is_file():
                return {**empty, "error": "Pipeline çıktısı henüz yok."}
            try:
                from pipeline.validate import validate_pipeline
                result = validate_pipeline(self.parquet_dir, self.worlds_dir)
            except Exception as exc:
                return {**empty, "ok": False, "error": f"{type(exc).__name__}: {exc}"}
            keys = ("ok", "forbidden_column_count", "mismatch_count", "players_checked", "labels_checked",
                    "forbidden_columns", "mismatch_examples", "worlds_not_in_pipeline")
            return {**{k: result.get(k) for k in keys}, "error": None}

        return self._view("validation", build)

    @staticmethod
    def _ping(host="localhost", port=9092, timeout=0.15):
        try:
            with socket.create_connection((host, port), timeout=timeout):
                return True
        except OSError:
            return False

    def health(self):
        # Önce doğrulama: view yeniden kurulursa load_errors sıfırlanır.
        validation = self._validation()
        tables = {name: int(len(self._table(name)))
                  for name in ("match_player_card", "daily_player_summary", "labeled_dataset")}
        return {
            "kafka": self._ping(),
            "unity_exe": (self.root / "Builds" / "Headless" / "Breakpoint.exe").is_file(),
            "parquet_rows": tables,
            "validation": validation,
            "load_errors": dict(self.load_errors),
        }

    def config_view(self):
        return self._json(self.config_path, {})

    # ---- dünyalar ----

    def list_worlds(self):
        def build():
            rows = []
            for world_id in self._world_ids():
                meta = self._meta(world_id)
                card = self._world_frame("match_player_card", world_id)
                daily = self._world_frame("daily_player_summary", world_id)
                balance = self._balance(card)
                scores = card[card["team_id"] >= 0].groupby(["match_id", "team_id"])["team_score"].first() \
                    if len(card) else []
                rows.append({
                    **meta,
                    "parquet_matches": balance["matches"],
                    "avg_kills_per_match": balance["avg_kills_per_match"],
                    "avg_score": mean(scores),
                    "avg_accuracy": ratio(column_sum(card, "shots_hit"), column_sum(card, "shots_fired")),
                    "blowout_rate": balance["blowout_rate"],
                    "early_exit_rate": ratio(column_sum(daily, "early_exits_count"),
                                             column_sum(daily, "sessions_count")),
                    "draw_rate": balance["draw_rate"],
                })
            return rows

        return self._view("worlds", build)

    def world_detail(self, world_id):
        if world_id not in self._world_ids():
            return None

        def build():
            meta = self._meta(world_id)
            truth = self._truth(world_id)
            card = self._world_frame("match_player_card", world_id)
            daily = self._world_frame("daily_player_summary", world_id)
            states = truth["daily"]
            churn_days = [p["churned_day"] for p in truth["profiles"].values() if p["churned_day"] is not None]
            last = max([int(meta.get("days") or 0)]
                       + [int(f["sim_day"].max()) for f in (card, daily, states) if len(f)])
            series = []
            for day in range(1, last + 1):
                c = card[card["sim_day"] == day] if len(card) else card
                d = daily[daily["sim_day"] == day] if len(daily) else daily
                s = states[states["sim_day"] == day] if len(states) else states
                events = [e for e in meta.get("world_events", [])
                          if e["sim_day"] <= day < e["sim_day"] + e["duration_days"]]
                series.append({
                    "sim_day": day,
                    "matches": int(c["match_id"].nunique()) if len(c) else 0,
                    "active_players": int((d["matches_played"] > 0).sum()) if len(d) else 0,
                    "cumulative_churned": sum(1 for x in churn_days if x <= day),
                    "avg_motivation": mean(s["motivation"]) if len(s) else None,
                    "busy_players": int(s["life_busy"].sum()) if len(s) else 0,
                    "avg_kd": ratio(column_sum(c, "kills"), column_sum(c, "deaths")),
                    "avg_accuracy": ratio(column_sum(c, "shots_hit"), column_sum(c, "shots_fired")),
                    "blowout_rate": mean(c["blowout_loss"]) if len(c) else None,
                    "early_exits": int(column_sum(d, "early_exits_count")),
                    "world_event_active": bool(events) or bool(column_sum(d, "world_event_active")),
                    "world_event_severity": max((e["severity"] for e in events), default=0.0),
                })
            return {"meta": meta, "daily": series, "players": self._player_rows(world_id)}

        return self._view(f"world:{world_id}", build)

    def player_detail(self, world_id, player_id):
        if world_id not in self._world_ids():
            return None
        summary = next((p for p in self.world_detail(world_id)["players"] if p["player_id"] == player_id), None)
        if summary is None:
            return None

        def build():
            truth = self._truth(world_id)
            card = self._world_frame("match_player_card", world_id)
            daily = self._world_frame("daily_player_summary", world_id)
            preds = self._predictions()
            best = self._results().get("best_model")
            by_day = {}

            def rows_of(frame):
                return records(frame[frame["player_id"] == player_id]) if "player_id" in frame else []

            for row in rows_of(daily):
                by_day[int(row["sim_day"])] = dict(row)
            for row in rows_of(truth["daily"]):
                target = by_day.setdefault(int(row["sim_day"]), {"sim_day": int(row["sim_day"])})
                target.update(motivation=row.get("motivation"), life_busy=row.get("life_busy"))
                target.setdefault("matches_played", row.get("matches_played"))
            if len(preds):
                for row in rows_of(preds[preds["world_id"] == world_id]):
                    target = by_day.setdefault(int(row["sim_day"]), {"sim_day": int(row["sim_day"])})
                    target.update(
                        risk=row.get(f"{best}_probability"), prediction=row.get(f"{best}_prediction"),
                        rule_prediction=row.get(f"{RULE}_prediction"), will_churn_7d=row.get("will_churn_7d"))
            matches = rows_of(card)
            matches.sort(key=lambda m: (m["sim_day"], str(m["match_id"])))
            profile = truth["profiles"].get(player_id, {})
            hidden = {k: profile.get(k) for k in PROFILE_FIELDS}
            hidden["tier"] = tier_of(profile.get("skill"))
            observed = {k: v for k, v in summary.items()
                        if k not in hidden and k not in ("last_motivation", "busy_days")}
            return {
                "world_id": world_id, "player_id": player_id, "preset": self._meta(world_id).get("preset"),
                "best_model": best, "threshold": self._results().get("models", {}).get(best, {})
                .get("test", {}).get("threshold"),
                "profile": observed, "ground_truth_profile": {**hidden, "busy_days": summary["busy_days"]},
                "daily": [by_day[day] for day in sorted(by_day)], "matches": matches,
            }

        return self._view(f"player:{world_id}:{player_id}", build)

    # ---- tanı ----

    def diagnostics(self):
        return self._view("diagnostics", self._build_diagnostics)

    def _build_diagnostics(self):
        players, joined = [], []
        for world_id in self._world_ids():
            preset = self._meta(world_id).get("preset")
            players += [{**p, "preset": preset} for p in self._player_rows(world_id)]
            states = self._truth(world_id)["daily"]
            if len(states):
                joined.append(states[["world_id", "player_id", "sim_day", "motivation", "life_busy"]])
        profiled = [p for p in players if p["skill"] is not None]

        def group(members):
            return {
                "players": len(members),
                "churn_rate": ratio(sum(p["churned_day"] is not None for p in members), len(members)),
                "avg_kd": mean([p["avg_kd"] for p in members]),
                "avg_matches": mean([p["matches_total"] for p in members]),
                "avg_early_exits": mean([p["early_exits"] for p in members]),
            }

        by_tier = [{"tier": tier, "preset": preset,
                    **group([p for p in profiled if p["tier"] == tier and p["preset"] == preset])}
                   for tier in TIERS for preset in PRESETS]
        by_personality = [{"axis": axis, "level": level,
                           **group([p for p in profiled
                                    if p[axis] is not None and level_of(p[axis]) == level])}
                          for axis in AXES for level in ("Düşük", "Orta", "Yüksek")]

        states = pd.concat(joined, ignore_index=True) if joined else pd.DataFrame()
        daily = self._table("daily_player_summary")
        merged = pd.DataFrame()
        if len(states) and len(daily):
            merged = daily.merge(states, on=["world_id", "player_id", "sim_day"], how="inner")

        bins = []
        for label, low, high in (("0.0-0.25", 0.0, 0.25), ("0.25-0.50", 0.25, 0.5),
                                 ("0.50-0.75", 0.5, 0.75), ("0.75-1.0", 0.75, 1.01)):
            part = merged[(merged["motivation"] >= low) & (merged["motivation"] < high)
                          & (merged["matches_played"] > 0)] if len(merged) else merged
            played = column_sum(part, "matches_played")
            bins.append({
                "bin": label, "player_days": int(len(part)), "matches": int(played),
                "accuracy": ratio(column_sum(part, "shots_hit"), column_sum(part, "shots_fired")),
                "kd": ratio(column_sum(part, "kills"), column_sum(part, "deaths")),
                "deaths_per_match": ratio(column_sum(part, "deaths"), played),
                "cores_per_match": ratio(column_sum(part, "cores_deposited"), played),
                "early_exit_rate": ratio(column_sum(part, "early_exits_count"),
                                         column_sum(part, "sessions_count")),
            })

        return {
            "by_skill_tier": by_tier,
            "by_personality": by_personality,
            "motivation_vs_gameplay": bins,
            "match_balance": self._balance(self._table("match_player_card")),
            "life_busy_analysis": self._life_busy(merged, states),
        }

    def _life_busy(self, merged, states):
        busy = merged[merged["life_busy"] == True] if len(merged) else merged  # noqa: E712
        out = {
            "busy_player_days": int(len(busy)),
            "absent_3d_share_all_worlds": ratio((busy["days_since_last_login"] >= 3).sum(), len(busy))
            if len(busy) else None,
            "test_busy_rows": 0, "rule_false_alarm_rate": None, "ml_false_alarm_rate": None,
            "rule_false_alarms": 0, "ml_false_alarms": 0, "best_model": self._results().get("best_model"),
        }
        preds = self._predictions()
        ml = f"{out['best_model']}_prediction"
        if not len(preds) or not len(states) or ml not in preds:
            return out
        rows = preds.merge(states, on=["world_id", "player_id", "sim_day"], how="inner")
        rows = rows[(rows["life_busy"] == True) & (rows["will_churn_7d"] == 0)]  # noqa: E712
        out.update(
            test_busy_rows=int(len(rows)),
            rule_false_alarms=int(rows[f"{RULE}_prediction"].sum()),
            ml_false_alarms=int(rows[ml].sum()),
            rule_false_alarm_rate=ratio(rows[f"{RULE}_prediction"].sum(), len(rows)),
            ml_false_alarm_rate=ratio(rows[ml].sum(), len(rows)))
        return out

    # ---- modeller ----

    def models_view(self):
        return self._view("models", self._build_models)

    def _build_models(self):
        results = self._results()
        best = results.get("best_model")
        column, flag = f"{best}_probability", f"{best}_prediction"
        preds = self._predictions()
        empty_groups = {name: {"rows": 0, "players": 0, "items": []} for name in
                        ("ml_only_hits", "rule_false_alarms_spared", "ml_false_positives", "ml_false_negatives")}
        out = {**results, "top_risk_players": list(results.get("top_risk_players", [])),
               "early_warning_players": [], "disagreements": empty_groups}
        if not len(preds) or column not in preds:
            return out

        keys = ["world_id", "player_id", "sim_day"]
        daily = self._table("daily_player_summary")
        rows = preds
        if len(daily):
            rows = preds.merge(daily[keys + [s for s in SIGNALS if s in daily]], on=keys, how="left")

        def item(row):
            return {
                "world_id": row["world_id"], "player_id": row["player_id"], "sim_day": row["sim_day"],
                "risk": row[column], "ml_prediction": row[flag], "rule_prediction": row[f"{RULE}_prediction"],
                "will_churn_7d": row["will_churn_7d"], "days_since_last_login": row["days_since_last_login"],
                **{s: row.get(s) for s in SIGNALS},
            }

        def pick(frame, order, ascending):
            ordered = frame.sort_values(order + keys, ascending=ascending + [True] * len(keys))
            unique = ordered.drop_duplicates(keys[:2])
            return {"rows": int(len(frame)), "players": int(len(unique)),
                    "items": [item(r) for r in records(unique.head(GROUP_LIMIT))]}

        y, ml, rule = rows["will_churn_7d"] == 1, rows[flag] == 1, rows[f"{RULE}_prediction"] == 1
        out["early_warning_players"] = pick(
            rows[rows["days_since_last_login"] <= 2], [column], [False])["items"]
        out["disagreements"] = {
            "ml_only_hits": pick(rows[y & ml & ~rule], [column], [False]),
            "rule_false_alarms_spared": pick(rows[~y & rule & ~ml], ["days_since_last_login", column],
                                             [False, True]),
            "ml_false_positives": pick(rows[~y & ml], [column], [False]),
            "ml_false_negatives": pick(rows[y & ~ml], [column], [True]),
        }
        lookup = rows.set_index(keys)
        enriched = []
        for top in out["top_risk_players"]:
            key = (top["world_id"], top["player_id"], top["sim_day"])
            extra = {}
            if key in lookup.index:
                extra = {k: lookup.loc[[key]].iloc[0][k]
                         for k in ("days_since_last_login", "will_churn_7d")}
            enriched.append({**top, **extra})
        out["top_risk_players"] = enriched
        return out

    # ---- genel bakış ----

    def overview(self):
        # Doğrulama kendi önbelleğinde; view içinde view load_errors'u sıfırlayacağı için önce alınır.
        validation = self._validation()
        worlds = self.list_worlds()
        balance = self.diagnostics()["match_balance"]
        models = self.models_view()

        def total(key, rows):
            return sum(w.get(key) or 0 for w in rows)

        presets = []
        for preset in PRESETS:
            members = [w for w in worlds if w.get("preset") == preset]
            presets.append({
                "preset": preset, "worlds": len(members),
                "matches": total("total_matches", members),
                "players": total("total_players_ever", members),
                "churned": total("total_churned", members),
                "churn_rate": ratio(total("total_churned", members), total("total_players_ever", members)),
                **{k: mean([w.get(k) for w in members]) for k in
                   ("avg_kills_per_match", "avg_score", "avg_accuracy", "blowout_rate",
                    "early_exit_rate", "draw_rate")},
            })

        best = models.get("best_model")
        scores = models.get("models", {})

        def brief(name):
            test = scores.get(name, {}).get("test", {})
            return {"name": name, **{k: test.get(k) for k in ("f1", "pr_auc", "precision", "recall")}}

        daily = self._table("daily_player_summary")
        unretained = None
        if len(daily):
            baseline = daily.groupby(["world_id", "player_id"])["baseline_matches_7d"].max()
            unretained = ratio((baseline < RETAINED_MIN).sum(), len(baseline))
        kpis = {
            "worlds": len(worlds),
            "total_matches": total("total_matches", worlds),
            "total_players": total("total_players_ever", worlds),
            "total_churned": total("total_churned", worlds),
            "churn_rate": ratio(total("total_churned", worlds), total("total_players_ever", worlds)),
            "unretained_rate": unretained,
        }
        summary = {"best": brief(best) if best in scores else None,
                   "rule": brief(RULE) if RULE in scores else None}
        return {"kpis": kpis, "presets": presets, "model_summary": summary, "worlds": worlds,
                "alerts": self._alerts(validation, presets, unretained, balance, models, summary)}

    @staticmethod
    def _alerts(validation, presets, unretained, balance, models, summary):
        alerts = []

        def add(level, title, detail, tab):
            alerts.append({"level": level, "title": title, "detail": detail, "target_tab": tab})

        def pct(value):
            return "—" if value is None else f"%{value * 100:.1f}"

        if validation["ok"] is None:
            add("warn", "Pipeline doğrulaması yapılamadı", validation["error"] or "", "run")
        elif validation["ok"]:
            add("ok", "Sızıntı yok, etiketler %100 uyumlu",
                f"{validation['players_checked']} oyuncu, {validation['labels_checked']} etiket kontrol edildi.", "run")
        else:
            add("issue", "Gizli sütun sızıntısı veya etiket uyuşmazlığı",
                validation["error"] or f"{validation['forbidden_column_count']} yasak sütun, "
                f"{validation['mismatch_count']} uyuşmazlık.", "run")

        rates = {p["preset"]: p["churn_rate"] for p in presets}
        if None not in (rates.get("dengeli"), rates.get("sert_ortam")):
            gap = rates["sert_ortam"] - rates["dengeli"]
            add("ok" if gap >= 0.05 else "warn",
                "Sert ortam daha çok oyuncu kaybettiriyor" if gap >= 0.05
                else "Sert ortam, dengeliden belirgin ayrışmıyor",
                f"Bırakma: dengeli {pct(rates['dengeli'])}, sert ortam {pct(rates['sert_ortam'])} "
                f"(fark {gap * 100:+.1f} puan; beklenen en az +5).", "quality")

        if unretained is not None:
            level = "issue" if unretained > 0.30 else "warn" if unretained > 0.15 else "ok"
            add(level, "Tutunamayan oyuncu oranı " + ("makul" if level == "ok" else "yüksek"),
                f"İlk haftada {RETAINED_MIN} maçtan az oynayanlar: {pct(unretained)} (eşik %15).", "worlds")

        draw, zero = balance["draw_rate"], balance["zero_score_rate"]
        if draw is not None or zero is not None:
            high = (draw or 0) > 0.10 or (zero or 0) > 0.10
            add("warn" if high else "ok", "Berabere / 0 puanlı maç " + ("oranı yüksek" if high else "oranı düşük"),
                f"Berabere {pct(draw)}, 0 puanlı {pct(zero)} (eşik %10).", "quality")

        wins = balance["team_win_rates"]
        if all(w is not None for w in wins):
            spread = max(abs(w - 0.25 * (1 - (draw or 0))) for w in wins)
            add("warn" if spread > 0.07 else "ok",
                "Takım galibiyetleri " + ("dengesiz" if spread > 0.07 else "dengeli"),
                " · ".join(f"T{i} {pct(w)}" for i, w in enumerate(wins)), "quality")

        known = [p for p in models.get("top_risk_players", []) if p.get("days_since_last_login") is not None]
        if known:
            late = sum(p["days_since_last_login"] >= 3 for p in known)
            share = late / len(known)
            add("warn" if share > 0.5 else "ok",
                "Risk listesi geç yakalananlarla dolu" if share > 0.5 else "Risk listesi erken müdahaleye uygun",
                f"En riskli {len(known)} kaydın {late} tanesi zaten 3+ gündür yok.", "models")

        best, rule = summary["best"], summary["rule"]
        if best and rule and None not in (best["f1"], rule["f1"], best["pr_auc"], rule["pr_auc"]):
            won = (best["f1"] > rule["f1"]) + (best["pr_auc"] > rule["pr_auc"])
            add(("issue", "warn", "ok")[won],
                ("Model basit kuralı geçemiyor", "Model kuralı yalnız bir ölçütte geçiyor",
                 "Model basit kuralı geçiyor")[won],
                f"Test F1 {best['f1']:.3f} / kural {rule['f1']:.3f}; "
                f"PR-AUC {best['pr_auc']:.3f} / kural {rule['pr_auc']:.3f}.", "models")
        else:
            add("warn", "Model sonucu yok", "Model Eğit işini çalıştırın.", "run")

        order = {"issue": 0, "warn": 1, "ok": 2}
        return sorted(alerts, key=lambda a: order[a["level"]])
