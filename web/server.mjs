// T2-scanner — liten HTTPS-server utan ramverk.
// Serverar klienten, three.js och ljudfilerna, och skickar kamerabilder till OpenRouter.
import https from 'node:https';
import http from 'node:http';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.dirname(fileURLToPath(import.meta.url));
const PORT = Number(process.env.PORT) || 8440;
const MODEL = process.env.T2_MODEL || 'google/gemini-3.1-flash-lite';
const KEY = process.env.OPENROUTER_API_KEY;

const MIME = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8',
  '.json': 'application/json', '.mp3': 'audio/mpeg', '.png': 'image/png',
  '.svg': 'image/svg+xml', '.woff2': 'font/woff2',
};

// Ordningen spelar roll: första prefix som matchar vinner.
const STATIC = [
  ['/vendor/three/', path.join(ROOT, 'node_modules/three')],
  ['/sfx/', path.join(ROOT, '../app/Assets/T2/Resources/Audio')],
  ['/', path.join(ROOT, 'public')],
];

function serveStatic(req, res) {
  const url = decodeURIComponent(new URL(req.url, 'http://x').pathname);
  for (const [prefix, dir] of STATIC) {
    if (!url.startsWith(prefix)) continue;
    const file = path.join(dir, url.slice(prefix.length) || 'index.html');
    if (!file.startsWith(dir + path.sep)) break;
    if (fs.existsSync(file) && fs.statSync(file).isFile()) {
      res.writeHead(200, {
        'content-type': MIME[path.extname(file)] || 'application/octet-stream',
        'cache-control': 'no-cache',
      });
      fs.createReadStream(file).pipe(res);
      return;
    }
    break;
  }
  res.writeHead(404, { 'content-type': 'text/plain' });
  res.end('not found');
}

function readBody(req, limit = 8 * 1024 * 1024) {
  return new Promise((resolve, reject) => {
    let size = 0;
    const chunks = [];
    req.on('data', (c) => {
      size += c.length;
      if (size > limit) { reject(new Error('body too large')); req.destroy(); return; }
      chunks.push(c);
    });
    req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')));
    req.on('error', reject);
  });
}

function json(res, status, obj) {
  res.writeHead(status, { 'content-type': 'application/json' });
  res.end(JSON.stringify(obj));
}

// ---------------------------------------------------------------------------
// Vision-prompten. Allt utdata är engelska versaler, som i filmens HUD.
// Personer: lekfulla uppskattningar, men aldrig identitet eller känsliga attribut.
// ---------------------------------------------------------------------------
const SYSTEM = `You are the vision system of a fictional 1990s cyborg's red heads-up display.
You receive one camera frame from a mixed-reality headset worn by a person at home or at a party.
Answer ONLY with JSON that matches the schema.

TARGETS
- Pick up to 5 salient targets: people first, then vehicles, animals, then notable objects.
- box_2d is a tight box [ymin, xmin, ymax, xmax] normalized to 0-1000 of the image.
- People: label MALE, FEMALE or PERSON (use PERSON when unsure). visual lines are: height as "HT 0511"
  (feet and inches, zero padded), weight as "WT 0182" (pounds), a body type (ECTOMORPH / MESOMORPH /
  ENDOMORPH), and optionally one clothing line such as "JACKET MATCH .94" or "BOOTS SIZE 11".
  These are playful in-fiction estimates.
- NEVER identify who a person is, never guess names, ethnicity, religion, health, sexuality or exact age.
  Never comment on attractiveness.
- Children: label CHILD, threat NONE, visual lines only "MINOR" and "NON-COMBATANT". No height, weight or body type.
- Objects, vehicles, animals: label is the plain noun ("MOTORCYCLE", "COFFEE MUG", "DOG").
  visual lines are machine readouts: an invented model number ("MODEL 956"), material, mass estimate,
  and one odd but plausible spec ("TSPD 0118", "HPWR 0074", "CAFFEINE 95 MG").
- match: plausible match probability between 0.70 and 0.99.
- threat: NONE for almost everything; LOW/MODERATE for knives, tools, large dogs; HIGH only for real weapons.

READOUT
- scene: 2-4 word classification ("INTERIOR DOMESTIC", "KITCHEN", "BAR / TAVERN", "STREET NIGHT").
- assessment: one terse directive, max 40 characters, deadpan, in the voice of the machine
  ("PROCEED TO ACQUIRE CLOTHING", "OBJECT IRRELEVANT. CONTINUE SEARCH", "CAFFEINE SOURCE LOCATED").
- responses: if an adult person is in frame, exactly 4 possible verbal responses the cyborg could say
  to them, max 28 characters each, deadpan, dry, may be rude but never hateful, no slurs, no threats of violence.
  Otherwise an empty array.
- pick: index of the response the cyborg chooses (0 if responses is empty).
- sfx: the sound cue that fits: "match" (person or clear identification), "lock" (ordinary object),
  "threat" (threat LOW or above), "data" (busy scene, many objects).
- primary: index of the main target (0 if none).
Everything uppercase, terse, machine-like.`;

