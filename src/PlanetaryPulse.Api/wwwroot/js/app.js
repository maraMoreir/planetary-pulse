import { api } from "./api.js";
import { Tesseract } from "./tesseract.js";

// ---------------------------------------------------------------- constantes
const CATEGORY_COLORS = {
  "wildfires": "#ff6a3d",
  "volcanoes": "#ff2e63",
  "severe-storms": "#5ad1ff",
  "ice-snow": "#e6f1ff",
  "floods": "#3d7bff",
  "earthquakes": "#c18bff",
  "drought": "#e0b04a",
  "landslides": "#c08552",
  "dust-haze": "#d6c28f",
  "temperature-extremes": "#ff9e2c",
  "water-color": "#2ee6c5",
  "manmade": "#9aa4b2",
  "other": "#8090a0",
};
const SEVERITY_LABEL = { critical: "Crítica", high: "Alta", moderate: "Moderada", low: "Baixa" };
const KIND_LABEL = { reserve: "Reserva", route: "Rota", city: "Cidade", facility: "Instalação", other: "Outro" };
const UPDATE_LABEL = {
  created: "Evento registrado", detailsChanged: "Detalhes atualizados", geometryAdded: "Nova posição",
  geometryChanged: "Posição revisada", magnitudeChanged: "Magnitude alterada", closed: "Evento encerrado", reopened: "Evento reaberto",
};
const DAY = 86_400_000;
const EARTH_KM = 6371.0088;

const $ = sel => document.querySelector(sel);
const fmtInt = n => new Intl.NumberFormat("pt-BR").format(n);
const fmtDate = d => new Date(d).toLocaleDateString("pt-BR", { day: "2-digit", month: "short", year: "numeric" });
const fmtDateTime = d => new Date(d).toLocaleString("pt-BR", { day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit" });
const fmtCoord = (lat, lon) => `${Math.abs(lat).toFixed(2)}°${lat >= 0 ? "N" : "S"} · ${Math.abs(lon).toFixed(2)}°${lon >= 0 ? "L" : "O"}`;
const esc = s => String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]);
const colorOf = code => CATEGORY_COLORS[code] ?? CATEGORY_COLORS.other;

function toast(message, isError = false) {
  const el = $("#toast");
  el.textContent = message;
  el.className = `toast show${isError ? " error" : ""}`;
  clearTimeout(toast.timer);
  toast.timer = setTimeout(() => (el.className = "toast"), 3600);
}

function haversineKm(aLat, aLon, bLat, bLon) {
  const r = Math.PI / 180, dLat = (bLat - aLat) * r, dLon = (bLon - aLon) * r;
  const h = Math.sin(dLat / 2) ** 2 + Math.cos(aLat * r) * Math.cos(bLat * r) * Math.sin(dLon / 2) ** 2;
  return 2 * EARTH_KM * Math.asin(Math.sqrt(h));
}

function circle(lat, lon, radiusKm, steps = 72) {
  const r = Math.PI / 180, d = radiusKm / EARTH_KM, φ1 = lat * r, λ1 = lon * r;
  const points = [];
  for (let i = 0; i <= steps; i++) {
    const θ = (i / steps) * 2 * Math.PI;
    const φ2 = Math.asin(Math.sin(φ1) * Math.cos(d) + Math.cos(φ1) * Math.sin(d) * Math.cos(θ));
    const λ2 = λ1 + Math.atan2(Math.sin(θ) * Math.sin(d) * Math.cos(φ1), Math.cos(d) - Math.sin(φ1) * Math.sin(φ2));
    points.push([φ2 / r, ((λ2 / r + 540) % 360) - 180]);
  }
  return points;
}

// ---------------------------------------------------------------- estado
const state = {
  events: [],
  categories: [],
  areas: [],
  status: "open",
  periodDays: 0,
  hidden: new Set(),            // categorias desligadas
  time: { live: true, t: Date.now(), windowDays: 30, min: Date.now() - 365 * DAY, playing: false },
  view: { name: "areas" },      // areas | event | area | new-area
  selectedEvent: null,          // detalhes carregados
  draft: null,                  // nova área em edição
  lastSyncId: null,
};

