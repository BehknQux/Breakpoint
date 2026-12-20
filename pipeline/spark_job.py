"""Ham `game-events` JSONL -> PySpark -> üç Parquet tablosu.

`ground_truth.jsonl` burada ASLA okunmaz; `worlds/` altından yalnız
`world_meta.json` içindeki `split` ve `days` alınır.
"""

import argparse
import json
import os
import shutil
import sys
from pathlib import Path

from pyspark.sql import SparkSession, Window
from pyspark.sql import functions as F
from pyspark.sql import types as T

from pipeline import FORBIDDEN_COLUMNS

S, I, D, B = T.StringType(), T.IntegerType(), T.DoubleType(), T.BooleanType()

# Yalnız burada listelenen alanlar okunur; fazladan (gizli) alanlar hiç yüklenmez.
EVENT_SCHEMA = T.StructType([T.StructField(name, dtype) for name, dtype in [
    ("event_id", S), ("event_type", S), ("schema_version", I), ("world_id", S), ("sim_day", I),
    ("match_id", S), ("session_id", S), ("player_id", S), ("team_id", I),
    ("players", T.ArrayType(S)), ("winner_team", I), ("scores", T.ArrayType(D)), ("duration", D),
    ("hit", B), ("attacker_id", S), ("target_id", S), ("amount", D), ("killer_id", S), ("victim_id", S),
    ("speed", D), ("health", D), ("action", S), ("early_exit", B), ("severity", D),
]])

MATCH_KEY = ["world_id", "match_id"]
CARD_KEY = ["world_id", "match_id", "player_id"]
PLAYER_KEY = ["world_id", "player_id"]
DAY_KEY = ["world_id", "player_id", "sim_day"]


def get_spark(app_name="breakpoint-churn"):
    # Windows'ta işçiler aynı venv yorumlayıcısını kullanmalı ("python3" Store kısayoluna düşer).
    os.environ.setdefault("PYSPARK_PYTHON", sys.executable)
    os.environ.setdefault("PYSPARK_DRIVER_PYTHON", sys.executable)
    return (SparkSession.builder.master("local[*]").appName(app_name)
            .config("spark.driver.memory", "6g")
            .config("spark.sql.session.timeZone", "UTC")
            .config("spark.sql.shuffle.partitions", "32")
            .config("spark.driver.host", "127.0.0.1")
            .config("spark.driver.bindAddress", "127.0.0.1")
            .config("spark.ui.enabled", "false")
            .getOrCreate())


def read_events(spark, raw_dir):
    files = sorted(p.resolve().as_posix() for p in Path(raw_dir).glob("*.jsonl"))
    if not files:
        raise FileNotFoundError(f"{raw_dir} altinda *.jsonl yok")
    return (spark.read.schema(EVENT_SCHEMA).json(files)
            .filter((F.col("schema_version") == 2) & F.col("event_id").isNotNull()
                    & (F.col("world_id") != "") & (F.col("sim_day") >= 1))
            .dropDuplicates(["event_id"]))


def read_world_meta(spark, worlds_dir, world_ids):
    rows = []
    for world_id in world_ids:
        path = Path(worlds_dir) / world_id / "world_meta.json"
        meta = json.loads(path.read_text(encoding="utf-8-sig")) if path.is_file() else {}
        days = meta.get("days")
        rows.append((world_id, meta.get("split") or "unknown", int(days) if days else None))
    schema = T.StructType([T.StructField("world_id", S), T.StructField("world_split", S),
                           T.StructField("meta_days", I)])
    return spark.createDataFrame(rows, schema)


def _of_type(events, event_type):
    return events.filter(F.col("event_type") == event_type)


def _present(name):
    return F.col(name).isNotNull() & (F.col(name) != "")


