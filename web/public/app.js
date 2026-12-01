// T2-scanner — huvudlogik: tillstånd, skanning, skärmläge och WebXR-läge.
import * as THREE from '/vendor/three/build/three.module.js';
import { Hud, menuCursor } from './hud.js';
import * as sfx from './sfx.js';
import { cam, startCamera, cameraAlive, grabFrame } from './camera.js';

const $ = (id) => document.getElementById(id);
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

// Quest har inga devtools i headsetet — loggar skickas också till serverns terminal.
function log(level, ...parts) {
  const msg = parts.map((x) => (typeof x === 'string' ? x : JSON.stringify(x))).join(' ');
  (level === 'error' ? console.error : console.log)(msg);
  fetch('/api/log', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ level, msg }) }).catch(() => {});
}
window.addEventListener('error', (e) => log('error', e.message, `${e.filename}:${e.lineno}`));
window.addEventListener('unhandledrejection', (e) => log('error', 'promise:', String(e.reason?.message || e.reason)));

// --- Kalibrering (sparas per headset i webbläsaren) ----------------------------
const CALIB_KEY = 't2.calib.v1';
const CALIB_DEFAULT = { hfov: 80, yaw: 0, pitch: -4, wash: 0.42 };
function loadCalib() {
  try { return { ...CALIB_DEFAULT, ...JSON.parse(localStorage.getItem(CALIB_KEY) || '{}') }; } catch { return { ...CALIB_DEFAULT }; }
}
function saveCalib() {
  try { localStorage.setItem(CALIB_KEY, JSON.stringify(state.calib)); } catch { /* privat läge */ }
}

const state = {
  phase: 'idle', // idle | scanning | result | error
  result: null,
  scanStart: 0,
  resultAt: 0,
  ms: 0,
  message: '',
  auto: false,
  vision: 'wash', // wash = röd slöja över passthrough · feed = kamerabilden rödfiltrerad
  calib: loadCalib(),
  calibrating: false,
  cursor: -1,
  mode: null, // screen | xr
};

const HUD_W = 1600;
const hud = new Hud(HUD_W, 1200);
let scanLoop = null;
let hum = null;

// --- Skanning ----------------------------------------------------------------
async function scan() {
  if (state.phase === 'scanning') return;
  sfx.resume();
  if (!cameraAlive()) {
    try { await startCamera(); } catch (e) { fail('NO OPTICAL FEED'); log('error', 'kameran startade inte:', e.message); return; }
  }
  const frame = grabFrame(1024);
  if (frame.meanLum < 2) { fail('OPTICAL FEED BLACK'); log('error', 'svart bildruta från', cam.label); return; }

  state.phase = 'scanning';
  state.scanStart = performance.now();
  state.message = '';
  if (state.mode === 'xr') capturePose();
  sfx.play('servo', { gain: 0.6 });
  scanLoop = sfx.play('scan', { loop: true, gain: 0.6 });
  try {
    const r = await fetch('/api/scan', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ image: frame.dataUrl }) });
    const d = await r.json();
    if (!d.ok) throw new Error(d.error || `HTTP ${r.status}`);
    state.result = d.result;
    state.ms = d.ms;
    state.resultAt = performance.now();
    state.phase = 'result';
    state.cursor = -1;
    hud.newResult();
    if (state.mode === 'xr') placeDetPlane();
    sfx.play('lock');
    if (d.result.sfx !== 'lock') setTimeout(() => sfx.play(d.result.sfx), 380);
    if (d.result.targets.length > 2 && d.result.sfx !== 'data') setTimeout(() => sfx.play('data', { gain: 0.5 }), 900);
  } catch (e) {
    fail('ANALYSIS FAILURE');
    log('error', 'skanning:', e.message);
  } finally {
    scanLoop?.stop();
    scanLoop = null;
  }
}

function fail(msg) {
  state.phase = 'error';
  state.message = msg;
  state.resultAt = performance.now();
  sfx.play('error');
}

function toggleAuto() { state.auto = !state.auto; sfx.play('select'); }
function toggleVision() { state.vision = state.vision === 'wash' ? 'feed' : 'wash'; sfx.play('servo', { gain: 0.5 }); }

// Gemensamt för båda lägena, varje bildruta.
function tick(now) {
  if (state.auto && state.phase !== 'scanning' && now - state.resultAt > 6000) scan();
  const c = menuCursor(state, now);
  if (c.index !== state.cursor) {
    state.cursor = c.index;
    if (c.index >= 0) sfx.play('select', { gain: c.final ? 1 : 0.6 });
  }
}