// ---------------------------------------------------------------- fundo estrelado
function starfield() {
  const canvas = $("#stars"), ctx = canvas.getContext("2d");
  let stars = [];
  const resize = () => {
    const dpr = Math.min(devicePixelRatio || 1, 2);
    canvas.width = innerWidth * dpr; canvas.height = innerHeight * dpr;
    stars = Array.from({ length: Math.round((innerWidth * innerHeight) / 2600) }, () => ({
      x: Math.random() * canvas.width, y: Math.random() * canvas.height,
      r: Math.random() ** 3 * 1.6 * dpr + 0.25, a: Math.random() * 0.7 + 0.15, tw: Math.random() * 0.02,
      warm: Math.random() < 0.12,
    }));
  };
  const draw = t => {
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    for (const s of stars) {
      const a = s.a + Math.sin(t * s.tw * 0.06 + s.x) * 0.15;
      ctx.fillStyle = s.warm ? `rgba(255,214,170,${a})` : `rgba(220,232,255,${a})`;
      ctx.beginPath(); ctx.arc(s.x, s.y, s.r, 0, Math.PI * 2); ctx.fill();
    }
    requestAnimationFrame(draw);
  };
  addEventListener("resize", resize);
  resize(); requestAnimationFrame(draw);
}

// ---------------------------------------------------------------- globo
const globe = Globe({ animateIn: true })($("#globe"))
  .backgroundColor("rgba(0,0,0,0)")
  .globeImageUrl("vendor/img/earth-night.jpg")
  .bumpImageUrl("vendor/img/earth-topology.png")
  .showAtmosphere(true)
  .atmosphereColor("#e8a65a")
  .atmosphereAltitude(0.2)
  .pointLat("latitude").pointLng("longitude")
  .pointColor(d => colorOf(d.category))
  .pointAltitude(d => 0.004 + Math.min(0.06, magnitudeHeight(d)))
  .pointRadius(0.13)
  .pointResolution(6)
  .pointsMerge(true)
  .pointsTransitionDuration(0)
  .pathPoints("points").pathPointLat(p => p[0]).pathPointLng(p => p[1])
  .pathColor(d => d.color)
  .pathStroke(d => d.stroke)
  .pathDashLength(d => d.dash)
  .pathDashGap(d => d.gap)
  .pathDashAnimateTime(d => d.animate)
  .pathTransitionDuration(0)
  .ringLat("lat").ringLng("lng")
  .ringColor(d => t => `rgba(${d.rgb},${1 - t})`)
  .ringMaxRadius(d => d.max)
  .ringPropagationSpeed(d => d.speed)
  .ringRepeatPeriod(d => d.period)
  .polygonGeoJsonGeometry("geometry")
  .polygonCapColor(d => d.cap)
  .polygonSideColor(() => "rgba(0,0,0,0)")
  .polygonStrokeColor(() => false)
  .polygonAltitude(0.002)
  .polygonsTransitionDuration(0)
  .labelLat("lat").labelLng("lng").labelText("text")
  .labelColor(() => "rgba(244,214,166,.92)")
  .labelSize(0.55).labelDotRadius(0.25).labelResolution(2).labelAltitude(0.006);

// Cliques tratados no DOM e convertidos para lat/lon: o onGlobeClick do globe.gl não dispara quando o clique
// cai sobre outra camada (pontos mesclados, áreas, rótulos), que é justamente onde o usuário costuma clicar.
{
  const el = $("#globe");
  let down = null;
  el.addEventListener("pointerdown", e => (down = { x: e.clientX, y: e.clientY }));
  el.addEventListener("pointerup", e => {
    if (!down || Math.hypot(e.clientX - down.x, e.clientY - down.y) > 5) return; // foi arrasto, não clique
    const rect = el.getBoundingClientRect();
    const coords = globe.toGlobeCoords(e.clientX - rect.left, e.clientY - rect.top);
    if (coords) onGlobeClick(coords.lat, coords.lng);
  });
}

globe.pointOfView({ lat: -12, lng: -48, altitude: 2.4 });
const controls = globe.controls();
controls.autoRotate = true;
controls.autoRotateSpeed = 0.22;
controls.enableDamping = true;
controls.addEventListener("start", () => (controls.autoRotate = false));
addEventListener("resize", () => globe.width(innerWidth).height(innerHeight));

function magnitudeHeight(e) {
  if (e.magnitude == null) return 0;
  switch ((e.magnitudeUnit || "").toLowerCase()) {
    case "kts": return e.magnitude / 3000;
    case "acres": return Math.log10(e.magnitude + 1) / 500;
    default: return Math.log10(e.magnitude + 1) / 600;
  }
}

// ---------------------------------------------------------------- filtros
function visibleEvents() {
  const { time } = state;
  return state.events.filter(e => {
    if (state.hidden.has(e.category)) return false;
    const first = e.first, last = e.last;
    if (!time.live) return first <= time.t && last >= time.t - time.windowDays * DAY;
    if (state.status !== "all" && e.status !== state.status) return false;
    if (state.periodDays > 0 && last < Date.now() - state.periodDays * DAY) return false;
    return true;
  });
}

