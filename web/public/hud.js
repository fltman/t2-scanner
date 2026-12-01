// HUD-ritning med Canvas 2D. Samma kod används i skärmläget och i headsetet,
// där canvasarna blir texturer.
//   hud — huvudlåst: textblock, analys, svarsmeny, sikte
//   det — bildrutans koordinater: boxar runt mål. I headsetet förankras den i rummet
//         där huvudet pekade när bilden togs.

export const FONT = '"Helvetica Neue", Helvetica, Arial, Roboto, sans-serif';

const rnd = (n) => Math.floor(Math.random() * n);
const digits = (n) => Array.from({ length: n }, () => rnd(10)).join('');
const pad = (n, w) => String(n).padStart(w, '0');
const fmtProb = (p) => '.' + pad(Math.round(p * 100) % 100, 2);

// Text som "skrivs ut" tecken för tecken från t0.
function typed(s, t0, now, cps = 50) {
  const n = Math.floor(((now - t0) * cps) / 1000);
  return n <= 0 ? '' : s.slice(0, n);
}

function wrap(s, max) {
  const out = [];
  let line = '';
  for (const w of s.split(/\s+/).filter(Boolean)) {
    if (line && (line + ' ' + w).length > max) { out.push(line); line = w; } else line = line ? line + ' ' + w : w;
  }
  if (line) out.push(line);
  return out;
}

// Svarsmenyn: markören går ett varv genom alternativen och stannar på det modellen valde.
export function menuCursor(st, now) {
  const r = st.result;
  if (st.phase !== 'result' || !r || !r.responses.length) return { index: -1, final: false };
  const t = now - st.resultAt - 1800;
  if (t < 0) return { index: -1, final: false };
  const step = Math.floor(t / 420);
  const n = r.responses.length;
  if (step >= n + r.pick) return { index: r.pick, final: true };
  return { index: step % n, final: false };
}

export class Hud {
  constructor(w, h) {
    this.hud = document.createElement('canvas');
    this.det = document.createElement('canvas');
    this.resize(w, h);
    this.rows = [];
    this.lastRoll = 0;
    this.scanNo = 40000 + rnd(9999);
    this.detDirty = true;
    this.detHasContent = false;
  }

  resize(w, h) {
    for (const c of [this.hud, this.det]) { c.width = w; c.height = h; }
    this.detDirty = true;
  }

  newResult() {
    this.detDirty = true;
    this.scanNo = 40000 + rnd(9999);
  }

  // Ritar båda lagren. Returnerar true om det-lagret ändrades (då behöver texturen laddas upp).
  draw(st, now) {
    this.drawHud(st, now);
    return this.drawDet(st, now);
  }

  style(g, s) {
    g.fillStyle = '#fff6f2';
    g.strokeStyle = '#fff6f2';
    g.shadowColor = 'rgba(255,205,195,0.9)';
    g.shadowBlur = 8 * s;
    g.letterSpacing = `${2 * s}px`;
    g.textBaseline = 'top';
    g.lineCap = 'square';
  }

  text(g, str, x, y, size, align = 'left', alpha = 1) {
    if (!str) return;
    g.font = `700 ${size}px ${FONT}`;
    g.textAlign = align;
    g.globalAlpha = alpha;
    g.fillText(str, x, y);
    g.globalAlpha = 1;
  }

