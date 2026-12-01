// Skicka en bildfil till /api/scan: node test/scan-image.mjs bild.jpg [url] [ut.png]
// Med ut.png ritas boxarna på bilden (python3 + Pillow) så att man kan se om de sitter rätt.
import fs from 'node:fs';
import { execFileSync } from 'node:child_process';

process.env.NODE_TLS_REJECT_UNAUTHORIZED = '0';
const [file, base = 'https://localhost:8440', outPng] = process.argv.slice(2);
const ext = file.split('.').pop().toLowerCase();
const image = `data:image/${ext === 'jpg' ? 'jpeg' : ext};base64,${fs.readFileSync(file).toString('base64')}`;
const t0 = Date.now();
const r = await fetch(`${base}/api/scan`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ image }) });
const d = await r.json();
const u = d.usage || {};
console.log(`${Date.now() - t0} ms · ${d.model} · tok ${u.total_tokens} (reasoning ${u.completion_tokens_details?.reasoning_tokens ?? '?'})`);
if (!d.ok) { console.log('FEL', d.error); process.exit(1); }
const res = d.result;
console.log(res.scene, '|', res.assessment, '|', res.responses.join(' / '));
for (const t of res.targets) console.log(' ', t.label, t.box.join(','), t.visual.join(' · '));
if (outPng) {
  const py = `import sys,json
from PIL import Image, ImageDraw
im=Image.open(sys.argv[1]).convert('RGB'); W,H=im.size; dr=ImageDraw.Draw(im)
for t in json.loads(sys.argv[3]):
  y0,x0,y1,x1=t['box']; dr.rectangle([x0*W/1000,y0*H/1000,x1*W/1000,y1*H/1000],outline=(0,255,0),width=3); dr.text((x0*W/1000+4,y0*H/1000+4),t['label'],fill=(0,255,0))
im.save(sys.argv[2])`;
  execFileSync('python3', ['-c', py, file, outPng, JSON.stringify(res.targets)]);
}
