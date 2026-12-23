// Oscillopsia simulator, web version.
// Shows the phone's rear camera as two side-by-side images for a clip-in headset, and
// uses the phone's motion sensors to drive the instability (see model.js).

import {
  OscillopsiaModel, SensorFrame, demoMotion, samplingRotation, computeGeometry, defaultParams,
} from './model.js';
import { HELP } from './help.js';

const SETTINGS_KEY = 'oscillopsia.settings.v1';
const ULTRA_WIDE_FOV_DEG = 104;
const WIDE_FOV_DEG = 66;
const MAX_LATENCY_SHIFT_DEG = 8;
const DOUBLE_TAP_MS = 400;
const BLUR_TAPS = 12;
// Camera picture sizes to step through. Widescreen first: it is what phones deliver
// most reliably at 60 pictures a second. The squarer ones can see further up and down.
const PICTURE_SIZES = [
  { w: 1280, h: 720 }, { w: 1920, h: 1080 }, { w: 1920, h: 1440 }, { w: 1440, h: 1080 }, { w: 640, h: 480 },
];

// Google Cardboard (2015 design): lenses 64 mm apart and 39 mm from the screen.
// Distortion 1 is that viewer's own lens profile (see model.js).
const CARDBOARD = { lensSeparationMm: 64, lensFocalMm: 39, distortion: 1 };

// Phones are turned to switch between settings and the headset view; computers cannot
// be, so there the settings are a panel over the picture.
const isPhone = window.matchMedia('(pointer: coarse)').matches;

const $ = (id) => document.getElementById(id);
const canvas = $('view');
const video = $('camera');
const panel = $('panel');
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

// ---------------------------------------------------------------- settings

function defaultSettings() {
  return {
    sim: defaultParams(),
    effectOn: true,
    demoMotion: false,
    // Headset fit. These start out set for a Google Cardboard viewer.
    splitScreen: true,
    lensSeparationMm: CARDBOARD.lensSeparationMm,
    lensFocalMm: CARDBOARD.lensFocalMm,
    verticalOffsetMm: 0,
    distortion: CARDBOARD.distortion,
    // Camera.
    cameraLabel: '',
    cameraFovDeg: 0,        // 0 = choose from the camera type
    zoom: 1,
    pictureSize: 0,
    // Motion sensors.
    latencyMs: 70,
    invertYaw: false,
    invertPitch: false,
    invertRoll: false,
    showReadout: false,
  };
}

function loadSettings() {
  const settings = defaultSettings();
  try {
    const saved = JSON.parse(localStorage.getItem(SETTINGS_KEY) || 'null');
    if (saved && typeof saved === 'object') {
      const sim = Object.assign(settings.sim, saved.sim || {});
      Object.assign(settings, saved, { sim });
    }
  } catch (e) { /* storage unavailable or corrupt: use the defaults */ }
  return settings;
}

function saveSettings() {
  try {
    localStorage.setItem(SETTINGS_KEY, JSON.stringify(settings));
  } catch (e) { /* private browsing: settings just won't be remembered */ }
}

const settings = loadSettings();

function getPath(path) {
  return path.split('.').reduce((o, k) => o[k], settings);
}

function setPath(path, value) {
  const keys = path.split('.');
  const last = keys.pop();
  keys.reduce((o, k) => o[k], settings)[last] = value;
}

// ---------------------------------------------------------------- state

const model = new OscillopsiaModel();
const sensorFrame = new SensorFrame();
const rot0 = new Float32Array(9);
const rot1 = new Float32Array(9);

const state = {
  started: false,
  layout: '',           // 'menu' (phone upright), 'panel' (computer, settings open) or 'viewer'
  panelOpen: true,
  sidewaysChecks: 0,
  problem: '',
  toast: '',
  toastUntil: 0,
  // camera
  stream: null,
  track: null,
  cameras: [],
  cameraReady: false,
  autoFovDeg: WIDE_FOV_DEG,
  newVideoFrame: false,
  cameraFrames: 0,
  cameraFps: 0,
  // motion
  motionSeen: false,
  motionRefused: false,
  lastMotionMs: 0,
  wasDemo: false,
  sumX: 0, sumY: 0, sumZ: 0, sumVertical: 0, motionCount: 0,
  head: { yaw: 0, pitch: 0, roll: 0, verticalAccel: 0 },
  // drawing
  renderScale: 1,
  screenFrames: 0,
  screenFps: 0,
  fpsClockMs: 0,
  slowSeconds: 0,
  geometry: null,
  lastTapMs: -1e9,
  effectBeforeTap: true,
};

// ---------------------------------------------------------------- drawing

const VERTEX_SHADER = `#version 300 es
in vec2 aCorner;
out vec2 vScreenUV;
void main() {
  vScreenUV = aCorner;
  gl_Position = vec4(aCorner * 2.0 - 1.0, 0.0, 1.0);
}`;

