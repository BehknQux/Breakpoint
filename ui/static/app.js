"use strict";

// ---------- yardımcılar ----------
const $ = (sel, root = document) => root.querySelector(sel);
const $$ = (sel, root = document) => [...root.querySelectorAll(sel)];
const esc = v => String(v ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
const has = v => v !== null && v !== undefined;
const num = (v, d = 2) => has(v) ? Number(v).toLocaleString("tr-TR", { maximumFractionDigits: d }) : "—";
const int = v => num(v, 0);
const pct = v => has(v) ? "%" + num(v * 100, 1) : "—";
const COLORS = ["#5aa9ff", "#37d39a", "#ffc24b", "#b48cff", "#ff6b7a"];
const MODEL_NAMES = { rule_3d_absent: "Kural: 3 gün yok", logistic_regression: "Lojistik Regresyon", random_forest: "Random Forest", gradient_boosting: "Gradient Boosting" };
const modelName = k => MODEL_NAMES[k] || k || "—";

const state = { tab: "overview", world: null, filter: "all", search: "", truth: false, split: "test", risk: "early", group: "ml_only_hits", jobId: null, running: false };

async function api(path, body) {
  const options = body === undefined ? {} : { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) };
  const response = await fetch("/api/" + path, options);
  const data = await response.json().catch(() => null);
  if (!response.ok) throw new Error(data?.detail || `HTTP ${response.status}`);
  return data;
}

// ---------- tablo ----------
// columns: {key, label, fmt(value,row) -> güvenli HTML, truth, cls}
function table(host, columns, rows, { onClick, rowClass, sort } = {}) {
  const cols = columns.filter(c => !c.truth || state.truth);
  let order = sort || null;
  const draw = () => {
    const data = [...rows];
    if (order) {
      const [key, dir] = order;
      data.sort((a, b) => {
        const x = a[key], y = b[key];
        if (!has(x)) return has(y) ? 1 : 0;
        if (!has(y)) return -1;
        return (typeof x === "string" ? x.localeCompare(y, "tr") : x - y) * dir;
      });
    }
    host.innerHTML = rows.length ? `<div class="scroll"><table><thead><tr>${cols.map(c =>
      `<th data-key="${c.key}" class="${c.truth ? "truth" : ""}">${esc(c.label)}${order?.[0] === c.key ? (order[1] > 0 ? " ▲" : " ▼") : ""}</th>`).join("")}</tr></thead><tbody>${data.map((r, i) =>
      `<tr data-i="${i}" class="${onClick ? "click " : ""}${rowClass?.(r) || ""}">${cols.map(c =>
        `<td class="${c.truth ? "truth " : ""}${c.cls || ""}">${c.fmt ? c.fmt(r[c.key], r) : esc(r[c.key] ?? "—")}</td>`).join("")}</tr>`).join("")}</tbody></table></div>`
      : `<p class="note">Gösterilecek kayıt yok.</p>`;
    $$("th", host).forEach(th => th.onclick = () => {
      order = [th.dataset.key, order?.[0] === th.dataset.key ? -order[1] : -1];
      draw();
    });
    if (onClick) $$("tbody tr", host).forEach(tr => tr.onclick = () => onClick(data[tr.dataset.i]));
  };
  draw();
}

// ---------- SVG grafikler ----------
const legend = items => `<div class="legend">${items.map(([name, color]) => `<span><i style="background:${color}"></i>${esc(name)}</span>`).join("")}</div>`;
const niceMax = v => { if (!(v > 0)) return 1; const p = 10 ** Math.floor(Math.log10(v)); return Math.ceil(v / p * 2) / 2 * p; };

function axes(W, H, m, max, fmt) {
  return [0, .5, 1].map(t => {
    const y = H - m.b - t * (H - m.t - m.b);
    return `<line x1="${m.l}" x2="${W - m.r}" y1="${y}" y2="${y}" stroke="#273452"/><text x="${m.l - 6}" y="${y + 4}" text-anchor="end">${fmt(t * max)}</text>`;
  }).join("");
}

// Gün bazlı çizgi/sütun paneli. bands: [{from,to,color,label}]
function dayChart(host, days, { title, key, color, type = "line", max, fmt = v => num(v, 2), bands = [], threshold, tip }) {
  const W = 860, H = 130, m = { l: 46, r: 8, t: 8, b: 18 };
  const n = days.length;
  const top = max || niceMax(Math.max(0, ...days.map(d => d[key] || 0)));
  const step = (W - m.l - m.r) / Math.max(n, 1);
  const x = i => m.l + (i + .5) * step, y = v => H - m.b - (v / top) * (H - m.t - m.b);
  let marks = "";
  if (type === "bar") {
    marks = days.map((d, i) => d[key] > 0 ? `<rect x="${x(i) - step * .35}" y="${y(d[key])}" width="${step * .7}" height="${H - m.b - y(d[key])}" fill="${color}"/>` : "").join("");
  } else {
    let pen = "M";
    const path = days.map((d, i) => {
      if (!has(d[key])) { pen = "M"; return ""; }
      const s = `${pen}${x(i).toFixed(1)},${y(d[key]).toFixed(1)}`;
      pen = "L";
      return s;
    }).join(" ");
    marks = `<path d="${path}" fill="none" stroke="${color}" stroke-width="2"/>` +
      days.map((d, i) => has(d[key]) ? `<circle cx="${x(i)}" cy="${y(d[key])}" r="1.8" fill="${color}"/>` : "").join("");
  }
  const shade = bands.map(b => days.map((d, i) => d.sim_day >= b.from && d.sim_day <= b.to
    ? `<rect x="${x(i) - step / 2}" y="${m.t}" width="${step}" height="${H - m.t - m.b}" fill="${b.color}"/>` : "").join("")).join("");
  const limit = has(threshold) ? `<line x1="${m.l}" x2="${W - m.r}" y1="${y(threshold)}" y2="${y(threshold)}" stroke="#ff6b7a" stroke-dasharray="5 4"/>` : "";
  const labels = days.map((d, i) => i % Math.ceil(n / 12 || 1) === 0 ? `<text x="${x(i)}" y="${H - 4}" text-anchor="middle">${d.sim_day}</text>` : "").join("");
  const hover = days.map((d, i) => `<rect x="${x(i) - step / 2}" y="0" width="${step}" height="${H}" fill="transparent" data-tip="${esc(
    `Gün ${d.sim_day}\n${title}: ${has(d[key]) ? fmt(d[key]) : "—"}${tip ? "\n" + tip(d) : ""}`)}"/>`).join("");
  host.insertAdjacentHTML("beforeend", `<h3 style="color:${color}">${esc(title)}</h3><svg viewBox="0 0 ${W} ${H}" role="img" aria-label="${esc(title)}">${shade}${axes(W, H, m, top, fmt)}${marks}${limit}${labels}${hover}</svg>`);
}

