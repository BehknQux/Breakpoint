"""Model sonuçlarından Türkçe sunum grafikleri ve raporu üretir."""

import argparse
import json
from collections import Counter
from pathlib import Path

import matplotlib

matplotlib.use("Agg")

import matplotlib.pyplot as plt
import numpy as np
import pandas as pd
from matplotlib.ticker import MaxNLocator, PercentFormatter

from .train_eval import ABSENCE, DAY_KEY, FEATURE_LABELS, RULE, TARGET

MODEL_LABELS = {
    RULE: "3 gündür girmedi",
    "logistic_regression": "Lojistik regresyon",
    "random_forest": "Random Forest",
    "gradient_boosting": "Güçlendirilmiş ağaçlar",
}
PRESETS = {"dengeli": "Dengeli", "sert_ortam": "Sert ortam", "custom": "Özel"}
COLORS = ["#697386", "#00695c", "#2357a6", "#a44716"]
STORY_TITLES = (
    "Üç gün dolmadan erken uyarı", "Kötü seri veya dünya olayı sonrası bırakma",
    "Dış hayat molasından dönüş", "Düzenli devam eden oyuncu",
)


def load_worlds(worlds_dir, test_worlds):
    metadata, truth = {}, {}
    for path in sorted(Path(worlds_dir).glob("*/world_meta.json")):
        meta = json.loads(path.read_text(encoding="utf-8"))
        metadata[meta["world_id"]] = meta
    for world in test_worlds:
        path = Path(worlds_dir) / world / "ground_truth.jsonl"
        if path.is_file():
            with path.open(encoding="utf-8") as stream:
                truth[world] = [json.loads(line) for line in stream if line.strip()]
    return metadata, truth


def save_figure(fig, directory, filename):
    fig.savefig(directory / filename, dpi=150, facecolor="white")
    plt.close(fig)


def polish(ax):
    ax.spines[["top", "right"]].set_visible(False)
    ax.grid(axis="y", alpha=0.18)
    ax.set_axisbelow(True)


def world_trajectories(daily, match_counts, metadata, test_worlds, churn_days, directory):
    fig, axes = plt.subplots(2, 1, figsize=(11, 6.5), sharex=True, layout="constrained")
    fig.suptitle("Test dünyalarında maç hacmi ve kalıcı bırakma", fontweight="bold")
    for i, world in enumerate(test_worlds):
        sample = daily[daily["world_id"] == world]
        meta = metadata.get(world, {})
        days = np.arange(1, max(meta.get("days", 0), int(sample["sim_day"].max())
                                if not sample.empty else 0) + 1)
        color = COLORS[i % len(COLORS)]
        label = f"{world} · {PRESETS.get(meta.get('preset'), 'Ortam bilinmiyor')}"
        if match_counts is None:
            activity = sample.groupby("sim_day")["matches_played"].sum()
        else:
            activity = match_counts.get(world, pd.Series(dtype=int))
        axes[0].plot(days, activity.reindex(days, fill_value=0), label=label, color=color)
        if world in churn_days:
            churn = Counter(churn_days[world].values())
            axes[1].step(days, np.cumsum([churn[day] for day in days]), where="post",
                         label=label, color=color)
        seen_events = set(sample.loc[sample["world_event_active"].eq(1), "sim_day"])
        seen_events.update(event["sim_day"] for event in meta.get("world_events", [])
                           if "sim_day" in event)
        for ax in axes:
            for day in sorted(seen_events):
                ax.axvspan(day - .5, day + .5, color=color, alpha=.10)
    axes[0].set_ylabel("Toplam maç" if match_counts is not None else "Toplam oyuncu-maç")
    axes[1].set(xlabel="Simülasyon günü", ylabel="Kümülatif bırakan oyuncu")
    for ax in axes:
        polish(ax)
        if ax.get_legend_handles_labels()[0]:
            ax.legend(frameon=False, fontsize=8, ncol=2, title="Gölgeler: dünya olayları")
    save_figure(fig, directory, "world_trajectories.png")