function render() {
  const visible = visibleEvents();
  globe.pointsData(visible);
  renderOverlays();
  renderTelemetry(visible);
}

function renderOverlays() {
  const paths = [], rings = [], labels = [], caps = [];
  const cap = (lat, lon, radiusKm, color) => caps.push({
    cap: color,
    // [lon, lat] e anel no sentido horário (convenção do d3-geo usada pelo globo; no sentido inverso o
    // polígono vira o "resto do planeta")
    geometry: { type: "Polygon", coordinates: [circle(lat, lon, radiusKm).map(([la, lo]) => [lo, la])] },
  });

  for (const a of state.areas) {
    const hot = a.activeImpacts > 0;
    paths.push({
      points: circle(a.center.latitude, a.center.longitude, a.radiusKm),
      color: hot ? ["rgba(255,138,61,.95)", "rgba(232,166,90,.35)"] : ["rgba(143,211,255,.85)", "rgba(143,211,255,.25)"],
      stroke: state.view.name === "area" && state.view.id === a.id ? 2.4 : 1.4,
      dash: 0.04, gap: 0.015, animate: 12000,
    });
    labels.push({ lat: a.center.latitude, lng: a.center.longitude, text: a.name });
    cap(a.center.latitude, a.center.longitude, a.radiusKm, hot ? "rgba(255,138,61,.10)" : "rgba(143,211,255,.08)");
    if (hot) rings.push({ lat: a.center.latitude, lng: a.center.longitude, rgb: "255,138,61", max: 3, speed: 1.2, period: 2200 });
  }

  if (state.draft?.lat != null) {
    paths.push({ points: circle(state.draft.lat, state.draft.lon, state.draft.radiusKm), color: "rgba(232,166,90,1)", stroke: 2, dash: 0.02, gap: 0.01, animate: 3000 });
    cap(state.draft.lat, state.draft.lon, state.draft.radiusKm, "rgba(232,166,90,.16)");
    rings.push({ lat: state.draft.lat, lng: state.draft.lon, rgb: "232,166,90", max: 2, speed: 2, period: 900 });
  }

  const ev = state.selectedEvent;
  if (ev) {
    const track = ev.geometries.map(g => g.type === "Point" ? [g.coordinates[1], g.coordinates[0]] : null).filter(Boolean);
    if (track.length > 1) paths.push({ points: track, color: ["rgba(143,211,255,.2)", "rgba(143,211,255,1)"], stroke: 1.1, dash: 1, gap: 0, animate: 0 });
    rings.push({ lat: ev.latestPosition.latitude, lng: ev.latestPosition.longitude, rgb: hexToRgb(colorOf(ev.category.code)), max: 5, speed: 2.5, period: 900 });
  }

  globe.pathsData(paths).ringsData(rings).labelsData(labels).polygonsData(caps);
}

function hexToRgb(hex) {
  const n = parseInt(hex.slice(1), 16);
  return `${(n >> 16) & 255},${(n >> 8) & 255},${n & 255}`;
}

function renderTelemetry(visible) {
  $("#stat-visible").textContent = fmtInt(visible.length);
  $("#stat-open").textContent = fmtInt(state.events.filter(e => e.status === "open").length);
  $("#stat-areas").textContent = fmtInt(state.areas.length);
  $("#stat-impacts").textContent = fmtInt(state.areas.reduce((s, a) => s + a.activeImpacts, 0));

  // contagem por categoria respeitando status/período/tempo, mas não o próprio filtro de categoria
  const hidden = state.hidden;
  state.hidden = new Set();
  const counts = {};
  for (const e of visibleEvents()) counts[e.category] = (counts[e.category] || 0) + 1;
  state.hidden = hidden;

  const list = $("#categories");
  list.innerHTML = state.categories.map(c => {
    const n = counts[c.code] || 0;
    const known = state.events.some(e => e.category === c.code);
    const cls = [hidden.has(c.code) ? "off" : hidden.size ? "on" : "", known ? "" : "empty"].join(" ");
    return `<li class="${cls}" data-code="${esc(c.code)}" title="Clique para mostrar/ocultar">
      <span class="swatch" style="color:${colorOf(c.code)}"></span><span>${esc(c.name)}</span><span class="count">${fmtInt(n)}</span></li>`;
  }).join("");
}

