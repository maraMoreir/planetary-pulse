// Hipercubo 4D (tesseract) projetado em 2D. Desenho original em canvas, sem dependências.
// 16 vértices (±1)^4; arestas ligam vértices que diferem em uma única coordenada (32 arestas).

const VERTICES = [];
for (let i = 0; i < 16; i++) VERTICES.push([0, 1, 2, 3].map(b => (i >> b) & 1 ? 1 : -1));

const EDGES = [];
for (let i = 0; i < 16; i++)
  for (let b = 0; b < 4; b++) {
    const j = i ^ (1 << b);
    if (i < j) EDGES.push([i, j]);
  }

function rotate(v, a, b, angle) {
  const c = Math.cos(angle), s = Math.sin(angle);
  const out = v.slice();
  out[a] = v[a] * c - v[b] * s;
  out[b] = v[a] * s + v[b] * c;
  return out;
}

export class Tesseract {
  constructor(canvas) {
    this.canvas = canvas;
    this.ctx = canvas.getContext("2d");
    this.phase = 0;          // ligado ao momento escolhido na linha do tempo
    this.spin = 0;           // rotação contínua
    this.speed = 0.0035;
    this.energy = 0;         // pulso visual ao mudar de momento
    this.dpr = Math.min(window.devicePixelRatio || 1, 2);
    const size = canvas.clientWidth || canvas.width;
    canvas.width = size * this.dpr;
    canvas.height = size * this.dpr;
    this.reduceMotion = matchMedia("(prefers-reduced-motion: reduce)").matches;
    requestAnimationFrame(this.frame);
  }

  setPhase(progress) {
    const next = progress * Math.PI * 2;
    this.energy = Math.min(1, this.energy + Math.abs(next - this.phase) * 4);
    this.phase = next;
  }

  setPlaying(playing) { this.speed = playing ? 0.012 : 0.0035; }

  frame = () => {
    if (!this.reduceMotion) this.spin += this.speed;
    this.energy *= 0.94;
    this.draw();
    requestAnimationFrame(this.frame);
  };

  project(v) {
    let p = rotate(v, 0, 3, this.spin * 0.9 + this.phase);        // XW: o "giro" característico do hipercubo
    p = rotate(p, 1, 3, this.spin * 0.45 + this.phase * 0.5);     // YW
    p = rotate(p, 2, 3, this.phase * 0.25);                       // ZW
    p = rotate(p, 0, 1, this.spin * 0.3);                         // XY
    p = rotate(p, 1, 2, 0.55);                                    // inclinação fixa para leitura 3D
    const w = 1 / (2.6 - p[3]);                                   // perspectiva 4D → 3D
    const x = p[0] * w, y = p[1] * w, z = p[2] * w;
    const k = 1 / (2.4 - z);                                      // perspectiva 3D → 2D
    return { x: x * k, y: y * k, depth: p[3], z };
  }

  draw() {
    const { ctx, canvas } = this;
    const W = canvas.width, H = canvas.height, scale = W * 0.98;
    ctx.clearRect(0, 0, W, H);

    // Núcleo de luz
    const glow = ctx.createRadialGradient(W / 2, H / 2, 0, W / 2, H / 2, W / 2);
    glow.addColorStop(0, `rgba(232,166,90,${0.16 + this.energy * 0.25})`);
    glow.addColorStop(1, "rgba(232,166,90,0)");
    ctx.fillStyle = glow;
    ctx.fillRect(0, 0, W, H);

    const pts = VERTICES.map(v => this.project(v));
    const toScreen = p => [W / 2 + p.x * scale, H / 2 + p.y * scale];

    ctx.lineCap = "round";
    for (const [i, j] of EDGES) {
      const a = pts[i], b = pts[j];
      const inner = (a.depth + b.depth) / 2;                       // w médio: cubo "interno" x "externo"
      const t = (inner + 1.6) / 3.2;
      const [x1, y1] = toScreen(a), [x2, y2] = toScreen(b);
      const grad = ctx.createLinearGradient(x1, y1, x2, y2);
      const warm = `rgba(232,166,90,${0.25 + t * 0.7})`;
      const cold = `rgba(143,211,255,${0.2 + (1 - t) * 0.55})`;
      grad.addColorStop(0, t > 0.5 ? warm : cold);
      grad.addColorStop(1, t > 0.5 ? cold : warm);
      ctx.strokeStyle = grad;
      ctx.lineWidth = (0.6 + t * 1.3) * this.dpr;
      ctx.beginPath();
      ctx.moveTo(x1, y1);
      ctx.lineTo(x2, y2);
      ctx.stroke();
    }

    for (const p of pts) {
      const [x, y] = toScreen(p);
      const t = (p.depth + 1.6) / 3.2;
      ctx.fillStyle = `rgba(255,236,210,${0.35 + t * 0.6})`;
      ctx.beginPath();
      ctx.arc(x, y, (1 + t * 1.8 + this.energy * 2) * this.dpr, 0, Math.PI * 2);
      ctx.fill();
    }
  }
}