// Gruplu sütun: groups = ["A","B"], series = [{name, color, values:[...], notes:[...]}]
function barChart(host, title, groups, series, fmt = v => num(v, 2)) {
  const W = 420, H = 200, m = { l: 46, r: 6, t: 14, b: 22 };
  const top = niceMax(Math.max(0, ...series.flatMap(s => s.values.map(v => v || 0))));
  const gw = (W - m.l - m.r) / groups.length, bw = gw * .8 / series.length;
  const bars = groups.map((g, i) => series.map((s, j) => {
    const v = s.values[i], h = has(v) ? v / top * (H - m.t - m.b) : 0, x = m.l + i * gw + gw * .1 + j * bw;
    return `<rect x="${x}" y="${H - m.b - h}" width="${bw - 2}" height="${h}" rx="2" fill="${s.color}" data-tip="${esc(`${g} · ${s.name}\n${fmt(v)}${s.notes ? "\n" + s.notes[i] : ""}`)}"/>` +
      `<text x="${x + bw / 2 - 1}" y="${H - m.b - h - 3}" text-anchor="middle">${has(v) ? fmt(v) : "—"}</text>`;
  }).join("") + `<text x="${m.l + i * gw + gw / 2}" y="${H - 6}" text-anchor="middle">${esc(g)}</text>`).join("");
  host.insertAdjacentHTML("beforeend", `<div class="card"><h2>${esc(title)}</h2>${series.length > 1 ? legend(series.map(s => [s.name, s.color])) : ""}<svg viewBox="0 0 ${W} ${H}" role="img" aria-label="${esc(title)}">${axes(W, H, m, top, fmt)}${bars}</svg></div>`);
}

function curveChart(host, title, xLabel, yLabel, curves) {
  const W = 420, H = 320, m = { l: 40, r: 10, t: 10, b: 34 };
  const x = v => m.l + v * (W - m.l - m.r), y = v => H - m.b - v * (H - m.t - m.b);
  const lines = curves.map(c => {
    const points = [...c.points].sort((a, b) => a[0] - b[0]);
    return `<polyline fill="none" stroke="${c.color}" stroke-width="2" points="${points.map(p => `${x(p[0])},${y(p[1])}`).join(" ")}"/>` +
      points.map(p => `<circle cx="${x(p[0])}" cy="${y(p[1])}" r="3.5" fill="transparent" data-tip="${esc(`${c.name}\n${xLabel} ${num(p[0], 3)}\n${yLabel} ${num(p[1], 3)}`)}"/>`).join("");
  }).join("");
  const ticks = [0, .5, 1].map(t => `<text x="${x(t)}" y="${H - m.b + 14}" text-anchor="middle">${num(t, 1)}</text>`).join("");
  host.insertAdjacentHTML("beforeend", `<div class="card"><h2>${esc(title)}</h2>${legend(curves.map(c => [c.name, c.color]))}<svg viewBox="0 0 ${W} ${H}" role="img" aria-label="${esc(title)}">${axes(W, H, m, 1, v => num(v, 1))}${ticks}${lines}<text x="${W / 2}" y="${H - 4}" text-anchor="middle">${esc(xLabel)} → (dikey: ${esc(yLabel)})</text></svg></div>`);
}

document.addEventListener("mousemove", e => {
  const tip = $("#tooltip"), target = e.target.closest?.("[data-tip]");
  tip.hidden = !target;
  if (!target) return;
  tip.textContent = target.dataset.tip;
  tip.style.left = Math.min(e.clientX + 14, innerWidth - tip.offsetWidth - 8) + "px";
  tip.style.top = Math.min(e.clientY + 14, innerHeight - tip.offsetHeight - 8) + "px";
});

// ---------- üst şerit ----------
async function loadStatus() {
  const host = $("#status");
  try {
    const h = await api("health"), v = h.validation, job = h.active_job;
    const light = (ok, text, off = "warn") => `<span class="badge ${ok ? "ok" : off}">● ${text}</span>`;
    const check = v.ok === null ? `<span class="badge warn">Doğrulama yok</span>`
      : v.ok ? `<span class="badge ok">0 Sızıntı / %100 Uyum</span>`
      : `<span class="badge issue">${int(v.forbidden_column_count)} sızıntı / ${int(v.mismatch_count)} uyuşmazlık</span>`;
    host.innerHTML = light(h.kafka, h.kafka ? "Kafka açık" : "Kafka kapalı") +
      light(h.unity_exe, h.unity_exe ? "Unity exe hazır" : "Unity exe yok") + check +
      `<span class="badge ${job ? "warn" : ""}">${job ? "⏳ Çalışıyor: " + esc(job.kind) : "Boşta"}</span>` +
      (Object.keys(h.load_errors).length ? `<span class="badge issue">Okunamayan dosya var</span>` : "");
    const finished = state.running && !job;
    state.running = !!job;
    if (job && !state.jobId) state.jobId = job.id;
    if (finished && state.tab !== "run") render();
  } catch (err) {
    host.innerHTML = `<span class="badge issue">Sunucuya ulaşılamıyor</span>`;
  }
}

