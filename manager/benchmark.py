"""Calibrate Breakpoint's timing, telemetry volume, and production capacity."""

import argparse
import json
import math
from datetime import datetime, timezone
from itertools import product
from pathlib import Path
from statistics import mean
from time import perf_counter
from uuid import uuid4

from .unity_worker import UnityWorkerError, UnityWorkerPool


TIMINGS = [
    {"mode": "time_scale", "capture_dt": None, "time_scale": scale}
    for scale in (1.0, 5.0, 10.0, 20.0, 40.0)
] + [
    {"mode": "capture_dt", "capture_dt": step, "time_scale": 1.0}
    for step in (0.0333333, 0.05)
]
GOALS = ("Aggressive", "Cautious", "Collector")
METHODS = ("Straight", "Ambusher", "Shadow", "HitAndRun")


def make_specs(world_id, seeds, duration, countdown, position_hz):
    specs = []
    for order, seed in enumerate(seeds, start=1):
        match_id = f"{world_id}-{order}"
        players = []
        for team, slot in product(range(4), range(3)):
            index = team * 3 + slot
            players.append({
                "player_id": f"{world_id}-p{index:02d}",
                "session_id": f"{match_id}-p{index:02d}",
                "team_id": team,
                # Interleave each skill tier across the four teams.
                "skill": 0.15 + 0.75 * (4 * slot + team) / 11,
                "goal": GOALS[slot],
                "method": METHODS[index % len(METHODS)],
                "motivation": 1.0,
                "patience": 0.5,
                "focus": 0.5,
                "competitiveness": 0.5,
            })
        specs.append({
            "world_id": world_id,
            "sim_day": 1,
            "match_order": order,
            "match_id": match_id,
            "seed": seed,
            "match_duration_s": duration,
            "tower_countdown_s": countdown,
            "enable_objective": True,
            "position_hz": position_hz,
            "players": players,
        })
    return specs


def summarize_matches(results):
    scores = [sum(result["scores"]) for result in results]
    events = mean(result["events_emitted"] for result in results)
    summary = {
        "wall_seconds": mean(result["wall_seconds"] for result in results),
        "avg_total_score": mean(scores),
        "non_zero_score_rate": mean(score != 0 for score in scores),
        "avg_events_emitted": events,
        "est_mb_per_match": events * 230 / 1e6,
    }
    for field, metric in [
        ("kills", "avg_kills"),
        ("deaths", "avg_deaths"),
        ("damage_dealt", "avg_damage"),
        ("cores_deposited", "avg_cores_deposited"),
    ]:
        summary[metric] = mean(
            sum(player[field] for player in result["players"]) for result in results
        )
    return summary


def select_timing(rows, *, no_kafka):
    reference = rows[0]
    for row in rows:
        metrics = ["avg_kills", "avg_damage"]
        if no_kafka:
            metrics.append("avg_deaths")
        elif reference["avg_events_emitted"] > 0 or row["avg_events_emitted"] > 0:
            metrics.append("avg_events_emitted")
        row["relative_differences"] = {
            metric: abs(row[metric] - reference[metric]) / max(reference[metric], 1.0)
            for metric in metrics
        }
        row["max_relative_difference"] = max(row["relative_differences"].values())
        row["fidelity_ok"] = row["max_relative_difference"] <= 0.15

    qualified = [row for row in rows[1:] if row["fidelity_ok"]]
    if qualified:
        return max([reference, *qualified], key=lambda row: row["speedup"]), None
    fallback = min(rows[1:], key=lambda row: (row["max_relative_difference"], -row["speedup"]))
    return fallback, "%15 sadakat eşiğini geçen alternatif hız modu bulunamadı. En düşük sapmalı alternatif seçildi."