// --- Skärmläge (dator/telefon) -------------------------------------------------
function startScreen() {
  state.mode = 'screen';
  $('landing').hidden = true;
  const cv = $('screen');
  cv.hidden = false;
  cv.addEventListener('click', scan);
  addEventListener('keydown', (e) => {
    if (e.code === 'Space') { e.preventDefault(); scan(); }
    if (e.key === 'a') toggleAuto();
    if (e.key === 'Escape') location.reload();
  });
  sfx.play('boot');
  hum = sfx.play('hum', { loop: true, gain: 0.2 });
  requestAnimationFrame(screenLoop);
}

function screenLoop() {
  const now = performance.now();
  tick(now);
  const cv = $('screen');
  const dpr = Math.min(2, devicePixelRatio || 1);
  const W = Math.round(innerWidth * dpr), H = Math.round(innerHeight * dpr);
  if (cv.width !== W || cv.height !== H) { cv.width = W; cv.height = H; }
  const g = cv.getContext('2d');
  // Bildrutan "contain" med svarta kanter, som i filmen
  let w = W, h = W / cam.aspect;
  if (h > H) { h = H; w = H * cam.aspect; }
  const x = (W - w) / 2, y = (H - h) / 2;
  g.fillStyle = '#000';
  g.fillRect(0, 0, W, H);
  g.save();
  g.filter = 'grayscale(1) contrast(1.35) brightness(1.1)';
  g.drawImage(cam.video, x, y, w, h);
  g.restore();
  g.save();
  g.globalCompositeOperation = 'multiply';
  g.fillStyle = '#ff2014';
  g.fillRect(x, y, w, h);
  g.globalCompositeOperation = 'screen';
  g.fillStyle = '#3a0000';
  g.fillRect(x, y, w, h);
  g.restore();
  hud.draw(state, now);
  g.drawImage(hud.det, x, y, w, h);
  g.drawImage(hud.hud, x, y, w, h);
  requestAnimationFrame(screenLoop);
}

// --- WebXR-läge (Quest) --------------------------------------------------------
const HUD_DIST = 1.4; // m, huvudlåst textplan
const HUD_HFOV = 64; // grader som HUD-planet täcker (Quest 3 ser ~110°, textblocken ska synas utan att vrida ögonen)
const DET_DIST = 2.5; // m, planet där boxarna ritas
let renderer, scene, camera, hudMesh, hudTex, detMesh, detTex, washMesh, feedMesh, feedPivot;
const lastPose = { pos: new THREE.Vector3(), quat: new THREE.Quaternion() };
const capPose = { pos: new THREE.Vector3(), quat: new THREE.Quaternion() };

const FEED_VERT = `varying vec2 vUv; void main(){ vUv = uv; gl_Position = projectionMatrix * modelViewMatrix * vec4(position,1.0); }`;
// Luminans → filmens röda monokrom: mörkt blodrött, mellantoner rött, högdagrar mot rosavitt.
const FEED_FRAG = `
  uniform sampler2D map; uniform float opacity; varying vec2 vUv;
  void main(){
    vec3 c = texture2D(map, vUv).rgb;
    float l = clamp((dot(c, vec3(0.299,0.587,0.114)) - 0.03) * 1.4, 0.0, 1.0);
    vec3 col = vec3(0.05,0.0,0.0) + vec3(1.0,0.09,0.05) * l + vec3(0.0,0.55,0.48) * pow(l, 3.0);
    vec2 d = abs(vUv - 0.5) * 2.0;
    float edge = 1.0 - smoothstep(0.86, 1.0, max(d.x, d.y));
    gl_FragColor = vec4(col, opacity * edge);
    #include <colorspace_fragment>
  }`;

function overlayMaterial(map) {
  return new THREE.MeshBasicMaterial({ map, transparent: true, depthTest: false, depthWrite: false });
}