const FRAGMENT_SHADER = `#version 300 es
precision highp float;

uniform sampler2D uCamera;
uniform vec2 uScreen;        // drawing size in pixels
uniform vec4 uEyeCenters;    // xy = left lens centre, zw = right lens centre (screen uv)
uniform vec2 uTanPerUV;      // tangent of the viewing angle per unit of screen uv
uniform vec2 uDistortion;    // k1, k2 of the headset lens
uniform vec2 uCamScale;      // camera image uv per unit tangent
uniform vec3 uRot0[3];       // sampling rotation at one end of the smear (rows)
uniform vec3 uRot1[3];       // ...and at the other end
uniform float uSplit;        // 1 = one image per eye, 0 = single flat image

in vec2 vScreenUV;
out vec4 outColor;

vec2 cameraUV(vec3 dir) {
  // Pinhole projection onto the camera picture.
  vec2 t = dir.xy / max(dir.z, 0.05);
  return t * uCamScale + 0.5;
}

void main() {
  // Which eye is this pixel for, and where is it relative to that lens?
  float rightEye = step(0.5, vScreenUV.x) * uSplit;
  vec2 centre = mix(uEyeCenters.xy, uEyeCenters.zw, rightEye);
  vec2 p = (vScreenUV - centre) * uTanPerUV;

  // The lens magnifies more toward its edge, so a pixel further out is seen at a
  // steeper angle than its position alone suggests.
  float r2 = dot(p, p);
  p *= 1.0 + uDistortion.x * r2 + uDistortion.y * r2 * r2;

  // Direction this pixel is seen in (x right, y up, z forward), pushed off target by
  // the gaze error. Two rotations bracket the smear for this frame.
  vec3 d = vec3(p, 1.0);
  vec3 d0 = vec3(dot(uRot0[0], d), dot(uRot0[1], d), dot(uRot0[2], d));
  vec3 d1 = vec3(dot(uRot1[0], d), dot(uRot1[1], d), dot(uRot1[2], d));
  vec2 uv0 = cameraUV(d0);
  vec2 uv1 = cameraUV(d1);

  // A little per-pixel jitter turns banding in the smear into fine grain.
  vec2 px = vScreenUV * uScreen;
  float jitter = fract(52.9829189 * fract(dot(px, vec2(0.06711056, 0.00583715))));

  vec3 sum = vec3(0.0);
  for (int i = 0; i < ${BLUR_TAPS}; i++) {
    vec2 uv = mix(uv0, uv1, (float(i) + jitter) / ${BLUR_TAPS}.0);
    // Fade to black just inside the edge of what the camera can see.
    vec2 edge = min(uv, 1.0 - uv);
    float inside = clamp(min(edge.x, edge.y) * 60.0, 0.0, 1.0);
    sum += texture(uCamera, uv).rgb * inside;
  }
  outColor = vec4(sum / ${BLUR_TAPS}.0, 1.0);
}`;

let gl = null;
let uniforms = {};
let cameraTexture = null;
let textureSize = { w: 0, h: 0 };

function compileShader(type, source) {
  const shader = gl.createShader(type);
  gl.shaderSource(shader, source);
  gl.compileShader(shader);
  if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) {
    throw new Error(gl.getShaderInfoLog(shader));
  }
  return shader;
}

function setUpDrawing() {
  gl = canvas.getContext('webgl2', { alpha: false, antialias: false, powerPreference: 'high-performance' });
  if (!gl) {
    state.problem = 'This browser cannot draw the picture (WebGL 2 is missing). Update iOS and try again.';
    return;
  }
  const program = gl.createProgram();
  gl.attachShader(program, compileShader(gl.VERTEX_SHADER, VERTEX_SHADER));
  gl.attachShader(program, compileShader(gl.FRAGMENT_SHADER, FRAGMENT_SHADER));
  gl.linkProgram(program);
  if (!gl.getProgramParameter(program, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(program));
  gl.useProgram(program);

  const corners = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, corners);
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([0, 0, 1, 0, 0, 1, 1, 1]), gl.STATIC_DRAW);
  const location = gl.getAttribLocation(program, 'aCorner');
  gl.enableVertexAttribArray(location);
  gl.vertexAttribPointer(location, 2, gl.FLOAT, false, 0, 0);

  for (const name of ['uCamera', 'uScreen', 'uEyeCenters', 'uTanPerUV', 'uDistortion', 'uCamScale', 'uRot0', 'uRot1', 'uSplit']) {
    uniforms[name] = gl.getUniformLocation(program, name);
  }

  cameraTexture = gl.createTexture();
  gl.bindTexture(gl.TEXTURE_2D, cameraTexture);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
  gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
  uploadPicture(testPattern());
  gl.uniform1i(uniforms.uCamera, 0);
}