def build_match_player_card(events):
    in_match = events.filter(_present("match_id"))

    emitted = in_match.filter(_present("player_id")).select(*CARD_KEY, "sim_day", "team_id", "session_id")
    listed = (_of_type(in_match, "match_start")
              .select(*MATCH_KEY, "sim_day", F.explode("players").alias("player_id"))
              .filter(_present("player_id"))
              .select(*CARD_KEY, "sim_day", F.lit(-1).alias("team_id"), F.lit("").alias("session_id")))
    roster = (emitted.unionByName(listed)
              .groupBy(*CARD_KEY)
              .agg(F.min("sim_day").alias("sim_day"),
                   F.coalesce(F.max(F.when(F.col("team_id") >= 0, F.col("team_id"))), F.lit(-1)).alias("team_id"),
                   F.coalesce(F.max(F.when(_present("session_id"), F.col("session_id"))), F.lit("")).alias("session_id")))

    ends = (_of_type(in_match, "match_end").groupBy(*MATCH_KEY)
            .agg(F.first("winner_team", ignorenulls=True).alias("winner_team"),
                 F.first("scores", ignorenulls=True).alias("scores"),
                 F.first("duration", ignorenulls=True).alias("match_duration_s")))

    shots = (_of_type(in_match, "shot").groupBy(*CARD_KEY)
             .agg(F.count(F.lit(1)).alias("shots_fired"),
                  F.sum(F.coalesce(F.col("hit").cast("int"), F.lit(0))).alias("shots_hit")))

    damage = _of_type(in_match, "damage")
    dealt = (damage.select(*MATCH_KEY, F.col("attacker_id").alias("player_id"), "amount")
             .filter(_present("player_id")).groupBy(*CARD_KEY).agg(F.sum("amount").alias("damage_dealt")))
    taken = (damage.select(*MATCH_KEY, F.coalesce("target_id", "player_id").alias("player_id"), "amount")
             .groupBy(*CARD_KEY).agg(F.sum("amount").alias("damage_taken")))

    deaths_raw = (_of_type(in_match, "death")
                  .select(*MATCH_KEY, "killer_id", F.coalesce("victim_id", "player_id").alias("victim_id")))
    deaths = (deaths_raw.select(*MATCH_KEY, F.col("victim_id").alias("player_id"))
              .groupBy(*CARD_KEY).agg(F.count(F.lit(1)).alias("deaths")))
    killer_team = roster.select(*MATCH_KEY, F.col("player_id").alias("killer_id"),
                                F.col("team_id").alias("killer_team"))
    victim_team = roster.select(*MATCH_KEY, F.col("player_id").alias("victim_id"),
                                F.col("team_id").alias("victim_team"))
    kills = (deaths_raw.filter(_present("killer_id") & (F.col("killer_id") != F.col("victim_id")))
             .join(killer_team, MATCH_KEY + ["killer_id"], "left")
             .join(victim_team, MATCH_KEY + ["victim_id"], "left")
             # Takımı bilinmeyen çiftler sayılır; yalnız kesin takım arkadaşı öldürmeleri elenir.
             .filter(~F.coalesce((F.col("killer_team") >= 0) & (F.col("killer_team") == F.col("victim_team")),
                                 F.lit(False)))
             .select(*MATCH_KEY, F.col("killer_id").alias("player_id"))
             .groupBy(*CARD_KEY).agg(F.count(F.lit(1)).alias("kills")))

    spotted = _of_type(in_match, "target_spotted").groupBy(*CARD_KEY).agg(F.count(F.lit(1)).alias("targets_spotted"))

    def count_action(action, alias):
        return F.sum(F.when(F.col("action") == action, 1).otherwise(0)).alias(alias)

    cores = (_of_type(in_match, "core_event").groupBy(*CARD_KEY)
             .agg(count_action("picked", "cores_picked"), count_action("dropped", "cores_dropped"),
                  count_action("deposited", "cores_deposited")))
    towers = _of_type(in_match, "tower_event")
    stolen = (towers.filter(_present("player_id")).groupBy(*CARD_KEY)
              .agg(count_action("stolen", "towers_stolen")))
    cashed = (towers.filter(F.col("action") == "cashed_out").groupBy(*MATCH_KEY, "team_id")
              .agg(F.count(F.lit(1)).alias("team_towers_cashed_out")))
    positions = (_of_type(in_match, "position").groupBy(*CARD_KEY)
                 .agg(F.avg("speed").alias("avg_speed"), F.avg("health").alias("avg_health"),
                      F.count(F.lit(1)).alias("position_samples")))

    card = roster.join(ends, MATCH_KEY, "left")
    for part in (shots, dealt, taken, deaths, kills, spotted, cores, stolen, positions):
        card = card.join(part, CARD_KEY, "left")
    card = card.join(cashed, MATCH_KEY + ["team_id"], "left")
    card = card.fillna(0, subset=[
        "shots_fired", "shots_hit", "damage_dealt", "damage_taken", "deaths", "kills", "targets_spotted",
        "cores_picked", "cores_dropped", "cores_deposited", "towers_stolen", "team_towers_cashed_out",
        "position_samples"])

    # match_end'i olmayan (yarım) maçlarda skor/sonuç alanları null kalır.
    result_known = F.col("winner_team").isNotNull() & (F.col("team_id") >= 0)
    card = (card
            .withColumn("team_score", F.when(F.col("team_id") >= 0, F.get(F.col("scores"), F.col("team_id"))))
            .withColumn("max_opponent_score", F.when(F.col("team_id") >= 0, F.array_max(
                F.filter(F.col("scores"), lambda _, i: i != F.col("team_id")))))
            .withColumn("score_diff", F.col("team_score") - F.col("max_opponent_score"))
            .withColumn("won", F.when(result_known, (F.col("winner_team") == F.col("team_id")).cast("int")))
            .withColumn("blowout_loss", F.when(result_known, F.coalesce(
                (F.col("won") == 0) & ((F.col("score_diff") <= -500) | (
                    F.col("max_opponent_score") >= 2 * F.greatest(F.col("team_score"), F.lit(100.0)))),
                F.lit(False)).cast("int")))
            .withColumn("accuracy", F.col("shots_hit") / F.greatest(F.col("shots_fired"), F.lit(1)))
            .withColumn("kd_ratio", F.col("kills") / F.greatest(F.col("deaths"), F.lit(1)))
            .drop("scores"))
    return card.select("world_id", "sim_day", "match_id", "player_id", "team_id", "session_id",
                       *[c for c in card.columns if c not in
                         ("world_id", "sim_day", "match_id", "player_id", "team_id", "session_id")])


