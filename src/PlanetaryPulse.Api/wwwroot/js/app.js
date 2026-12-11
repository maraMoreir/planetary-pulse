import { api } from "./api.js";
import { Tesseract } from "./tesseract.js";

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

const HTML_ESCAPES = { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" };

const query = selector => document.querySelector(selector);
const fmtInt = number => new Intl.NumberFormat("pt-BR").format(number);
const fmtDate = value => new Date(value).toLocaleDateString("pt-BR", { day: "2-digit", month: "short", year: "numeric" });
const fmtDateTime = value => new Date(value).toLocaleString("pt-BR", { day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit" });
const fmtCoord = (lat, lon) => `${Math.abs(lat).toFixed(2)}°${lat >= 0 ? "N" : "S"} · ${Math.abs(lon).toFixed(2)}°${lon >= 0 ? "L" : "O"}`;
const esc = text => String(text ?? "").replace(/[&<>"']/g, character => HTML_ESCAPES[character]);
const colorOf = code => CATEGORY_COLORS[code] ?? CATEGORY_COLORS.other;
const plural = (count, singular, pluralForm) => (count > 1 ? pluralForm : singular);

function toast(message, isError = false) {
  const element = query("#toast");
  element.textContent = message;
  element.className = `toast show${isError ? " error" : ""}`;
  clearTimeout(toast.timer);
  toast.timer = setTimeout(() => (element.className = "toast"), 3600);
}

const DEG_TO_RAD = Math.PI / 180;

function haversineKm(fromLat, fromLon, toLat, toLon) {
  const deltaLat = (toLat - fromLat) * DEG_TO_RAD;
  const deltaLon = (toLon - fromLon) * DEG_TO_RAD;
  const haversine = Math.sin(deltaLat / 2) ** 2 +
    Math.cos(fromLat * DEG_TO_RAD) * Math.cos(toLat * DEG_TO_RAD) * Math.sin(deltaLon / 2) ** 2;
  return 2 * EARTH_KM * Math.asin(Math.sqrt(haversine));
}

/** Pontos [lat, lon] de um círculo geodésico com o raio dado, para desenhar no globo. */
function circle(lat, lon, radiusKm, steps = 72) {
  const angularRadius = radiusKm / EARTH_KM;
  const centerLat = lat * DEG_TO_RAD;
  const centerLon = lon * DEG_TO_RAD;
  const points = [];
  for (let step = 0; step <= steps; step++) {
    const bearing = (step / steps) * 2 * Math.PI;
    const pointLat = Math.asin(
      Math.sin(centerLat) * Math.cos(angularRadius) + Math.cos(centerLat) * Math.sin(angularRadius) * Math.cos(bearing));
    const pointLon = centerLon + Math.atan2(
      Math.sin(bearing) * Math.sin(angularRadius) * Math.cos(centerLat),
      Math.cos(angularRadius) - Math.sin(centerLat) * Math.sin(pointLat));
    points.push([pointLat / DEG_TO_RAD, ((pointLon / DEG_TO_RAD + 540) % 360) - 180]);
  }
  return points;
}
const state = {
  events: [],
  categories: [],
  areas: [],
  status: "open",
  periodDays: 0,
  hiddenCategories: new Set(),
  time: { live: true, current: Date.now(), windowDays: 30, min: Date.now() - 365 * DAY, playing: false },
  view: { name: "areas" },
  selectedEvent: null,
  draft: null,
  lastSyncId: null,
};

function starfield() {
  const canvas = query("#stars");
  const context = canvas.getContext("2d");
  let stars = [];

  const resize = () => {
    const pixelRatio = Math.min(devicePixelRatio || 1, 2);
    canvas.width = innerWidth * pixelRatio;
    canvas.height = innerHeight * pixelRatio;
    stars = Array.from({ length: Math.round((innerWidth * innerHeight) / 2600) }, () => ({
      x: Math.random() * canvas.width,
      y: Math.random() * canvas.height,
      radius: Math.random() ** 3 * 1.6 * pixelRatio + 0.25,
      alpha: Math.random() * 0.7 + 0.15,
      twinkle: Math.random() * 0.02,
      warm: Math.random() < 0.12,
    }));
  };

  const draw = timestamp => {
    context.clearRect(0, 0, canvas.width, canvas.height);
    for (const star of stars) {
      const alpha = star.alpha + Math.sin(timestamp * star.twinkle * 0.06 + star.x) * 0.15;
      context.fillStyle = star.warm ? `rgba(255,214,170,${alpha})` : `rgba(220,232,255,${alpha})`;
      context.beginPath();
      context.arc(star.x, star.y, star.radius, 0, Math.PI * 2);
      context.fill();
    }
    requestAnimationFrame(draw);
  };

  addEventListener("resize", resize);
  resize();
  requestAnimationFrame(draw);
}

const globe = Globe({ animateIn: true })(query("#globe"))
  .backgroundColor("rgba(0,0,0,0)")
  .globeImageUrl("vendor/img/earth-night.jpg")
  .bumpImageUrl("vendor/img/earth-topology.png")
  .showAtmosphere(true)
  .atmosphereColor("#e8a65a")
  .atmosphereAltitude(0.2)
  .pointLat("latitude").pointLng("longitude")
  .pointColor(mapEvent => colorOf(mapEvent.category))
  .pointAltitude(mapEvent => 0.004 + Math.min(0.06, magnitudeHeight(mapEvent)))
  .pointRadius(0.13)
  .pointResolution(6)
  .pointsMerge(true)
  .pointsTransitionDuration(0)
  .pathPoints("points").pathPointLat(point => point[0]).pathPointLng(point => point[1])
  .pathColor(path => path.color)
  .pathStroke(path => path.stroke)
  .pathDashLength(path => path.dash)
  .pathDashGap(path => path.gap)
  .pathDashAnimateTime(path => path.animate)
  .pathTransitionDuration(0)
  .ringLat("lat").ringLng("lng")
  .ringColor(ring => progress => `rgba(${ring.rgb},${1 - progress})`)
  .ringMaxRadius(ring => ring.max)
  .ringPropagationSpeed(ring => ring.speed)
  .ringRepeatPeriod(ring => ring.period)
  .polygonGeoJsonGeometry("geometry")
  .polygonCapColor(polygon => polygon.cap)
  .polygonSideColor(() => "rgba(0,0,0,0)")
  .polygonStrokeColor(() => false)
  .polygonAltitude(0.002)
  .polygonsTransitionDuration(0)
  .labelLat("lat").labelLng("lng").labelText("text")
  .labelColor(() => "rgba(244,214,166,.92)")
  .labelSize(0.55).labelDotRadius(0.25).labelResolution(2).labelAltitude(0.006);

/**
 * Cliques tratados no DOM e convertidos para lat/lon, porque o onGlobeClick do globe.gl não dispara
 * quando o clique cai sobre outra camada (pontos, áreas, rótulos).
 */
function listenToGlobeClicks() {
  const element = query("#globe");
  const maxClickDrift = 5;
  let pointerStart = null;
  element.addEventListener("pointerdown", event => (pointerStart = { x: event.clientX, y: event.clientY }));
  element.addEventListener("pointerup", event => {
    const wasDrag = !pointerStart || Math.hypot(event.clientX - pointerStart.x, event.clientY - pointerStart.y) > maxClickDrift;
    if (wasDrag) return;
    const bounds = element.getBoundingClientRect();
    const coordinates = globe.toGlobeCoords(event.clientX - bounds.left, event.clientY - bounds.top);
    if (coordinates) onGlobeClick(coordinates.lat, coordinates.lng);
  });
}
listenToGlobeClicks();

globe.pointOfView({ lat: -12, lng: -48, altitude: 2.4 });
const controls = globe.controls();
controls.autoRotate = true;
controls.autoRotateSpeed = 0.22;
controls.enableDamping = true;
controls.addEventListener("start", () => (controls.autoRotate = false));
addEventListener("resize", () => globe.width(innerWidth).height(innerHeight));

function magnitudeHeight(mapEvent) {
  if (mapEvent.magnitude == null) return 0;
  switch ((mapEvent.magnitudeUnit || "").toLowerCase()) {
    case "kts": return mapEvent.magnitude / 3000;
    case "acres": return Math.log10(mapEvent.magnitude + 1) / 500;
    default: return Math.log10(mapEvent.magnitude + 1) / 600;
  }
}

function visibleEvents({ ignoreCategoryFilter = false } = {}) {
  const { time } = state;
  return state.events.filter(mapEvent => {
    if (!ignoreCategoryFilter && state.hiddenCategories.has(mapEvent.category)) return false;
    if (!time.live) return mapEvent.first <= time.current && mapEvent.last >= time.current - time.windowDays * DAY;
    if (state.status !== "all" && mapEvent.status !== state.status) return false;
    if (state.periodDays > 0 && mapEvent.last < Date.now() - state.periodDays * DAY) return false;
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
  const addCap = (lat, lon, radiusKm, color) => caps.push({
    cap: color,
    geometry: { type: "Polygon", coordinates: [circle(lat, lon, radiusKm).map(([pointLat, pointLon]) => [pointLon, pointLat])] },
  });

  for (const area of state.areas) {
    const { latitude, longitude } = area.center;
    const hasImpacts = area.activeImpacts > 0;
    paths.push({
      points: circle(latitude, longitude, area.radiusKm),
      color: hasImpacts ? ["rgba(255,138,61,.95)", "rgba(232,166,90,.35)"] : ["rgba(143,211,255,.85)", "rgba(143,211,255,.25)"],
      stroke: state.view.name === "area" && state.view.id === area.id ? 2.4 : 1.4,
      dash: 0.04, gap: 0.015, animate: 12000,
    });
    labels.push({ lat: latitude, lng: longitude, text: area.name });
    addCap(latitude, longitude, area.radiusKm, hasImpacts ? "rgba(255,138,61,.10)" : "rgba(143,211,255,.08)");
    if (hasImpacts) rings.push({ lat: latitude, lng: longitude, rgb: "255,138,61", max: 3, speed: 1.2, period: 2200 });
  }

  const draft = state.draft;
  if (draft?.lat != null) {
    paths.push({ points: circle(draft.lat, draft.lon, draft.radiusKm), color: "rgba(232,166,90,1)", stroke: 2, dash: 0.02, gap: 0.01, animate: 3000 });
    addCap(draft.lat, draft.lon, draft.radiusKm, "rgba(232,166,90,.16)");
    rings.push({ lat: draft.lat, lng: draft.lon, rgb: "232,166,90", max: 2, speed: 2, period: 900 });
  }

  const selected = state.selectedEvent;
  if (selected) {
    const track = selected.geometries
      .filter(geometry => geometry.type === "Point")
      .map(geometry => [geometry.coordinates[1], geometry.coordinates[0]]);
    if (track.length > 1) paths.push({ points: track, color: ["rgba(143,211,255,.2)", "rgba(143,211,255,1)"], stroke: 1.1, dash: 1, gap: 0, animate: 0 });
    const { latitude, longitude } = selected.latestPosition;
    rings.push({ lat: latitude, lng: longitude, rgb: hexToRgb(colorOf(selected.category.code)), max: 5, speed: 2.5, period: 900 });
  }

  globe.pathsData(paths).ringsData(rings).labelsData(labels).polygonsData(caps);
}

function hexToRgb(hex) {
  const value = parseInt(hex.slice(1), 16);
  return `${(value >> 16) & 255},${(value >> 8) & 255},${value & 255}`;
}

function renderTelemetry(visible) {
  query("#stat-visible").textContent = fmtInt(visible.length);
  query("#stat-open").textContent = fmtInt(state.events.filter(mapEvent => mapEvent.status === "open").length);
  query("#stat-areas").textContent = fmtInt(state.areas.length);
  query("#stat-impacts").textContent = fmtInt(state.areas.reduce((total, area) => total + area.activeImpacts, 0));

  const counts = {};
  for (const mapEvent of visibleEvents({ ignoreCategoryFilter: true })) {
    counts[mapEvent.category] = (counts[mapEvent.category] || 0) + 1;
  }

  const hidden = state.hiddenCategories;
  query("#categories").innerHTML = state.categories.map(category => {
    const count = counts[category.code] || 0;
    const hasEvents = state.events.some(mapEvent => mapEvent.category === category.code);
    const filterClass = hidden.has(category.code) ? "off" : hidden.size ? "on" : "";
    const classes = [filterClass, hasEvents ? "" : "empty"].join(" ");
    return `<li class="${classes}" data-code="${esc(category.code)}" title="Clique para mostrar/ocultar">
      <span class="swatch" style="color:${colorOf(category.code)}"></span><span>${esc(category.name)}</span><span class="count">${fmtInt(count)}</span></li>`;
  }).join("");
}

/** O primeiro clique isola a categoria; os seguintes ligam e desligam cada uma. */
query("#categories").addEventListener("click", event => {
  const item = event.target.closest("li[data-code]");
  if (!item) return;
  const code = item.dataset.code;
  const hidden = state.hiddenCategories;
  if (hidden.size === 0) state.categories.forEach(category => category.code !== code && hidden.add(category.code));
  else if (hidden.has(code)) hidden.delete(code);
  else hidden.add(code);
  if (state.categories.every(category => hidden.has(category.code))) hidden.clear();
  render();
});

function segmented(selector, onChange) {
  query(selector).addEventListener("click", event => {
    const clicked = event.target.closest("button");
    if (!clicked) return;
    query(selector).querySelectorAll("button").forEach(button => button.classList.toggle("active", button === clicked));
    onChange(clicked.dataset.value);
  });
}
segmented("#status-filter", value => { state.status = value; render(); });
segmented("#period-filter", value => { state.periodDays = Number(value); render(); });
segmented("#layer-filter", value => setLayer(value));

/** Camada de satélite: mosaico VIIRS (NOAA-20) True Color do dia anterior, servido pelo NASA GIBS. */
function setLayer(layer) {
  const credit = query("#layer-credit");
  if (layer === "satellite") {
    const date = new Date(Date.now() - DAY).toISOString().slice(0, 10);
    globe.globeTileEngineUrl((x, y, level) =>
      `https://gibs.earthdata.nasa.gov/wmts/epsg3857/best/VIIRS_NOAA20_CorrectedReflectance_TrueColor/default/${date}/GoogleMapsCompatible_Level9/${level}/${y}/${x}.jpg`)
      .globeTileEngineMaxLevel(9);
    query("#layer-date").textContent = new Date(date + "T12:00:00Z").toLocaleDateString("pt-BR");
    credit.hidden = false;
  } else {
    globe.globeTileEngineUrl(null);
    globe.globeImageUrl("vendor/img/earth-night.jpg");
    credit.hidden = true;
  }
}

const tesseract = new Tesseract(query("#tesseract"));
const slider = query("#time-slider");

function updateTimeUi() {
  const { time } = state;
  query("#time-mode").textContent = time.live ? "AGORA · AO VIVO" : time.playing ? "VIAJANDO NO TEMPO" : "MOMENTO SELECIONADO";
  query("#time-date").textContent = new Date(time.live ? Date.now() : time.current).toLocaleDateString("pt-BR", { day: "2-digit", month: "2-digit", year: "numeric" });
  query("#time-live").classList.toggle("active", time.live);
  query("#time-play").textContent = time.playing ? "❚❚" : "▶";
  query("#status-filter").classList.toggle("disabled", !time.live);
  query("#period-filter").classList.toggle("disabled", !time.live);
  const progress = (time.current - time.min) / Math.max(1, Date.now() - time.min);
  slider.value = Math.round((time.live ? 1 : progress) * 1000);
  tesseract.setPhase(time.live ? 1 : progress);
}

slider.addEventListener("input", () => {
  const { time } = state;
  time.live = false;
  time.current = time.min + (Number(slider.value) / 1000) * (Date.now() - time.min);
  updateTimeUi();
  render();
});

query("#time-live").addEventListener("click", () => {
  stopPlaying();
  state.time.live = true;
  state.time.current = Date.now();
  updateTimeUi();
  render();
});

query("#time-window").addEventListener("change", event => { state.time.windowDays = Number(event.target.value); render(); });

query("#time-play").addEventListener("click", () => (state.time.playing ? stopPlaying() : startPlaying()));

function startPlaying() {
  const { time } = state;
  if (time.live || time.current >= Date.now() - DAY) time.current = time.min;
  time.live = false;
  time.playing = true;
  tesseract.setPlaying(true);
  const framesToCrossHistory = 360;
  const step = Math.max(DAY, (Date.now() - time.min) / framesToCrossHistory);
  time.timer = setInterval(() => {
    time.current += step;
    if (time.current >= Date.now()) {
      time.current = Date.now();
      stopPlaying();
    }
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

const detail = query("#detail");

function show(view) {
  state.view = view;
  if (view.name !== "event") state.selectedEvent = null;
  if (view.name !== "new-area") {
    state.draft = null;
    document.body.classList.remove("picking");
  }
  renderDetail();
  renderOverlays();
}

function renderDetail() {
  const renderers = { "areas": renderAreasView, "new-area": renderNewAreaView, "event": renderEventView, "area": renderAreaView };
  renderers[state.view.name]?.();
}

function renderAreasView() {
  const items = state.areas.map(area => `
    <li data-area="${area.id}">
      <div class="row"><span class="name">${esc(area.name)}</span>
        ${area.activeImpacts > 0 ? `<span class="badge high">${area.activeImpacts} ${plural(area.activeImpacts, "impacto", "impactos")}</span>` : `<span class="meta">estável</span>`}</div>
      <div class="meta">${KIND_LABEL[area.kind] ?? area.kind} · raio ${fmtInt(area.radiusKm)} km · ${fmtCoord(area.center.latitude, area.center.longitude)}</div>
    </li>`).join("");

  detail.innerHTML = `
    <div class="panel-title"><span>Áreas monitoradas</span><span class="tick">${String(state.areas.length).padStart(2, "0")}</span></div>
    ${state.areas.length ? `<ul class="list">${items}</ul>` : `<div class="empty-state">Nenhuma área cadastrada ainda. Cadastre uma reserva, cidade, rota ou instalação para saber quando um evento natural chegar perto.</div>`}
    <button class="primary" id="new-area">+ Nova área</button>
    <div class="panel-title" style="margin-top:22px"><span>Como ler o globo</span><span class="tick">i</span></div>
    <div class="empty-state">Cada ponto é um evento natural, colorido pela categoria. Pontos mais altos têm maior magnitude. Círculos são as áreas monitoradas: <span style="color:var(--high)">laranja</span> quando há impacto ativo.</div>`;

  detail.querySelectorAll("[data-area]").forEach(item => item.addEventListener("click", () => openArea(item.dataset.area)));
  query("#new-area").addEventListener("click", () => {
    state.draft = { name: "", kind: "city", radiusKm: 150, lat: null, lon: null };
    show({ name: "new-area" });
    document.body.classList.add("picking");
  });
}

function renderNewAreaView() {
  const draft = state.draft;
  const isEditing = Boolean(draft.id);
  const hasCenter = draft.lat != null;
  const kindOptions = Object.entries(KIND_LABEL)
    .map(([kind, label]) => `<option value="${kind}" ${kind === draft.kind ? "selected" : ""}>${label}</option>`)
    .join("");

  detail.innerHTML = `
    <div class="detail-head"><button class="back" id="back">← Voltar</button><span class="tick muted">${isEditing ? "edição" : "nova área"}</span></div>
    <h2>${isEditing ? "Editar área monitorada" : "Cadastrar área monitorada"}</h2>
    <p class="pick-hint">${hasCenter ? "Centro definido. Clique de novo no globo para ajustar." : "Clique no globo para definir o centro da área."}</p>
    <form class="area-form" id="area-form" autocomplete="off">
      <label>Nome<input name="name" required maxlength="200" placeholder="Ex.: Reserva do Xingu" value="${esc(draft.name)}"></label>
      <label>Tipo
        <select name="kind">${kindOptions}</select>
      </label>
      <label>Raio · <span id="radius-out" class="coords">${fmtInt(draft.radiusKm)} km</span>
        <input type="range" name="radiusKm" min="10" max="2000" step="10" value="${draft.radiusKm}">
      </label>
      <label>Centro<span class="coords">${hasCenter ? fmtCoord(draft.lat, draft.lon) : "—"}</span></label>
      <button class="primary" type="submit" ${hasCenter ? "" : "disabled"}>${isEditing ? "Salvar e reavaliar impactos" : "Cadastrar e cruzar com eventos"}</button>
    </form>`;

  query("#back").addEventListener("click", () => (isEditing ? openArea(draft.id) : show({ name: "areas" })));
  const form = query("#area-form");
  form.name.addEventListener("input", event => (draft.name = event.target.value));
  form.kind.addEventListener("change", event => (draft.kind = event.target.value));
  form.radiusKm.addEventListener("input", event => {
    draft.radiusKm = Number(event.target.value);
    query("#radius-out").textContent = `${fmtInt(draft.radiusKm)} km`;
    renderOverlays();
  });
  form.addEventListener("submit", async event => {
    event.preventDefault();
    const submitButton = form.querySelector("button[type=submit]");
    submitButton.disabled = true;
    try {
      const body = { name: draft.name, kind: draft.kind, latitude: draft.lat, longitude: draft.lon, radiusKm: draft.radiusKm };
      const area = isEditing ? await api.updateArea(draft.id, body) : await api.createArea(body);
      toast(`Área "${area.name}" ${isEditing ? "atualizada" : "cadastrada"} · ${area.activeImpacts} impacto(s) ativo(s)`);
      await loadAreas();
      openArea(area.id);
    } catch (error) {
      toast(error.message, true);
      submitButton.disabled = false;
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
    const { center, radiusKm } = data.area;
    globe.pointOfView({ lat: center.latitude, lng: center.longitude, altitude: Math.min(2.2, 0.35 + radiusKm / 900) }, 1400);
    controls.autoRotate = false;
  } catch (error) {
    toast(error.message, true);
    show({ name: "areas" });
  }
}

function renderAreaView() {
  const data = state.view.data;
  if (!data) return;
  const { area, impacts } = data;
  const countBySeverity = impacts.reduce((counts, impact) => {
    counts[impact.severity] = (counts[impact.severity] || 0) + 1;
    return counts;
  }, {});
  const severityBadges = Object.entries(countBySeverity)
    .map(([severity, count]) => `<span class="badge ${severity}">${count} ${SEVERITY_LABEL[severity]}</span>`)
    .join(" ");
  const impactItems = impacts.map(impact => `
      <li data-event="${esc(impact.event.id)}">
        <div class="row"><span class="badge ${impact.severity}">${SEVERITY_LABEL[impact.severity]}</span><span class="meta">${impact.distanceKm.toFixed(1)} km</span></div>
        <span class="name">${esc(impact.event.title)}</span>
        <span class="meta"><span style="color:${colorOf(impact.event.category.code)}">●</span> ${esc(impact.event.category.name)} · desde ${fmtDate(impact.firstMatchedAt)}</span>
      </li>`).join("");

  detail.innerHTML = `
    <div class="detail-head"><button class="back" id="back">← Áreas</button><span class="tag" style="color:var(--ice)">${KIND_LABEL[area.kind] ?? area.kind}</span></div>
    <h2>${esc(area.name)}</h2>
    <dl class="facts">
      <dt>Centro</dt><dd>${fmtCoord(area.center.latitude, area.center.longitude)}</dd>
      <dt>Raio</dt><dd>${fmtInt(area.radiusKm)} km <span class="muted">(alerta até ${fmtInt(area.radiusKm * 1.5)} km)</span></dd>
      <dt>Impactos</dt><dd>${impacts.length ? severityBadges : "nenhum no momento"}</dd>
    </dl>
    <div class="row-actions"><button class="back" id="edit-area">Editar área</button><button class="back danger" id="delete-area">Remover área</button></div>
    <div class="panel-title"><span>Eventos afetando a área</span><span class="tick">${String(impacts.length).padStart(2, "0")}</span></div>
    ${impacts.length ? `<ul class="list">${impactItems}</ul>` : `<div class="empty-state">Nenhum evento ativo dentro do raio ou da faixa de alerta desta área.</div>`}`;

  query("#back").addEventListener("click", () => show({ name: "areas" }));
  query("#edit-area").addEventListener("click", () => {
    state.draft = { id: area.id, name: area.name, kind: area.kind, radiusKm: area.radiusKm, lat: area.center.latitude, lon: area.center.longitude };
    show({ name: "new-area" });
    document.body.classList.add("picking");
  });
  query("#delete-area").addEventListener("click", async event => {
    const deleteButton = event.currentTarget;
    if (deleteButton.dataset.confirm !== "1") {
      deleteButton.dataset.confirm = "1";
      deleteButton.textContent = "Clique de novo para confirmar a remoção";
      return;
    }
    try {
      await api.deleteArea(area.id);
      toast(`Área "${area.name}" removida`);
      show({ name: "areas" });
      await loadAreas();
    } catch (error) {
      toast(error.message, true);
    }
  });
  detail.querySelectorAll("[data-event]").forEach(item =>
    item.addEventListener("click", () => openEvent(item.dataset.event, { from: state.view })));
}

async function openEvent(id, { from } = {}) {
  try {
    const naturalEvent = await api.event(id);
    state.selectedEvent = naturalEvent;
    state.view = { name: "event", id, from };
    renderEventView();
    renderOverlays();
    const { latitude, longitude } = naturalEvent.latestPosition;
    globe.pointOfView({ lat: latitude, lng: longitude, altitude: 0.9 }, 1400);
    controls.autoRotate = false;
  } catch (error) {
    toast(error.message, true);
  }
}

function renderEventView() {
  const naturalEvent = state.selectedEvent;
  if (!naturalEvent) return;
  const color = colorOf(naturalEvent.category.code);
  const from = state.view.from;
  const magnitude = naturalEvent.latestMagnitude
    ? `${fmtInt(naturalEvent.latestMagnitude.value)} ${esc(naturalEvent.latestMagnitude.unit ?? "")}`
    : "—";
  const history = [...naturalEvent.history].reverse();
  const geometryCount = naturalEvent.geometries.length;
  const geometrySummary = `${geometryCount} ${plural(geometryCount, "observação", "observações")}${geometryCount > 1 ? " · trajetória no globo" : ""}`;
  const sourceLinks = naturalEvent.sources
    .map(source => `<a href="${esc(source.url)}" target="_blank" rel="noopener noreferrer">${esc(source.id)} ↗</a>`)
    .join(" · ");
  const historyItems = history
    .map(update => `<li><time>${fmtDateTime(update.recordedAt)}</time><strong>${UPDATE_LABEL[update.kind] ?? update.kind}</strong><br><span class="muted">${esc(update.description)}</span></li>`)
    .join("");

  detail.innerHTML = `
    <div class="detail-head">
      <button class="back" id="back">← ${from?.name === "area" ? "Área" : "Voltar"}</button>
      <span class="badge ${naturalEvent.status}">${naturalEvent.status === "open" ? "Ativo" : "Encerrado"}</span>
    </div>
    <h2>${esc(naturalEvent.title)}</h2>
    <span class="tag" style="color:${color}"><span class="swatch"></span>${esc(naturalEvent.category.name)}</span>
    ${naturalEvent.description ? `<p class="muted" style="line-height:1.5">${esc(naturalEvent.description)}</p>` : ""}
    <dl class="facts">
      <dt>Posição</dt><dd>${fmtCoord(naturalEvent.latestPosition.latitude, naturalEvent.latestPosition.longitude)}</dd>
      <dt>Magnitude</dt><dd>${magnitude}</dd>
      <dt>Início</dt><dd>${fmtDateTime(naturalEvent.firstObservedAt)}</dd>
      <dt>Última obs.</dt><dd>${fmtDateTime(naturalEvent.lastObservedAt)}</dd>
      ${naturalEvent.closedAt ? `<dt>Encerrado</dt><dd>${fmtDateTime(naturalEvent.closedAt)}</dd>` : ""}
      <dt>Geometrias</dt><dd>${geometrySummary}</dd>
      <dt>Áreas</dt><dd>${naturalEvent.activeImpacts ? `<span style="color:var(--amber)">${naturalEvent.activeImpacts} sob impacto</span>` : "nenhuma afetada"}</dd>
      <dt>Fontes</dt><dd>${sourceLinks || "—"}</dd>
    </dl>
    <div class="panel-title"><span>Clima no local · NASA POWER</span><span class="tick">7D</span></div>
    <div class="climate" id="climate"><span class="muted">Carregando dados climáticos…</span></div>
    <div class="panel-title"><span>Histórico</span><span class="tick">${String(history.length).padStart(2, "0")}</span></div>
    <ul class="timeline">${historyItems}</ul>`;

  loadClimate(naturalEvent.id);

  query("#back").addEventListener("click", () => {
    state.selectedEvent = null;
    if (from?.name === "area") {
      state.view = from;
      renderAreaView();
      renderOverlays();
    } else {
      show({ name: "areas" });
    }
  });
}

async function loadClimate(id) {
  const climateBox = () => (state.selectedEvent?.id === id ? query("#climate") : null);
  try {
    const climate = await api.climate(id);
    if (!climateBox()) return;
    const formatValue = (value, unit, digits = 1) =>
      value == null ? "—" : `${value.toLocaleString("pt-BR", { maximumFractionDigits: digits })}${unit}`;
    const { summary } = climate;
    const endDate = new Date(climate.end + "T12:00:00Z").toLocaleDateString("pt-BR", { day: "2-digit", month: "2-digit" });
    climateBox().innerHTML = `
      <div class="grid">
        <div class="metric"><strong>${formatValue(summary.avgTemperatureC, "°C")}</strong><span>temp. média</span></div>
        <div class="metric"><strong>${formatValue(summary.maxTemperatureC, "°C")}</strong><span>máxima</span></div>
        <div class="metric"><strong>${formatValue(summary.totalPrecipitationMm, " mm")}</strong><span>chuva</span></div>
        <div class="metric"><strong>${formatValue(summary.avgHumidityPct, "%", 0)}</strong><span>umidade</span></div>
        <div class="metric"><strong>${formatValue(summary.avgWindMs, " m/s")}</strong><span>vento</span></div>
        <div class="metric"><strong>${endDate}</strong><span>até</span></div>
      </div>
      ${climateChart(climate.days)}
      <div class="legend"><span><i style="background:var(--amber)"></i>máxima diária</span><span><i style="background:var(--ice);height:6px"></i>chuva</span></div>`;
  } catch (error) {
    if (climateBox()) climateBox().innerHTML = `<span class="muted">${esc(error.message)}</span>`;
  }
}

function climateChart(days) {
  const width = 320;
  const height = 70;
  const padding = 4;
  const temperatures = days.map(day => day.temperatureMaxC).filter(value => value != null);
  const rainfall = days.map(day => day.precipitationMm ?? 0);
  const minTemperature = Math.min(...temperatures);
  const temperatureRange = Math.max(1, Math.max(...temperatures) - minTemperature);
  const maxRainfall = Math.max(1, ...rainfall);
  const xFor = index => padding + (index * (width - 2 * padding)) / Math.max(1, days.length - 1);

  const bars = rainfall.map((millimeters, index) => {
    const barHeight = (millimeters / maxRainfall) * (height - 18);
    return `<rect x="${xFor(index) - 5}" y="${height - barHeight}" width="10" height="${barHeight}" fill="rgba(143,211,255,.45)"/>`;
  }).join("");

  const linePoints = days
    .map((day, index) => {
      if (day.temperatureMaxC == null) return null;
      const yPosition = padding + (1 - (day.temperatureMaxC - minTemperature) / temperatureRange) * (height - 24);
      return `${xFor(index)},${yPosition}`;
    })
    .filter(Boolean)
    .join(" ");

  return `<svg viewBox="0 0 ${width} ${height}" preserveAspectRatio="none" role="img" aria-label="Temperatura máxima e chuva nos últimos 7 dias">
    ${bars}<polyline points="${linePoints}" fill="none" stroke="#e8a65a" stroke-width="1.6" vector-effect="non-scaling-stroke"/></svg>`;
}

/** Em modo de cadastro define o centro da área; fora dele, abre o evento visível mais próximo do clique. */
function onGlobeClick(lat, lng) {
  if (state.view.name === "new-area") {
    state.draft.lat = +lat.toFixed(4);
    state.draft.lon = +lng.toFixed(4);
    renderNewAreaView();
    renderOverlays();
    return;
  }

  const toleranceKm = globe.pointOfView().altitude * 450;
  let nearest = null;
  let nearestDistanceKm = Infinity;
  for (const mapEvent of visibleEvents()) {
    const distanceKm = haversineKm(lat, lng, mapEvent.latitude, mapEvent.longitude);
    if (distanceKm < nearestDistanceKm) {
      nearest = mapEvent;
      nearestDistanceKm = distanceKm;
    }
  }
  if (nearest && nearestDistanceKm <= toleranceKm) openEvent(nearest.id);
}

async function loadEvents() {
  const rows = await api.mapEvents();
  state.events = rows.map(row => ({ ...row, first: Date.parse(row.firstObservedAt), last: Date.parse(row.lastObservedAt) }));
  const firstObservations = state.events.map(mapEvent => mapEvent.first).filter(Number.isFinite);
  const oldestAllowed = Date.now() - 3 * 365 * DAY;
  state.time.min = Math.max(Math.min(...firstObservations, Date.now() - 30 * DAY), oldestAllowed);
}

async function loadAreas() {
  state.areas = await api.areas();
  if (state.view.name === "areas") renderAreasView();
  render();
}

async function refreshSync() {
  try {
    const syncStatus = await api.syncStatus();
    const pill = query("#sync-pill");
    if (!syncStatus) {
      pill.className = "sync";
      query("#sync-text").textContent = "aguardando 1ª sincronização";
      return;
    }

    const succeeded = syncStatus.status === "Succeeded";
    pill.className = `sync ${succeeded ? "ok" : "fail"}`;
    const minutesAgo = syncStatus.finishedAt ? Math.max(0, Math.round((Date.now() - Date.parse(syncStatus.finishedAt)) / 60000)) : null;
    const when = minutesAgo === null ? "…" : minutesAgo < 1 ? "agora" : `há ${minutesAgo} min`;
    pill.title = `${syncStatus.error ?? ""} Última sincronização: ${syncStatus.finishedAt ? fmtDateTime(syncStatus.finishedAt) : "—"}`.trim();
    query("#sync-text").textContent = succeeded
      ? `EONET sincronizada ${when} · ${fmtInt(syncStatus.fetched)} eventos`
      : `falha na sincronização ${when}`;

    if (syncStatus.id !== state.lastSyncId) {
      const isFirstCheck = state.lastSyncId === null;
      state.lastSyncId = syncStatus.id;
      if (!isFirstCheck && succeeded) {
        await Promise.all([loadEvents(), loadAreas()]);
        render();
      }
    }
  } catch {
    query("#sync-pill").className = "sync fail";
    query("#sync-text").textContent = "API indisponível";
  }
}

function tickClock() {
  query("#clock-utc").textContent = new Date().toISOString().slice(11, 19);
  if (state.time.live) query("#time-date").textContent = new Date().toLocaleDateString("pt-BR");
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
  } catch (error) {
    toast(`Não foi possível carregar os dados: ${error.message}`, true);
  }
  query("#boot-screen").classList.add("done");
  setInterval(refreshSync, 30_000);
}

boot();