$("#categories").addEventListener("click", e => {
  const li = e.target.closest("li[data-code]");
  if (!li) return;
  const code = li.dataset.code;
  // Primeiro clique isola a categoria; cliques seguintes alternam.
  if (state.hidden.size === 0) state.categories.forEach(c => c.code !== code && state.hidden.add(c.code));
  else if (state.hidden.has(code)) state.hidden.delete(code);
  else state.hidden.add(code);
  if (state.categories.every(c => state.hidden.has(c.code))) state.hidden.clear();
  render();
});

function segmented(id, onChange) {
  $(id).addEventListener("click", e => {
    const btn = e.target.closest("button");
    if (!btn) return;
    $(id).querySelectorAll("button").forEach(b => b.classList.toggle("active", b === btn));
    onChange(btn.dataset.value);
  });
}
segmented("#status-filter", v => { state.status = v; render(); });
segmented("#period-filter", v => { state.periodDays = Number(v); render(); });
segmented("#layer-filter", v => setLayer(v));

// Camada de satélite: mosaico VIIRS (NOAA-20) True Color do dia anterior (NASA GIBS, WMTS em Web Mercator).
function setLayer(layer) {
  const credit = $("#layer-credit");
  if (layer === "satellite") {
    const date = new Date(Date.now() - DAY).toISOString().slice(0, 10);
    globe.globeTileEngineUrl((x, y, level) =>
      `https://gibs.earthdata.nasa.gov/wmts/epsg3857/best/VIIRS_NOAA20_CorrectedReflectance_TrueColor/default/${date}/GoogleMapsCompatible_Level9/${level}/${y}/${x}.jpg`)
      .globeTileEngineMaxLevel(9);
    $("#layer-date").textContent = new Date(date + "T12:00:00Z").toLocaleDateString("pt-BR");
    credit.hidden = false;
  } else {
    globe.globeTileEngineUrl(null);
    globe.globeImageUrl("vendor/img/earth-night.jpg");
    credit.hidden = true;
  }
}

// ---------------------------------------------------------------- tesseract / linha do tempo
const tesseract = new Tesseract($("#tesseract"));
const slider = $("#time-slider");

function updateTimeUi() {
  const { time } = state;
  $("#time-mode").textContent = time.live ? "AGORA · AO VIVO" : time.playing ? "VIAJANDO NO TEMPO" : "MOMENTO SELECIONADO";
  $("#time-date").textContent = new Date(time.live ? Date.now() : time.t).toLocaleDateString("pt-BR", { day: "2-digit", month: "2-digit", year: "numeric" });
  $("#time-live").classList.toggle("active", time.live);
  $("#time-play").textContent = time.playing ? "❚❚" : "▶";
  $("#status-filter").classList.toggle("disabled", !time.live);
  $("#period-filter").classList.toggle("disabled", !time.live);
  const progress = (time.t - time.min) / Math.max(1, Date.now() - time.min);
  slider.value = Math.round((time.live ? 1 : progress) * 1000);
  tesseract.setPhase(time.live ? 1 : progress);
}

slider.addEventListener("input", () => {
  const { time } = state;
  time.live = false;
  time.t = time.min + (Number(slider.value) / 1000) * (Date.now() - time.min);
  updateTimeUi();
  render();
});

$("#time-live").addEventListener("click", () => {
  stopPlaying();
  state.time.live = true;
  state.time.t = Date.now();
  updateTimeUi();
  render();
});

$("#time-window").addEventListener("change", e => { state.time.windowDays = Number(e.target.value); render(); });

$("#time-play").addEventListener("click", () => (state.time.playing ? stopPlaying() : startPlaying()));

function startPlaying() {
  const { time } = state;
  if (time.live || time.t >= Date.now() - DAY) time.t = time.min;
  time.live = false;
  time.playing = true;
  tesseract.setPlaying(true);
  const span = Date.now() - time.min;
  const step = Math.max(DAY, span / 360);   // ~360 quadros para atravessar todo o histórico
  time.timer = setInterval(() => {
    time.t += step;
    if (time.t >= Date.now()) { time.t = Date.now(); stopPlaying(); }
    updateTimeUi();
    render();
  }, 80);
  updateTimeUi();
}

function stopPlaying() {
  clearInterval(state.time.timer);
  state.time.playing = false;
  tesseract.setPlaying(false);
  updateTimeUi();
}

// ---------------------------------------------------------------- painel da direita
const detail = $("#detail");

function show(view) {
  state.view = view;
  if (view.name !== "event") state.selectedEvent = null;
  if (view.name !== "new-area") { state.draft = null; document.body.classList.remove("picking"); }
  renderDetail();
  renderOverlays();
}