// ---------- 1. Genel bakış ----------
const worldColumns = [
  { key: "world_id", label: "Dünya" }, { key: "preset", label: "Ortam" }, { key: "split", label: "Ayrım" },
  { key: "total_matches", label: "Maç", fmt: int }, { key: "total_players_ever", label: "Oyuncu", fmt: int },
  { key: "churn_rate", label: "Bırakma", fmt: pct }, { key: "avg_kills_per_match", label: "Öldürme/maç", fmt: v => num(v, 1) },
  { key: "avg_score", label: "Ort. puan", fmt: v => num(v, 0) }, { key: "avg_accuracy", label: "İsabet", fmt: pct },
  { key: "blowout_rate", label: "Ezilme", fmt: pct }, { key: "early_exit_rate", label: "Erken çıkış", fmt: pct },
  { key: "draw_rate", label: "Berabere", fmt: pct },
];

async function viewOverview(view) {
  const o = await api("overview");
  if (!view.isConnected) return;
  const k = o.kpis, best = o.model_summary.best, rule = o.model_summary.rule;
  const kpi = (label, value, note) => `<div class="card kpi"><span>${label}</span><b>${value}</b><span>${note}</span></div>`;
  view.innerHTML = `<div class="kpis">
    ${kpi("Dünya", int(k.worlds), "simüle edilen")}
    ${kpi("Toplam maç", int(k.total_matches), "tüm dünyalar")}
    ${kpi("Toplam oyuncu", int(k.total_players), `${int(k.total_churned)} bırakan`)}
    ${kpi("Bırakma oranı", pct(k.churn_rate), "cevap anahtarına göre")}
    ${kpi("En iyi model F1", num(best?.f1, 3), `${esc(modelName(best?.name))} · kural ${num(rule?.f1, 3)}`)}
    ${kpi("En iyi model PR-AUC", num(best?.pr_auc, 3), `kural ${num(rule?.pr_auc, 3)}`)}
  </div>
  <div class="card"><h2>Sistem tanısı: nerede eksik var?</h2>${o.alerts.map(a =>
    `<button class="alert ${esc(a.level)}" data-go="${esc(a.target_tab)}"><b>${{ ok: "✔", warn: "▲", issue: "✖" }[a.level]} ${esc(a.title)}</b><span>${esc(a.detail)}</span></button>`).join("")}</div>
  <div class="grid">${o.presets.map(p => `<div class="card"><h2>${p.preset === "dengeli" ? "Dengeli" : "Sert Ortam"} · ${int(p.worlds)} dünya</h2>
    <table><tbody>${[["Bırakma oranı", pct(p.churn_rate)], ["Oyuncu / maç", `${int(p.players)} / ${int(p.matches)}`], ["İsabet", pct(p.avg_accuracy)],
      ["Ezilme", pct(p.blowout_rate)], ["Erken çıkış", pct(p.early_exit_rate)], ["Berabere", pct(p.draw_rate)]]
      .map(([a, b]) => `<tr><td>${a}</td><td>${b}</td></tr>`).join("")}</tbody></table></div>`).join("")}</div>
  <div class="card"><h2>Dünyalar</h2><div id="worldTable"></div></div>`;
  $$("[data-go]", view).forEach(b => b.onclick = () => go(b.dataset.go));
  table($("#worldTable"), worldColumns, o.worlds, { onClick: w => { state.world = w.world_id; go("worlds"); } });
}

// ---------- 2. Dünyalar ----------
const truthToggle = () => `<label class="truth"><input type="checkbox" id="truth" ${state.truth ? "checked" : ""}> Cevap Anahtarı Göster</label>`;