function uploadPicture(source) {
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, source);
  textureSize = {
    w: source.videoWidth || source.width,
    h: source.videoHeight || source.height,
  };
}

// Shown until the camera delivers a picture.
function testPattern() {
  const w = 640, h = 360, cell = 40;
  const c = document.createElement('canvas');
  c.width = w;
  c.height = h;
  const x = c.getContext('2d');
  for (let row = 0; row < h / cell; row++) {
    for (let col = 0; col < w / cell; col++) {
      x.fillStyle = (row + col) % 2 ? '#464646' : '#c8c8c8';
      x.fillRect(col * cell, row * cell, cell, cell);
    }
  }
  x.fillStyle = '#3c78dc';
  x.fillRect(0, 0, w, 16);                 // blue strip marks the top
  x.fillStyle = '#dc2828';
  x.fillRect(w / 2 - 2, 0, 4, h);
  x.fillRect(0, h / 2 - 2, w, 4);
  x.fillStyle = '#000';
  x.font = 'bold 28px sans-serif';
  x.textAlign = 'center';
  x.fillText('Waiting for the camera', w / 2, h / 2 - 16);
  return c;
}

// Physical size of the drawing area, needed to line the two images up with the lenses.
function screenMetrics() {
  const cssWidth = canvas.clientWidth || window.innerWidth;
  const cssHeight = canvas.clientHeight || window.innerHeight;
  if (!isPhone) {
    // On a computer: pretend to be a typical phone.
    return { widthMm: 145, heightMm: (145 * cssHeight) / cssWidth, centreUpMm: 0, measured: false };
  }
  // iPhones draw 3 pixels per point at 460 per inch, or 2 at 326.
  const dpr = window.devicePixelRatio || 1;
  let pointsPerInch = 160;
  if (/iPhone|iPod/.test(navigator.userAgent)) pointsPerInch = dpr >= 3 ? 460 / 3 : 326 / 2;
  const pointsPerMm = pointsPerInch / 25.4;
  // In Safari the address bar takes a strip off the top, so the middle of the page
  // sits a little below the middle of the glass. Lenses line up with the glass.
  const screenShort = Math.min(window.screen.width, window.screen.height);
  const centreUpPoints = state.layout === 'viewer' ? Math.max(0, (screenShort - cssHeight) / 2) : 0;
  return {
    widthMm: cssWidth / pointsPerMm,
    heightMm: cssHeight / pointsPerMm,
    centreUpMm: centreUpPoints / pointsPerMm,
    measured: true,
  };
}

function resizeCanvas() {
  const dpr = Math.min(window.devicePixelRatio || 1, 3) * state.renderScale;
  const w = Math.max(1, Math.round((canvas.clientWidth || window.innerWidth) * dpr));
  const h = Math.max(1, Math.round((canvas.clientHeight || window.innerHeight) * dpr));
  if (canvas.width !== w || canvas.height !== h) {
    canvas.width = w;
    canvas.height = h;
  }
}

function draw() {
  if (!gl) return;
  resizeCanvas();

  if (state.cameraReady && video.readyState >= 2 && (state.newVideoFrame || !video.requestVideoFrameCallback)) {
    uploadPicture(video);
    state.newVideoFrame = false;
  }

  const metrics = screenMetrics();
  const geometry = computeGeometry({
    screenWidthMm: metrics.widthMm,
    screenHeightMm: metrics.heightMm,
    centreUpMm: metrics.centreUpMm,
    // The small preview above the phone's settings is always a single image.
    split: settings.splitScreen && state.layout !== 'menu',
    lensSeparationMm: settings.lensSeparationMm,
    lensFocalMm: settings.lensFocalMm,
    verticalOffsetMm: settings.verticalOffsetMm,
    distortion: settings.distortion,
    cameraFovDeg: settings.cameraFovDeg > 0 ? settings.cameraFovDeg : state.autoFovDeg,
    cameraWidthPx: textureSize.w,
    cameraHeightPx: textureSize.h,
    zoom: settings.zoom,
  });
  state.geometry = geometry;

  gl.viewport(0, 0, canvas.width, canvas.height);
  gl.uniform2f(uniforms.uScreen, canvas.width, canvas.height);
  gl.uniform4fv(uniforms.uEyeCenters, geometry.eyeCenters);
  gl.uniform2fv(uniforms.uTanPerUV, geometry.tanPerUV);
  gl.uniform2fv(uniforms.uDistortion, geometry.distortion);
  gl.uniform2fv(uniforms.uCamScale, geometry.camScale);
  gl.uniform3fv(uniforms.uRot0, rot0);
  gl.uniform3fv(uniforms.uRot1, rot1);
  gl.uniform1f(uniforms.uSplit, geometry.split ? 1 : 0);
  gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
}