def build_daily_summary(events, card, meta):
    per_day = card.groupBy(*DAY_KEY).agg(
        F.count(F.lit(1)).alias("matches_played"),
        F.count("won").alias("results"), F.sum("won").alias("wins"), F.sum("blowout_loss").alias("blowouts"),
        F.sum("kills").alias("kills"), F.sum("deaths").alias("deaths"),
        F.sum("shots_fired").alias("shots_fired"), F.sum("shots_hit").alias("shots_hit"),
        F.sum("damage_dealt").alias("damage_dealt"), F.sum("cores_deposited").alias("cores_deposited"))

    session_events = events.filter(F.col("event_type").isin("session_start", "session_end") & _present("player_id"))
    sessions = session_events.groupBy(*DAY_KEY).agg(
        F.count_distinct(F.when(F.col("event_type") == "session_start", F.col("session_id"))).alias("sessions_count"),
        F.count_distinct(F.when((F.col("event_type") == "session_end") & F.col("early_exit"),
                                F.col("session_id"))).alias("early_exits_count"))

    world_days = (_of_type(events, "world_event").groupBy("world_id", "sim_day")
                  .agg(F.lit(1).alias("world_event_active"), F.max("severity").alias("world_event_severity")))

    last_day = (events.groupBy("world_id").agg(F.max("sim_day").alias("seen_days"))
                .join(meta, "world_id", "left")
                .select("world_id", F.coalesce("meta_days", "seen_days").alias("world_max_day")))
    joined = (per_day.select(*DAY_KEY).unionByName(sessions.select(*DAY_KEY))
              .groupBy(*PLAYER_KEY).agg(F.min("sim_day").alias("joined_day")))
    grid = (joined.join(last_day, "world_id")
            .filter(F.col("joined_day") <= F.col("world_max_day"))
            .withColumn("sim_day", F.explode(F.sequence("joined_day", "world_max_day"))))

    counters = ["matches_played", "results", "wins", "blowouts", "kills", "deaths", "shots_fired", "shots_hit",
                "damage_dealt", "cores_deposited", "sessions_count", "early_exits_count"]
    daily = (grid.join(per_day, DAY_KEY, "left")
             .join(sessions, DAY_KEY, "left")
             .join(world_days, ["world_id", "sim_day"], "left")
             .fillna(0, subset=counters + ["world_event_active"])
             .fillna(0.0, subset=["world_event_severity"])
             .withColumn("logged_in", ((F.col("sessions_count") > 0) | (F.col("matches_played") > 0)).cast("int"))
             .withColumn("player_age_days", F.col("sim_day") - F.col("joined_day") + 1))

    # Izgara yoğun olduğu için satır penceresi == takvim günü penceresi; hiçbiri sim_day sonrasını görmez.
    history = Window.partitionBy(*PLAYER_KEY).orderBy("sim_day")
    to_date = history.rowsBetween(Window.unboundedPreceding, Window.currentRow)

    def total(column, days):
        return F.sum(column).over(history.rowsBetween(-(days - 1), Window.currentRow))

    def base(column):
        first_week = F.when(F.col("player_age_days") <= 7, F.col(column)).otherwise(0)
        return F.sum(first_week).over(to_date)

    def ratio(numerator, denominator):
        return F.try_divide(numerator, denominator)

    def at_least_one(column):
        return F.greatest(column, F.lit(1))

    kd_7d = F.when(total("matches_played", 7) > 0, total("kills", 7) / at_least_one(total("deaths", 7)))
    kd_base = F.when(base("matches_played") > 0, base("kills") / at_least_one(base("deaths")))
    accuracy_7d = ratio(total("shots_hit", 7), total("shots_fired", 7))
    accuracy_base = ratio(base("shots_hit"), base("shots_fired"))
    damage_7d = ratio(total("damage_dealt", 7), total("matches_played", 7))
    damage_base = ratio(base("damage_dealt"), base("matches_played"))
    cores_7d = ratio(total("cores_deposited", 7), total("matches_played", 7))
    cores_base = ratio(base("cores_deposited"), base("matches_played"))

    features = {
        "days_since_last_login": F.col("sim_day") - F.last(
            F.when(F.col("logged_in") == 1, F.col("sim_day")), ignorenulls=True).over(to_date),
        "matches_last_3d": total("matches_played", 3),
        "matches_last_7d": total("matches_played", 7),
        "matches_last_14d": total("matches_played", 14),
        "avg_matches_7d": total("matches_played", 7) / F.lit(7.0),
        "avg_matches_14d": total("matches_played", 14) / F.lit(14.0),
        "login_days_7d": total("logged_in", 7),
        "login_days_14d": total("logged_in", 14),
        "baseline_matches_7d": base("matches_played"),
        "baseline_avg_daily": base("matches_played") / F.lit(7.0),
        "win_rate_7d": ratio(total("wins", 7), total("results", 7)),
        "kd_7d": kd_7d,
        "accuracy_7d": accuracy_7d,
        "damage_per_match_7d": damage_7d,
        "cores_per_match_7d": cores_7d,
        "blowout_rate_7d": ratio(total("blowouts", 7), total("results", 7)),
        "early_exit_rate_7d": ratio(total("early_exits_count", 7), total("sessions_count", 7)),
        "kd_ratio_vs_base": ratio(kd_7d, kd_base),
        "accuracy_ratio_vs_base": ratio(accuracy_7d, accuracy_base),
        "damage_ratio_vs_base": ratio(damage_7d, damage_base),
        "cores_ratio_vs_base": ratio(cores_7d, cores_base),
        # Son 3 günde hiç galibiyet yoksa o günlerdeki yenilgi sayısı, varsa 0.
        "losing_streak_recent": F.when(total("wins", 3) == 0, total("results", 3)).otherwise(0),
        "world_events_7d": total("world_event_active", 7),
    }
    daily = daily.select("*", *[expr.alias(name) for name, expr in features.items()])
    return (daily
            .withColumn("activity_ratio_7d_vs_base",
                        ratio(F.col("avg_matches_7d"), F.col("baseline_avg_daily")))
            .withColumn("activity_ratio_14d_vs_base",
                        ratio(F.col("avg_matches_14d"), F.col("baseline_avg_daily")))
            .withColumn("activity_trend_7d_vs_14d",
                        ratio(F.col("avg_matches_7d"), F.col("avg_matches_14d"))))


