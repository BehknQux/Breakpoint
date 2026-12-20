"""Breakpoint churn paneli. Çalıştırma: streamlit run ui/streamlit_app.py"""

import sys
from pathlib import Path

import pandas as pd
import plotly.express as px
import plotly.graph_objects as go
import streamlit as st
from plotly.subplots import make_subplots

ROOT = Path(__file__).resolve().parent.parent
if str(ROOT) not in sys.path:  # `streamlit run` yalnız ui/ klasörünü yola ekler
    sys.path.insert(0, str(ROOT))

from model.train_eval import FEATURE_LABELS  # noqa: E402
from ui.data_loader import DataStore  # noqa: E402
from ui.job_runner import JobError, JobRunner  # noqa: E402

PRESET_LABELS = {"dengeli": "Dengeli", "sert_ortam": "Sert Ortam"}
MODEL_LABELS = {"rule_3d_absent": "Kural: 3 gündür girmedi", "logistic_regression": "Lojistik Regresyon",
                "random_forest": "Random Forest", "gradient_boosting": "Gradient Boosting"}
AXIS_LABELS = {"patience": "Sabır", "focus": "Odak", "competitiveness": "Rekabetçilik"}
JOB_LABELS = {"run_world": "Yeni dünya", "benchmark": "Kalibrasyon", "kafka_extract": "Kafka'dan çekme",
              "spark_job": "Spark işi", "validate": "Doğrulama", "train_eval": "Model eğitimi",
              "report": "Rapor üretimi"}
STATUS_LABELS = {"running": "Çalışıyor", "succeeded": "Başarılı", "failed": "Başarısız", "stopped": "Durduruldu"}
COLUMNS = {
    "world_id": "Dünya", "preset": "Ortam", "split": "Bölüm", "seed": "Tohum", "days": "Gün",
    "players_per_world": "Başlangıç oyuncusu", "total_matches": "Maç", "total_players_ever": "Oyuncu",
    "total_churned": "Bırakan", "churn_rate": "Bırakma oranı", "complete": "Tamamlandı",
    "parquet_matches": "Parquet maçı", "avg_kills_per_match": "Öldürme / maç", "avg_score": "Ort. skor",
    "avg_accuracy": "İsabet", "blowout_rate": "Ezilme oranı", "early_exit_rate": "Erken çıkış oranı",
    "draw_rate": "Berabere oranı", "worlds": "Dünya sayısı", "matches": "Maç", "players": "Oyuncu",
    "churned": "Bırakan", "player_id": "Oyuncu", "joined_day": "Katılım günü", "status": "Durum",
    "matches_total": "Maç", "baseline_matches_7d": "İlk hafta maçı", "avg_kd": "K/D",
    "avg_damage": "Ort. hasar", "cores_deposited": "Çekirdek", "early_exits": "Erken çıkış",
    "sessions": "Oturum", "max_risk": "En yüksek risk", "busy_days": "Mola günü",
    "churned_day": "Bıraktığı gün", "last_motivation": "Son heves", "tier": "Seviye", "skill": "Beceri",
    "goal": "Amaç", "method": "Yöntem", "patience": "Sabır", "focus": "Odak",
    "competitiveness": "Rekabetçilik", "normal_daily_matches": "Normal günlük maç",
    "sim_day": "Gün", "match_id": "Maç no", "won": "Kazandı", "team_score": "Takım skoru",
    "score_diff": "Skor farkı", "kills": "Öldürme", "deaths": "Ölüm", "accuracy": "İsabet",
    "damage_dealt": "Hasar", "blowout_loss": "Ezilerek yenilgi", "risk": "Risk",
    "ml_prediction": "ML alarmı", "rule_prediction": "Kural alarmı", "will_churn_7d": "7 günde bıraktı",
    "days_since_last_login": "Girmediği gün", "activity_ratio_7d_vs_base": "Aktivite / ilk hafta",
    "kd_ratio_vs_base": "K/D / ilk hafta", "accuracy_ratio_vs_base": "İsabet / ilk hafta",
    "early_exit_rate_7d": "Erken çıkış (7g)", "losing_streak_recent": "Yenilgi serisi",
    "reasons": "Nedenler",
}
PERCENT = ("churn_rate", "avg_accuracy", "blowout_rate", "early_exit_rate", "draw_rate", "accuracy",
           "max_risk", "risk")