function renderDetail() {
  const v = state.view;
  if (v.name === "areas") return renderAreasView();
  if (v.name === "new-area") return renderNewAreaView();
  if (v.name === "event") return renderEventView();
  if (v.name === "area") return renderAreaView();
}

function renderAreasView() {
  const items = state.areas.map(a => `
    <li data-area="${a.id}">
      <div class="row"><span class="name">${esc(a.name)}</span>
        ${a.activeImpacts > 0 ? `<span class="badge high">${a.activeImpacts} impacto${a.activeImpacts > 1 ? "s" : ""}</span>` : `<span class="meta">estável</span>`}</div>
      <div class="meta">${KIND_LABEL[a.kind] ?? a.kind} · raio ${fmtInt(a.radiusKm)} km · ${fmtCoord(a.center.latitude, a.center.longitude)}</div>
    </li>`).join("");

  detail.innerHTML = `
    <div class="panel-title"><span>Áreas monitoradas</span><span class="tick">${String(state.areas.length).padStart(2, "0")}</span></div>
    ${state.areas.length ? `<ul class="list">${items}</ul>` : `<div class="empty-state">Nenhuma área cadastrada ainda. Cadastre uma reserva, cidade, rota ou instalação para saber quando um evento natural chegar perto.</div>`}
    <button class="primary" id="new-area">+ Nova área</button>
    <div class="panel-title" style="margin-top:22px"><span>Como ler o globo</span><span class="tick">i</span></div>
    <div class="empty-state">Cada ponto é um evento natural, colorido pela categoria. Pontos mais altos têm maior magnitude. Círculos são as áreas monitoradas: <span style="color:var(--high)">laranja</span> quando há impacto ativo.</div>`;

  detail.querySelectorAll("[data-area]").forEach(li => li.addEventListener("click", () => openArea(li.dataset.area)));
  $("#new-area").addEventListener("click", () => {
    state.draft = { name: "", kind: "city", radiusKm: 150, lat: null, lon: null };
    show({ name: "new-area" });
    document.body.classList.add("picking");
  });
}

function renderNewAreaView() {
  const d = state.draft;
  detail.innerHTML = `
    <div class="detail-head"><button class="back" id="back">← Voltar</button><span class="tick muted">${d.id ? "edição" : "nova área"}</span></div>
    <h2>${d.id ? "Editar área monitorada" : "Cadastrar área monitorada"}</h2>
    <p class="pick-hint">${d.lat == null ? "Clique no globo para definir o centro da área." : "Centro definido. Clique de novo no globo para ajustar."}</p>
    <form class="area-form" id="area-form" autocomplete="off">
      <label>Nome<input name="name" required maxlength="200" placeholder="Ex.: Reserva do Xingu" value="${esc(d.name)}"></label>
      <label>Tipo
        <select name="kind">${Object.entries(KIND_LABEL).map(([k, l]) => `<option value="${k}" ${k === d.kind ? "selected" : ""}>${l}</option>`).join("")}</select>
      </label>
      <label>Raio · <span id="radius-out" class="coords">${fmtInt(d.radiusKm)} km</span>
        <input type="range" name="radiusKm" min="10" max="2000" step="10" value="${d.radiusKm}">
      </label>
      <label>Centro<span class="coords">${d.lat == null ? "—" : fmtCoord(d.lat, d.lon)}</span></label>
      <button class="primary" type="submit" ${d.lat == null ? "disabled" : ""}>${d.id ? "Salvar e reavaliar impactos" : "Cadastrar e cruzar com eventos"}</button>
    </form>`;

  $("#back").addEventListener("click", () => (d.id ? openArea(d.id) : show({ name: "areas" })));
  const form = $("#area-form");
  form.name.addEventListener("input", e => (d.name = e.target.value));
  form.kind.addEventListener("change", e => (d.kind = e.target.value));
  form.radiusKm.addEventListener("input", e => {
    d.radiusKm = Number(e.target.value);
    $("#radius-out").textContent = `${fmtInt(d.radiusKm)} km`;
    renderOverlays();
  });
  form.addEventListener("submit", async e => {
    e.preventDefault();
    const button = form.querySelector("button[type=submit]");
    button.disabled = true;
    try {
      const body = { name: d.name, kind: d.kind, latitude: d.lat, longitude: d.lon, radiusKm: d.radiusKm };
      const area = d.id ? await api.updateArea(d.id, body) : await api.createArea(body);
      toast(`Área "${area.name}" ${d.id ? "atualizada" : "cadastrada"} · ${area.activeImpacts} impacto(s) ativo(s)`);
      await loadAreas();
      openArea(area.id);
    } catch (err) {
      toast(err.message, true);
      button.disabled = false;
    }
  });
}