  drawHud(st, now) {
    const g = this.hud.getContext('2d');
    const W = this.hud.width, H = this.hud.height, s = W / 1600;
    g.clearRect(0, 0, W, H);
    this.style(g, s);
    const F = 34 * s, LH = F * 1.15;
    const r = st.phase === 'result' ? st.result : null;
    const p = r?.targets?.[r.primary];
    const t0 = st.resultAt;
    const scanning = st.phase === 'scanning';

    if (now - this.lastRoll > (scanning ? 70 : 450)) {
      this.rows = [0, 1, 2, 3].map(() => `${digits(6)} ${digits(3)} ${digits(2)}${digits(6)} ${digits(3)}`);
      this.flick = digits(2);
      this.lastRoll = now;
    }

    // Övre vänstra hörnet
    this.text(g, `SCAN MODE ${this.scanNo}`, 70 * s, 64 * s, F);
    this.text(g, st.auto ? 'AUTO ACQUISITION' : 'MANUAL ACQUISITION', 70 * s, 64 * s + LH, F * 0.62, 'left', 0.85);
    if (st.vision === 'feed') this.text(g, 'OPTIC: DIRECT FEED', 70 * s, 64 * s + LH * 1.7, F * 0.62, 'left', 0.85);

    // Vänster block, högerjusterat som i filmen
    const lx = 0.37 * W;
    let y = 0.23 * H;
    if (r && p) {
      this.text(g, typed(`MATCH PROBABILITY  ${fmtProb(p.match)}`, t0 + 200, now), lx, y, F, 'right');
      y += LH * 1.5;
      wrap(r.assessment, 20).forEach((line, i) => {
        this.text(g, typed(line, t0 + 900 + i * 450, now), lx, y + i * LH, F, 'right');
      });
    } else if (r) {
      this.text(g, typed('NO TARGET ACQUIRED', t0 + 200, now), lx, y, F, 'right');
      y += LH * 1.5;
      wrap(r.assessment, 20).forEach((line, i) => this.text(g, typed(line, t0 + 800 + i * 450, now), lx, y + i * LH, F, 'right'));
    } else if (scanning) {
      this.text(g, `MATCH PROBABILITY  .${this.flick}`, lx, y, F, 'right', 0.8);
      this.text(g, 'SIZE ASSESSMENT', lx, y + LH * 1.5, F, 'right', 0.8);
    }

    // VISUAL-blocket (den gula rutan i referensbilden)
    if (p) {
      const vx = 0.27 * W, vy = 0.5 * H;
      const lines = [`${p.label}`, ...p.visual];
      this.text(g, typed('VISUAL:', t0 + 600, now), vx, vy, F, 'right');
      lines.forEach((line, i) => this.text(g, typed(line, t0 + 900 + i * 300, now), vx, vy + (i + 1) * LH, F, 'right'));
    }

    // Scen, övre högra
    const rx = 0.66 * W;
    if (r) {
      this.text(g, 'SCENE:', rx, 0.16 * H, F * 0.8);
      this.text(g, typed(r.scene, t0 + 300, now), rx, 0.16 * H + LH * 0.85, F);
    } else {
      this.text(g, 'SCAN LEVEL', rx, 0.16 * H, F * 0.8);
      this.text(g, '*'.repeat(18), rx, 0.16 * H + LH * 0.75, F * 0.6, 'left', 0.8);
      this.text(g, scanning ? digits(4) : '2341', rx, 0.16 * H + LH * 1.3, F * 0.8);
    }

    // ANALYSIS
    const ay = 0.38 * H;
    this.text(g, 'ANALYSIS:', rx, ay, F);
    if (r && r.targets.length) this.text(g, 'MATCH:', rx + 0.2 * W, ay, F);
    this.text(g, '*'.repeat(34), rx, ay + LH * 0.85, F * 0.6, 'left', 0.85);
    const rows = r && r.targets.length
      ? r.targets.map((t) => `${pad(rnd(900) + 100, 3)} ${t.label.replace(/\s+/g, '').slice(0, 4).padEnd(4)} ${pad(Math.round(t.match * 99999), 5)}`)
      : this.rows;
    rows.slice(0, 5).forEach((row, i) => {
      // Raderna i resultatläget får fasta siffror per resultat
      const str = r && r.targets.length ? this.stableRow(r, i, row) : row;
      this.text(g, r ? typed(str, t0 + 500 + i * 200, now, 70) : str, rx, ay + LH * (1.35 + i * 0.85), F * 0.82, 'left', 0.95);
    });

    // Statusrad längst ned
    const by = 0.88 * H;
    if (scanning) {
      const n = Math.floor((now - st.scanStart) / 90) % 30;
      this.text(g, 'SCANNING ' + '*'.repeat(n), 0.5 * W, by, F, 'center');
    } else if (st.phase === 'error') {
      if (Math.floor(now / 300) % 2 === 0) this.text(g, st.message || 'SYSTEM ERROR', 0.5 * W, by, F, 'center');
    } else if (st.phase === 'idle') {
      if (Math.floor(now / 600) % 2 === 0) this.text(g, st.message || 'AWAITING TARGET', 0.5 * W, by, F, 'center');
    } else if (r) {
      this.text(g, `ANALYSIS TIME ${(st.ms / 1000).toFixed(2)} SEC`, 0.5 * W, by, F * 0.6, 'center', 0.7);
    }

    // Svarsmeny
    if (r && r.responses.length) this.drawMenu(g, st, now, W, H, s, F);

    // Sikte i mitten
    this.drawReticle(g, st, now, W, H, s);

    // Kalibrering
    if (st.calibrating) {
      const c = st.calib;
      const lines = ['CALIBRATION', `HFOV ${c.hfov.toFixed(1)}`, `YAW ${c.yaw.toFixed(1)}`, `PITCH ${c.pitch.toFixed(1)}`, `TINT ${(c.wash * 100).toFixed(0)}`];
      lines.forEach((l, i) => this.text(g, l, 0.5 * W, 0.62 * H + i * LH * 0.8, F * 0.7, 'center'));
    }
  }

