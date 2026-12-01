// Kameran. På Quest 3 exponerar webbläsaren passthrough-kameran som en vanlig getUserMedia-kamera.
// ?src=/test/bild.jpg ersätter kameran med en stillbild (för utveckling på datorn).

export const cam = { video: null, stream: null, aspect: 4 / 3, label: '', settings: {} };

function ensureVideo() {
  if (cam.video) return cam.video;
  const v = document.createElement('video');
  v.muted = true;
  v.playsInline = true;
  v.autoplay = true;
  // Ligger kvar i DOM:en (nästan osynlig) — vissa webbläsare stryper video som inte är monterad.
  Object.assign(v.style, { position: 'fixed', left: '0', bottom: '0', width: '2px', height: '2px', opacity: '0.01', pointerEvents: 'none' });
  document.body.appendChild(v);
  cam.video = v;
  return v;
}

async function stillImageStream(url) {
  const img = new Image();
  img.src = url;
  await img.decode();
  const c = document.createElement('canvas');
  c.width = img.naturalWidth;
  c.height = img.naturalHeight;
  const g = c.getContext('2d');
  // Rita om bilden kontinuerligt så att strömmen lever
  const draw = () => { g.drawImage(img, 0, 0); requestAnimationFrame(draw); };
  draw();
  return c.captureStream(15);
}

export async function startCamera() {
  const v = ensureVideo();
  const src = new URLSearchParams(location.search).get('src');
  const stream = src
    ? await stillImageStream(src)
    : await navigator.mediaDevices.getUserMedia({
      audio: false,
      video: { facingMode: { ideal: 'environment' }, width: { ideal: 1280 }, height: { ideal: 960 } },
    });
  cam.stream?.getTracks().forEach((t) => t.stop());
  cam.stream = stream;
  v.srcObject = stream;
  await v.play();
  const t0 = performance.now();
  while (!v.videoWidth && performance.now() - t0 < 5000) await new Promise((r) => setTimeout(r, 50));
  cam.aspect = v.videoWidth && v.videoHeight ? v.videoWidth / v.videoHeight : 4 / 3;
  const track = stream.getVideoTracks()[0];
  cam.label = track?.label || (src ? `still:${src}` : '');
  cam.settings = track?.getSettings?.() || {};
  return cam;
}

export function cameraAlive() {
  const t = cam.stream?.getVideoTracks()[0];
  return Boolean(t && t.readyState === 'live' && cam.video && cam.video.readyState >= 2);
}

const grab = document.createElement('canvas');
const probe = document.createElement('canvas');
probe.width = 32;
probe.height = 24;

// Tar en JPEG av aktuell bildruta, plus medelljusstyrkan (för att upptäcka svart flöde).
export function grabFrame(maxW = 1024) {
  const v = cam.video;
  const w = Math.min(maxW, v.videoWidth);
  const h = Math.round((w * v.videoHeight) / v.videoWidth);
  grab.width = w;
  grab.height = h;
  grab.getContext('2d').drawImage(v, 0, 0, w, h);
  const pg = probe.getContext('2d', { willReadFrequently: true });
  pg.drawImage(grab, 0, 0, 32, 24);
  const px = pg.getImageData(0, 0, 32, 24).data;
  let sum = 0;
  for (let i = 0; i < px.length; i += 4) sum += px[i] * 0.299 + px[i + 1] * 0.587 + px[i + 2] * 0.114;
  return { dataUrl: grab.toDataURL('image/jpeg', 0.75), meanLum: sum / (px.length / 4) };
}
