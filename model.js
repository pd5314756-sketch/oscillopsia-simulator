// Oscillopsia model for bilateral vestibular loss. No browser dependencies, so it
// can be tested on its own.
//
// With a working vestibulo-ocular reflex (VOR) the eyes counter-rotate against every
// head movement, so the world stays still on the retina. With bilateral vestibular
// loss the eyes are dragged along with the head and the world appears to move the
// opposite way. What is left to stabilise vision is slow (visual pursuit) or late
// (catch-up saccades), so:
//   - slow head movements still look steady,
//   - quick ones smear the image (retinal slip),
//   - and the eye then jumps back onto its target (the "jerk").
//
// The model tracks the gaze error: how far the eyes have been dragged off target.
// The app shows a healthy-eyed viewer the camera image rotated by that error.
//
// Sign convention for all angles and rates, as seen by the wearer:
//   yaw   + = head turns right
//   pitch + = head tips up
//   roll  + = head tilts clockwise (right ear down)

const RAD2DEG = 180 / Math.PI;
const TWO_PI = 2 * Math.PI;
const MAX_STEP = 0.05;
const BOUNCE_HIGH_PASS_HZ = 0.5;
const BLUR_SMOOTHING_SEC = 0.025;

const clamp = (v, lo, hi) => (v < lo ? lo : v > hi ? hi : v);
const finite = (v) => (Number.isFinite(v) ? v : 0);

export function defaultParams() {
  return {
    vorGain: 0.1,               // fraction of the normal reflex that remains (1 = healthy)
    rollWeight: 0.5,            // torsional slip is far less visible than the other two
    pursuitCutoffHz: 1.0,       // vision alone holds the image steady below about this...
    pursuitMaxDegPerSec: 30,    // ...and cannot follow faster than this
    saccades: true,             // catch-up eye movements
    saccadeThresholdDeg: 2.5,
    saccadeLatencySec: 0.13,
    saccadeDurationSec: 0.05,
    saccadeRefractorySec: 0.18,
    saccadeAccuracy: 0.9,
    maxErrorDeg: 10,            // the image cannot be pushed further than this
    stepBounce: 1,              // vertical bobbing of the head while walking...
    viewingDistanceM: 2,        // ...shown for a target this far away
    blurPersistenceSec: 0.04,   // smear length = slip speed x this time
    maxBlurDeg: 6,
  };
}

export class OscillopsiaModel {
  constructor() {
    this.saccadeCount = 0;
    this.reset();
  }

  reset() {
    this.errYaw = this.errPitch = this.errRoll = 0;
    this.slipYaw = this.slipPitch = this.slipRoll = 0;
    this.phase = 'idle';
    this.overThresholdTime = this.phaseTimeLeft = 0;
    this.saccadeYaw = this.saccadePitch = 0;
    this.accelMean = this.bounceVel = this.bouncePos = 0;
    // Outputs: rotate the camera sampling direction by these angles (degrees)...
    this.yaw = this.pitch = this.roll = 0;
    // ...and smear across this much, centred on them.
    this.blurYaw = this.blurPitch = this.blurRoll = 0;
    this.slipDegPerSec = 0;
  }