// ---------------------------------------------------------------- camera

function cameraScore(label) {
  const name = (label || '').toLowerCase();
  if (/front|user|selfie|facetime|truedepth/.test(name)) return -10;
  let score = 0;
  if (name.includes('ultra')) score += 4;
  if (/dual|triple/.test(name)) score -= 3;
  if (name.includes('tele')) score -= 5;
  return score;
}

function isUltraWide(label) {
  const name = (label || '').toLowerCase();
  return name.includes('ultra') && !/dual|triple/.test(name);
}

function stopCamera() {
  state.cameraReady = false;
  if (state.stream) state.stream.getTracks().forEach((t) => t.stop());
  state.stream = null;
  state.track = null;
}

async function startCamera(deviceId) {
  stopCamera();
  const size = PICTURE_SIZES[settings.pictureSize] || PICTURE_SIZES[0];
  // 60 pictures a second if the camera can: a slow camera adds lag.
  const wanted = { width: { ideal: size.w }, height: { ideal: size.h }, frameRate: { ideal: 60 } };
  if (deviceId) wanted.deviceId = { exact: deviceId };
  else wanted.facingMode = { ideal: 'environment' };

  state.stream = await navigator.mediaDevices.getUserMedia({ video: wanted, audio: false });
  state.track = state.stream.getVideoTracks()[0];
  state.autoFovDeg = isUltraWide(state.track.label) ? ULTRA_WIDE_FOV_DEG : WIDE_FOV_DEG;
  video.srcObject = state.stream;
  await video.play();
  state.cameraReady = true;
  if (video.requestVideoFrameCallback) {
    const onFrame = () => {
      state.newVideoFrame = true;
      state.cameraFrames++;
      if (video.srcObject === state.stream) video.requestVideoFrameCallback(onFrame);
    };
    video.requestVideoFrameCallback(onFrame);
  }
}

// Opens the rear camera, then switches to the ultra-wide one if the phone has it:
// it is the only camera that comes close to filling a headset's field of view.
// (Camera names are only readable once permission has been given.)
async function openBestCamera() {
  if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
    state.problem = 'This page cannot reach the camera. Open it in Safari over a secure (https) link.';
    return;
  }
  try {
    await startCamera(null);
    const devices = await navigator.mediaDevices.enumerateDevices();
    state.cameras = devices.filter((d) => d.kind === 'videoinput');

    let choice = state.cameras.find((d) => d.label && d.label === settings.cameraLabel);
    if (!choice) {
      let best = -Infinity;
      for (const d of state.cameras) {
        const score = cameraScore(d.label);
        if (score > best) {
          best = score;
          choice = d;
        }
      }
    }
    const current = state.track.getSettings().deviceId;
    if (choice && choice.deviceId && choice.deviceId !== current && cameraScore(choice.label) > cameraScore(state.track.label)) {
      try {
        await startCamera(choice.deviceId);
      } catch (e) {
        await startCamera(null);    // that camera would not open: stay with the default
      }
    }
    if (state.problem.startsWith('Camera')) state.problem = '';
  } catch (e) {
    stopCamera();
    state.problem = e && e.name === 'NotAllowedError'
      ? 'Camera access was refused. Allow it for this site in Settings > Safari > Camera, then reload.'
      : 'Camera could not be started (' + (e && e.name ? e.name : 'unknown error') + ').';
  }
}

// Changing camera takes a moment. Run such changes one at a time, so that quick
// presses cannot overlap and leave a camera running that nothing is showing.
let cameraJobs = Promise.resolve();

function queueCamera(job) {
  cameraJobs = cameraJobs.then(job).catch(() => {});
  return cameraJobs;
}

function nextCamera() {
  if (!state.started) return start();
  return queueCamera(async () => {
    if (!state.cameras.length || !state.track) return;
    const current = state.track.getSettings().deviceId;
    const index = state.cameras.findIndex((d) => d.deviceId === current);
    const next = state.cameras[(index + 1) % state.cameras.length];
    try {
      await startCamera(next.deviceId);
      settings.cameraLabel = state.track.label;
      saveSettings();
    } catch (e) {
      await openBestCamera();
    }
  });
}

function nextPictureSize() {
  if (!state.started) return start();
  return queueCamera(async () => {
    if (!state.track) return;
    settings.pictureSize = (settings.pictureSize + 1) % PICTURE_SIZES.length;
    saveSettings();
    const current = state.track.getSettings().deviceId;
    try {
      await startCamera(current || null);
    } catch (e) {
      settings.pictureSize = 0;
      await openBestCamera();
    }
  });
}

// ---------------------------------------------------------------- motion sensors