async function viewWorlds(view) {
  const worlds = await api("worlds");
  if (!view.isConnected) return;
  if (!worlds.length) { view.innerHTML = `<div class="card">Henüz dünya yok. “Çalıştır &amp; Yönet” sekmesinden bir dünya kurun.</div>`; return; }
  if (!worlds.some(w => w.world_id === state.world)) state.world = worlds[0].world_id;
  const detail = await api("worlds/" + encodeURIComponent(state.world));
  if (!view.isConnected) return;
  const meta = detail.meta, events = meta.world_events || [];
  view.innerHTML = `<div class="toolbar"><select id="world">${worlds.map(w => `<option value="${esc(w.world_id)}" ${w.world_id === state.world ? "selected" : ""}>${esc(w.world_id)} · ${esc(w.preset)} · ${esc(w.split)}</option>`).join("")}</select>
    ${truthToggle()}<span class="note">${int(meta.total_matches)} maç · ${int(meta.total_players_ever)} oyuncu · bırakma ${pct(meta.churn_rate)}${meta.complete ? "" : " · dünya henüz tamamlanmadı"}</span></div>
    <div class="card"><h2>Günlük akış</h2><div class="note">Sarı gölge: dünya olayı. ${events.map(e => `Gün ${int(e.sim_day)}: ${esc(e.description)} (${num(e.severity)})`).join(" · ") || "Bu dünyada olay yok."}</div><div id="charts"></div></div>
    <div class="card"><h2>Oyuncular</h2><div class="toolbar">${[["all", "Tümü"], ["churned", "Bırakanlar"], ["active", "Aktifler"], ["unretained", "Tutunamayanlar"]]
      .map(([k, t]) => `<button data-filter="${k}" class="${state.filter === k ? "on" : ""}">${t}</button>`).join("")}
      <input id="search" placeholder="Oyuncu ara…" value="${esc(state.search)}"><span class="note" id="count"></span></div><div id="players"></div></div>`;

  const bands = events.map(e => ({ from: e.sim_day, to: e.sim_day + e.duration_days - 1, color: "rgba(255,194,75,.14)" }));
  const charts = $("#charts");
  dayChart(charts, detail.daily, { title: "Günlük maç", key: "matches", color: COLORS[0], type: "bar", bands, fmt: int,
    tip: d => `Aktif oyuncu: ${d.active_players}\nErken çıkış: ${d.early_exits}\nK/D: ${num(d.avg_kd)} · İsabet: ${pct(d.avg_accuracy)}\nEzilme: ${pct(d.blowout_rate)}` });
  dayChart(charts, detail.daily, { title: "Kümülatif bırakan", key: "cumulative_churned", color: COLORS[4], bands, fmt: int });
  if (state.truth) dayChart(charts, detail.daily, { title: "Ortalama gizli heves", key: "avg_motivation", color: COLORS[3], bands, max: 1, tip: d => `Molada: ${d.busy_players}` });

  const columns = [
    { key: "player_id", label: "Oyuncu" }, { key: "joined_day", label: "Katıldı", fmt: int }, { key: "matches_total", label: "Maç", fmt: int },
    { key: "baseline_matches_7d", label: "İlk hafta", fmt: int }, { key: "avg_kd", label: "K/D", fmt: v => num(v) },
    { key: "avg_accuracy", label: "İsabet", fmt: pct }, { key: "avg_damage", label: "Hasar/maç", fmt: v => num(v, 0) },
    { key: "cores_deposited", label: "Çekirdek", fmt: int }, { key: "early_exits", label: "Erken çıkış", fmt: int },
    { key: "churned_day", label: "Bıraktığı gün", fmt: v => has(v) ? `<span class="badge issue">gün ${int(v)}</span>` : "aktif" },
    { key: "max_risk", label: "En yüksek risk", fmt: pct },
    { key: "tier", label: "Seviye", truth: true }, { key: "skill", label: "Beceri", truth: true, fmt: v => num(v) },
    { key: "goal", label: "Hedef", truth: true }, { key: "method", label: "Yöntem", truth: true },
    { key: "patience", label: "Sabır", truth: true, fmt: v => num(v) }, { key: "focus", label: "Odak", truth: true, fmt: v => num(v) },
    { key: "competitiveness", label: "Rekabet", truth: true, fmt: v => num(v) },
    { key: "busy_days", label: "Mola günü", truth: true, fmt: int }, { key: "last_motivation", label: "Son heves", truth: true, fmt: v => num(v) },
  ];
  const tests = { all: () => true, churned: p => has(p.churned_day), active: p => !has(p.churned_day), unretained: p => p.retained_baseline === false };
  const drawPlayers = () => {
    const rows = detail.players.filter(p => tests[state.filter](p) && p.player_id.toLowerCase().includes(state.search.toLowerCase()));
    $("#count").textContent = `${rows.length} / ${detail.players.length} oyuncu`;
    table($("#players"), columns, rows, { onClick: p => openPlayer(p.world_id, p.player_id) });
  };
  drawPlayers();
  $("#world").onchange = e => { state.world = e.target.value; render(); };
  $("#truth").onchange = e => { state.truth = e.target.checked; render(); };
  $("#search").oninput = e => { state.search = e.target.value; drawPlayers(); };
  $$("[data-filter]", view).forEach(b => b.onclick = () => {
    state.filter = b.dataset.filter;
    $$("[data-filter]", view).forEach(x => x.classList.toggle("on", x === b));
    drawPlayers();
  });
}

// ---------- Oyuncu Röntgeni ----------
function closeDrawer() { $("#drawer").hidden = $("#backdrop").hidden = true; }

let drawerToken = 0;