@st.cache_resource
def get_store():
    return DataStore(ROOT)


@st.cache_resource
def get_runner():
    return JobRunner(ROOT)


def pct(value):
    return "—" if value is None or pd.isna(value) else f"%{value * 100:.1f}"


def num(value, digits=2):
    return "—" if value is None or pd.isna(value) else f"{value:.{digits}f}"


def table(rows, columns=None, **kwargs):
    """Kayıt listesini Türkçe başlıklı st.dataframe olarak çizer."""
    frame = pd.DataFrame(rows)
    if frame.empty:
        st.info("Gösterilecek kayıt yok.")
        return
    if columns:
        frame = frame[[c for c in columns if c in frame]]
    for column in frame.columns.intersection(PERCENT):
        frame[column] = pd.to_numeric(frame[column], errors="coerce") * 100
    config = {c: st.column_config.NumberColumn(COLUMNS.get(c, c), format="%.1f%%") if c in PERCENT
              else st.column_config.Column(COLUMNS.get(c, c)) for c in frame.columns}
    st.dataframe(frame, width="stretch", hide_index=True, column_config=config, **kwargs)


def chart(figure, **layout):
    figure.update_layout(margin=dict(l=10, r=10, t=60, b=10), **layout)
    st.plotly_chart(figure, width="stretch")


def metric_row(items):
    for column, (label, value) in zip(st.columns(len(items)), items):
        column.metric(label, value)


# ---- kenar çubuğu ----

def render_sidebar(store, runner):
    with st.sidebar:
        st.title("Breakpoint")
        st.subheader("Sistem durumu")
        health = store.health()
        if health["kafka"]:
            st.success("Kafka açık")
        else:
            st.warning("Kafka kapalı")
        if health["unity_exe"]:
            st.success("Unity exe hazır")
        else:
            st.warning("Unity exe yok")
        validation = health["validation"]
        if validation["ok"]:
            st.success("Doğrulama: 0 Sızıntı / %100 Uyum")
        elif validation["ok"] is None:
            st.warning(f"Doğrulama yapılamadı: {validation['error']}")
        else:
            st.error(validation["error"] or f"Doğrulama: {validation['forbidden_column_count']} yasak sütun, "
                     f"{validation['mismatch_count']} uyuşmazlık")
        active = runner.active()
        if active:
            st.info(f"Çalışan iş: {JOB_LABELS.get(active['kind'], active['kind'])}")
        else:
            st.caption("Çalışan iş yok")
        for path, error in health["load_errors"].items():
            st.error(f"{Path(path).name} okunamadı: {error}")

        if st.button("Veriyi Yenile", width="stretch"):
            store.clear()
            st.rerun()

        worlds = store.list_worlds()
        st.subheader("Veri özeti")
        st.caption(f"{len(worlds)} dünya · {sum(w.get('total_matches') or 0 for w in worlds)} maç · "
                   f"{health['parquet_rows']['labeled_dataset']} etiketli satır")


# ---- 1. genel bakış ----