  stableRow(r, i, row) {
    if (this._rowsFor !== r) { this._rowsFor = r; this._rows = {}; }
    return (this._rows[i] ??= row);
  }

  drawMenu(g, st, now, W, H, s, F) {
    const r = st.result;
    const c = menuCursor(st, now);
    if (now - st.resultAt < 1500) return;
    const x = 0.6 * W, y = 0.62 * H, f = F * 0.78, lh = f * 1.35;
    // Mörk platta så att menyn går att läsa ovanpå boxar och etiketter
    g.save();
    g.shadowBlur = 0;
    g.fillStyle = 'rgba(40,0,0,0.72)';
    g.fillRect(x - 22 * s, y - 16 * s, 0.37 * W + 24 * s, lh * (1.4 + r.responses.length) + 24 * s);
    g.restore();
    this.text(g, 'RESPONSE OPTIONS:', x, y, f);
    this.text(g, '*'.repeat(26), x, y + lh * 0.75, f * 0.75, 'left', 0.85);
    r.responses.forEach((resp, i) => {
      const ly = y + lh * (1.4 + i);
      const blinkOff = c.final && i === c.index && now - st.resultAt < 1800 + 420 * (r.responses.length + r.pick + 2) && Math.floor(now / 140) % 2;
      if (i === c.index && !blinkOff) {
        g.save();
        g.shadowBlur = 0;
        g.fillRect(x - 10 * s, ly - 6 * s, 0.37 * W, lh * 0.95);
        g.fillStyle = '#5c0000';
        this.text(g, resp, x, ly, f);
        g.restore();
      } else {
        this.text(g, resp, x, ly, f, 'left', 0.9);
      }
    });
  }

  drawReticle(g, st, now, W, H, s) {
    const cx = W / 2, cy = H / 2, R = 0.055 * H;
    g.save();
    g.globalAlpha = 0.55;
    g.lineWidth = 2.5 * s;
    g.beginPath();
    g.arc(cx, cy, R, 0, Math.PI * 2);
    g.moveTo(cx - R * 1.5, cy); g.lineTo(cx - R * 0.4, cy);
    g.moveTo(cx + R * 0.4, cy); g.lineTo(cx + R * 1.5, cy);
    g.moveTo(cx, cy - R * 1.5); g.lineTo(cx, cy - R * 0.4);
    g.moveTo(cx, cy + R * 0.4); g.lineTo(cx, cy + R * 1.5);
    g.stroke();
    if (st.phase === 'scanning') {
      g.globalAlpha = 0.9;
      g.lineWidth = 5 * s;
      const a = (now - st.scanStart) / 180;
      for (let k = 0; k < 4; k++) {
        g.beginPath();
        g.arc(cx, cy, R * 1.35, a + k * Math.PI / 2, a + k * Math.PI / 2 + 0.7);
        g.stroke();
      }
    }
    g.restore();
  }