async function openPlayer(world, player, day) {
  const token = ++drawerToken;
  const drawer = $("#drawer");
  drawer.hidden = $("#backdrop").hidden = false;
  drawer.innerHTML = `<p class="note">Yükleniyor…</p>`;
  let p;
  try {
    p = await api(`worlds/${encodeURIComponent(world)}/players/${encodeURIComponent(player)}`);
  } catch (err) {
    drawer.innerHTML = `<button id="close">Kapat</button><p class="error">${esc(err.message)}</p>`;
    $("#close").onclick = closeDrawer;
    return;
  }
  if (token !== drawerToken) return;
  const s = p.profile, g = p.ground_truth_profile;
  const facts = [["Katıldı", "gün " + int(s.joined_day)], ["Maç", int(s.matches_total)], ["K/D", num(s.avg_kd)], ["İsabet", pct(s.avg_accuracy)],
    ["İlk hafta", int(s.baseline_matches_7d) + " maç"], ["Durum", has(s.churned_day) ? `gün ${int(s.churned_day)} bıraktı` : "aktif"]];
  drawer.innerHTML = `<div class="toolbar"><button id="close">✕ Kapat</button><h2 style="margin:0">Oyuncu Röntgeni · ${esc(player)}</h2><span class="note">${esc(world)} · ${esc(p.preset)}</span>${truthToggle()}</div>
    ${has(day) ? `<p class="note">Listeden gelinen gün: <b>${int(day)}</b> (grafikte mavi gölge).</p>` : ""}
    <div class="kpis">${facts.map(([a, b]) => `<div class="card kpi"><span>${a}</span><b style="font-size:18px">${b}</b></div>`).join("")}</div>
    ${state.truth ? `<div class="card truth">Cevap anahtarı — ${esc(g.tier || "—")} · beceri ${num(g.skill)} · ${esc(g.goal || "—")} / ${esc(g.method || "—")} · sabır ${num(g.patience)} · odak ${num(g.focus)} · rekabet ${num(g.competitiveness)} · mola ${int(g.busy_days)} gün</div>` : ""}
    <div class="card" id="playerCharts"></div>
    <div class="card"><h2>Maç maç karne (${p.matches.length})</h2><div id="matches"></div></div>`;
  const days = p.daily, bands = [];
  if (state.truth) days.filter(d => d.life_busy).forEach(d => bands.push({ from: d.sim_day, to: d.sim_day, color: "rgba(180,140,255,.22)" }));
  if (has(s.churned_day)) bands.push({ from: s.churned_day, to: s.churned_day, color: "rgba(255,107,122,.4)" });
  if (has(day)) bands.push({ from: day, to: day, color: "rgba(90,169,255,.35)" });
  const host = $("#playerCharts");
  host.innerHTML = `<div class="note">Kırmızı: bırakma günü${state.truth ? " · Mor: dış hayat molası" : ""}. Risk yalnız test dünyalarında, etiketli günlerde vardır.</div>`;
  dayChart(host, days, { title: "Günlük maç", key: "matches_played", color: COLORS[0], type: "bar", bands, fmt: int,
    tip: d => `Son girişten beri: ${int(d.days_since_last_login)} gün\nErken çıkış: ${int(d.early_exits_count)}` });
  if (days.some(d => has(d.risk))) dayChart(host, days, { title: `Model riski (${modelName(p.best_model)})`, key: "risk", color: COLORS[2], max: 1, bands, fmt: pct, threshold: p.threshold,
    tip: d => has(d.risk) ? `ML: ${d.prediction ? "uyarı" : "sakin"} · Kural: ${d.rule_prediction ? "uyarı" : "sakin"}\nGerçek (7 gün): ${d.will_churn_7d ? "bıraktı" : "kaldı"}` : "" });
  if (state.truth) dayChart(host, days, { title: "Gizli heves", key: "motivation", color: COLORS[3], max: 1, bands, tip: d => d.life_busy ? "Molada" : "" });
  table($("#matches"), [
    { key: "sim_day", label: "Gün", fmt: int }, { key: "match_id", label: "Maç" }, { key: "team_id", label: "Takım", fmt: v => v >= 0 ? "T" + v : "—" },
    { key: "won", label: "Sonuç", fmt: (v, r) => r.winner_team === -1 ? "berabere" : !has(v) ? "—" : v ? "galibiyet" : r.blowout_loss ? "ezildi" : "yenilgi" },
    { key: "kills", label: "Öldürme", fmt: int }, { key: "deaths", label: "Ölüm", fmt: int }, { key: "accuracy", label: "İsabet", fmt: pct },
    { key: "damage_dealt", label: "Hasar", fmt: v => num(v, 0) }, { key: "damage_taken", label: "Alınan", fmt: v => num(v, 0) },
    { key: "cores_deposited", label: "Çekirdek", fmt: int }, { key: "towers_stolen", label: "Kule çalma", fmt: int },
    { key: "team_score", label: "Takım puanı", fmt: v => num(v, 0) }, { key: "score_diff", label: "Fark", fmt: v => num(v, 0) },
    { key: "match_duration_s", label: "Süre sn", fmt: v => num(v, 0) },
  ], p.matches);
  $("#close").onclick = closeDrawer;
  $("#truth", drawer).onchange = e => { state.truth = e.target.checked; openPlayer(world, player, day); if (state.tab === "worlds") render(); };
}