def render_overview(store):
    overview = store.overview()
    kpis, best = overview["kpis"], overview["model_summary"]["best"] or {}
    metric_row([("Dünya", kpis["worlds"]), ("Toplam Maç", kpis["total_matches"]),
                ("Toplam Oyuncu", kpis["total_players"]), ("Bırakma Oranı", pct(kpis["churn_rate"])),
                ("En İyi Model F1", num(best.get("f1"), 3)), ("En İyi Model PR-AUC", num(best.get("pr_auc"), 3))])

    st.subheader("Sistem Tanısı (Nerede eksik var?)")
    show = {"issue": st.error, "warn": st.warning, "ok": st.success}
    for alert in overview["alerts"]:
        show[alert["level"]](f"**{alert['title']}** — {alert['detail']}")

    st.subheader("Dengeli ve Sert Ortam karşılaştırması")
    presets = [{**p, "preset": PRESET_LABELS[p["preset"]]} for p in overview["presets"]]
    left, right = st.columns(2)
    with left:
        table(presets)
    with right:
        names = {"churn_rate": "Bırakma", "early_exit_rate": "Erken çıkış", "blowout_rate": "Ezilme",
                 "avg_accuracy": "İsabet", "draw_rate": "Berabere"}
        long = pd.DataFrame([{"Ortam": p["preset"], "Ölçüt": label, "Oran (%)": p[key] * 100}
                             for p in presets for key, label in names.items() if p[key] is not None])
        if not long.empty:
            chart(px.bar(long, x="Ölçüt", y="Oran (%)", color="Ortam", barmode="group"))

    st.subheader("Tüm dünyalar")
    table(overview["worlds"], ["world_id", "preset", "split", "seed", "days", "total_matches",
                               "total_players_ever", "total_churned", "churn_rate", "avg_kills_per_match",
                               "avg_score", "avg_accuracy", "early_exit_rate", "blowout_rate",
                               "draw_rate", "complete"])


# ---- 2. dünyalar ve oyuncular ----

def add_bands(figure, days, color, label, **kwargs):
    """Ardışık günleri tek gölge bandında birleştirir."""
    bands = []
    for day in sorted(days):
        if bands and day == bands[-1][1] + 1:
            bands[-1][1] = day
        else:
            bands.append([day, day])
    for start, end in bands:
        figure.add_vrect(x0=start - 0.5, x1=end + 0.5, fillcolor=color, opacity=0.15, line_width=0,
                         annotation_text=label, annotation_position="top left", **kwargs)


def world_figure(detail, show_key):
    daily = pd.DataFrame(detail["daily"])
    titles = ["Günlük maç", "Kümülatif bırakan oyuncu"] + (["Ortalama gizli heves"] if show_key else [])
    figure = make_subplots(rows=len(titles), cols=1, shared_xaxes=True, subplot_titles=titles,
                           vertical_spacing=0.09)
    figure.add_trace(go.Bar(x=daily["sim_day"], y=daily["matches"], name="Maç"), row=1, col=1)
    figure.add_trace(go.Scatter(x=daily["sim_day"], y=daily["cumulative_churned"], name="Bırakan",
                                mode="lines"), row=2, col=1)
    if show_key:
        figure.add_trace(go.Scatter(x=daily["sim_day"], y=daily["avg_motivation"], name="Heves",
                                    line=dict(color="purple", dash="dash")), row=3, col=1)
    for event in detail["meta"].get("world_events", []):
        start = event["sim_day"]
        add_bands(figure, range(start, start + event["duration_days"]), "orange",
                  event.get("kind", "olay"), row="all", col=1)
    figure.update_xaxes(title_text="Simülasyon günü", row=len(titles), col=1)
    return figure, 230 * len(titles)