function setupThree() {
  if (renderer) return;
  renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true });
  renderer.setPixelRatio(1);
  renderer.setSize(innerWidth, innerHeight);
  renderer.setClearColor(0x000000, 0);
  renderer.xr.enabled = true;
  renderer.domElement.id = 'gl';
  document.body.appendChild(renderer.domElement);
  scene = new THREE.Scene();
  camera = new THREE.PerspectiveCamera(70, innerWidth / innerHeight, 0.01, 100);
  scene.add(camera);

  // Röd slöja: en sfär runt huvudet, alfablandad över passthrough
  washMesh = new THREE.Mesh(
    new THREE.SphereGeometry(0.5, 24, 16),
    new THREE.MeshBasicMaterial({ color: 0xff1a0d, transparent: true, opacity: state.calib.wash, side: THREE.BackSide, depthTest: false, depthWrite: false }),
  );
  washMesh.renderOrder = -10;
  camera.add(washMesh);

  // Kamerabilden rödfiltrerad, huvudlåst och placerad efter kamerans synfält
  const videoTex = new THREE.VideoTexture(cam.video);
  videoTex.colorSpace = THREE.SRGBColorSpace;
  feedPivot = new THREE.Object3D();
  camera.add(feedPivot);
  feedMesh = new THREE.Mesh(
    new THREE.PlaneGeometry(1, 1),
    new THREE.ShaderMaterial({ uniforms: { map: { value: videoTex }, opacity: { value: 0.95 } }, vertexShader: FEED_VERT, fragmentShader: FEED_FRAG, transparent: true, depthTest: false, depthWrite: false }),
  );
  feedMesh.renderOrder = 0;
  feedMesh.visible = false;
  feedPivot.add(feedMesh);

  detTex = new THREE.CanvasTexture(hud.det);
  detTex.colorSpace = THREE.SRGBColorSpace;
  detMesh = new THREE.Mesh(new THREE.PlaneGeometry(1, 1), overlayMaterial(detTex));
  detMesh.renderOrder = 5;
  detMesh.visible = false;
  scene.add(detMesh);

  hudTex = new THREE.CanvasTexture(hud.hud);
  hudTex.colorSpace = THREE.SRGBColorSpace;
  hudMesh = new THREE.Mesh(new THREE.PlaneGeometry(1, 1), overlayMaterial(hudTex));
  hudMesh.renderOrder = 10;
  hudMesh.position.z = -HUD_DIST;
  camera.add(hudMesh);

  layout();
}

function calibRotation() {
  const c = state.calib;
  return new THREE.Quaternion().setFromEuler(new THREE.Euler(THREE.MathUtils.degToRad(c.pitch), THREE.MathUtils.degToRad(-c.yaw), 0, 'YXZ'));
}

// Storlekar utifrån kalibreringen: kamerans synfält avgör hur stort boxplanet är.
function layout() {
  const hudW = 2 * HUD_DIST * Math.tan(THREE.MathUtils.degToRad(HUD_HFOV / 2));
  hudMesh.scale.set(hudW, hudW * (hud.hud.height / hud.hud.width), 1);
  const detW = 2 * DET_DIST * Math.tan(THREE.MathUtils.degToRad(state.calib.hfov / 2));
  const detH = detW / cam.aspect;
  feedMesh.scale.set(detW, detH, 1);
  feedMesh.position.z = -DET_DIST;
  feedPivot.quaternion.copy(calibRotation());
  detMesh.scale.set(detW, detH, 1);
}

function capturePose() {
  capPose.pos.copy(lastPose.pos);
  capPose.quat.copy(lastPose.quat);
}

// Boxplanet förankras i rummet där huvudet pekade när bilden togs, så att boxarna
// ligger kvar på föremålen när man vrider på huvudet.
function placeDetPlane() {
  const q = capPose.quat.clone().multiply(calibRotation());
  detMesh.quaternion.copy(q);
  detMesh.position.copy(capPose.pos).add(new THREE.Vector3(0, 0, -DET_DIST).applyQuaternion(q));
  detMesh.visible = true;
}

async function enterXR() {
  setupThree();
  const session = await navigator.xr.requestSession('immersive-ar', { optionalFeatures: ['local-floor', 'hand-tracking'] });
  state.mode = 'xr';
  renderer.xr.setReferenceSpaceType('local');
  await renderer.xr.setSession(session);
  session.addEventListener('select', scan);
  session.addEventListener('end', () => {
    renderer.setAnimationLoop(null);
    hum?.stop();
    state.mode = null;
    $('landing').hidden = false;
  });
  $('landing').hidden = true;
  renderer.setAnimationLoop(xrLoop);
  sfx.play('boot');
  hum = sfx.play('hum', { loop: true, gain: 0.2 });
  // Diagnos: lever kameraflödet inne i den immersiva sessionen?
  const t0 = cam.video.currentTime;
  setTimeout(() => log('info', 'xr-kamera', { alive: cameraAlive(), advanced: cam.video.currentTime - t0, w: cam.video.videoWidth, h: cam.video.videoHeight, label: cam.label }), 2500);
}