def label_daily(daily, meta):
    """contracts_v2.md Bölüm 3. Dönüş: (labeled_dataset, oyuncu başına çıkarılan bırakma günü)."""
    player = Window.partitionBy(*PLAYER_KEY)
    marked = daily.withColumn("_baseline", F.max("baseline_matches_7d").over(player))
    rule = ((F.col("_baseline") >= 3) & (F.col("player_age_days") >= 21)
            & (F.col("avg_matches_14d") < F.lit(0.25) * (F.col("_baseline") / F.lit(7.0))))
    marked = marked.withColumn("churned_day", F.min(F.when(rule, F.col("sim_day"))).over(player))

    inferred = marked.groupBy(*PLAYER_KEY).agg(
        F.first("churned_day", ignorenulls=True).alias("churned_day"),
        F.max("_baseline").alias("baseline_matches_7d"))

    churn = F.col("churned_day")
    labeled = (marked
               .filter((F.col("_baseline") >= 3) & (F.col("player_age_days") >= 8)
                       & (F.col("sim_day") <= F.col("world_max_day") - 7)
                       & (churn.isNull() | (F.col("sim_day") < churn)))
               .withColumn("will_churn_7d", F.coalesce(
                   (churn >= F.col("sim_day") + 1) & (churn <= F.col("sim_day") + 7), F.lit(False)).cast("int"))
               .join(meta.select("world_id", "world_split"), "world_id", "left")
               .fillna("unknown", subset=["world_split"])
               .drop("_baseline", *FORBIDDEN_COLUMNS))
    leaked = FORBIDDEN_COLUMNS.intersection(labeled.columns)
    assert not leaked, f"gizli sutun sizintisi: {sorted(leaked)}"
    return labeled, inferred