// Safari is the only browser that asks permission this way, and it also reports motion
// with its own conventions, so this doubles as "are we on an iPhone".
const safariMotion = typeof DeviceMotionEvent !== 'undefined'
  && typeof DeviceMotionEvent.requestPermission === 'function';

function onMotion(event) {
  const rate = event.rotationRate;
  if (!rate || rate.alpha === null || rate.alpha === undefined) return;

  // Rotation rate about the phone's x (right edge), y (top) and z (out of screen)
  // axes, in degrees per second. Safari hands them over as alpha, beta, gamma in
  // that order; the web standard used elsewhere has alpha = z, beta = x, gamma = y.
  let wx, wy, wz;
  if (safariMotion) {
    wx = rate.alpha; wy = rate.beta; wz = rate.gamma;
  } else {
    wx = rate.beta; wy = rate.gamma; wz = rate.alpha;
  }

  let vertical = 0;
  const total = event.accelerationIncludingGravity;
  const own = event.acceleration;
  if (total && total.x !== null && own && own.x !== null) {
    // Direction gravity pulls. Safari reports acceleration with the opposite sign to
    // the standard, for both the gravity part and the phone's own movement.
    const sign = safariMotion ? 1 : -1;
    let gx = sign * (total.x - own.x), gy = sign * (total.y - own.y), gz = sign * (total.z - own.z);
    const g = Math.hypot(gx, gy, gz);
    if (g > 1) {
      gx /= g; gy /= g; gz /= g;
      sensorFrame.updateFromGravity(gx, gy);
      // Upward acceleration of the phone, in m/s^2.
      vertical = sign * (own.x * gx + own.y * gy + own.z * gz);
    }
  }

  state.sumX += wx;
  state.sumY += wy;
  state.sumZ += wz;
  state.sumVertical += vertical;
  state.motionCount++;
  state.motionSeen = true;
  state.lastMotionMs = performance.now();
}

async function startMotion() {
  if (typeof DeviceMotionEvent === 'undefined') return;
  if (safariMotion) {
    try {
      const answer = await DeviceMotionEvent.requestPermission();
      if (answer !== 'granted') {
        state.motionRefused = true;
        state.problem = 'Motion access was refused, so the picture cannot react to your head. '
          + 'Close this tab, open the page again and choose Allow.';
        return;
      }
    } catch (e) {
      state.motionRefused = true;
      return;
    }
  }
  window.addEventListener('devicemotion', onMotion);
}

// Head movement for this frame. Returns false when it is the canned demo.
function readHead(nowMs) {
  // A computer has no motion sensors, so previewing there always uses the demo.
  const computer = !state.motionSeen && !isPhone;
  const demo = settings.demoMotion || computer;
  if (demo !== state.wasDemo) {
    model.reset();      // don't carry demo movement over into real movement, or back
    state.wasDemo = demo;
  }
  if (demo) {
    state.head = demoMotion(nowMs / 1000);
    return false;
  }
  if (state.motionCount > 0) {
    const n = state.motionCount;
    const head = sensorFrame.toHead(state.sumX / n, state.sumY / n, state.sumZ / n);
    head.verticalAccel = state.sumVertical / n;
    if (settings.invertYaw) head.yaw = -head.yaw;
    if (settings.invertPitch) head.pitch = -head.pitch;
    if (settings.invertRoll) head.roll = -head.roll;
    state.head = head;
    state.sumX = state.sumY = state.sumZ = state.sumVertical = 0;
    state.motionCount = 0;
  } else if (nowMs - state.lastMotionMs > 150) {
    state.head = { yaw: 0, pitch: 0, roll: 0, verticalAccel: 0 };
  }
  return true;
}

// ---------------------------------------------------------------- frame loop

let lastFrameMs = 0;

function frame(nowMs) {
  requestAnimationFrame(frame);
  const dt = lastFrameMs ? (nowMs - lastFrameMs) / 1000 : 0;
  lastFrameMs = nowMs;

  const real = readHead(nowMs);
  const head = state.head;
  if (settings.effectOn) {
    model.step(settings.sim, dt, head.yaw, head.pitch, head.roll, head.verticalAccel);
  } else {
    model.reset();
  }

  // The camera picture is always slightly old, which on its own makes the world lag
  // behind a head turn. Shifting by "speed x delay" cancels most of that, so the only
  // instability left is the simulated one.
  const delay = real ? clamp(settings.latencyMs, 0, 250) / 1000 : 0;
  const lag = (rate) => clamp(rate * delay, -MAX_LATENCY_SHIFT_DEG, MAX_LATENCY_SHIFT_DEG);
  const yaw = model.yaw + lag(head.yaw);
  const pitch = model.pitch + lag(head.pitch);
  const roll = model.roll + lag(head.roll);
  samplingRotation(yaw - model.blurYaw / 2, pitch - model.blurPitch / 2, roll - model.blurRoll / 2, rot0);
  samplingRotation(yaw + model.blurYaw / 2, pitch + model.blurPitch / 2, roll + model.blurRoll / 2, rot1);

  draw();
  countFrames(nowMs);
  updateOverlays(nowMs);
}