def select_match(rows, *, quick):
    by_settings = {(row["match_duration_s"], row["position_hz"]): row for row in rows}
    candidate = by_settings[180, 2.0]
    duration = 180
    if candidate["avg_total_score"] < 1000 or candidate["avg_cores_deposited"] < 2:
        duration = 120 if quick else 300
    at_two_hz = by_settings[duration, 2.0]
    position_hz = 2.0 if at_two_hz["est_mb_per_match"] * 1000 < 400 else 1.0
    chosen = by_settings[duration, position_hz]
    return {
        "match_duration_s": duration,
        "tower_countdown_s": chosen["tower_countdown_s"],
        "enable_objective": True,
        "position_hz": position_hz,
    }


def size_worlds(matches_per_minute, target_minutes):
    days = 60
    matches_per_player = 2.5
    roster_size = 12
    budget = matches_per_minute * target_minutes
    matches_per_roster = days * matches_per_player
    rosters = 5
    splits = (3, 1, 1)
    for candidate in ((5, 2, 2), (4, 2, 2), (4, 1, 2)):
        if sum(candidate) * rosters * matches_per_roster <= budget:
            splits = candidate
            break
    rosters = max(1, min(rosters, math.floor(budget / (sum(splits) * matches_per_roster))))
    total = int(sum(splits) * rosters * matches_per_roster)
    return {
        "players_per_world": rosters * roster_size,
        "days_per_world": days,
        "avg_matches_per_player_per_day": matches_per_player,
        "train_worlds": splits[0],
        "val_worlds": splits[1],
        "test_worlds": splits[2],
        "estimated_total_matches": total,
        "estimated_total_minutes": total / matches_per_minute,
    }


def run_batch(options, timing, workers, specs):
    with UnityWorkerPool(
        workers, options.exe, time_scale=timing["time_scale"], capture_dt=timing["capture_dt"],
        kafka=options.kafka, topic=options.topic, no_kafka=options.no_kafka,
    ) as pool:
        started = perf_counter()
        results = pool.run_matches(specs)
        flushes = [] if options.no_kafka else pool.flush_all()
        elapsed = perf_counter() - started
    return results, elapsed, flushes