def write_parquet(df, path):
    """Önce Spark yazıcısı; Windows'ta winutils/hadoop.dll yoksa pyarrow. Dönüş: kullanılan yazıcı."""
    path = Path(path).resolve()
    try:
        df.write.mode("overwrite").parquet(path.as_posix())
        return "spark"
    except Exception as error:
        markers = ("winutils", "HADOOP_HOME", "hadoop.home.dir", "UnsatisfiedLinkError", "NativeIO")
        if os.name != "nt" or not any(marker in str(error) for marker in markers):
            raise
        print(f"[spark_job] Spark Parquet yazici Windows/Hadoop hatasi verdi; pyarrow kullaniliyor: {path.name}")

    import pyarrow.parquet as pq

    table = df.toArrow()
    if path.exists():
        shutil.rmtree(path)  # yalnız bu tablonun kendi çıktı klasörü (overwrite)
    path.mkdir(parents=True)
    pq.write_table(table, path / "part-00000.parquet")
    return "pyarrow"


def run_pipeline(raw_dir, worlds_dir, out_dir, spark=None) -> dict:
    spark = spark or get_spark()
    out_dir = Path(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    events = read_events(spark, raw_dir)
    world_ids = sorted(p.stem for p in Path(raw_dir).glob("*.jsonl"))
    meta = read_world_meta(spark, worlds_dir, world_ids)
    meta_days = meta.select("world_id", "meta_days")
    events = (events.join(meta_days, "world_id", "left")
              .filter(F.col("meta_days").isNull() | (F.col("sim_day") <= F.col("meta_days")))
              .drop("meta_days"))

    card = build_match_player_card(events).cache()
    daily = build_daily_summary(events, card, meta).cache()
    labeled, inferred = label_daily(daily, meta)
    labeled = labeled.cache()

    tables = {"match_player_card": card, "daily_player_summary": daily, "labeled_dataset": labeled}
    report = {"worlds": world_ids, "rows": {}, "writers": {}}
    for name, df in tables.items():
        leaked = FORBIDDEN_COLUMNS.intersection(df.columns)
        assert not leaked, f"{name}: gizli sutun sizintisi: {sorted(leaked)}"
        report["writers"][name] = write_parquet(df, out_dir / name)
        report["rows"][name] = df.count()

    churn_rows = [row.asDict() for row in inferred.orderBy(*PLAYER_KEY).collect()]
    (out_dir / "inferred_churn_days.json").write_text(json.dumps(churn_rows, indent=1), encoding="utf-8")
    spark.catalog.clearCache()
    return report


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--raw-dir", default="data/raw_events")
    parser.add_argument("--worlds-dir", default="worlds")
    parser.add_argument("--out-dir", default="data/parquet")
    parser.add_argument("--from-kafka", action="store_true", help="önce Kafka'dan raw-dir'e çek")
    parser.add_argument("--bootstrap", default="localhost:9092")
    parser.add_argument("--topic", default="game-events")
    parser.add_argument("--worlds", help="--from-kafka ile: virgülle ayrılmış world_id listesi")
    args = parser.parse_args(argv)
    if args.from_kafka:
        from pipeline.kafka_extract import extract_from_kafka
        worlds = [w.strip() for w in args.worlds.split(",") if w.strip()] if args.worlds else None
        print(extract_from_kafka(args.bootstrap, args.topic, args.raw_dir, worlds))

    spark = get_spark()
    try:
        print(json.dumps(run_pipeline(args.raw_dir, args.worlds_dir, args.out_dir, spark), indent=2))
    finally:
        spark.stop()


if __name__ == "__main__":
    main()