def model_comparison(models, test_prevalence, directory):
    fig, axes = plt.subplots(1, 3, figsize=(14, 4.5), layout="constrained")
    fig.suptitle("Test dünyaları · Model ve 3 gün kuralı", fontweight="bold")
    x = np.arange(3)
    for index, (name, label) in enumerate(MODEL_LABELS.items()):
        metrics = models[name]["test"]
        color = COLORS[index]
        axes[0].bar(x + (index - 1.5) * .19,
                    [metrics[key] for key in ("recall", "precision", "f1")],
                    width=.18, color=color, label=label)
        for ax, key in zip(axes[1:], ("pr_curve", "roc_curve")):
            if metrics[key]:
                ax.plot(*np.asarray(metrics[key]).T, color=color, linewidth=2)
    axes[0].set_xticks(x, ["Yakalama\noranı", "Alarm\ndoğruluğu", "F1"])
    axes[0].set_title("Seçilen alarm eşiklerinde")
    axes[0].legend(frameon=False, fontsize=8)
    axes[1].set(title="Precision–Recall", xlabel="Yakalama oranı", ylabel="Alarm doğruluğu")
    axes[1].axhline(test_prevalence, linestyle=":", color="#777777", label="Pozitif etiket oranı")
    axes[1].legend(frameon=False, fontsize=8)
    axes[2].set(title="ROC", xlabel="Yanlış alarm oranı", ylabel="Yakalama oranı")
    axes[2].plot([0, 1], [0, 1], ":", color="#777777")
    for ax in axes:
        ax.set_ylim(0, 1.03)
        ax.yaxis.set_major_formatter(PercentFormatter(1))
        polish(ax)
    for ax in axes[1:]:
        ax.set_xlim(0, 1)
        ax.xaxis.set_major_formatter(PercentFormatter(1))
    save_figure(fig, directory, "model_vs_rule.png")


def feature_chart(results, directory):
    entries = results["permutation_importance"][:12][::-1]
    fig, ax = plt.subplots(figsize=(10, 5.5), layout="constrained")
    ax.barh([FEATURE_LABELS[entry["feature"]] for entry in entries],
            [entry["mean"] for entry in entries], xerr=[entry["std"] for entry in entries],
            color="#00695c", error_kw={"ecolor": "#364152", "capsize": 3})
    ax.axvline(0, color="#697386", linewidth=.8)
    ax.set(title=f"Öne çıkan risk sinyalleri · {MODEL_LABELS[results['best_model']]}",
           xlabel="Sinyal karıştırıldığında doğrulama PR-AUC düşüşü (ortalama ± SS)")
    polish(ax)
    save_figure(fig, directory, "feature_importance.png")


def truth_by_player(truth):
    states, profiles, churn_days = {}, {}, {world: {} for world in truth}
    for world, records in truth.items():
        for record in records:
            player = record["player_id"]
            key = (world, player)
            if record["record_type"] == "profile":
                profiles[key] = record
            elif record["record_type"] == "daily_state":
                states.setdefault(key, []).append(record)
                day = record.get("churned_day")
                if day is not None:
                    churn_days[world][player] = min(day, churn_days[world].get(player, day))
    return states, profiles, churn_days


