// Genererar HUD-ljuden med ElevenLabs Sound Effects (POST /v1/sound-generation).
// Varje generering kostar krediter. Filer som redan finns i sfx/ hoppas ALLTID över;
// vill man göra om en effekt raderar man filen själv och kör igen med --only <namn>.
//
//   source ~/.zprofile; export ELEVENLABS_API_KEY; node tools/make-sfx.mjs [--only scan,lock] [--dry]
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
const OUT = path.join(ROOT, 'app/Assets/T2/Resources/Audio');

// Inga filmspecifika ljud eller melodier, bara generisk 80/90-tals sci-fi-HUD.
export const SFX = {
  boot: { secs: 3, text: 'Retro 1980s sci-fi cyborg vision system booting up: rising electronic whine, digital chirps and a final confirmation beep. Dry, no music.' },
  scan: { secs: 3, loop: true, text: 'Rhythmic electronic scanning sweep, fast digital chirping and soft clicking of a retro sci-fi targeting computer, steady and loopable. No music.' },
  lock: { secs: 1, text: 'Sharp digital target lock-on beep, two quick rising tones, retro 80s sci-fi computer interface.' },
  data: { secs: 2, text: 'Rapid computer data readout: fast teletype-like digital beeps and chatter from an old terminal printing numbers.' },
  match: { secs: 1.5, text: 'Positive identification confirmed: clean two-tone electronic chime from a cyborg heads-up display, cold and machine-like.' },
  threat: { secs: 2, text: 'Aggressive pulsing electronic warning alarm, sci-fi heads-up display threat detected, harsh and urgent.' },
  servo: { secs: 1.5, text: 'Small mechanical servo motor whir and hydraulic hiss, robotic head turning, metallic and precise.' },
  hum: { secs: 10, loop: true, text: 'Low steady ambient electronic hum of a machine vision system, subtle dark drone with faint high-frequency whine, seamless loop.' },
  select: { secs: 0.5, text: 'Single short crisp UI selection blip, retro computer menu cursor moving.' },
  error: { secs: 1, text: 'Low descending error buzz from a retro computer, short and dry.' },
  // Röstuppdrag och glitchar
  listen: { secs: 1, text: 'Microphone open chirp: short rising two-tone electronic blip from a retro computer, ready to record a voice command.' },
  acquired: { secs: 2, text: 'Mission target acquired: cold triumphant three-tone electronic confirmation chime from a cyborg heads-up display, short and precise.' },
  glitch: { secs: 1, text: 'Short digital glitch burst: stuttering corrupted data noise, bit-crushed crackle, video signal tearing, sci-fi.' },
};

const args = process.argv.slice(2);
const only = args.includes('--only') ? args[args.indexOf('--only') + 1].split(',') : null;
const dry = args.includes('--dry');
const KEY = process.env.ELEVENLABS_API_KEY;

fs.mkdirSync(OUT, { recursive: true });
const todo = Object.entries(SFX).filter(([name]) => (!only || only.includes(name)) && !fs.existsSync(path.join(OUT, `${name}.mp3`)));
if (!todo.length) { console.log('Alla ljud finns redan i sfx/ — inget att generera.'); process.exit(0); }
const secs = todo.reduce((a, [, s]) => a + s.secs, 0);
console.log(`Att generera: ${todo.map(([n]) => n).join(', ')} (${secs} s ljud totalt)`);
if (dry) process.exit(0);
if (!KEY) { console.error('ELEVENLABS_API_KEY saknas. Kör: source ~/.zprofile; export ELEVENLABS_API_KEY'); process.exit(1); }

for (const [name, s] of todo) {
  const r = await fetch('https://api.elevenlabs.io/v1/sound-generation?output_format=mp3_44100_128', {
    method: 'POST',
    headers: { 'xi-api-key': KEY, 'content-type': 'application/json' },
    body: JSON.stringify({ text: s.text, duration_seconds: s.secs, prompt_influence: 0.6, loop: Boolean(s.loop), model_id: 'eleven_text_to_sound_v2' }),
  });
  if (!r.ok) { console.error(`✗ ${name}: HTTP ${r.status} ${(await r.text()).slice(0, 300)}`); process.exitCode = 1; continue; }
  const buf = Buffer.from(await r.arrayBuffer());
  fs.writeFileSync(path.join(OUT, `${name}.mp3`), buf);
  console.log(`✓ ${name}.mp3 (${(buf.length / 1024).toFixed(0)} kB)`);
}