def calibrate(options):
    run_id = f"bench-{uuid4().hex}"
    seeds = [101] if options.quick else [101, 202]
    duration = 30 if options.quick else 60
    fidelity = []
    volume = []
    scaling = []
    warnings = []

    print("Deney 1/4 — Hız ve sadakat", flush=True)
    for index, timing in enumerate(TIMINGS):
        specs = make_specs(f"{run_id}-f{index}", seeds, duration, 25, 2.0)
        results, _, _ = run_batch(options, timing, len(seeds), specs)
        row = summarize_matches(results)
        fidelity.append({
            **row, "timing": timing, "avg_score": row["avg_total_score"],
            "speedup": duration / row["wall_seconds"],
        })
    selected, warning = select_timing(fidelity, no_kafka=options.no_kafka)
    timing = selected["timing"]
    if warning:
        warnings.append(warning)

    print("Deney 2/4 — Maç süresi ve telemetri hacmi", flush=True)
    durations = [(120, 30), (180, 45)] if options.quick else [(180, 45), (300, 45), (600, 60)]
    rates = [1.0, 2.0] if options.quick else [1.0, 2.0, 5.0]
    for index, ((duration, countdown), rate) in enumerate(product(durations, rates)):
        specs = make_specs(f"{run_id}-v{index}", seeds, duration, countdown, rate)
        results, _, _ = run_batch(options, timing, len(seeds), specs)
        volume.append({
            "match_duration_s": duration, "tower_countdown_s": countdown, "position_hz": rate,
            **summarize_matches(results),
        })
    match = select_match(volume, quick=options.quick)
    if options.no_kafka:
        warnings.append("Kafka kapalı. Telemetri boyutu ölçülmedi ve konum sıklığı 2 Hz seçildi.")
    if options.quick and match["match_duration_s"] == 120:
        warnings.append("Hızlı kipte 180 sn üretkenlik eşiğini geçemedi. Ölçülen 120 sn seçildi.")

    print("Deney 3/4 — Paralel ölçekleme", flush=True)
    n_matches = 4 if options.quick else 8
    for workers in (1, 2, 4):
        specs = make_specs(
            f"{run_id}-s{workers}", range(101, 101 + n_matches), match["match_duration_s"],
            match["tower_countdown_s"], match["position_hz"],
        )
        _, elapsed, flushes = run_batch(options, timing, workers, specs)
        throughput = n_matches * 60 / elapsed
        scaling.append({
            "workers": workers, "matches": n_matches, "wall_seconds": elapsed,
            "matches_per_minute": throughput,
            "matches_per_minute_per_worker": throughput / workers,
            "flushes": flushes,
        })
    fastest = max(scaling, key=lambda row: row["matches_per_minute"])
    if any(ack["failed"] or ack["dropped"] for row in scaling for ack in row["flushes"]):
        warnings.append("Ölçekleme deneyinde Kafka olay kaybı görüldü. JSON dosyasındaki flush sayaçlarına bakın.")

    print("Deney 4/4 — Dünya boyutu", flush=True)
    throughput = fastest["matches_per_minute"]
    world = size_worlds(throughput, options.target_minutes)
    if world["estimated_total_minutes"] > options.target_minutes:
        warnings.append("Beş dünyalık asgari plan hedef süreyi aşıyor.")
    return {
        "generated_at": datetime.now(timezone.utc).isoformat(),
        "unity_exe": options.exe,
        "kafka_bootstrap": options.kafka,
        "kafka_topic": "game-events",
        "timing": timing,
        "match": match,
        "parallel_workers": fastest["workers"],
        "measured_matches_per_minute": throughput,
        "world": world,
        "experiments": {
            "quick": options.quick, "kafka_enabled": not options.no_kafka,
            "benchmark_topic": options.topic, "target_minutes": options.target_minutes,
            "fidelity": fidelity, "volume": volume, "scaling": scaling, "warnings": warnings,
        },
    }


def timing_label(timing):
    if timing["mode"] == "capture_dt":
        return f'Sabit adım {timing["capture_dt"]:.7g} sn'
    return f'Time scale {timing["time_scale"]:g}×'


def markdown_table(headers, rows):
    return [
        "| " + " | ".join(headers) + " |",
        "| " + " | ".join("---" for _ in headers) + " |",
        *("| " + " | ".join(map(str, row)) + " |" for row in rows),
    ]