  drawDet(st, now) {
    const g = this.det.getContext('2d');
    const W = this.det.width, H = this.det.height, s = W / 1600;
    const r = st.phase === 'result' ? st.result : null;
    if (!r) {
      if (this.detHasContent) { g.clearRect(0, 0, W, H); this.detHasContent = false; return true; }
      return false;
    }
    const age = now - st.resultAt;
    const blinking = r.targets.some((t) => t.threat === 'HIGH');
    if (!this.detDirty && age > 3500 && !blinking) return false;
    this.detDirty = false;
    this.detHasContent = true;
    g.clearRect(0, 0, W, H);
    this.style(g, s);
    const F = 30 * s;

    r.targets.forEach((t, i) => {
      const appear = 350 + i * 300;
      if (age < appear) return;
      const k = Math.min(1, (age - appear) / 250); // 0→1 när boxen "landar"
      const [y0, x0, y1, x1] = t.box;
      let x = (x0 * W) / 1000, y = (y0 * H) / 1000, w = ((x1 - x0) * W) / 1000, h = ((y1 - y0) * H) / 1000;
      const grow = 1 + (1 - k) * 0.15;
      x -= (w * (grow - 1)) / 2; y -= (h * (grow - 1)) / 2; w *= grow; h *= grow;
      g.globalAlpha = k;
      const primary = i === r.primary;

      if (primary) {
        const L = Math.min(w, h) * 0.2;
        g.lineWidth = 4 * s;
        g.beginPath();
        for (const [cx, cy, dx, dy] of [[x, y, 1, 1], [x + w, y, -1, 1], [x, y + h, 1, -1], [x + w, y + h, -1, -1]]) {
          g.moveTo(cx, cy + dy * L); g.lineTo(cx, cy); g.lineTo(cx + dx * L, cy);
        }
        g.stroke();
        // Hårkors på huvudmålet
        const cx = x + w / 2, cy = y + h / 2, R = Math.max(28 * s, Math.min(90 * s, Math.min(w, h) * 0.18));
        g.lineWidth = 2.5 * s;
        g.beginPath();
        g.arc(cx, cy, R, 0, Math.PI * 2);
        g.moveTo(cx - R * 1.4, cy); g.lineTo(cx + R * 1.4, cy);
        g.moveTo(cx, cy - R * 1.4); g.lineTo(cx, cy + R * 1.4);
        g.stroke();
      } else {
        g.lineWidth = 2.5 * s;
        g.setLineDash([16 * s, 10 * s]);
        g.beginPath();
        g.roundRect(x, y, w, h, Math.min(w, h) * 0.12);
        g.stroke();
        g.setLineDash([]);
      }

      // Etikett ovanför boxen (eller innanför om den når bildens överkant)
      const ly = y > F * 2.6 ? y - F * 1.25 : y + 10 * s;
      const threat = t.threat !== 'NONE' && !(t.threat === 'HIGH' && Math.floor(now / 250) % 2);
      // Huvudmålets detaljer står redan i VISUAL-blocket, där räcker hårkorset
      if (!primary) this.text(g, `VISUAL: ${t.label}`, x + 4 * s, ly, F);
      if (!primary && t.visual[0]) this.text(g, t.visual[0], x + 4 * s, ly + F * 1.1 * (y > F * 2.6 ? -1 : 1), F * 0.75, 'left', 0.9);
      if (threat) this.text(g, `THREAT: ${t.threat}`, x + 4 * s, y + h + 8 * s, F);
      g.globalAlpha = 1;
    });
    return true;
  }
}
