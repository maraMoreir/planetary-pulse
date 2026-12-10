const compactLayout = matchMedia("(max-width: 900px), (max-height: 520px)");
const tabButtons = [...document.querySelectorAll(".mobile-tabs [data-sheet]")];
const globeElement = document.querySelector("#globe");
const detailPanel = document.querySelector("#detail");
const tapDistanceLimit = 10;
const globeTapResponseWindowMs = 3000;
const closeSheetAfterEmptyTapMs = 1200;

let lastGlobeTapAt = Number.NEGATIVE_INFINITY;
let pendingCloseTimer = null;
let pointerStart = null;

function openSheet(sheetName) {
  if (sheetName) document.body.dataset.sheet = sheetName;
  else delete document.body.dataset.sheet;
  for (const button of tabButtons) {
    const isActive = button.dataset.sheet === sheetName;
    button.classList.toggle("active", isActive);
    button.setAttribute("aria-expanded", String(isActive));
  }
}

function currentSheet() {
  return document.body.dataset.sheet ?? null;
}

for (const button of tabButtons) {
  button.addEventListener("click", () => {
    const sheetName = button.dataset.sheet;
    openSheet(currentSheet() === sheetName ? null : sheetName);
  });
}

globeElement.addEventListener("pointerdown", event => {
  pointerStart = { x: event.clientX, y: event.clientY };
});

globeElement.addEventListener("pointerup", event => {
  if (!compactLayout.matches || !pointerStart) return;
  const movedDistance = Math.hypot(event.clientX - pointerStart.x, event.clientY - pointerStart.y);
  pointerStart = null;
  if (movedDistance > tapDistanceLimit) return;
  lastGlobeTapAt = performance.now();
  if (document.body.classList.contains("picking")) return;
  clearTimeout(pendingCloseTimer);
  pendingCloseTimer = setTimeout(() => openSheet(null), closeSheetAfterEmptyTapMs);
});

new MutationObserver(() => {
  if (!compactLayout.matches) return;
  const changedAfterGlobeTap = performance.now() - lastGlobeTapAt < globeTapResponseWindowMs;
  if (!changedAfterGlobeTap) return;
  clearTimeout(pendingCloseTimer);
  openSheet("detail");
}).observe(detailPanel, { childList: true, subtree: true, characterData: true });

new MutationObserver(() => {
  if (compactLayout.matches && document.body.classList.contains("picking")) openSheet("detail");
}).observe(document.body, { attributeFilter: ["class"] });

compactLayout.addEventListener("change", () => {
  if (!compactLayout.matches) openSheet(null);
});