const prevButtons = new Map();
let lastHudDraw = 0;
let lastFrameT = 0;

function pollInput(dt) {
  const session = renderer.xr.getSession();
  let calibrating = false;
  for (const src of session.inputSources) {
    const gp = src.gamepad;
    if (!gp) continue;
    const pressed = gp.buttons.map((b) => b.pressed);
    const prev = prevButtons.get(src.handedness) || [];
    const edge = (i) => pressed[i] && !prev[i];
    if (edge(4)) toggleVision(); // A / X
    if (edge(5)) toggleAuto(); // B / Y
    if (pressed[1]) {
      // Grepp + styrspak = kalibrering. Höger: synfält (upp/ned) och röd ton (vänster/höger). Vänster: förskjutning.
      calibrating = true;
      const sx = gp.axes[2] || 0, sy = gp.axes[3] || 0;
      const c = state.calib;
      if (src.handedness === 'right') {
        if (Math.abs(sy) > 0.15) c.hfov = clamp(c.hfov - sy * 15 * dt, 40, 120);
        if (Math.abs(sx) > 0.15) c.wash = clamp(c.wash + sx * 0.3 * dt, 0, 0.85);
      } else {
        if (Math.abs(sx) > 0.15) c.yaw = clamp(c.yaw + sx * 8 * dt, -25, 25);
        if (Math.abs(sy) > 0.15) c.pitch = clamp(c.pitch - sy * 8 * dt, -25, 25);
      }
    }
    prevButtons.set(src.handedness, pressed);
  }
  if (state.calibrating && !calibrating) { saveCalib(); if (state.result) placeDetPlane(); }
  state.calibrating = calibrating;
  if (calibrating) layout();
}

function xrLoop(t) {
  const now = performance.now();
  const dt = lastFrameT ? Math.min(0.1, (t - lastFrameT) / 1000) : 1 / 72;
  lastFrameT = t;
  pollInput(dt);
  tick(now);
  // Canvas-uppladdning kostar — HUD:en ritas om i ~20 Hz, inte i bildfrekvensen.
  if (now - lastHudDraw > 50) {
    lastHudDraw = now;
    const detChanged = hud.draw(state, now);
    hudTex.needsUpdate = true;
    if (detChanged) detTex.needsUpdate = true;
  }
  if (state.phase !== 'result') detMesh.visible = false;
  feedMesh.visible = state.vision === 'feed' && cameraAlive();
  feedMesh.material.uniforms.opacity.value = state.calibrating ? 0.5 : 0.95;
  washMesh.material.opacity = state.calib.wash;
  renderer.render(scene, camera);
  const xc = renderer.xr.getCamera();
  xc.getWorldPosition(lastPose.pos);
  xc.getWorldQuaternion(lastPose.quat);
}

// --- Start ---------------------------------------------------------------------
async function activate() {
  const status = $('status');
  $('activate').disabled = true;
  status.textContent = 'Startar ljud och kamera …';
  try {
    const loaded = await sfx.initAudio();
    sfx.resume();
    await startCamera();
    hud.resize(HUD_W, Math.round(HUD_W / cam.aspect));
    log('info', 'kamera', { label: cam.label, w: cam.video.videoWidth, h: cam.video.videoHeight, settings: cam.settings, ua: navigator.userAgent, sfx: loaded.length });
    status.textContent = `Kamera: ${cam.label || 'okänd'} · ${cam.video.videoWidth}×${cam.video.videoHeight} · ljudfiler ${loaded.length}/${sfx.NAMES.length}`;
    $('preview').srcObject = cam.stream;
    $('preview').hidden = false;
    $('screenBtn').disabled = false;
    const arOk = await navigator.xr?.isSessionSupported?.('immersive-ar').catch(() => false);
    $('arBtn').disabled = !arOk;
    if (!arOk) $('arBtn').textContent = 'AR stöds inte här';
  } catch (e) {
    status.textContent = `Kunde inte starta kameran: ${e.message}`;
    log('error', 'aktivering:', e.message);
    $('activate').disabled = false;
  }
}

$('activate').addEventListener('click', activate);
$('screenBtn').addEventListener('click', startScreen);
$('arBtn').addEventListener('click', () => enterXR().catch((e) => { $('status').textContent = `AR-start misslyckades: ${e.message}`; log('error', 'xr:', e.message); }));
fetch('/api/config').then((r) => r.json()).then((c) => {
  $('model').textContent = c.hasKey ? `Modell: ${c.model}` : '⚠ Servern saknar OPENROUTER_API_KEY';
}).catch(() => {});