def player_figure(detail, show_key):
    daily = pd.DataFrame(detail["daily"])
    has_risk = "risk" in daily and daily["risk"].notna().any()
    titles = ["Günlük maç"] + (["Model riski"] if has_risk else []) + (["Gizli heves"] if show_key else [])
    figure = make_subplots(rows=len(titles), cols=1, shared_xaxes=True, subplot_titles=titles,
                           vertical_spacing=0.09)
    figure.add_trace(go.Bar(x=daily["sim_day"], y=daily.get("matches_played"), name="Maç"), row=1, col=1)
    row = 2
    if has_risk:
        figure.add_trace(go.Scatter(x=daily["sim_day"], y=daily["risk"], name="Model riski",
                                    mode="lines+markers", line=dict(color="red")), row=row, col=1)
        if detail["threshold"] is not None:
            figure.add_hline(y=detail["threshold"], line_dash="dot", line_color="red",
                             annotation_text=f"Eşik {detail['threshold']:.2f}", row=row, col=1)
        figure.update_yaxes(range=[0, 1.05], row=row, col=1)
        row += 1
    if show_key:
        figure.add_trace(go.Scatter(x=daily["sim_day"], y=daily.get("motivation"), name="Gizli heves",
                                    line=dict(color="purple", dash="dash")), row=row, col=1)
        if "life_busy" in daily:
            add_bands(figure, daily.loc[daily["life_busy"] == True, "sim_day"].astype(int),  # noqa: E712
                      "gray", "Dış hayat molası", row="all", col=1)
        churned = detail["profile"].get("churned_day")
        if churned is not None and not pd.isna(churned):
            figure.add_vline(x=churned, line_color="black", line_width=2, row="all", col=1)
            figure.add_annotation(x=churned, y=1, yref="paper", text="Bıraktı", showarrow=False, yshift=12)
    figure.update_xaxes(title_text="Simülasyon günü", row=len(titles), col=1)
    return figure, 230 * len(titles)


def render_worlds(store):
    worlds = store.list_worlds()
    if not worlds:
        st.info("Henüz dünya yok. 'Çalıştır & Yönet' sekmesinden bir dünya kurun.")
        return
    info = {w["world_id"]: w for w in worlds}
    c1, c2, c3, c4 = st.columns([2, 1, 2, 2])
    world_id = c1.selectbox(
        "Dünya", list(info), key="world",
        format_func=lambda w: f"{w} · {PRESET_LABELS.get(info[w].get('preset'), '?')} · {info[w].get('split', '?')}")
    show_key = c2.toggle("Cevap Anahtarı Göster", value=False, key="answer_key")
    status = c3.selectbox("Oyuncu filtresi", ["Tümü", "Bırakanlar", "Aktifler", "Tutunamayanlar"], key="status")
    query = c4.text_input("Oyuncu ara", key="query").strip().lower()

    detail = store.world_detail(world_id)
    if detail is None:
        st.warning("Dünya okunamadı.")
        return
    if detail["daily"]:
        figure, height = world_figure(detail, show_key)
        chart(figure, height=height, showlegend=False)

    players = []
    for player in detail["players"]:
        churned = player["churned_day"] is not None
        unretained = player["retained_baseline"] is False
        if (status == "Bırakanlar" and not churned) or (status == "Aktifler" and churned) \
                or (status == "Tutunamayanlar" and not unretained) or query not in player["player_id"].lower():
            continue
        players.append({**player, "status": "Bıraktı" if churned else "Aktif"})

    st.subheader(f"Oyuncular ({len(players)})")
    columns = ["player_id", "status", "joined_day", "matches_total", "baseline_matches_7d", "avg_kd",
               "avg_accuracy", "avg_damage", "cores_deposited", "early_exits", "sessions", "max_risk"]
    if show_key:
        columns += ["churned_day", "tier", "skill", "goal", "method", "patience", "focus", "competitiveness",
                    "normal_daily_matches", "busy_days", "last_motivation"]
    table(players, columns)

    st.subheader("Oyuncu Röntgeni")
    if not players:
        return
    player_id = st.selectbox("Oyuncu", [p["player_id"] for p in players], key=f"player_{world_id}")
    render_player(store, world_id, player_id, show_key)