async function openArea(id) {
  show({ name: "area", id, loading: true });
  detail.innerHTML = `<div class="empty-state">Carregando impactos…</div>`;
  try {
    const data = await api.areaImpacts(id);
    if (state.view.name !== "area" || state.view.id !== id) return;
    state.view.data = data;
    renderAreaView();
    const a = data.area;
    globe.pointOfView({ lat: a.center.latitude, lng: a.center.longitude, altitude: Math.min(2.2, 0.35 + a.radiusKm / 900) }, 1400);
    controls.autoRotate = false;
  } catch (err) {
    toast(err.message, true);
    show({ name: "areas" });
  }
}

function renderAreaView() {
  const data = state.view.data;
  if (!data) return;
  const { area, impacts } = data;
  const bySeverity = impacts.reduce((acc, i) => ((acc[i.severity] = (acc[i.severity] || 0) + 1), acc), {});
  detail.innerHTML = `
    <div class="detail-head"><button class="back" id="back">← Áreas</button><span class="tag" style="color:var(--ice)">${KIND_LABEL[area.kind] ?? area.kind}</span></div>
    <h2>${esc(area.name)}</h2>
    <dl class="facts">
      <dt>Centro</dt><dd>${fmtCoord(area.center.latitude, area.center.longitude)}</dd>
      <dt>Raio</dt><dd>${fmtInt(area.radiusKm)} km <span class="muted">(alerta até ${fmtInt(area.radiusKm * 1.5)} km)</span></dd>
      <dt>Impactos</dt><dd>${impacts.length ? Object.entries(bySeverity).map(([s, n]) => `<span class="badge ${s}">${n} ${SEVERITY_LABEL[s]}</span>`).join(" ") : "nenhum no momento"}</dd>
    </dl>
    <div class="row-actions"><button class="back" id="edit-area">Editar área</button><button class="back danger" id="delete-area">Remover área</button></div>
    <div class="panel-title"><span>Eventos afetando a área</span><span class="tick">${String(impacts.length).padStart(2, "0")}</span></div>
    ${impacts.length ? `<ul class="list">${impacts.map(i => `
      <li data-event="${esc(i.event.id)}">
        <div class="row"><span class="badge ${i.severity}">${SEVERITY_LABEL[i.severity]}</span><span class="meta">${i.distanceKm.toFixed(1)} km</span></div>
        <span class="name">${esc(i.event.title)}</span>
        <span class="meta"><span style="color:${colorOf(i.event.category.code)}">●</span> ${esc(i.event.category.name)} · desde ${fmtDate(i.firstMatchedAt)}</span>
      </li>`).join("")}</ul>` : `<div class="empty-state">Nenhum evento ativo dentro do raio ou da faixa de alerta desta área.</div>`}`;

  $("#back").addEventListener("click", () => show({ name: "areas" }));
  $("#edit-area").addEventListener("click", () => {
    state.draft = { id: area.id, name: area.name, kind: area.kind, radiusKm: area.radiusKm, lat: area.center.latitude, lon: area.center.longitude };
    show({ name: "new-area" });
    document.body.classList.add("picking");
  });
  $("#delete-area").addEventListener("click", async e => {
    const btn = e.currentTarget;
    if (btn.dataset.confirm !== "1") {
      btn.dataset.confirm = "1";
      btn.textContent = "Clique de novo para confirmar a remoção";
      return;
    }
    try {
      await api.deleteArea(area.id);
      toast(`Área "${area.name}" removida`);
      show({ name: "areas" });
      await loadAreas();
    } catch (err) {
      toast(err.message, true);
    }
  });
  detail.querySelectorAll("[data-event]").forEach(li => li.addEventListener("click", () => openEvent(li.dataset.event, { from: state.view })));
}

async function openEvent(id, { from } = {}) {
  try {
    const ev = await api.event(id);
    state.selectedEvent = ev;
    state.view = { name: "event", id, from };
    renderEventView();
    renderOverlays();
    globe.pointOfView({ lat: ev.latestPosition.latitude, lng: ev.latestPosition.longitude, altitude: 0.9 }, 1400);
    controls.autoRotate = false;
  } catch (err) {
    toast(err.message, true);
  }
}