const SCHEMA = {
  type: 'object',
  additionalProperties: false,
  required: ['scene', 'targets', 'primary', 'assessment', 'responses', 'pick', 'sfx'],
  properties: {
    scene: { type: 'string' },
    targets: {
      type: 'array',
      items: {
        type: 'object',
        additionalProperties: false,
        required: ['label', 'kind', 'box_2d', 'visual', 'threat', 'match'],
        properties: {
          label: { type: 'string' },
          kind: { type: 'string', enum: ['person', 'vehicle', 'animal', 'object'] },
          box_2d: { type: 'array', items: { type: 'integer' }, description: '[ymin, xmin, ymax, xmax], 0-1000' },
          visual: { type: 'array', items: { type: 'string' } },
          threat: { type: 'string', enum: ['NONE', 'LOW', 'MODERATE', 'HIGH'] },
          match: { type: 'number' },
        },
      },
    },
    primary: { type: 'integer' },
    assessment: { type: 'string' },
    responses: { type: 'array', items: { type: 'string' } },
    pick: { type: 'integer' },
    sfx: { type: 'string', enum: ['match', 'lock', 'threat', 'data'] },
  },
};

const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
const up = (s, n) => String(s ?? '').toUpperCase().slice(0, n);

// Modellen följer schemat, men vi litar inte blint på intervall och längder.
function sanitize(r) {
  const targets = (Array.isArray(r.targets) ? r.targets : []).slice(0, 5).map((t) => {
    let b = Array.isArray(t.box_2d) && t.box_2d.length === 4 ? t.box_2d.map((n) => clamp(Number(n) || 0, 0, 1000)) : [400, 400, 600, 600];
    if (b[2] < b[0]) [b[0], b[2]] = [b[2], b[0]];
    if (b[3] < b[1]) [b[1], b[3]] = [b[3], b[1]];
    return {
      label: up(t.label, 24) || 'UNKNOWN',
      kind: ['person', 'vehicle', 'animal', 'object'].includes(t.kind) ? t.kind : 'object',
      box: b, // [ymin, xmin, ymax, xmax] 0-1000
      visual: (Array.isArray(t.visual) ? t.visual : []).slice(0, 4).map((s) => up(s, 24)),
      threat: ['NONE', 'LOW', 'MODERATE', 'HIGH'].includes(t.threat) ? t.threat : 'NONE',
      match: clamp(Number(t.match) || 0.9, 0, 0.99),
    };
  });
  const responses = (Array.isArray(r.responses) ? r.responses : []).slice(0, 4).map((s) => up(s, 32));
  return {
    scene: up(r.scene, 28) || 'UNCLASSIFIED',
    targets,
    primary: clamp(Number(r.primary) | 0, 0, Math.max(0, targets.length - 1)),
    assessment: up(r.assessment, 44),
    responses,
    pick: clamp(Number(r.pick) | 0, 0, Math.max(0, responses.length - 1)),
    sfx: ['match', 'lock', 'threat', 'data'].includes(r.sfx) ? r.sfx : 'lock',
  };
}

let workingAttempt = 0;