def render_player(store, world_id, player_id, show_key):
    detail = store.player_detail(world_id, player_id)
    if detail is None:
        st.warning("Oyuncu bulunamadı.")
        return
    profile = detail["profile"]
    metric_row([("Maç", profile["matches_total"]), ("İlk hafta maçı", num(profile["baseline_matches_7d"], 0)),
                ("K/D", num(profile["avg_kd"])), ("İsabet", pct(profile["avg_accuracy"])),
                ("Erken çıkış", num(profile["early_exits"], 0)), ("En yüksek risk", pct(profile["max_risk"]))])
    if show_key:
        hidden = detail["ground_truth_profile"]
        st.caption("Gizli profil (cevap anahtarı)")
        metric_row([("Seviye", hidden["tier"] or "—"), ("Beceri", num(hidden["skill"])),
                    ("Sabır", num(hidden["patience"])), ("Odak", num(hidden["focus"])),
                    ("Rekabetçilik", num(hidden["competitiveness"])), ("Mola günü", num(hidden["busy_days"], 0))])
        churned = profile.get("churned_day")
        st.caption(f"Amaç: {hidden['goal']} · Yöntem: {hidden['method']} · "
                   f"Normal günlük maç: {num(hidden['normal_daily_matches'])} · "
                   f"Bıraktığı gün: {'—' if churned is None else int(churned)}")
    if detail["daily"]:
        figure, height = player_figure(detail, show_key)
        chart(figure, height=height, showlegend=False)

    st.caption("Maç maç karne")
    matches = []
    for match in detail["matches"]:
        fired = match.get("shots_fired")
        matches.append({**match, "accuracy": match.get("shots_hit", 0) / fired if fired else None})
    table(matches, ["sim_day", "match_id", "won", "team_score", "score_diff", "kills", "deaths", "accuracy",
                    "damage_dealt", "cores_deposited", "blowout_loss"])


# ---- 3. simülasyon kalitesi ----

def render_quality(store):
    data = store.diagnostics()

    left, right = st.columns(2)
    with left:
        tiers = pd.DataFrame(data["by_skill_tier"])
        tiers["Ortam"] = tiers["preset"].map(PRESET_LABELS)
        tiers["Bırakma oranı (%)"] = pd.to_numeric(tiers["churn_rate"]) * 100
        chart(px.bar(tiers, x="tier", y="Bırakma oranı (%)", color="Ortam", barmode="group",
                     hover_data={"players": True}, labels={"tier": "Beceri seviyesi", "players": "Oyuncu"}),
              title="Beceri seviyesi ve ortama göre bırakma")
    with right:
        rows = pd.DataFrame(data["by_personality"])
        labels = rows["axis"].map(AXIS_LABELS) + " · " + rows["level"]
        figure = make_subplots(rows=2, cols=1, shared_xaxes=True, vertical_spacing=0.12,
                               subplot_titles=["Bırakma oranı (%)", "Oyuncu başına erken çıkış"])
        figure.add_trace(go.Bar(x=labels, y=pd.to_numeric(rows["churn_rate"]) * 100, name="Bırakma (%)"),
                         row=1, col=1)
        figure.add_trace(go.Bar(x=labels, y=rows["avg_early_exits"], name="Erken çıkış"), row=2, col=1)
        chart(figure, title="Kişilik eksenleri", height=500, showlegend=False)

    left, right = st.columns(2)
    with left:
        st.subheader("Heves → Oyun İçi Performans")
        metrics = {"İsabet": "accuracy", "K/D": "kd", "Ölüm / maç": "deaths_per_match",
                   "Çekirdek / maç": "cores_per_match", "Erken çıkış oranı": "early_exit_rate"}
        choice = st.selectbox("Ölçüt", list(metrics), key="motivation_metric")
        bins = pd.DataFrame(data["motivation_vs_gameplay"])
        chart(px.bar(bins, x="bin", y=metrics[choice], hover_data=["player_days", "matches"],
                     labels={"bin": "Gizli heves aralığı", metrics[choice]: choice,
                             "player_days": "Oyuncu-gün", "matches": "Maç"}))
    with right:
        st.subheader("Maç Dengesi")
        balance = data["match_balance"]
        wins = [None if w is None else w * 100 for w in balance["team_win_rates"]]
        chart(go.Figure(go.Bar(x=[f"Takım {i}" for i in range(len(wins))], y=wins)),
              yaxis_title="Galibiyet payı (%)")
        metric_row([("Berabere", pct(balance["draw_rate"])), ("0 puanlı", pct(balance["zero_score_rate"])),
                    ("Ezilme", pct(balance["blowout_rate"]))])

    left, _ = st.columns(2)
    with left:
        st.subheader("Dış Hayat Molasında Yanlış Alarm")
        busy = data["life_busy_analysis"]
        if busy["rule_false_alarm_rate"] is None:
            st.info("Test tahmini bulunmadığı için kıyas yapılamıyor.")
            return
        chart(go.Figure(go.Bar(
            x=[MODEL_LABELS["rule_3d_absent"], MODEL_LABELS.get(busy["best_model"], busy["best_model"])],
            y=[busy["rule_false_alarm_rate"] * 100, busy["ml_false_alarm_rate"] * 100],
            text=[f"{busy['rule_false_alarms']} alarm", f"{busy['ml_false_alarms']} alarm"])),
            yaxis_title="Yanlış alarm oranı (%)")
        st.caption(f"Molada olup 7 gün içinde bırakmayan {busy['test_busy_rows']} test satırı üzerinden.")