  // Rates in degrees per second, verticalAccel in m/s^2 (up positive, gravity removed).
  step(p, dt, yawRate, pitchRate, rollRate, verticalAccel) {
    if (!(dt > 0)) return;
    if (dt > MAX_STEP) dt = MAX_STEP;
    yawRate = finite(yawRate);
    pitchRate = finite(pitchRate);
    rollRate = finite(rollRate);
    verticalAccel = finite(verticalAccel);

    const loss = 1 - clamp(p.vorGain, 0, 1);

    // Head movement the reflex fails to cancel.
    const driveYaw = loss * yawRate;
    const drivePitch = loss * pitchRate;
    const driveRoll = loss * p.rollWeight * rollRate;

    // Pursuit pulls the eye back toward the target, but only slowly.
    const k = TWO_PI * clamp(p.pursuitCutoffHz, 0.05, 3);
    const pursuitMax = Math.max(0, p.pursuitMaxDegPerSec);
    let pursuitYaw = k * this.errYaw;
    let pursuitPitch = k * this.errPitch;
    const pursuitMag = Math.hypot(pursuitYaw, pursuitPitch);
    if (pursuitMag > pursuitMax) {
      const s = pursuitMax / pursuitMag;
      pursuitYaw *= s;
      pursuitPitch *= s;
    }
    const pursuitRoll = clamp(k * this.errRoll, -pursuitMax, pursuitMax);

    // What is left is the speed the image slides across the retina.
    const vYaw = driveYaw - pursuitYaw;
    const vPitch = drivePitch - pursuitPitch;
    const vRoll = driveRoll - pursuitRoll;
    this.errYaw += vYaw * dt;
    this.errPitch += vPitch * dt;
    this.errRoll += vRoll * dt;

    this.stepSaccade(p, dt);

    // Past the limit the image just holds; the smear carries the rest.
    const maxErr = Math.max(0.1, p.maxErrorDeg);
    const mag = Math.hypot(this.errYaw, this.errPitch);
    if (mag > maxErr) {
      const s = maxErr / mag;
      this.errYaw *= s;
      this.errPitch *= s;
    }
    this.errRoll = clamp(this.errRoll, -maxErr * 0.5, maxErr * 0.5);

    // Vertical bobbing: acceleration -> displacement, with slow drift filtered out.
    this.accelMean += (verticalAccel - this.accelMean) * (1 - Math.exp(-dt / 1.0));
    const accel = verticalAccel - this.accelMean;
    const leak = TWO_PI * BOUNCE_HIGH_PASS_HZ;
    this.bounceVel += (accel - leak * this.bounceVel) * dt;
    const bouncePosRate = this.bounceVel - leak * this.bouncePos;
    this.bouncePos = clamp(this.bouncePos + bouncePosRate * dt, -0.1, 0.1);
    const distance = Math.max(0.3, p.viewingDistanceM);
    const bounceScale = (loss * Math.max(0, p.stepBounce) * RAD2DEG) / distance;
    // Head moves up -> line of sight ends up above the target, same as tipping up.
    const bounceDeg = bounceScale * this.bouncePos;
    const bounceDegPerSec = bounceScale * bouncePosRate;

    // Smear follows the slip speed (not the saccade: vision is suppressed during those).
    const a = 1 - Math.exp(-dt / BLUR_SMOOTHING_SEC);
    this.slipYaw += (vYaw - this.slipYaw) * a;
    this.slipPitch += (vPitch + bounceDegPerSec - this.slipPitch) * a;
    this.slipRoll += (vRoll - this.slipRoll) * a;
    this.slipDegPerSec = Math.hypot(this.slipYaw, this.slipPitch);

    const persistence = Math.max(0, p.blurPersistenceSec);
    let blurYaw = this.slipYaw * persistence;
    let blurPitch = this.slipPitch * persistence;
    const blurRoll = this.slipRoll * persistence;
    const maxBlur = Math.max(0, p.maxBlurDeg);
    const blurMag = Math.hypot(blurYaw, blurPitch);
    if (blurMag > maxBlur && blurMag > 0) {
      const s = maxBlur / blurMag;
      blurYaw *= s;
      blurPitch *= s;
    }
    this.blurYaw = blurYaw;
    this.blurPitch = blurPitch;
    this.blurRoll = clamp(blurRoll, -maxBlur, maxBlur);

    this.yaw = this.errYaw;
    this.pitch = this.errPitch + bounceDeg;
    this.roll = this.errRoll;
  }

  stepSaccade(p, dt) {
    if (!p.saccades) {
      this.phase = 'idle';
      this.overThresholdTime = 0;
      return;
    }
    if (this.phase === 'idle') {
      if (Math.hypot(this.errYaw, this.errPitch) > p.saccadeThresholdDeg) {
        this.overThresholdTime += dt;
        if (this.overThresholdTime >= p.saccadeLatencySec) {
          const accuracy = clamp(p.saccadeAccuracy, 0, 1);
          this.saccadeYaw = this.errYaw * accuracy;
          this.saccadePitch = this.errPitch * accuracy;
          this.phaseTimeLeft = Math.max(0.001, p.saccadeDurationSec);
          this.phase = 'saccade';
          this.saccadeCount++;
        }
      } else {
        this.overThresholdTime = 0;
      }
    } else if (this.phase === 'saccade') {
      const duration = Math.max(0.001, p.saccadeDurationSec);
      const part = Math.min(dt, this.phaseTimeLeft) / duration;
      this.errYaw -= this.saccadeYaw * part;
      this.errPitch -= this.saccadePitch * part;
      this.phaseTimeLeft -= dt;
      if (this.phaseTimeLeft <= 0) {
        this.phase = 'refractory';
        this.phaseTimeLeft = p.saccadeRefractorySec;
      }
    } else {
      this.phaseTimeLeft -= dt;
      if (this.phaseTimeLeft <= 0) {
        this.phase = 'idle';
        this.overThresholdTime = 0;
      }
    }
  }
}

// Rotation applied to a view direction (x right, y up, z forward) to get the direction
// to sample from the camera. Row-major 3x3 written into `m`.
// Positive yaw samples further right, which makes the scene slide left.
export function samplingRotation(yawDeg, pitchDeg, rollDeg, m) {
  const y = yawDeg / RAD2DEG, x = pitchDeg / RAD2DEG, z = rollDeg / RAD2DEG;
  const cy = Math.cos(y), sy = Math.sin(y);
  const cx = Math.cos(x), sx = Math.sin(x);
  const cz = Math.cos(z), sz = Math.sin(z);
  m[0] = cy * cz + sy * sx * sz;
  m[1] = cy * sz - sy * sx * cz;
  m[2] = sy * cx;
  m[3] = -cx * sz;
  m[4] = cx * cz;
  m[5] = sx;
  m[6] = -sy * cz + cy * sx * sz;
  m[7] = -sy * sz - cy * sx * cz;
  m[8] = cy * cx;
  return m;
}

