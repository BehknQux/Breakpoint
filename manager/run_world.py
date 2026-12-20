"""Tek dünya veya sim_params.json planındaki tüm dünyaları üreten CLI."""

import argparse
import json
from pathlib import Path

from .presets import PRESETS
from .unity_worker import UnityWorkerError
from .world_sim import WorldConfig, WorldSimulator

DEFAULT_PARAMS = "config/sim_params.json"
SPLITS = ("train", "val", "test")


def batch_plan(params: dict, seed: int) -> list[dict]:
    """Her split için dünyalar; dengeli ve sert_ortam dönüşümlüdür (2+ dünyalı split ikisini de içerir)."""
    world = params.get("world", params)
    presets = ("dengeli", "sert_ortam")
    plan = []
    for split_index, split in enumerate(SPLITS):
        for i in range(int(world[f"{split}_worlds"])):
            plan.append({
                "world_id": f"w_{split}_{i + 1:02d}", "split": split,
                # Tek dünyalı split'ler de birbirinden farklı paket alsın diye split'e göre kaydırılır.
                "preset": presets[(i + split_index) % 2],
                "seed": seed + len(plan),
            })
    return plan


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    target = parser.add_mutually_exclusive_group(required=True)
    target.add_argument("--world-id")
    target.add_argument("--batch-from-params", metavar="PARAMS")
    parser.add_argument("--preset", choices=sorted(PRESETS), default="dengeli")
    parser.add_argument("--custom-pool", help="--preset custom için oyuncu havuzu JSON'u")
    parser.add_argument("--days", type=int)
    parser.add_argument("--players", type=int)
    parser.add_argument("--seed", type=int, default=42)
    parser.add_argument("--params", default=DEFAULT_PARAMS)
    parser.add_argument("--split", choices=SPLITS, default="train")
    parser.add_argument("--worlds-dir", default="worlds")
    parser.add_argument("--no-kafka", action="store_true")
    parser.add_argument("--dry-run", action="store_true", help="Unity yerine sentetik maç")
    parser.add_argument("--workers", type=int)
    options = parser.parse_args(argv)

    params_path = options.batch_from_params or options.params
    # Varsayılan dosya henüz üretilmemiş olabilir; açıkça verilen yol ise var olmalı.
    if params_path != DEFAULT_PARAMS and not Path(params_path).is_file():
        parser.error(f"params file not found: {params_path}")

    common = {
        "days": options.days, "players": options.players, "parallel_workers": options.workers,
        "worlds_dir": options.worlds_dir, "no_kafka": options.no_kafka, "dry_run": options.dry_run,
    }
    try:
        if options.batch_from_params:
            params = json.loads(Path(params_path).read_text(encoding="utf-8-sig"))
            worlds = []
            for entry in batch_plan(params, options.seed):
                config = WorldConfig.from_params(params_path, **common, **entry)
                worlds.append(WorldSimulator(config).run())
            manifest = Path(options.worlds_dir) / "manifest.json"
            manifest.parent.mkdir(parents=True, exist_ok=True)
            manifest.write_text(
                json.dumps({"worlds": worlds}, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        else:
            config = WorldConfig.from_params(
                params_path, **common, world_id=options.world_id, preset=options.preset,
                custom_pool=options.custom_pool, seed=options.seed, split=options.split,
            )
            worlds = [WorldSimulator(config).run()]
    except (UnityWorkerError, OSError, ValueError, KeyError) as exc:
        parser.exit(1, f"{type(exc).__name__}: {exc}\n")
    for meta in worlds:
        print(f"{meta['world_id']} ({meta['preset']}/{meta['split']}): {meta['total_matches']} maç, "
              f"bırakma {meta['total_churned']}/{meta['total_players_ever']} = {meta['churn_rate']:.1%}")


if __name__ == "__main__":
    main()