def render_report(config):
    experiments = config["experiments"]
    match = config["match"]
    world = config["world"]
    log_mode = "açık" if experiments["kafka_enabled"] else "kapalı"
    run_mode = "Hızlı" if experiments["quick"] else "Tam"
    lines = [
        "# Breakpoint kalibrasyon raporu", "",
        f'{run_mode} koşu, Kafka {log_mode}, {config["generated_at"]}.', "",
        f'{timing_label(config["timing"])} seçildi. Maç süresi {match["match_duration_s"]} sn, '
        f'kule geri sayımı {match["tower_countdown_s"]} sn, konum sıklığı {match["position_hz"]:g} Hz.',
        f'{config["parallel_workers"]} işçi ile dakikada {config["measured_matches_per_minute"]:.2f} maç ölçüldü.',
        "",
    ]
    lines.extend(f"- {warning}" for warning in experiments["warnings"])
    lines.extend(["", "## 1. Hız ve sadakat", ""])
    lines.extend(markdown_table(
        ("Kip", "Duvar sn", "Hız", "Öldürme", "Ölüm", "Hasar", "Puan", "Çekirdek", "Olay", "Sapma", "Geçti"),
        (
            (timing_label(row["timing"]), f'{row["wall_seconds"]:.2f}', f'{row["speedup"]:.2f}×',
             f'{row["avg_kills"]:.1f}', f'{row["avg_deaths"]:.1f}', f'{row["avg_damage"]:.1f}',
             f'{row["avg_score"]:.1f}', f'{row["avg_cores_deposited"]:.1f}',
             f'{row["avg_events_emitted"]:.1f}', f'{row["max_relative_difference"]:.1%}',
             "Evet" if row["fidelity_ok"] else "Hayır")
            for row in experiments["fidelity"]
        ),
    ))
    lines.extend(["", "## 2. Maç süresi ve telemetri hacmi", ""])
    lines.extend(markdown_table(
        ("Maç sn", "Kule sn", "Konum Hz", "Duvar sn", "Öldürme", "Çekirdek", "Puan", "Pozitif puan", "Olay", "MB/maç"),
        (
            (row["match_duration_s"], row["tower_countdown_s"], row["position_hz"],
             f'{row["wall_seconds"]:.2f}', f'{row["avg_kills"]:.1f}', f'{row["avg_cores_deposited"]:.1f}',
             f'{row["avg_total_score"]:.1f}', f'{row["non_zero_score_rate"]:.1%}',
             f'{row["avg_events_emitted"]:.1f}', f'{row["est_mb_per_match"]:.3f}')
            for row in experiments["volume"]
        ),
    ))
    lines.extend(["", "## 3. Paralel ölçekleme", ""])
    lines.extend(markdown_table(
        ("İşçi", "Maç", "Duvar sn", "Maç/dk", "Maç/dk/işçi"),
        (
            (row["workers"], row["matches"], f'{row["wall_seconds"]:.2f}', f'{row["matches_per_minute"]:.2f}',
             f'{row["matches_per_minute_per_worker"]:.2f}')
            for row in experiments["scaling"]
        ),
    ))
    lines.extend(["", "## 4. Dünya boyutu", ""])
    lines.extend(markdown_table(
        ("Oyuncu/dünya", "Gün/dünya", "Maç/oyuncu/gün", "Eğitim", "Doğrulama", "Test", "Toplam maç", "Tahmin dk", "Hedef dk"),
        [(world["players_per_world"], world["days_per_world"], world["avg_matches_per_player_per_day"],
          world["train_worlds"], world["val_worlds"], world["test_worlds"], world["estimated_total_matches"],
          f'{world["estimated_total_minutes"]:.2f}', experiments["target_minutes"])],
    ))
    return "\n".join(lines) + "\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--exe", default="Builds/Headless/Breakpoint.exe")
    parser.add_argument("--kafka", default="localhost:9092")
    parser.add_argument("--topic", default="game-events-bench")
    parser.add_argument("--no-kafka", action="store_true", help="disable Kafka throughout the benchmark")
    parser.add_argument("--output", type=Path, default=Path("config/sim_params.json"))
    parser.add_argument("--report", type=Path, default=Path("reports/benchmark_report.md"))
    parser.add_argument("--target-minutes", type=float, default=12.0)
    parser.add_argument("--quick", action="store_true", help="run shorter matches with fewer seeds")
    options = parser.parse_args()
    if not math.isfinite(options.target_minutes) or options.target_minutes <= 0:
        parser.error("--target-minutes must be finite and positive")
    if options.output.resolve() == options.report.resolve():
        parser.error("--output and --report must be different paths")
    try:
        config = calibrate(options)
        report = render_report(config)
        options.output.parent.mkdir(parents=True, exist_ok=True)
        options.report.parent.mkdir(parents=True, exist_ok=True)
        options.output.write_text(json.dumps(config, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        options.report.write_text(report, encoding="utf-8")
    except (UnityWorkerError, OSError) as exc:
        parser.exit(1, f"{exc}\n")
    for warning in config["experiments"]["warnings"]:
        print(f"Uyarı — {warning}")
    print(f"{options.output} ve {options.report} yazıldı.")


if __name__ == "__main__":
    main()