function renderEventView() {
  const ev = state.selectedEvent;
  if (!ev) return;
  const color = colorOf(ev.category.code);
  const from = state.view.from;
  const magnitude = ev.latestMagnitude ? `${fmtInt(ev.latestMagnitude.value)} ${esc(ev.latestMagnitude.unit ?? "")}` : "—";
  const history = [...ev.history].reverse();
  detail.innerHTML = `
    <div class="detail-head">
      <button class="back" id="back">← ${from?.name === "area" ? "Área" : "Voltar"}</button>
      <span class="badge ${ev.status}">${ev.status === "open" ? "Ativo" : "Encerrado"}</span>
    </div>
    <h2>${esc(ev.title)}</h2>
    <span class="tag" style="color:${color}"><span class="swatch"></span>${esc(ev.category.name)}</span>
    ${ev.description ? `<p class="muted" style="line-height:1.5">${esc(ev.description)}</p>` : ""}
    <dl class="facts">
      <dt>Posição</dt><dd>${fmtCoord(ev.latestPosition.latitude, ev.latestPosition.longitude)}</dd>
      <dt>Magnitude</dt><dd>${magnitude}</dd>
      <dt>Início</dt><dd>${fmtDateTime(ev.firstObservedAt)}</dd>
      <dt>Última obs.</dt><dd>${fmtDateTime(ev.lastObservedAt)}</dd>
      ${ev.closedAt ? `<dt>Encerrado</dt><dd>${fmtDateTime(ev.closedAt)}</dd>` : ""}
      <dt>Geometrias</dt><dd>${ev.geometries.length} observaç${ev.geometries.length > 1 ? "ões" : "ão"}${ev.geometries.length > 1 ? " · trajetória no globo" : ""}</dd>
      <dt>Áreas</dt><dd>${ev.activeImpacts ? `<span style="color:var(--amber)">${ev.activeImpacts} sob impacto</span>` : "nenhuma afetada"}</dd>
      <dt>Fontes</dt><dd>${ev.sources.map(s => `<a href="${esc(s.url)}" target="_blank" rel="noopener noreferrer">${esc(s.id)} ↗</a>`).join(" · ") || "—"}</dd>
    </dl>
    <div class="panel-title"><span>Clima no local · NASA POWER</span><span class="tick">7D</span></div>
    <div class="climate" id="climate"><span class="muted">Carregando dados climáticos…</span></div>
    <div class="panel-title"><span>Histórico</span><span class="tick">${String(history.length).padStart(2, "0")}</span></div>
    <ul class="timeline">${history.map(h => `<li><time>${fmtDateTime(h.recordedAt)}</time><strong>${UPDATE_LABEL[h.kind] ?? h.kind}</strong><br><span class="muted">${esc(h.description)}</span></li>`).join("")}</ul>`;

  loadClimate(ev.id);

  $("#back").addEventListener("click", () => {
    state.selectedEvent = null;
    if (from?.name === "area") { state.view = from; renderAreaView(); renderOverlays(); }
    else show({ name: "areas" });
  });
}

async function loadClimate(id) {
  const box = () => (state.selectedEvent?.id === id ? $("#climate") : null);
  try {
    const c = await api.climate(id);
    if (!box()) return;
    const fmt = (v, unit, digits = 1) => (v == null ? "—" : `${v.toLocaleString("pt-BR", { maximumFractionDigits: digits })}${unit}`);
    box().innerHTML = `
      <div class="grid">
        <div class="metric"><strong>${fmt(c.summary.avgTemperatureC, "°C")}</strong><span>temp. média</span></div>
        <div class="metric"><strong>${fmt(c.summary.maxTemperatureC, "°C")}</strong><span>máxima</span></div>
        <div class="metric"><strong>${fmt(c.summary.totalPrecipitationMm, " mm")}</strong><span>chuva</span></div>
        <div class="metric"><strong>${fmt(c.summary.avgHumidityPct, "%", 0)}</strong><span>umidade</span></div>
        <div class="metric"><strong>${fmt(c.summary.avgWindMs, " m/s")}</strong><span>vento</span></div>
        <div class="metric"><strong>${new Date(c.end + "T12:00:00Z").toLocaleDateString("pt-BR", { day: "2-digit", month: "2-digit" })}</strong><span>até</span></div>
      </div>
      ${climateChart(c.days)}
      <div class="legend"><span><i style="background:var(--amber)"></i>máxima diária</span><span><i style="background:var(--ice);height:6px"></i>chuva</span></div>`;
  } catch (err) {
    if (box()) box().innerHTML = `<span class="muted">${esc(err.message)}</span>`;
  }
}