def choose_stories(daily, preds, best, states, profiles, churn_days):
    daily_groups = daily.groupby(DAY_KEY[:2], sort=False)
    candidates = []
    for (world, player), forecasts in preds.groupby(DAY_KEY[:2], sort=True):
        key = (world, player)
        track = (daily_groups.get_group(key).sort_values("sim_day")
                 if key in daily_groups.groups else daily.iloc[:0])
        forecasts = forecasts.sort_values("sim_day")
        history = sorted(states.get(key, []), key=lambda record: record["sim_day"])
        busy_days = {record["sim_day"] for record in history if record.get("life_busy")}
        churn_day = churn_days.get(world, {}).get(player)
        model_alert = forecasts[f"{best}_prediction"].eq(1)
        rule_alert = forecasts[f"{RULE}_prediction"].eq(1)
        positive_days = forecasts[TARGET].eq(1)
        early = forecasts[model_alert & positive_days & forecasts[ABSENCE].lt(3)]
        true_rule_alerts = forecasts.loc[rule_alert & positive_days, "sim_day"]
        if not true_rule_alerts.empty:
            early = early[early["sim_day"] < true_rule_alerts.min()]
        bad_run = False
        if churn_day is not None:
            recent = track[track["sim_day"].between(churn_day - 7, churn_day)]
            patience = profiles.get(key, {}).get("patience", 1)
            bad_run = (recent["world_event_active"].eq(1).any()
                       or recent.get("losing_streak_recent", pd.Series(dtype=float)).ge(2).any()
                       or (patience <= .35 and recent.get("early_exits_count",
                                                          pd.Series(dtype=float)).gt(0).any()))
        false_rule = forecasts[rule_alert & ~model_alert & forecasts[TARGET].eq(0)]
        # Molanın alarm gününe kadar kesintisiz sürmesi gerekmez. Son girişten
        # sonraki bir mola ve alarmdan sonraki bir maç aynı vakayı bağlar.
        breaks = false_rule[false_rule.apply(
            lambda row: any(row["sim_day"] - row[ABSENCE] < day <= row["sim_day"]
                            for day in busy_days), axis=1)] if not false_rule.empty else false_rule
        last_active = track.loc[track["matches_played"].gt(0), "sim_day"].max()
        returned = (churn_day is None and not breaks.empty and last_active > breaks["sim_day"].min())
        healthy = (bool(history) and churn_day is None and not model_alert.any()
                   and not rule_alert.any() and last_active >= forecasts["sim_day"].max())
        candidates.append({
            "key": key, "daily": track, "forecasts": forecasts, "history": history,
            "churn_day": churn_day, "busy_days": busy_days,
            "early_day": None if churn_day is None or early.empty else int(early["sim_day"].min()),
            "break_alarm_day": int(breaks["sim_day"].min()) if returned else None,
            "qualifies": (churn_day is not None and not early.empty, bad_run, returned, healthy),
            "disagreements": int((model_alert != rule_alert).sum()),
            "risk_range": forecasts[f"{best}_probability"].max() - forecasts[f"{best}_probability"].min(),
        })

    # Önce kalan kategorileri doldurabilen farklı oyuncuları eşleştir.
    def assign(category, visited):
        for index, candidate in enumerate(candidates):
            if index in visited or not candidate["qualifies"][category]:
                continue
            visited.add(index)
            if index not in assigned or assign(assigned[index], visited):
                assigned[index] = category
                return True
        return False

    assigned = {}
    for category in range(len(STORY_TITLES)):
        assign(category, set())
    stories = {category: (STORY_TITLES[category], candidates[index])
               for index, category in assigned.items()}
    unused = sorted((candidate for index, candidate in enumerate(candidates) if index not in assigned),
                    key=lambda candidate: (candidate["disagreements"], candidate["risk_range"]),
                    reverse=True)
    for category in range(len(STORY_TITLES)):
        if category not in stories and unused:
            stories[category] = ("Alternatif test vakası", unused.pop(0))
    return [stories.get(category) for category in range(len(STORY_TITLES))]


def story_chart(stories, best, threshold, directory):
    fig, axes = plt.subplots(2, 2, figsize=(13, 8), layout="constrained")
    fig.suptitle("Oyuncu hikâyeleri · Maçlar, risk ve simülasyon kayıtları", fontweight="bold")
    for ax, story in zip(axes.flat, stories):
        if story is None:
            ax.text(.5, .5, "Ek test oyuncusu bulunamadı", ha="center", transform=ax.transAxes)
            ax.set_axis_off()
            continue
        title, player = story
        world, player_id = player["key"]
        daily, forecasts, history = player["daily"], player["forecasts"], player["history"]
        bars = ax.twinx()
        bars.spines["left"].set_position(("outward", 58))
        bars.spines[["top", "right"]].set_visible(False)
        bars.yaxis.set_ticks_position("left")
        bars.yaxis.set_label_position("left")
        bars.yaxis.set_major_locator(MaxNLocator(integer=True))
        bars.bar(daily["sim_day"], daily["matches_played"], color="#c5d4ea", label="Günlük maç")
        bars.set_ylabel("Maç")
        ax.set_zorder(bars.get_zorder() + 1)
        ax.patch.set_visible(False)
        ax.plot(forecasts["sim_day"], forecasts[f"{best}_probability"],
                color="#b42318", linewidth=2, label="Model riski")
        ax.axhline(threshold, color="#b42318", linestyle=":", label="Alarm eşiği")
        for i, day in enumerate(sorted(player["busy_days"])):
            ax.axvspan(day - .5, day + .5, color="#db9a28", alpha=.22,
                       label="Dış hayat molası" if i == 0 else None)
        if player["churn_day"] is not None:
            ax.axvline(player["churn_day"], color="#263238", linewidth=1.5, label="Gerçek bırakma")
        motivation = ax.twinx()
        motivation.set_zorder(ax.get_zorder() + 1)
        if history:
            motivation.plot([row["sim_day"] for row in history], [row["motivation"] for row in history],
                            "--", linewidth=1.5, color="#7039a8", label="Gizli heves")
        motivation.spines["top"].set_visible(False)
        motivation.set(ylim=(0, 1.03), ylabel="Heves")
        motivation.tick_params(axis="y", colors="#7039a8")
        ax.set(title=f"{title}\n{world} / {player_id}", xlabel="Simülasyon günü",
               ylabel="Risk", ylim=(0, 1.03))
        ax.yaxis.set_major_formatter(PercentFormatter(1))
        polish(ax)
        handles = [item for layer in (bars, ax, motivation) for item in layer.get_legend_handles_labels()[0]]
        ax.legend(handles=handles, loc="upper center", bbox_to_anchor=(.5, -.17),
                  ncol=3, fontsize=7, frameon=False)
    save_figure(fig, directory, "player_stories.png")