function countFrames(nowMs) {
  state.screenFrames++;
  if (!state.fpsClockMs) state.fpsClockMs = nowMs;
  const elapsed = nowMs - state.fpsClockMs;
  if (elapsed < 1000) return;
  state.screenFps = (state.screenFrames * 1000) / elapsed;
  state.cameraFps = (state.cameraFrames * 1000) / elapsed;
  state.screenFrames = 0;
  state.cameraFrames = 0;
  state.fpsClockMs = nowMs;

  // If the phone cannot keep up, draw fewer pixels rather than stutter.
  state.slowSeconds = state.screenFps < 45 && !document.hidden ? state.slowSeconds + 1 : 0;
  if (state.slowSeconds >= 3 && state.renderScale > 0.5) {
    state.renderScale = Math.max(0.5, state.renderScale * 0.8);
    state.slowSeconds = 0;
  }
}

// ---------------------------------------------------------------- layout and overlays

function showToast(text, seconds) {
  state.toast = text;
  state.toastUntil = performance.now() + seconds * 1000;
}

function readoutText() {
  const cameraLine = state.cameraReady
    ? `camera ${video.videoWidth}×${video.videoHeight} at ${state.cameraFps.toFixed(0)} fps`
    : 'camera not running';
  const motionLine = state.motionSeen && !settings.demoMotion
    ? `sensors live, up = (${sensorFrame.upX}, ${sensorFrame.upY})`
    : 'demo movement';
  const h = state.head;
  return `${cameraLine}   screen ${state.screenFps.toFixed(0)} fps\n${motionLine}\n`
    + `head  right ${h.yaw.toFixed(0)}  up ${h.pitch.toFixed(0)}  tilt ${h.roll.toFixed(0)}  °/s\n`
    + `image offset ${model.yaw.toFixed(1)} / ${model.pitch.toFixed(1)}°   slip ${model.slipDegPerSec.toFixed(0)} °/s   jumps ${model.saccadeCount}`;
}

// On a phone: upright shows the settings with a small live picture above them, and
// sideways is the headset view. On a computer the settings panel opens and closes.
function wantedLayout() {
  if (isPhone) return window.innerHeight > window.innerWidth ? 'menu' : 'viewer';
  return state.panelOpen ? 'panel' : 'viewer';
}

function applyLayout() {
  const layout = wantedLayout();
  if (layout === state.layout) return;
  const previous = state.layout;
  state.layout = layout;
  document.body.dataset.layout = layout;
  panel.hidden = layout === 'viewer';

  if (layout === 'viewer') {
    closeHelp();
    state.lastTapMs = -1e9;
    saveSettings();
    if (state.started) {
      showToast(isPhone
        ? 'Tap: simulation on / off\nTurn the phone upright for settings'
        : 'Click: simulation on / off\nDouble-click: settings', 5);
    }
  } else {
    if (previous === 'viewer') {
      // The tap or turn that brought the settings up must not also press a control.
      panel.style.pointerEvents = 'none';
      setTimeout(() => { panel.style.pointerEvents = ''; }, 350);
    }
    refreshControls();
  }
}

let lastOverlayMs = 0;

function updateOverlays(nowMs) {
  applyLayout();
  if (nowMs - lastOverlayMs < 200) return;
  lastOverlayMs = nowMs;

  $('problem').textContent = state.problem;

  // Messages in the headset view, repeated in front of each eye.
  let text = '';
  if (state.layout === 'viewer') {
    if (state.problem) text = state.problem;
    else if (isPhone && !state.started) text = 'Tap to turn on the camera and motion';
    else if (nowMs < state.toastUntil) text = state.toast;
    if (settings.showReadout) text = text ? text + '\n' + readoutText() : readoutText();
  }
  const left = $('hudLeft'), right = $('hudRight');
  const centres = state.geometry ? state.geometry.eyeCenters : [0.5, 0.5, 0.5, 0.5];
  left.hidden = !text;
  right.hidden = !text || !settings.splitScreen;
  left.textContent = right.textContent = text;
  left.style.left = (settings.splitScreen ? centres[0] : 0.5) * 100 + '%';
  right.style.left = centres[2] * 100 + '%';

  if (state.layout === 'viewer') return;

  $('enableBox').hidden = !isPhone || state.started;
  $('screenInfo').textContent = isPhone
    ? `Lens settings assume the screen is ${((Math.max(window.innerWidth, window.innerHeight) * screenMetrics().widthMm) / canvas.clientWidth).toFixed(0)} mm long.`
    : '';
  $('cameraInfo').textContent = state.cameraReady && state.track
    ? `${state.track.label || 'Camera'} · ${video.videoWidth}×${video.videoHeight} · ${state.cameraFps.toFixed(0)} fps. `
      + 'If the picture looks zoomed in, press Next camera until it is wide.'
    : state.started ? 'Camera not running' : 'Camera is off';

  // Phone lying on its side while the page still thinks it is upright: the iPhone's
  // rotation lock is on, and the headset view can never appear until it is turned off.
  const sideways = state.layout === 'menu' && state.motionSeen && sensorFrame.upX !== 0;
  state.sidewaysChecks = sideways ? state.sidewaysChecks + 1 : 0;
  $('lockHint').hidden = state.sidewaysChecks < 8;
}