function climateChart(days) {
  const W = 320, H = 70, pad = 4, n = days.length;
  const temps = days.map(d => d.temperatureMaxC).filter(v => v != null);
  const rain = days.map(d => d.precipitationMm ?? 0);
  const tMin = Math.min(...temps), tMax = Math.max(...temps), rMax = Math.max(1, ...rain);
  const x = i => pad + (i * (W - 2 * pad)) / Math.max(1, n - 1);
  const bars = rain.map((r, i) => {
    const h = (r / rMax) * (H - 18);
    return `<rect x="${x(i) - 5}" y="${H - h}" width="10" height="${h}" fill="rgba(143,211,255,.45)"/>`;
  }).join("");
  const line = days.map((d, i) => d.temperatureMaxC == null ? null : `${x(i)},${pad + (1 - (d.temperatureMaxC - tMin) / Math.max(1, tMax - tMin)) * (H - 24)}`)
    .filter(Boolean).join(" ");
  return `<svg viewBox="0 0 ${W} ${H}" preserveAspectRatio="none" role="img" aria-label="Temperatura máxima e chuva nos últimos 7 dias">
    ${bars}<polyline points="${line}" fill="none" stroke="#e8a65a" stroke-width="1.6" vector-effect="non-scaling-stroke"/></svg>`;
}

// ---------------------------------------------------------------- clique no globo
function onGlobeClick(lat, lng) {
  if (state.view.name === "new-area") {
    state.draft.lat = +lat.toFixed(4);
    state.draft.lon = +lng.toFixed(4);
    renderNewAreaView();
    renderOverlays();
    return;
  }

  // Seleciona o evento visível mais próximo do clique (tolerância proporcional ao zoom).
  const tolerance = globe.pointOfView().altitude * 450;
  let best = null, bestDistance = Infinity;
  for (const e of visibleEvents()) {
    const d = haversineKm(lat, lng, e.latitude, e.longitude);
    if (d < bestDistance) { best = e; bestDistance = d; }
  }
  if (best && bestDistance <= tolerance) openEvent(best.id);
}

// ---------------------------------------------------------------- carregamento
async function loadEvents() {
  const rows = await api.mapEvents();
  state.events = rows.map(e => ({ ...e, first: Date.parse(e.firstObservedAt), last: Date.parse(e.lastObservedAt) }));
  const firsts = state.events.map(e => e.first).filter(Number.isFinite);
  // Começo da linha do tempo: o evento mais antigo, limitado a 3 anos para manter a navegação útil.
  state.time.min = Math.max(Math.min(...firsts, Date.now() - 30 * DAY), Date.now() - 3 * 365 * DAY);
}

async function loadAreas() {
  state.areas = await api.areas();
  if (state.view.name === "areas") renderAreasView();
  render();
}

async function refreshSync() {
  try {
    const s = await api.syncStatus();
    const pill = $("#sync-pill");
    if (!s) { pill.className = "sync"; $("#sync-text").textContent = "aguardando 1ª sincronização"; return; }
    const ok = s.status === "Succeeded";
    pill.className = `sync ${ok ? "ok" : "fail"}`;
    const minutes = s.finishedAt ? Math.max(0, Math.round((Date.now() - Date.parse(s.finishedAt)) / 60000)) : null;
    const when = minutes === null ? "…" : minutes < 1 ? "agora" : `há ${minutes} min`;
    pill.title = `${s.error ?? ""} Última sincronização: ${s.finishedAt ? fmtDateTime(s.finishedAt) : "—"}`.trim();
    $("#sync-text").textContent = ok ? `EONET sincronizada ${when} · ${fmtInt(s.fetched)} eventos` : `falha na sincronização ${when}`;
    if (s.id !== state.lastSyncId) {
      const first = state.lastSyncId === null;
      state.lastSyncId = s.id;
      if (!first && ok) { await Promise.all([loadEvents(), loadAreas()]); render(); }
    }
  } catch {
    $("#sync-pill").className = "sync fail";
    $("#sync-text").textContent = "API indisponível";
  }
}

function tickClock() {
  $("#clock-utc").textContent = new Date().toISOString().slice(11, 19);
  if (state.time.live) $("#time-date").textContent = new Date().toLocaleDateString("pt-BR");
}

async function boot() {
  starfield();
  tickClock();
  setInterval(tickClock, 1000);
  show({ name: "areas" });
  try {
    const [categories] = await Promise.all([api.categories(), loadEvents(), refreshSync()]);
    state.categories = categories;
    await loadAreas();
    updateTimeUi();
    render();
    if (!state.events.length) toast("Nenhum evento ainda. A primeira sincronização com a EONET pode levar alguns segundos.");
  } catch (err) {
    toast(`Não foi possível carregar os dados: ${err.message}`, true);
  }
  setInterval(refreshSync, 30_000);
}

boot();