def percent(value):
    return "—" if value is None else f"%{100 * value:.1f}".replace(".", ",")


def environment_summary(metadata, worlds):
    lines = [
        f"N (eğitim): **{len(worlds['train'])}** · X (doğrulama): **{len(worlds['val'])}** "
        f"· T (test): **{len(worlds['test'])}**",
        "",
        "| Ortam | N | X | T | Üstverideki oyuncu | Bırakan | Bırakma oranı |",
        "|---|---:|---:|---:|---:|---:|---:|",
    ]
    for preset, label in [*PRESETS.items(), (None, "Ortamı bilinmiyor")]:
        ids = {split: [world for world in values if metadata.get(world, {}).get("preset") == preset]
               for split, values in worlds.items()}
        records = [metadata[world] for values in ids.values() for world in values
                   if world in metadata and {"total_players_ever", "total_churned"} <= metadata[world].keys()]
        players = sum(meta["total_players_ever"] for meta in records)
        churned = sum(meta["total_churned"] for meta in records)
        rate = percent(churned / players if players else None)
        lines.append(f"| {label} | {len(ids['train'])} | {len(ids['val'])} | {len(ids['test'])} | "
                     f"{players if records else '—'} | {churned if records else '—'} | {rate} |")
    return lines


def story_text(story, best):
    title, player = story
    world, player_id = player["key"]
    forecasts = player["forecasts"]
    churn_day = player["churn_day"]
    if churn_day is not None:
        reality = f"Oyuncu {churn_day}. günde kalıcı olarak bıraktı."
    elif player["history"]:
        reality = "Cevap anahtarında kalıcı bırakma kaydı yok."
    else:
        reality = "Bu oyuncu için cevap anahtarı bulunamadı."
    if player["busy_days"]:
        days = ", ".join(map(str, sorted(player["busy_days"])))
        reality += f" Dış hayat molası günleri: {days}."
    if player["break_alarm_day"] is not None:
        reality += " Oyuncu moladan sonra yeniden maç oynadı."
    track = player["daily"]
    if churn_day is not None:
        recent = track[track["sim_day"].between(churn_day - 7, churn_day)]
        event_days = recent.loc[recent["world_event_active"].eq(1), "sim_day"].tolist()
        if event_days:
            reality += " Bırakma çevresindeki dünya olayı günleri: " + ", ".join(map(str, event_days)) + "."
        if "losing_streak_recent" in recent and recent["losing_streak_recent"].ge(2).any():
            reality += " Son hafta içinde en az iki maçlık bir yenilgi serisi görüldü."
    answers = []
    for name in (best, RULE):
        alerts = forecasts[forecasts[f"{name}_prediction"].eq(1)]
        first = "alarm vermedi" if alerts.empty else (
            f"ilk alarmı {int(alerts['sim_day'].min())}. günde verdi ({len(alerts)} alarm günü)")
        answers.append(f"{MODEL_LABELS[name]} {first}")
    if player["early_day"] is not None:
        lead = churn_day - player["early_day"]
        answers.append(f"Modelin kuraldan önceki isabetli uyarısı bırakmadan {lead} gün önce geldi")
    if player["break_alarm_day"] is not None:
        answers.append(f"Kural {player['break_alarm_day']}. günde yanlış alarm verdi ve model o gün sessiz kaldı")
    return [f"### {title} · {world} / {player_id}", "", f"**Gerçekte ne oldu?** {reality}",
            "", "**Model ve basit kural ne dedi?** " + ". ".join(answers) + ".", ""]


