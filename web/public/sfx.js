// Ljud. Effekterna genereras en gång med ElevenLabs (tools/make-sfx.mjs) och ligger i /sfx/.
// Saknas en fil spelas en enkel syntetiserad ersättare, så att allt fungerar utan dem.

export const NAMES = ['boot', 'scan', 'lock', 'data', 'match', 'threat', 'servo', 'hum', 'select', 'error'];

let ctx = null;
let master = null;
const buffers = {};

export async function initAudio() {
  if (ctx) return Object.keys(buffers);
  ctx = new AudioContext();
  master = ctx.createGain();
  master.gain.value = 0.85;
  master.connect(ctx.destination);
  await Promise.all(NAMES.map(async (n) => {
    try {
      const r = await fetch(`/sfx/${n}.mp3`);
      if (!r.ok) return;
      buffers[n] = await ctx.decodeAudioData(await r.arrayBuffer());
    } catch { /* syntes tar över */ }
  }));
  return Object.keys(buffers);
}

export function resume() { ctx?.resume(); }

export function play(name, { loop = false, gain = 1 } = {}) {
  if (!ctx) return { stop() {} };
  const g = ctx.createGain();
  g.gain.value = gain;
  g.connect(master);
  const buf = buffers[name];
  if (buf) {
    const src = ctx.createBufferSource();
    src.buffer = buf;
    src.loop = loop;
    src.connect(g);
    src.start();
    return {
      stop() {
        try { g.gain.setTargetAtTime(0, ctx.currentTime, 0.04); src.stop(ctx.currentTime + 0.25); } catch { /* redan stoppad */ }
      },
    };
  }
  return synth(name, g, loop);
}

// --- Syntetiserade ersättare -------------------------------------------------

function blip(out, freq, at, dur, type = 'square', vol = 0.25, freqEnd = null) {
  const o = ctx.createOscillator();
  const e = ctx.createGain();
  o.type = type;
  o.frequency.setValueAtTime(freq, at);
  if (freqEnd) o.frequency.exponentialRampToValueAtTime(freqEnd, at + dur);
  e.gain.setValueAtTime(0.0001, at);
  e.gain.exponentialRampToValueAtTime(vol, at + 0.01);
  e.gain.exponentialRampToValueAtTime(0.0001, at + dur);
  o.connect(e).connect(out);
  o.start(at);
  o.stop(at + dur + 0.02);
  return o;
}

function synth(name, out, loop) {
  const t = ctx.currentTime;
  switch (name) {
    case 'boot': blip(out, 180, t, 1.2, 'sawtooth', 0.15, 1400); blip(out, 1400, t + 1.25, 0.12, 'square', 0.2); break;
    case 'lock': blip(out, 1000, t, 0.08); blip(out, 1500, t + 0.1, 0.12); break;
    case 'match': blip(out, 880, t, 0.15, 'triangle', 0.3); blip(out, 1320, t + 0.17, 0.3, 'triangle', 0.3); break;
    case 'select': blip(out, 2200, t, 0.04, 'square', 0.15); break;
    case 'error': blip(out, 320, t, 0.5, 'sawtooth', 0.2, 120); break;
    case 'servo': blip(out, 70, t, 0.6, 'sawtooth', 0.12, 150); break;
    case 'data': for (let i = 0; i < 14; i++) blip(out, 600 + Math.random() * 1800, t + i * 0.06, 0.04, 'square', 0.12); break;
    case 'threat': for (let i = 0; i < 6; i++) blip(out, i % 2 ? 420 : 640, t + i * 0.18, 0.16, 'sawtooth', 0.2); break;
    case 'scan':
    case 'hum': {
      // Loopande ljud: schemalägg i omgångar tills stop()
      let alive = true;
      const tickLen = name === 'scan' ? 0.24 : 2;
      const step = () => {
        if (!alive) return;
        const at = ctx.currentTime + 0.02;
        if (name === 'scan') { blip(out, 1800, at, 0.05, 'square', 0.1); blip(out, 2400, at + 0.12, 0.04, 'square', 0.06); }
        else blip(out, 55, at, 2.1, 'sine', 0.08);
        if (loop) timer = setTimeout(step, tickLen * 1000);
      };
      let timer = null;
      step();
      return { stop() { alive = false; clearTimeout(timer); } };
    }
    default: blip(out, 1000, t, 0.1);
  }
  return { stop() {} };
}