// Turns raw phone gyro readings into head movement.
//
// The phone reports rotation about its own axes: x toward its right edge, y toward
// its top, z out of the screen. In the headset the phone lies on its side, so this
// works out which way is up from gravity: while worn, gravity points down the screen.
export class SensorFrame {
  constructor() {
    // Screen-up expressed in the phone's x/y axes.
    this.upX = 0;
    this.upY = 1;
  }

  // gx, gy: the direction gravity pulls, as a unit vector's x and y.
  updateFromGravity(gx, gy) {
    const ax = Math.abs(gx), ay = Math.abs(gy);
    // Looking steeply up or down, or lying flat: keep the last answer.
    if (Math.max(ax, ay) < 0.6) return;
    if (ay >= 2 * ax) {
      this.upX = 0;
      this.upY = gy < 0 ? 1 : -1;
    } else if (ax >= 2 * ay) {
      this.upX = gx < 0 ? 1 : -1;
      this.upY = 0;
    }
  }

  // wx, wy, wz: rotation rate about the phone's axes (right-hand rule).
  toHead(wx, wy, wz) {
    const rightX = this.upY, rightY = -this.upX;
    const aboutRight = wx * rightX + wy * rightY;
    const aboutUp = wx * this.upX + wy * this.upY;
    // The camera looks along -z:
    return { yaw: -aboutUp, pitch: aboutRight, roll: -wz };
  }
}

// Canned head movement (walking plus an occasional head turn) for trying the effect
// with the phone held in the hand.
export function demoMotion(t) {
  const step = TWO_PI * 1.9;      // steps per second
  const stride = step * 0.5;
  // Rates are the derivatives of small head angles (degrees).
  const pitch = 1.5 * step * Math.cos(step * t) + 0.4 * 2 * step * Math.cos(2 * step * t + 0.7);
  let yaw = 1.2 * stride * Math.cos(stride * t);
  const roll = 1.0 * stride * Math.cos(stride * t + 1.0);
  // About 2 cm of vertical head travel per step.
  const verticalAccel = -0.02 * step * step * Math.sin(step * t + 0.5);
  // A quick look to one side, then back, every five seconds.
  const cycle = t % 5;
  if (cycle < 0.6) {
    const s = Math.sin((Math.PI * cycle) / 0.6);
    const direction = Math.floor(t / 5) % 2 === 0 ? 1 : -1;
    yaw += direction * 160 * s * s;
  }
  return { yaw, pitch, roll, verticalAccel };
}

// Lens profile of the Google Cardboard v2 viewer at strength 1.
const K1 = 0.34;
const K2 = 0.55;
// Without a headset, show this much of the camera's width so there is room to shift.
const FLAT_FILL = 0.8;

// Works out where each eye's image sits on the screen and how screen positions map
// onto the camera picture.
//   screenWidthMm / screenHeightMm: physical size of the drawing area
//   centreUpMm: how far the lens axis sits above the middle of the drawing area
//   cameraFovDeg: the camera's field of view across the long side of its picture
export function computeGeometry(g) {
  const widthMm = Math.max(1, g.screenWidthMm);
  const heightMm = Math.max(1, g.screenHeightMm);

  const fov = clamp(g.cameraFovDeg, 20, 150);
  const tanLong = Math.tan((fov * Math.PI) / 360);
  const landscape = g.cameraWidthPx >= g.cameraHeightPx;
  const longPx = Math.max(1, landscape ? g.cameraWidthPx : g.cameraHeightPx);
  const shortPx = Math.max(1, landscape ? g.cameraHeightPx : g.cameraWidthPx);
  const tanShort = (tanLong * shortPx) / longPx;
  const tanX = landscape ? tanLong : tanShort;
  const tanY = landscape ? tanShort : tanLong;
  const zoom = clamp(g.zoom, 0.25, 4);

  const out = {
    split: !!g.split,
    camScale: [0.5 / (tanX * zoom), 0.5 / (tanY * zoom)],   // camera uv per unit tangent
    eyeCenters: [0.5, 0.5, 0.5, 0.5],                       // left x,y then right x,y (screen uv)
    tanPerUV: [0, 0],                                       // tangent of view angle per unit screen uv
    distortion: [0, 0],
  };

  if (g.split) {
    const half = (0.5 * g.lensSeparationMm) / widthMm;
    const cy = 0.5 + ((g.centreUpMm || 0) + g.verticalOffsetMm) / heightMm;
    out.eyeCenters = [0.5 - half, cy, 0.5 + half, cy];
    // A point r millimetres from the lens axis is seen at atan(r / focal length).
    const focal = Math.max(5, g.lensFocalMm);
    out.tanPerUV = [widthMm / focal, heightMm / focal];
    const strength = Math.max(0, g.distortion);
    out.distortion = [K1 * strength, K2 * strength];
  } else {
    const t = 2 * tanX * zoom * FLAT_FILL;
    out.tanPerUV = [t, (t * heightMm) / widthMm];
  }
  return out;
}