def presentation(results, metadata, stories, output):
    best, models = results["best_model"], results["models"]
    top, baseline = models[best]["test"], models[RULE]["test"]
    lines = [
        "# Breakpoint · 7 gün içinde oyuncu bırakma tahmini", "",
        "## Özet bulgular", "",
        f"Doğrulama dünyalarında seçilen model **{MODEL_LABELS[best]}**. "
        f"Testte modelin PR-AUC değeri **{percent(top['pr_auc'])}**, F1 değeri **{percent(top['f1'])}**. "
        f"Üç gün kuralı için bu değerler sırasıyla **{percent(baseline['pr_auc'])}** "
        f"ve **{percent(baseline['f1'])}**.", "",
        "PR-AUC, ortalama kesinlik (average precision) ile hesaplandı. "
        "ML alarm eşikleri doğrulama F1’ine göre seçildi. Test ölçümleri oyuncu-gün düzeyindedir.",
        "", "## Dünyalar ve ortamlar", "",
        *environment_summary(metadata, results["world_splits"]), "",
        "![Test dünyalarında maç hacmi, bırakma ve dünya olayları](figures/world_trajectories.png)", "",
        "## Model ve basit kuralın test sonuçları", "",
        "| Yöntem | Yakalama | Alarm doğruluğu | F1 | ROC-AUC | PR-AUC | Alarm oranı | Eşik | TP / FP / TN / FN |",
        "|---|---:|---:|---:|---:|---:|---:|---:|---:|",
    ]
    for name, label in MODEL_LABELS.items():
        metrics = models[name]["test"]
        values = [percent(metrics[key]) for key in ("recall", "precision", "f1", "roc_auc", "pr_auc", "alert_rate")]
        threshold = "3 gün" if name == RULE else percent(metrics["threshold"])
        counts = " / ".join(str(metrics[key]) for key in ("tp", "fp", "tn", "fn"))
        lines.append("| " + " | ".join([label, *values, threshold, counts]) + " |")
    lines += [
        "", "![Test ölçümleri ve PR ile ROC eğrileri](figures/model_vs_rule.png)", "",
        "![Doğrulama dünyalarındaki en önemli risk sinyalleri](figures/feature_importance.png)", "",
        "## En riskli test oyuncuları", "",
        "Her oyuncu için riskin en yüksek olduğu test günü kullanıldı. "
        "Sinyaller eğitim medyanı ve standart sapmasıyla karşılaştırıldı.", "",
        "| Dünya | Oyuncu | Gün | Risk | Öne çıkan sinyaller |",
        "|---|---|---:|---:|---|",
    ]
    for player in results["top_risk_players"][:10]:
        reasons = "<br>".join(player["reasons"])
        lines.append(f"| {player['world_id']} | {player['player_id']} | {player['sim_day']} | "
                     f"{percent(player['risk'])} | {reasons} |")
    lines += ["", "## Oyuncu hikâyeleri", "",
              "![Dört oyuncunun maç, risk, heves ve mola seyri](figures/player_stories.png)", ""]
    for story in stories:
        if story is not None:
            lines += story_text(story, best)
    if any(story is None for story in stories):
        lines += ["Bazı paneller için yeterli sayıda farklı test oyuncusu bulunamadı.", ""]
    (output / "churn_presentation.md").write_text("\n".join(lines), encoding="utf-8")


def report(parquet_dir, worlds_dir, results_path, preds_path, out_dir):
    parquet_dir = Path(parquet_dir)
    results = json.loads(Path(results_path).read_text(encoding="utf-8"))
    preds = pd.read_parquet(preds_path)
    worlds = results["world_splits"]["test"]
    filters = [("world_id", "in", worlds)]
    daily = pd.read_parquet(parquet_dir / "daily_player_summary", filters=filters)
    card_path = parquet_dir / "match_player_card"
    match_counts = None
    if card_path.exists():
        cards = pd.read_parquet(card_path, columns=["world_id", "sim_day", "match_id"], filters=filters)
        match_counts = {world: frame.groupby("sim_day")["match_id"].nunique()
                        for world, frame in cards.groupby("world_id")}
    metadata, truth = load_worlds(worlds_dir, worlds)
    states, profiles, churn_days = truth_by_player(truth)
    best = results["best_model"]
    stories = choose_stories(daily, preds, best, states, profiles, churn_days)
    output = Path(out_dir)
    figures = output / "figures"
    figures.mkdir(parents=True, exist_ok=True)
    world_trajectories(daily, match_counts, metadata, worlds, churn_days, figures)
    model_comparison(results["models"], preds[TARGET].mean(), figures)
    feature_chart(results, figures)
    story_chart(stories, best, results["models"][best]["test"]["threshold"], figures)
    presentation(results, metadata, stories, output)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--parquet-dir", type=Path, default=Path("data/parquet"))
    parser.add_argument("--worlds-dir", type=Path, default=Path("worlds"))
    parser.add_argument("--results", type=Path, default=Path("reports/model_results.json"))
    parser.add_argument("--preds", type=Path, default=Path("reports/test_predictions.parquet"))
    parser.add_argument("--out-dir", type=Path, default=Path("reports"))
    args = parser.parse_args(argv)
    report(args.parquet_dir, args.worlds_dir, args.results, args.preds, args.out_dir)


if __name__ == "__main__":
    main()
