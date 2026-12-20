"""Breakpoint churn veri hattı: Kafka `game-events` -> PySpark -> Parquet."""

# contracts_v2.md Bölüm 1: Kafka'ya ve Parquet özelliklerine asla girmeyen alanlar.
FORBIDDEN_COLUMNS = frozenset({
    "skill", "motivation", "patience", "focus", "competitiveness",
    "life_busy", "normal_daily_matches", "churned", "churned_day",
})