// ---------- 3. Kalite ----------
async function viewQuality(view) {
  const d = await api("diagnostics");
  if (!view.isConnected) return;
  const b = d.match_balance, busy = d.life_busy_analysis;
  view.innerHTML = `<p class="note">Bu sekme cevap anahtarını kullanır: simülasyonun beklenen davranışı üretip üretmediğini gösterir.</p><div class="grid" id="quality"></div>`;
  const host = $("#quality");
  const tiers = ["Novice", "Mid", "Pro"];
  const byTier = (preset, key) => tiers.map(t => d.by_skill_tier.find(r => r.tier === t && r.preset === preset));
  const tierSeries = [["dengeli", "Dengeli", COLORS[0]], ["sert_ortam", "Sert ortam", COLORS[4]]].map(([preset, name, color]) => {
    const rows = byTier(preset);
    return { name, color, values: rows.map(r => r.churn_rate), notes: rows.map(r => `${r.players} oyuncu · K/D ${num(r.avg_kd)} · ${num(r.avg_matches, 1)} maç`) };
  });
  barChart(host, "Beceri seviyesi × ortam: bırakma oranı", tiers, tierSeries, pct);
  const levels = ["Düşük", "Orta", "Yüksek"], axes = [["patience", "Sabır"], ["focus", "Odak"], ["competitiveness", "Rekabetçilik"]];
  const personality = key => axes.map(([axis, name], i) => ({
    name, color: COLORS[i + 1], values: levels.map(l => d.by_personality.find(r => r.axis === axis && r.level === l)[key]),
    notes: levels.map(l => `${d.by_personality.find(r => r.axis === axis && r.level === l).players} oyuncu`),
  }));
  barChart(host, "Kişilik × bırakma oranı", levels, personality("churn_rate"), pct);
  barChart(host, "Kişilik × oyuncu başı erken çıkış", levels, personality("avg_early_exits"), v => num(v, 1));
  const m = d.motivation_vs_gameplay, bins = m.map(r => r.bin), notes = m.map(r => `${r.player_days} oyuncu-gün · ${r.matches} maç`);
  [["accuracy", "Heves → İsabet", pct], ["kd", "Heves → K/D", num], ["deaths_per_match", "Heves → Ölüm/maç", num],
    ["cores_per_match", "Heves → Çekirdek/maç", num], ["early_exit_rate", "Heves → Erken çıkış oranı", pct]]
    .forEach(([key, title, fmt], i) => barChart(host, title, bins, [{ name: title, color: COLORS[i], values: m.map(r => r[key]), notes }], v => fmt(v)));
  barChart(host, "Takım galibiyet payları", ["T0", "T1", "T2", "T3"], [{ name: "Galibiyet", color: COLORS[1], values: b.team_win_rates }], pct);
  barChart(host, "Maç dengesi", ["Berabere", "0 puan", "Ezilme"], [{ name: "Oran", color: COLORS[2], values: [b.draw_rate, b.zero_score_rate, b.blowout_rate] }], pct);
  barChart(host, "Dış hayat molasında yanlış alarm", ["Test dünyaları"], [
    { name: "Kural: 3 gün yok", color: COLORS[4], values: [busy.rule_false_alarm_rate], notes: [`${busy.rule_false_alarms} / ${busy.test_busy_rows} mola günü`] },
    { name: modelName(busy.best_model), color: COLORS[1], values: [busy.ml_false_alarm_rate], notes: [`${busy.ml_false_alarms} / ${busy.test_busy_rows} mola günü`] },
  ], pct);
  view.insertAdjacentHTML("beforeend", `<div class="card">Maç başına ortalama: <b>${num(b.avg_kills_per_match, 1)}</b> öldürme · <b>${num(b.avg_damage_per_match, 0)}</b> hasar · <b>${num(b.avg_cores_per_match, 1)}</b> çekirdek (${int(b.matches)} maç).
    <div class="note">Tüm dünyalarda ${int(busy.busy_player_days)} mola oyuncu-günü; bunların ${pct(busy.absent_3d_share_all_worlds)} kadarında oyuncu 3+ gündür girmemiş.</div></div>`);
}

// ---------- 4. Modeller ----------
const GROUPS = [["ml_only_hits", "Erken Yakalananlar", "Modelin yakaladığı, kuralın kaçırdığı"], ["rule_false_alarms_spared", "Mola Tuzakları", "Kural alarm verdi, model haklı olarak sakin"],
  ["ml_false_positives", "ML Yanlış Alarmlar", "Model alarm verdi, oyuncu kaldı"], ["ml_false_negatives", "ML Kaçırdıkları", "Oyuncu bıraktı, model sakin kaldı"]];