// Turns on the motion sensors and the camera. Has to follow a tap: Safari only lets a
// page ask for motion access straight after one.
async function start() {
  if (state.started) return;
  state.started = true;
  await startMotion();
  await queueCamera(openBestCamera);
  keepScreenOn();
}

// Where the browser allows a page to take over the whole screen, do so. Safari on the
// iPhone does not; there the way to lose the address bar is to add the page to the
// Home Screen, which setUpControls() points out.
function goFullScreen() {
  const page = document.documentElement;
  const request = page.requestFullscreen || page.webkitRequestFullscreen;
  if (!request || document.fullscreenElement || document.webkitFullscreenElement) return;
  try {
    const result = request.call(page);
    if (result && result.catch) result.catch(() => {});
  } catch (e) { /* refused: carry on with the bars showing */ }
}

// The START button on a computer.
function closePanel() {
  goFullScreen();     // must happen straight after the click, before anything is awaited
  state.panelOpen = false;
  applyLayout();
  start();
}

// In the headset view one tap switches the simulation on or off for comparison (the
// button on a Cardboard viewer counts as a tap). On a computer a double click brings
// the settings back; on a phone, turning it upright does.
function onTap() {
  if (state.layout !== 'viewer') return;
  if (!state.started) {
    start();
    return;
  }
  const now = performance.now();
  if (!isPhone && now - state.lastTapMs < DOUBLE_TAP_MS) {
    settings.effectOn = state.effectBeforeTap;
    state.lastTapMs = -1e9;
    state.panelOpen = true;
    applyLayout();
    return;
  }
  state.lastTapMs = now;
  state.effectBeforeTap = settings.effectOn;
  settings.effectOn = !settings.effectOn;
  showToast(settings.effectOn ? 'Simulation ON' : 'Simulation OFF', 1.5);
}

let wakeLock = null;

async function keepScreenOn() {
  try {
    if (navigator.wakeLock) wakeLock = await navigator.wakeLock.request('screen');
  } catch (e) { /* not supported or refused: the running camera usually keeps the screen on */ }
}

// ---------------------------------------------------------------- controls

const refreshers = [];

function refreshControls() {
  refreshers.forEach((refresh) => refresh());
}

// Turns the name of a setting into something to tap for a short explanation.
function buildHelp(label) {
  const key = label.dataset.help;
  if (!HELP[key]) return;
  const title = label.textContent.trim();
  const link = document.createElement('button');
  link.type = 'button';
  link.className = 'helpLink';
  link.setAttribute('aria-label', title + ': what does this do?');
  const mark = document.createElement('span');
  mark.className = 'q';
  mark.textContent = '?';
  link.append(title, mark);
  label.replaceChildren(link);
  link.addEventListener('click', () => openHelp(title, HELP[key], link));
}

let helpOpener = null;

function openHelp(title, text, opener) {
  helpOpener = opener;
  $('helpTitle').textContent = title;
  $('helpText').replaceChildren(...text.split(/\n\s*\n/).map((paragraph) => {
    const p = document.createElement('p');
    p.textContent = paragraph.trim();
    return p;
  }));
  $('help').hidden = false;
  $('helpCard').scrollTop = 0;
  $('helpClose').focus({ preventScroll: true });
}

function closeHelp() {
  if ($('help').hidden) return;
  $('help').hidden = true;
  if (helpOpener && state.layout !== 'viewer') helpOpener.focus({ preventScroll: true });
  helpOpener = null;
}