# ---- 4. modeller ----

def curve_figure(models, split, key, x_title, y_title):
    figure = go.Figure()
    for name, model in models.items():
        points = model.get(split, {}).get(key) or []
        figure.add_trace(go.Scatter(x=[p[0] for p in points], y=[p[1] for p in points],
                                    name=MODEL_LABELS.get(name, name), mode="lines"))
    figure.update_layout(xaxis_title=x_title, yaxis_title=y_title,
                         legend=dict(orientation="h", y=-0.25))
    return figure


def render_models(store):
    view = store.models_view()
    models = view.get("models", {})
    if not models:
        st.info("Model sonucu yok. 'Çalıştır & Yönet' sekmesinden Model Eğit işini çalıştırın.")
        return
    split = {"Test": "test", "Doğrulama": "val"}[
        st.radio("Veri bölümü", ["Test", "Doğrulama"], horizontal=True, key="split_view")]

    names = {"f1": "F1", "pr_auc": "PR-AUC", "roc_auc": "ROC-AUC", "precision": "Kesinlik",
             "recall": "Duyarlılık", "alert_rate": "Alarm oranı", "threshold": "Eşik",
             "tp": "TP", "fp": "FP", "tn": "TN", "fn": "FN"}
    table([{"Model": MODEL_LABELS.get(name, name) + (" ★" if name == view.get("best_model") else ""),
            **{label: model.get(split, {}).get(key) for key, label in names.items()}}
           for name, model in models.items()])

    left, right = st.columns(2)
    with left:
        chart(curve_figure(models, split, "pr_curve", "Duyarlılık", "Kesinlik"), title="PR Eğrisi")
    with right:
        chart(curve_figure(models, split, "roc_curve", "Yanlış pozitif oranı", "Doğru pozitif oranı"),
              title="ROC Eğrisi")

    left, right = st.columns(2)
    with left:
        st.subheader("Özellik Önemi (İlk 15)")
        top = sorted(view.get("permutation_importance", []), key=lambda r: r["mean"], reverse=True)[:15]
        if top:
            top = top[::-1]
            chart(go.Figure(go.Bar(x=[r["mean"] for r in top],
                                   y=[FEATURE_LABELS.get(r["feature"], r["feature"]) for r in top],
                                   error_x=dict(type="data", array=[r["std"] for r in top]),
                                   orientation="h")),
                  xaxis_title="Permütasyon önemi (doğrulama, en iyi model)", height=520)
    with right:
        st.subheader("Karışıklık Matrisi")
        ids = list(models)
        best = view.get("best_model")
        name = st.selectbox("Model", ids, index=ids.index(best) if best in ids else 0,
                            format_func=lambda m: MODEL_LABELS.get(m, m), key="matrix_model")
        scores = models[name].get(split, {})
        if "tp" in scores:
            chart(px.imshow([[scores["tn"], scores["fp"]], [scores["fn"], scores["tp"]]], text_auto=True,
                            x=["Tahmin: Kalır", "Tahmin: Bırakır"], y=["Gerçek: Kalır", "Gerçek: Bırakır"],
                            color_continuous_scale="Blues"), height=440)

    st.subheader("Risk listeleri (test)")
    risk_columns = ["world_id", "player_id", "sim_day", "risk", "days_since_last_login", "will_churn_7d"]
    early_tab, top_tab = st.tabs(["Erken Müdahale (<=2 gün aktif)", "En Riskli 15"])
    with early_tab:
        table(view["early_warning_players"][:15], risk_columns + ["activity_ratio_7d_vs_base",
              "kd_ratio_vs_base", "accuracy_ratio_vs_base", "early_exit_rate_7d", "losing_streak_recent"])
    with top_tab:
        table([{**p, "reasons": " | ".join(p.get("reasons", []))} for p in view["top_risk_players"][:15]],
              risk_columns + ["reasons"])

    st.subheader("Hata & Anlaşmazlık Gezgini (test)")
    groups = {"Erken Yakalananlar": "ml_only_hits", "Mola Tuzakları": "rule_false_alarms_spared",
              "ML Yanlış Alarmlar": "ml_false_positives", "ML Kaçırdıkları": "ml_false_negatives"}
    explain = {"ml_only_hits": "Bırakacaklar; ML yakaladı, kural kaçırdı.",
               "rule_false_alarms_spared": "Kalacaklar; kural alarm verdi, ML vermedi.",
               "ml_false_positives": "Kalacaklar; ML yanlış alarm verdi.",
               "ml_false_negatives": "Bırakacaklar; ML kaçırdı."}
    group_id = groups[st.radio("Grup", list(groups), horizontal=True, key="error_group")]
    group = view["disagreements"][group_id]
    st.caption(f"{explain[group_id]} {group['rows']} satır, {group['players']} oyuncu.")
    items = group["items"]
    table(items, risk_columns + ["ml_prediction", "rule_prediction", "activity_ratio_7d_vs_base",
                                 "kd_ratio_vs_base", "accuracy_ratio_vs_base", "early_exit_rate_7d",
                                 "losing_streak_recent"])
    if items:
        by_id = {p["player_id"]: p for p in items}
        player_id = st.selectbox("İncelenecek oyuncu", list(by_id), key=f"error_player_{group_id}")
        item = by_id[player_id]
        detail = store.player_detail(item["world_id"], player_id)
        if detail:
            metric_row([("Risk", pct(item["risk"])), ("Gün", int(item["sim_day"])),
                        ("Girmediği gün", num(item["days_since_last_login"], 0)),
                        ("Maç", detail["profile"]["matches_total"]), ("K/D", num(detail["profile"]["avg_kd"]))])
            st.caption("Ayrıntı için 'Dünyalar & Oyuncular' sekmesinde bu dünyayı ve oyuncuyu seçin.")


