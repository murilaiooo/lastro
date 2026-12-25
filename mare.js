// A maré do Lastro. As fórmulas das ondas, do brilho e da aurora são as mesmas de src/Lastro.App/Sky.cs e Brand.cs.
const Mare = (() => {
  const calm = matchMedia('(prefers-reduced-motion: reduce)');
  let paused = calm.matches, fine = 1, slow = 0;
  const all = new Set(), N = 96, POINTS = 72;
  const clamp = (x, a, b) => Math.min(b, Math.max(a, x));

  class Sea {
    /** el: a cena. back e front: telas atrás e na frente da janela. Só a janela da abertura flutua (floats): nas outras, o balanço enjoa. */
    constructor(el, { back, front, tint, depth = .8, use = .12, seed = 0, boat, floats = false, sink = 24, aurora = false }) {
      Object.assign(this, { el, back, front, depth, seed, boat, floats, sink, aurora });
      this.ink = tint.map(c => [...c]); this.to = tint.map(c => [...c]);
      this.cpu = this.gpu = this.goal = use; this.phase = 7 + seed;
      this.up = new Float32Array(N); this.v = new Float32Array(N);        // superfície que responde ao mouse
      this.tilt = 0; this.spin = 0; this.lift = 0; this.fall = 0; this.seen = false;
      this.g = document.createElement('canvas'); this.g.width = aurora ? 224 : 96; this.g.height = aurora ? 64 : 28;
      this.size(); new ResizeObserver(() => { this.size(); this.draw(0); }).observe(el);
      new IntersectionObserver(([e]) => {
        if (e.isIntersecting && !this.seen) this.launch();
        this.seen = e.isIntersecting; if (this.seen) wake();
      }, { rootMargin: '80px' }).observe(el);
      el.addEventListener('pointermove', e => {
        if (paused || e.pointerType === 'touch') return;
        const r = el.getBoundingClientRect(), u = (e.clientX - r.left) / r.width, y = (e.clientY - r.top) / r.height;
        const speed = clamp(Math.hypot(e.movementX, e.movementY), 0, 40);
        this.push(u, speed * .05 * clamp((y - .25) * 1.6, 0, 1));
      });
      all.add(this);
    }
    size() {
      const r = this.el.getBoundingClientRect(), d = Math.min(devicePixelRatio || 1, 1.5) * fine;
      this.w = r.width; this.h = this.el.offsetHeight;
      const b = this.boat; if (b) this.line = b.offsetTop + b.offsetHeight - this.sink;
      for (const c of [this.back, this.front]) if (c) { c.width = Math.round(this.w * d); c.height = Math.round(this.h * d); c.getContext('2d').setTransform(d, 0, 0, d, 0, 0); }
    }
    color(tint) { this.to = tint.map(c => [...c]); wake(); }
    push(u, force) {
      const at = clamp(Math.round(u * (N - 1)), 1, N - 2);
      for (let i = -5; i <= 5; i++) if (this.v[at + i] !== undefined) this.v[at + i] += force * Math.exp(-i * i / 8);
      wake();
    }
    /** A janela entra na água torta e o lastro a endireita. */
    launch() { if (this.floats && !paused) { this.tilt = -2.4; this.spin = 0; this.lift = -18; this.push(.6, 5); } }
    box() { const H = this.h * this.depth; return [H, this.h - H]; }
    /** Altura média e tamanho de cada onda. Com janela, a água fica sempre na borda de baixo dela. */
    rest(k) {
      const back = 1 - k / 5, use = k % 2 ? this.gpu : this.cpu;
      if (this.boat) return [this.line + [-16, -10, -4, 0, 24, 50][k] - 24 * use, (13 + 12 * back + 20 * use) * clamp(this.w / 1300, .55, 1.15)];
      const [H, top] = this.box();
      return [top + H * (.94 - .273 * back - .3 * use), H * (.045 + .05 * back + .07 * use) * Math.min(1, 620 / H)];
    }
    y(k, u) {
      const [level, tall] = this.rest(k), p = this.phase;
      const j = clamp(u, 0, 1) * (N - 1), a = Math.floor(j), b = Math.min(N - 1, a + 1), wet = this.up[a] + (this.up[b] - this.up[a]) * (j - a);
      return level + tall * (Math.sin(u * (4.2 + k * .7) + p * (.55 + .12 * k) + k * 1.7) + .45 * Math.sin(u * (9.5 - k * .6) - p * (.4 + .06 * k) + k)) + wet * (.35 + .13 * k);
    }
    step(dt) {
      const ease = 1 - Math.exp(-dt / .7);
      this.cpu += (this.goal - this.cpu) * ease; this.gpu += (this.goal * .8 - this.gpu) * ease;
      for (let k = 0; k < 3; k++) for (let c = 0; c < 3; c++) this.ink[k][c] += (this.to[k][c] - this.ink[k][c]) * ease;
      this.phase += dt * (.35 + .9 * Math.max(this.cpu, this.gpu));
      const { up, v } = this;
      for (let s = 0; s < 2; s++) {
        for (let i = 0; i < N; i++) { const l = up[i ? i - 1 : 0], r = up[i < N - 1 ? i + 1 : i]; v[i] = (v[i] + (l + r - 2 * up[i]) * .16 - up[i] * .006) * .984; }
        for (let i = 0; i < N; i++) up[i] = clamp(up[i] + v[i] * .5, -46, 46);
      }
      if (this.floats) {
        const b = this.boat, half = b.offsetWidth / 2 / this.w, mid = (b.offsetLeft + b.offsetWidth / 2) / this.w;
        const l = this.y(4, mid - half * .8), r = this.y(4, mid + half * .8), m = this.y(4, mid);
        const want = clamp(Math.atan2(r - l, b.offsetWidth * .8) * 57.3 * .35, -1.4, 1.4), rest = clamp((m - this.rest(4)[0]) * .4, -14, 14);
        this.spin += ((want - this.tilt) * 9 - this.spin * 3.2) * dt; this.tilt += this.spin * dt;
        this.fall += ((rest - this.lift) * 11 - this.fall * 2.6) * dt; this.lift += this.fall * dt;
        b.style.transform = `translate3d(0,${this.lift.toFixed(2)}px,0) rotate(${this.tilt.toFixed(3)}deg)`;
      }
    }
    glow() {
      const { width: W, height: H } = this.g, x2 = this.g.getContext('2d'), im = this.im ??= x2.createImageData(W, H), px = im.data, p = this.phase, au = this.aurora, use = Math.max(this.cpu, this.gpu), sin = Math.sin;
      const tone = x => 255 * (1 - Math.exp(-x / 165)), edge = [], force = [];
      for (let x = 0; x < W; x++) {
        const u = x / W;
        for (let k = 0; k < 4; k++) {
          edge[k] = au ? .62 + .13 * k - .16 * sin(u * (3.1 + k * .9) + p * (.32 + k * .07) + k * 2.1) - .07 * sin(u * 9.3 - p * .5 + k * 1.3) : 1.05;
          force[k] = Math.max(0, au ? (.62 + .38 * sin(u * (21 + 7 * k) + 2.2 * sin(u * 5 + p * .42) + p * (.5 + .2 * k))) * (.55 + .45 * sin(u * 4.4 - p * .27 + k * 1.9)) * (.62 + .5 * use) : (.55 + .45 * sin(u * (2.6 + k) + p * .21 + k * 2)) * .42);
        }
        for (let y = 0; y < H; y++) {
          const v = y / H; let r = 9, g = 11, b = 15;
          for (let k = 0; k < 4; k++) {
            const f = edge[k] - v, a = (f >= 0 ? Math.exp(-f * (au ? 2.6 : 4.6)) : Math.exp(f * 16)) * force[k], c = this.ink[k % 3];
            r += c[0] * a; g += c[1] * a; b += c[2] * a;
          }
          const o = (y * W + x) * 4, n = ((x * 13 + y * 29) & 7) / 8;
          px[o] = tone(r + n); px[o + 1] = tone(g + n); px[o + 2] = tone(b + n); px[o + 3] = 255;
        }
      }
      x2.putImageData(im, 0, 0);
    }
    waves(x, from, to) {
      const { w, h } = this;
      for (let k = from; k < to; k++) {
        const back = 1 - k / 5, c = this.ink[k % 3], pts = []; let top = h;
        for (let i = 0; i <= POINTS; i++) { const y = this.y(k, i / POINTS); pts.push(y); if (y < top) top = y; }
        const path = () => { x.beginPath(); pts.forEach((y, i) => x[i ? 'lineTo' : 'moveTo'](w * i / POINTS, y)); };
        const g = x.createLinearGradient(0, top, 0, h), s = (a, r, gg, b) => `rgba(${r | 0},${gg | 0},${b | 0},${a})`;
        g.addColorStop(0, s((165 - 80 * back) / 255, ...c)); g.addColorStop(1, s((70 - 30 * back) / 255, c[0] * .35, c[1] * .35, c[2] * .4));
        path(); x.lineTo(w, h + 2); x.lineTo(0, h + 2); x.closePath(); x.fillStyle = g; x.fill();
        path(); x.strokeStyle = s((245 - 140 * back) / 255, ...c.map(q => q + (255 - q) * .45)); x.lineWidth = 2.2 - back; x.stroke();
      }
    }
    draw(dt) {
      if (this.w < 40 || this.h < 40) return;
      if (dt) this.step(dt);
      this.tick = (this.tick | 0) + 1; if (this.aurora || this.tick % 3 === 1 || !dt) this.glow();
      const x = this.back.getContext('2d'); x.imageSmoothingQuality = 'high'; x.drawImage(this.g, 0, 0, this.w, this.h);
      if (!this.aurora) this.waves(x, 0, this.front ? 3 : 6);
      if (this.front) { const f = this.front.getContext('2d'); f.clearRect(0, 0, this.w, this.h); if (!this.aurora) this.waves(f, 3, 6); }
    }
  }

  /** A marca: duas barras e o pé em maré. */
  const marks = new Set();
  function mark(c, tall) {
    const d = Math.min(devicePixelRatio || 1, 2), u = tall / 10.7; c.width = Math.ceil(9 * u * d); c.height = Math.ceil(tall * d); c.style.width = 9 * u + 'px'; c.style.height = tall + 'px';
    const x = c.getContext('2d');
    const wave = (fill, a, ph, y) => { x.beginPath(); x.moveTo(0, tall); for (let i = 0; i <= 36; i++) x.lineTo(9 * u * i / 36, y + a * Math.sin(2 * Math.PI * (i / 36 - ph))); x.lineTo(9 * u, tall); x.fillStyle = fill; x.fill(); };
    const draw = t => {
      x.setTransform(d, 0, 0, d, 0, 0); x.clearRect(0, 0, 9 * u, tall); x.fillStyle = '#F2F4F3';
      for (let i = 0; i < 2; i++) { x.beginPath(); x.roundRect(0, i * 3.8 * u, 3.9 * u, 3.1 * u, .3 * u); x.fill(); }
      const top = 7.6 * u, a = .42 * u, p = t / 4; x.save(); x.beginPath(); x.roundRect(0, top - .7 * u, 9 * u, 3.8 * u, .3 * u); x.clip();
      wave('#3A80E2', a, .45 - p, top + a * .95); wave('#5BC6E2', a * .9, p, top + a * 2.1); x.restore();
    };
    draw(0); marks.add({ c, draw });
  }

  let last = 0, on = false, clock = 0;
  function frame(now) {
    const dt = Math.min(.05, (now - last) / 1000 || .016); last = now; clock += dt;
    // PC sem folga: menos pontos, mesma maré
    slow = dt > .03 ? slow + 1 : Math.max(0, slow - 1); if (slow > 45 && fine > .5) { fine *= .7; slow = 0; for (const s of all) s.size(); } let busy = false;
    for (const s of all) if (s.seen) { s.draw(dt); busy = true; }
    for (const m of marks) if (m.c.checkVisibility?.() ?? true) { m.draw(clock); busy = true; }
    if (!paused && busy && !document.hidden) requestAnimationFrame(frame); else on = false;
  }
  /** Parada, a maré ainda troca de cor e de altura: só não se mexe sozinha. */
  function wake() {
    if (paused) { for (const s of all) { s.ink = s.to.map(c => [...c]); s.cpu = s.goal; s.gpu = s.goal * .8; s.draw(0); } return; }
    if (!on) { on = true; last = performance.now(); requestAnimationFrame(frame); }
  }
  document.addEventListener('visibilitychange', () => { if (!document.hidden) wake(); });
  return { Sea, mark, wake, get paused() { return paused; }, pause(p) { paused = p; wake(); } };
})();