async function viewModels(view) {
  const m = await api("models"), names = Object.keys(m.models || {});
  if (!view.isConnected) return;
  if (!names.length) { view.innerHTML = `<div class="card">Model sonucu yok. “Çalıştır &amp; Yönet” sekmesinden Model Eğit işini başlatın.</div>`; return; }
  const split = state.split;
  view.innerHTML = `<div class="card"><h2>Model metrikleri</h2><div class="toolbar">${[["test", "Test"], ["val", "Doğrulama"]].map(([k, t]) => `<button data-split="${k}" class="${split === k ? "on" : ""}">${t}</button>`).join("")}
      <span class="note">En iyi (doğrulama PR-AUC): <b>${esc(modelName(m.best_model))}</b> · satıra tıklayınca karışıklık matrisi değişir</span></div><div id="metrics"></div></div>
    <div class="grid"><div class="card" id="confusion"></div></div>
    <div class="grid" id="curves"></div>
    <div class="card"><h2>Risk listesi</h2><div class="toolbar">${[["early", "Erken Müdahale (≤2 gün önce aktif)"], ["top", "En Riskli 15"]].map(([k, t]) => `<button data-risk="${k}" class="${state.risk === k ? "on" : ""}">${t}</button>`).join("")}</div><div id="risk"></div></div>
    <div class="card"><h2>Hata &amp; Anlaşmazlık Gezgini</h2><div class="toolbar">${GROUPS.map(([k, t]) => `<button data-group="${k}" class="${state.group === k ? "on" : ""}">${t} (${int(m.disagreements[k].players)})</button>`).join("")}</div>
      <p class="note" id="groupNote"></p><div id="disagreements"></div></div>`;

  const rows = names.map(n => ({ model: n, ...m.models[n][split] }));
  const showConfusion = name => {
    const r = m.models[name][split];
    $("#confusion").innerHTML = `<h2>Karışıklık matrisi · ${esc(modelName(name))}</h2><div class="confusion">${[["TP", "doğru alarm", r.tp], ["FP", "yanlış alarm", r.fp], ["FN", "kaçırılan", r.fn], ["TN", "doğru sakin", r.tn]]
      .map(([a, b, v]) => `<div><b>${int(v)}</b>${a} · ${b}</div>`).join("")}</div><p class="note">Birim: oyuncu-gün. Eşik ${num(r.threshold, 3)}, alarm oranı ${pct(r.alert_rate)}.</p>`;
  };
  table($("#metrics"), [{ key: "model", label: "Model", fmt: v => esc(modelName(v)) },
    ...[["recall", "Duyarlılık"], ["precision", "Kesinlik"], ["f1", "F1"], ["roc_auc", "ROC-AUC"], ["pr_auc", "PR-AUC"]].map(([key, label]) => ({ key, label, fmt: v => num(v, 3) })),
    { key: "alert_rate", label: "Alarm oranı", fmt: pct }], rows, { onClick: r => showConfusion(r.model), rowClass: r => r.model === m.best_model ? "best" : "" });
  showConfusion(m.best_model in m.models ? m.best_model : names[0]);

  const curves = key => names.map((n, i) => ({ name: modelName(n), color: COLORS[i % COLORS.length], points: m.models[n][split][key] || [] }));
  curveChart($("#curves"), "PR eğrisi", "Duyarlılık", "Kesinlik", curves("pr_curve"));
  curveChart($("#curves"), "ROC eğrisi", "Yanlış alarm oranı", "Duyarlılık", curves("roc_curve"));
  const importance = (m.permutation_importance || []).slice(0, 15), max = Math.max(1e-9, ...importance.map(f => f.mean));
  $("#curves").insertAdjacentHTML("beforeend", `<div class="card"><h2>Özellik önemi (ilk 15)</h2><svg viewBox="0 0 420 ${importance.length * 20}">${importance.map((f, i) => {
    const w = Math.max(0, f.mean) / max * 150;
    return `<text x="205" y="${i * 20 + 14}" text-anchor="end">${esc(f.feature)}</text><rect x="212" y="${i * 20 + 4}" width="${w}" height="12" rx="2" fill="${COLORS[0]}" data-tip="${esc(`${f.feature}\nönem ${num(f.mean, 4)} ± ${num(f.std, 4)}`)}"/><text x="${218 + w}" y="${i * 20 + 14}">${num(f.mean, 3)}</text>`;
  }).join("")}</svg></div>`);

  const open = r => openPlayer(r.world_id, r.player_id, r.sim_day);
  const base = [{ key: "player_id", label: "Oyuncu" }, { key: "sim_day", label: "Gün", fmt: int }, { key: "risk", label: "Risk", fmt: pct },
    { key: "days_since_last_login", label: "Yok (gün)", fmt: int },
    { key: "will_churn_7d", label: "Gerçek (7 gün)", fmt: v => !has(v) ? "—" : v ? '<span class="badge issue">bıraktı</span>' : '<span class="badge ok">kaldı</span>' }];
  const signals = [{ key: "activity_ratio_7d_vs_base", label: "Hacim / ilk hafta", fmt: v => num(v) }, { key: "kd_ratio_vs_base", label: "K/D oranı", fmt: v => num(v) },
    { key: "accuracy_ratio_vs_base", label: "İsabet oranı", fmt: v => num(v) }, { key: "early_exit_rate_7d", label: "Erken çıkış", fmt: pct },
    { key: "losing_streak_recent", label: "Yenilgi serisi", fmt: int }];
  const drawRisk = () => state.risk === "early"
    ? table($("#risk"), [...base, ...signals], m.early_warning_players, { onClick: open })
    : table($("#risk"), [...base, { key: "reasons", label: "Nedenler", cls: "wrap", fmt: v => (v || []).map(esc).join("<br>") }], m.top_risk_players, { onClick: open });
  const drawGroup = () => {
    const [, , note] = GROUPS.find(g => g[0] === state.group), group = m.disagreements[state.group];
    $("#groupNote").textContent = `${note}. ${group.rows} oyuncu-gün, ${group.players} oyuncu; en öğretici ${group.items.length} kayıt (test dünyaları).`;
    table($("#disagreements"), [...base, ...signals], group.items, { onClick: open });
  };
  drawRisk();
  drawGroup();
  $$("[data-split]", view).forEach(b => b.onclick = () => { state.split = b.dataset.split; render(); });
  for (const [attr, draw] of [["risk", drawRisk], ["group", drawGroup]]) {
    $$(`[data-${attr}]`, view).forEach(b => b.onclick = () => {
      state[attr] = b.dataset[attr];
      $$(`[data-${attr}]`, view).forEach(x => x.classList.toggle("on", x === b));
      draw();
    });
  }
}

// ---------- 5. Çalıştır ----------
const field = (name, label, value = "", type = "number") => `<label>${label}<input name="${name}" type="${type}" value="${value}"></label>`;
const select = (name, label, options) => `<label>${label}<select name="${name}">${options.map(o => `<option>${o}</option>`).join("")}</select></label>`;
const check = (name, label) => `<label class="check"><input type="checkbox" name="${name}">${label}</label>`;
const FORMS = [
  ["run_world", "Yeni Dünya Kur & Başlat", field("world_id", "Dünya kimliği", "w_deneme_01", "text") + select("preset", "Ortam", ["dengeli", "sert_ortam"]) + select("split", "Ayrım", ["train", "val", "test"]) +
    field("days", "Gün (boş: ayar)") + field("players", "Oyuncu (boş: ayar)") + field("seed", "Tohum", "42") + field("workers", "İşçi (boş: ayar)") + check("dry_run", "Sentetik (Unity yok)") + check("no_kafka", "Kafka'sız")],
  ["benchmark", "Kalibrasyon", field("target_minutes", "Hedef dakika", "12") + check("quick", "Hızlı") + check("no_kafka", "Kafka'sız"), "sim_params.json ve benchmark raporu yeniden yazılır."],
  ["kafka_extract", "Kafka'dan Çek", field("worlds", "Dünyalar (virgülle, boş: hepsi)", "", "text"), "Ham olay dosyaları yeniden yazılır."],
  ["spark_job", "Spark İşi", "", "Parquet tabloları yeniden üretilir."],
  ["validate", "Doğrula", ""],
  ["train_eval", "Model Eğit", "", "Model sonuçları yeniden yazılır."],
  ["report", "Rapor Üret", "", "Rapor dosyaları yeniden yazılır."],
];