function buildSlider(row) {
  const path = row.dataset.slider;
  const label = row.querySelector('label');
  label.dataset.help = path;
  const min = Number(row.dataset.min), max = Number(row.dataset.max), step = Number(row.dataset.step);
  const scale = Number(row.dataset.scale || 1);
  const digits = Number(row.dataset.digits || 0);
  const unit = row.dataset.unit || '';
  const auto = row.dataset.auto === '1';     // 0 means "choose for me"

  const minus = document.createElement('button');
  minus.className = 'step';
  minus.textContent = '−';
  const range = document.createElement('input');
  range.type = 'range';
  range.min = min;
  range.max = max;
  range.step = step;
  range.setAttribute('aria-label', label.textContent.trim());
  const plus = document.createElement('button');
  plus.className = 'step';
  plus.textContent = '+';
  const output = document.createElement('output');
  row.append(minus, range, plus, output);

  const shown = () => {
    const stored = getPath(path);
    return auto && !(stored > 0) ? state.autoFovDeg : stored * scale;
  };
  const refresh = () => {
    const value = shown();
    range.value = value;
    const isAuto = auto && !(getPath(path) > 0);
    output.textContent = value.toFixed(digits) + (isAuto ? unit + ' auto' : unit);
  };
  const set = (value) => {
    setPath(path, clamp(value, min, max) / scale);
    refreshControls();    // all of them: a preset button may no longer be the one in use
    saveSettings();
  };
  range.addEventListener('input', () => set(Number(range.value)));
  minus.addEventListener('click', () => set(shown() - step));
  plus.addEventListener('click', () => set(shown() + step));

  if (auto) {
    const reset = document.createElement('button');
    reset.textContent = 'Auto';
    reset.style.flex = '0 0 auto';
    reset.addEventListener('click', () => {
      setPath(path, 0);
      refresh();
      saveSettings();
    });
    row.append(reset);
  }
  refreshers.push(refresh);
}

function buildToggle(button) {
  const path = button.dataset.toggle;
  const refresh = () => {
    const on = !!getPath(path);
    button.classList.toggle('on', on);
    button.setAttribute('aria-pressed', on);
    button.textContent = on ? button.dataset.on : button.dataset.off;
  };
  button.addEventListener('click', () => {
    setPath(path, !getPath(path));
    refresh();
    saveSettings();
  });
  refreshers.push(refresh);
}

function setUpControls() {
  document.querySelectorAll('[data-slider]').forEach(buildSlider);
  document.querySelectorAll('[data-toggle]').forEach(buildToggle);
  document.querySelectorAll('[data-help]').forEach(buildHelp);

  // The preset in use is highlighted; none is when the slider sits between them.
  document.querySelectorAll('[data-preset]').forEach((button) => {
    const gain = Number(button.dataset.preset);
    button.addEventListener('click', () => {
      settings.sim.vorGain = gain;
      settings.effectOn = true;
      refreshControls();
      saveSettings();
    });
    refreshers.push(() => {
      const chosen = Math.abs(settings.sim.vorGain - gain) < 0.001;
      button.classList.toggle('on', chosen);
      button.setAttribute('aria-pressed', chosen);
    });
  });

  $('helpClose').addEventListener('click', closeHelp);
  $('help').addEventListener('click', (event) => {
    if (event.target === $('help')) closeHelp();
  });
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape') closeHelp();
  });

  const tabButtons = document.querySelectorAll('[data-tab]');
  tabButtons.forEach((button) => {
    button.addEventListener('click', () => {
      tabButtons.forEach((b) => b.classList.toggle('on', b === button));
      document.querySelectorAll('.tab').forEach((tab) => {
        tab.hidden = tab.id !== 'tab-' + button.dataset.tab;
      });
      refreshControls();
    });
  });

  $('cardboard').addEventListener('click', () => {
    Object.assign(settings, CARDBOARD, { splitScreen: true, verticalOffsetMm: 0 });
    refreshControls();
    saveSettings();
  });
  $('start').addEventListener('click', closePanel);
  $('enable').addEventListener('click', start);
  $('nextCamera').addEventListener('click', nextCamera);
  $('nextSize').addEventListener('click', nextPictureSize);
  canvas.addEventListener('click', onTap);

  // Coming back from the home screen: the camera and the screen lock need restarting.
  document.addEventListener('visibilitychange', async () => {
    if (document.hidden) {
      saveSettings();
      return;
    }
    lastFrameMs = 0;
    if (!state.started) return;
    keepScreenOn();
    if (!state.track || state.track.readyState !== 'live') await queueCamera(openBestCamera);
    else video.play().catch(() => {});
  });

  // In Safari on an iPhone (rather than opened from the Home Screen) the address bar
  // cannot be hidden by the page, so say how to get rid of it.
  $('installTip').hidden = navigator.standalone !== false;

  applyLayout();
  refreshControls();
}

// ---------------------------------------------------------------- start

try {
  setUpDrawing();
} catch (e) {
  state.problem = 'The picture could not be set up: ' + e.message;
}
setUpControls();
requestAnimationFrame(frame);

// For checking the app from a test script or the browser console.
window.oscillopsia = { settings, state, model, sensorFrame };
