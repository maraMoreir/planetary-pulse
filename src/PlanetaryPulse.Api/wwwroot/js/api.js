// Cliente mínimo da API do Planetary Pulse.
const BASE = "/api/v1";

async function request(path, options = {}) {
  const response = await fetch(BASE + path, { headers: { "Content-Type": "application/json" }, ...options });
  if (response.status === 204) return null;
  const body = await response.json().catch(() => null);
  if (!response.ok) {
    const details = body?.errors ? Object.values(body.errors).flat().join(" ") : body?.detail || body?.title;
    throw new Error(details || `Erro ${response.status}`);
  }
  return body;
}

export const api = {
  mapEvents: () => request("/events/map?status=all"),
  event: id => request(`/events/${encodeURIComponent(id)}`),
  climate: id => request(`/events/${encodeURIComponent(id)}/climate`),
  categories: () => request("/categories"),
  areas: () => request("/monitored-areas"),
  areaImpacts: id => request(`/monitored-areas/${id}/impacts`),
  createArea: area => request("/monitored-areas", { method: "POST", body: JSON.stringify(area) }),
  updateArea: (id, area) => request(`/monitored-areas/${id}`, { method: "PUT", body: JSON.stringify(area) }),
  deleteArea: id => request(`/monitored-areas/${id}`, { method: "DELETE" }),
  syncStatus: () => request("/sync/status"),
};
