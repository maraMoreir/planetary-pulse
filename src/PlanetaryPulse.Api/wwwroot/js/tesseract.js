const VERTEX_COUNT = 16;
const DIMENSIONS = 4;

const VERTICES = [];
for (let index = 0; index < VERTEX_COUNT; index++) {
  VERTICES.push([0, 1, 2, 3].map(axis => ((index >> axis) & 1 ? 1 : -1)));
}

const EDGES = [];
for (let from = 0; from < VERTEX_COUNT; from++) {
  for (let axis = 0; axis < DIMENSIONS; axis++) {
    const to = from ^ (1 << axis);
    if (from < to) EDGES.push([from, to]);
  }
}

function rotate(vector, firstAxis, secondAxis, angle) {
  const cos = Math.cos(angle);
  const sin = Math.sin(angle);
  const rotated = vector.slice();
  rotated[firstAxis] = vector[firstAxis] * cos - vector[secondAxis] * sin;
  rotated[secondAxis] = vector[firstAxis] * sin + vector[secondAxis] * cos;
  return rotated;
}

const depthRatio = depth => (depth + 1.6) / 3.2;

/** Hipercubo 4D projetado em 2D num canvas; a fase acompanha o momento escolhido na linha do tempo. */
export class Tesseract {
  constructor(canvas) {
    this.canvas = canvas;
    this.context = canvas.getContext("2d");
    this.phase = 0;
    this.spin = 0;
    this.speed = 0.0035;
    this.energy = 0;
    this.pixelRatio = Math.min(window.devicePixelRatio || 1, 2);
    const size = canvas.clientWidth || canvas.width;
    canvas.width = size * this.pixelRatio;
    canvas.height = size * this.pixelRatio;
    this.reduceMotion = matchMedia("(prefers-reduced-motion: reduce)").matches;
    requestAnimationFrame(this.frame);
  }

  setPhase(progress) {
    const nextPhase = progress * Math.PI * 2;
    this.energy = Math.min(1, this.energy + Math.abs(nextPhase - this.phase) * 4);
    this.phase = nextPhase;
  }

  setPlaying(playing) {
    this.speed = playing ? 0.012 : 0.0035;
  }

  frame = () => {
    if (!this.reduceMotion) this.spin += this.speed;
    this.energy *= 0.94;
    this.draw();
    requestAnimationFrame(this.frame);
  };

  project(vertex) {
    let rotated = rotate(vertex, 0, 3, this.spin * 0.9 + this.phase);
    rotated = rotate(rotated, 1, 3, this.spin * 0.45 + this.phase * 0.5);
    rotated = rotate(rotated, 2, 3, this.phase * 0.25);
    rotated = rotate(rotated, 0, 1, this.spin * 0.3);
    rotated = rotate(rotated, 1, 2, 0.55);

    const perspective4d = 1 / (2.6 - rotated[3]);
    const x3d = rotated[0] * perspective4d;
    const y3d = rotated[1] * perspective4d;
    const z3d = rotated[2] * perspective4d;
    const perspective3d = 1 / (2.4 - z3d);
    return { x: x3d * perspective3d, y: y3d * perspective3d, depth: rotated[3], z: z3d };
  }

  draw() {
    const { context, canvas } = this;
    const width = canvas.width;
    const height = canvas.height;
    const scale = width * 0.98;
    context.clearRect(0, 0, width, height);

    const glow = context.createRadialGradient(width / 2, height / 2, 0, width / 2, height / 2, width / 2);
    glow.addColorStop(0, `rgba(232,166,90,${0.16 + this.energy * 0.25})`);
    glow.addColorStop(1, "rgba(232,166,90,0)");
    context.fillStyle = glow;
    context.fillRect(0, 0, width, height);

    const projected = VERTICES.map(vertex => this.project(vertex));
    const toScreen = point => [width / 2 + point.x * scale, height / 2 + point.y * scale];

    context.lineCap = "round";
    for (const [fromIndex, toIndex] of EDGES) {
      const start = projected[fromIndex];
      const end = projected[toIndex];
      const ratio = depthRatio((start.depth + end.depth) / 2);
      const [startX, startY] = toScreen(start);
      const [endX, endY] = toScreen(end);

      const warm = `rgba(232,166,90,${0.25 + ratio * 0.7})`;
      const cold = `rgba(143,211,255,${0.2 + (1 - ratio) * 0.55})`;
      const gradient = context.createLinearGradient(startX, startY, endX, endY);
      gradient.addColorStop(0, ratio > 0.5 ? warm : cold);
      gradient.addColorStop(1, ratio > 0.5 ? cold : warm);

      context.strokeStyle = gradient;
      context.lineWidth = (0.6 + ratio * 1.3) * this.pixelRatio;
      context.beginPath();
      context.moveTo(startX, startY);
      context.lineTo(endX, endY);
      context.stroke();
    }

    for (const point of projected) {
      const [screenX, screenY] = toScreen(point);
      const ratio = depthRatio(point.depth);
      context.fillStyle = `rgba(255,236,210,${0.35 + ratio * 0.6})`;
      context.beginPath();
      context.arc(screenX, screenY, (1 + ratio * 1.8 + this.energy * 2) * this.pixelRatio, 0, Math.PI * 2);
      context.fill();
    }
  }
}