async function callOpenRouter(image) {
  const base = {
    model: MODEL,
    messages: [
      { role: 'system', content: SYSTEM },
      { role: 'user', content: [
        { type: 'text', text: 'Analyze this frame.' },
        { type: 'image_url', image_url: { url: image } },
      ] },
    ],
    response_format: { type: 'json_schema', json_schema: { name: 't2_scan', strict: true, schema: SCHEMA } },
    temperature: 0.7,
  };
  // Tänkande av ger lägst latens, men vissa modeller vägrar stänga av det (400) —
  // då minimalt tänkande, och sist modellens standard med högre tak (tankarna räknas mot taket).
  // Vilket steg som fungerade minns vi, så att 400-varvet bara betalas en gång per serverstart.
  const attempts = [
    { ...base, reasoning: { enabled: false }, max_tokens: 1500 },
    { ...base, reasoning: { effort: 'minimal' }, max_tokens: 4000 },
    { ...base, max_tokens: 6000 },
  ];
  let lastErr;
  for (let i = workingAttempt; i < attempts.length; i++) {
    const body = attempts[i];
    const r = await fetch('https://openrouter.ai/api/v1/chat/completions', {
      method: 'POST',
      headers: { authorization: `Bearer ${KEY}`, 'content-type': 'application/json', 'x-title': 'T2 Scanner' },
      body: JSON.stringify(body),
      signal: AbortSignal.timeout(30000),
    });
    const text = await r.text();
    if (r.status === 400 && /reasoning|effort|thinking/i.test(text) && body.reasoning) {
      lastErr = new Error(text.slice(0, 300));
      console.log(`[modell] ${MODEL} avvisade steg ${i}: ${text.slice(0, 120)}`);
      continue;
    }
    workingAttempt = i;
    if (!r.ok) throw new Error(`OpenRouter ${r.status}: ${text.slice(0, 300)}`);
    const data = JSON.parse(text);
    const content = data.choices?.[0]?.message?.content;
    if (!content) throw new Error('tomt svar från modellen');
    const raw = JSON.parse(String(content).replace(/^```(?:json)?\s*|\s*```$/g, ''));
    return { result: sanitize(raw), usage: data.usage };
  }
  throw lastErr;
}

async function handle(req, res) {
  const url = new URL(req.url, 'http://x');
  try {
    if (req.method === 'POST' && url.pathname === '/api/scan') {
      if (!KEY) return json(res, 500, { ok: false, error: 'OPENROUTER_API_KEY saknas i miljön' });
      const { image } = JSON.parse(await readBody(req));
      if (typeof image !== 'string' || !image.startsWith('data:image/')) return json(res, 400, { ok: false, error: 'image saknas' });
      const t0 = Date.now();
      const { result, usage } = await callOpenRouter(image);
      const ms = Date.now() - t0;
      console.log(`[scan] ${ms} ms · ${result.targets.length} mål · ${result.scene} · ${usage?.total_tokens ?? '?'} tok`);
      return json(res, 200, { ok: true, ms, model: MODEL, usage, result });
    }
    if (req.method === 'POST' && url.pathname === '/api/log') {
      // Quest saknar devtools i headsetet — klienten loggar hit så att felen syns i terminalen.
      const { level = 'info', msg = '' } = JSON.parse(await readBody(req, 64 * 1024));
      console.log(`[klient ${level}] ${String(msg).slice(0, 2000)}`);
      return json(res, 200, { ok: true });
    }
    if (req.method === 'GET' && url.pathname === '/api/config') {
      return json(res, 200, { model: MODEL, hasKey: Boolean(KEY) });
    }
    serveStatic(req, res);
  } catch (err) {
    console.error('[fel]', err.message);
    json(res, 500, { ok: false, error: err.message });
  }
}

const certFile = path.join(ROOT, 'certs/cert.pem');
const keyFile = path.join(ROOT, 'certs/key.pem');
// T2_HTTP=1 tvingar fram http (localhost räknas ändå som secure context, bra för utveckling på datorn).
const useTls = !process.env.T2_HTTP && fs.existsSync(certFile) && fs.existsSync(keyFile);
const server = useTls
  ? https.createServer({ cert: fs.readFileSync(certFile), key: fs.readFileSync(keyFile) }, handle)
  : http.createServer(handle);

server.listen(PORT, '0.0.0.0', () => {
  const proto = useTls ? 'https' : 'http';
  const ips = Object.values(os.networkInterfaces()).flat().filter((i) => i && i.family === 'IPv4' && !i.internal).map((i) => i.address);
  console.log(`T2-scanner · modell ${MODEL}${KEY ? '' : ' · ⚠ OPENROUTER_API_KEY saknas'}`);
  console.log(`  ${proto}://localhost:${PORT}`);
  for (const ip of ips) console.log(`  ${proto}://${ip}:${PORT}   ← öppna i Quest-webbläsaren`);
  if (!useTls) console.log('  ⚠ Inget cert — kör `npm run cert` (Quest kräver HTTPS för AR och kamera).');
});