async function viewRun(view) {
  const c = await api("config");
  if (!view.isConnected) return;
  const t = c.timing || {}, match = c.match || {}, w = c.world || {};
  view.innerHTML = `<div class="card"><h2>sim_params.json</h2>${Object.keys(c).length ? `<p>Zamanlama <b>${esc(t.mode)}</b> (adım ${num(t.capture_dt, 4)}, ölçek ${num(t.time_scale)}) · maç <b>${int(match.match_duration_s)} sn</b> · ${int(c.parallel_workers)} işçi · <b>${num(c.measured_matches_per_minute, 1)}</b> maç/dk · dünya: ${int(w.players_per_world)} oyuncu × ${int(w.days_per_world)} gün · ayrım ${int(w.train_worlds)}/${int(w.val_worlds)}/${int(w.test_worlds)}</p>
    <details><summary class="note">Tamamını göster</summary><pre>${esc(JSON.stringify(c, null, 2))}</pre></details>` : `<p class="note">Henüz yok; Kalibrasyon çalıştırın.</p>`}</div>
    <div class="grid">${FORMS.map(([kind, title, inputs, note]) => `<div class="card"><h2>${title}</h2>${note ? `<p class="note">${note}</p>` : ""}<form data-kind="${kind}">${inputs}<button class="primary">Başlat</button></form></div>`).join("")}</div>
    <div class="card"><div class="toolbar"><h2 style="margin:0">Canlı log</h2><span id="jobInfo" class="note">Henüz iş yok.</span><button id="stop" class="danger" disabled>Durdur</button></div><p class="error" id="jobError"></p><pre id="log"></pre></div>`;
  $$("form[data-kind]", view).forEach(form => form.onsubmit = async e => {
    e.preventDefault();
    const kind = form.dataset.kind, params = {};
    for (const el of form.elements) {
      if (!el.name) continue;
      if (el.type === "checkbox") params[el.name] = el.checked;
      else if (el.value.trim() !== "") params[el.name] = el.value.trim();
    }
    const note = FORMS.find(f => f[0] === kind)[3];
    if (note && !confirm(note + " Devam edilsin mi?")) return;
    $("#jobError").textContent = "";
    try {
      if (kind === "run_world" && (await api("worlds")).some(x => x.world_id === params.world_id)) {
        if (!confirm(`${params.world_id} zaten var. Mevcut dünya verisinin ÜZERİNE yazılacak ve geri alınamaz. Devam edilsin mi?`)) return;
        params.overwrite = true;
      }
      state.jobId = (await api("jobs", { kind, params })).id;
      state.running = true;
      await pollJob();
      loadStatus();
    } catch (err) {
      $("#jobError").textContent = err.message;
    }
    $("#log").scrollIntoView({ block: "nearest" });
  });
  $("#stop").onclick = async () => {
    try { await api(`jobs/${state.jobId}/stop`, {}); await pollJob(); loadStatus(); }
    catch (err) { $("#jobError").textContent = err.message; }
  };
  await pollJob();
}

async function pollJob() {
  if (state.tab !== "run" || !$("#log")) return;
  if (!state.jobId) {
    const jobs = await api("jobs");
    if (!jobs.length) return;
    state.jobId = jobs[0].id;
  }
  let job;
  try { job = await api("jobs/" + state.jobId); }
  catch (err) { state.jobId = null; return; }
  const log = $("#log");
  if (!log) return;
  const bottom = log.scrollHeight - log.scrollTop - log.clientHeight < 30;
  const labels = { running: "çalışıyor", succeeded: "başarılı", failed: "başarısız", stopped: "durduruldu" };
  $("#jobInfo").textContent = `#${job.id} ${job.command} · ${labels[job.status]}${has(job.returncode) ? " (kod " + job.returncode + ")" : ""}`;
  const text = job.log.join("\n");
  if (log.textContent !== text) { log.textContent = text; if (bottom) log.scrollTop = log.scrollHeight; }
  $("#stop").disabled = job.status !== "running";
}

// ---------- yönlendirme ----------
const VIEWS = { overview: viewOverview, worlds: viewWorlds, quality: viewQuality, models: viewModels, run: viewRun };
let renderToken = 0;

async function render() {
  const token = ++renderToken, view = $("#view");
  $$("#tabs button").forEach(b => b.classList.toggle("on", b.dataset.tab === state.tab));
  // Ayrı bir kapsayıcıya çizilir; hızlı sekme değişiminde eski yanıt yenisinin üstüne yazmaz.
  const box = document.createElement("div");
  box.innerHTML = `<p class="note">Yükleniyor…</p>`;
  const y = scrollY;
  view.style.minHeight = view.offsetHeight + "px";
  view.replaceChildren(box);
  try {
    await VIEWS[state.tab](box);
  } catch (err) {
    if (token === renderToken) box.innerHTML = `<div class="card error">Veri alınamadı: ${esc(err.message)}</div>`;
  }
  if (token === renderToken) { view.style.minHeight = ""; scrollTo(0, y); }
}

function go(tab) {
  state.tab = VIEWS[tab] ? tab : "overview";
  history.replaceState(null, "", "#" + state.tab);
  scrollTo(0, 0);
  render();
}

$$("#tabs button").forEach(b => b.onclick = () => go(b.dataset.tab));
$("#refresh").onclick = async () => { await api("refresh", {}).catch(() => null); loadStatus(); render(); };
$("#backdrop").onclick = closeDrawer;
document.addEventListener("keydown", e => { if (e.key === "Escape") closeDrawer(); });
setInterval(() => { if (state.running) pollJob().catch(() => null); }, 1500);
setInterval(loadStatus, 5000);
loadStatus();
go(location.hash.slice(1) || "overview");