# ---- 5. çalıştır ve yönet ----

def start_job(runner, kind, params=None):
    try:
        runner.start(kind, params)
    except JobError as error:
        st.error(str(error))
    else:
        st.rerun()


def render_job_status(runner):
    jobs = runner.list()
    if not jobs:
        st.info("Bu oturumda henüz iş başlatılmadı.")
        return
    job = runner.get(jobs[0]["id"])
    running = job["status"] == "running"
    left, middle, right = st.columns([3, 1, 1])
    left.markdown(f"**{JOB_LABELS.get(job['kind'], job['kind'])}** — {STATUS_LABELS[job['status']]}"
                  + ("" if job["returncode"] is None else f" (çıkış kodu {job['returncode']})"))
    if middle.button("İşi Durdur", disabled=not running, width="stretch"):
        runner.stop(job["id"])
        st.rerun()
    right.button("Logu Yenile", width="stretch")
    st.code(job["command"], language="bash")
    st.code("\n".join(job["log"][-60:]) or "(henüz çıktı yok)", language="log")


@st.fragment(run_every=2)
def live_job_status(runner):
    if runner.active() is None:
        st.rerun()  # iş bitti: tüm sayfa yeni veriyle çizilsin
    render_job_status(runner)


def render_run(store, runner):
    config = store.config_view()
    world = config.get("world", {})
    st.subheader("Simülasyon ayarları")
    metric_row([("Paralel işçi", config.get("parallel_workers", "—")),
                ("Maç / dakika", num(config.get("measured_matches_per_minute"), 1)),
                ("Dünya başına oyuncu", world.get("players_per_world", "—")),
                ("Dünya başına gün", world.get("days_per_world", "—"))])
    with st.expander("config/sim_params.json"):
        st.json(config)

    busy = runner.active() is not None
    left, right = st.columns(2)
    with left:
        st.subheader("Yeni Dünya Kur & Başlat")
        with st.form("new_world"):
            world_id = st.text_input("world_id", placeholder="w_train_05")
            preset = st.selectbox("preset", ["dengeli", "sert_ortam"], format_func=PRESET_LABELS.get)
            split = st.selectbox("split", ["train", "val", "test"])
            a, b = st.columns(2)
            days = a.number_input("days", 1, 365, int(world.get("days_per_world", 50)))
            players = b.number_input("players", 12, 1000, int(world.get("players_per_world", 48)))
            seed = a.number_input("seed", 0, 2**31 - 1, 42)
            workers = b.number_input("workers", 1, 16, int(config.get("parallel_workers", 4)))
            dry_run = st.checkbox("dry_run")
            no_kafka = st.checkbox("no_kafka")
            overwrite = st.checkbox("overwrite (var olan dünyanın üzerine yaz)")
            submitted = st.form_submit_button("Başlat", disabled=busy)
        if submitted:
            start_job(runner, "run_world", {
                "world_id": world_id.strip(), "preset": preset, "split": split, "days": int(days),
                "players": int(players), "seed": int(seed), "workers": int(workers), "dry_run": dry_run,
                "no_kafka": no_kafka, "overwrite": overwrite})
    with right:
        st.subheader("Tek tıkla işler")
        for label, kind in (("Kalibrasyon", "benchmark"), ("Kafka'dan Çek", "kafka_extract"),
                            ("Spark İşi", "spark_job"), ("Doğrula", "validate"),
                            ("Model Eğit", "train_eval"), ("Rapor Üret", "report")):
            if st.button(label, key=f"job_{kind}", disabled=busy, width="stretch"):
                start_job(runner, kind)

    st.subheader("İş durumu")
    if busy:
        live_job_status(runner)
    else:
        render_job_status(runner)


def main():
    st.set_page_config(page_title="Breakpoint · Churn Paneli", layout="wide")
    store, runner = get_store(), get_runner()
    render_sidebar(store, runner)
    st.title("Churn Paneli")
    overview, worlds, quality, models, run = st.tabs(
        ["Genel Bakış & Tanı", "Dünyalar & Oyuncular", "Simülasyon Kalitesi",
         "Modeller & Hata Analizi", "Çalıştır & Yönet"])
    with overview:
        render_overview(store)
    with worlds:
        render_worlds(store)
    with quality:
        render_quality(store)
    with models:
        render_models(store)
    with run:
        render_run(store, runner)


main()
