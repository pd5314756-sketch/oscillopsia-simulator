// Oscillopsia model for bilateral vestibular loss.
//
// This file has no Unity dependencies on purpose, so the maths can be unit tested
// outside Unity.
//
// The idea: with a working vestibulo-ocular reflex (VOR) the eyes counter-rotate
// against every head movement, so the world stays still on the retina. With
// bilateral vestibular loss the eyes are dragged along with the head, and the
// world appears to move the opposite way. What is left to stabilise vision is slow
// (visual pursuit) or late (catch-up saccades), so:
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

using System;

namespace OscillopsiaSim
{
    [Serializable]
    public class OscillopsiaParams
    {
        // Fraction of the normal reflex that remains. 1 = healthy, 0 = none.
        public float vorGain = 0.1f;
        // Torsional slip is far less visible than horizontal or vertical slip.
        public float rollWeight = 0.5f;

        // Visual pursuit holds the image steady below roughly this frequency...
        public float pursuitCutoffHz = 1.0f;
        // ...and cannot follow faster than this.
        public float pursuitMaxDegPerSec = 30f;

        // Catch-up saccades: once the eye is this far off target for this long, it jumps back.
        public bool saccades = true;
        public float saccadeThresholdDeg = 2.5f;
        public float saccadeLatencySec = 0.13f;
        public float saccadeDurationSec = 0.05f;
        public float saccadeRefractorySec = 0.18f;
        public float saccadeAccuracy = 0.9f;

        // The image cannot be pushed further than this (the camera only sees so far).
        public float maxErrorDeg = 10f;

        // Vertical bobbing of the head while walking, shown for a target this far away.
        public float stepBounce = 1f;
        public float viewingDistanceM = 2f;

        // Smear length = slip speed x this time.
        public float blurPersistenceSec = 0.04f;
        public float maxBlurDeg = 6f;

        public OscillopsiaParams Clone()
        {
            return (OscillopsiaParams)MemberwiseClone();
        }
    }

    public sealed class OscillopsiaModel
    {
        const float Rad2Deg = 57.29578f;
        const float TwoPi = 6.2831853f;
        const float MaxStep = 0.05f;
        const float BounceHighPassHz = 0.5f;
        const float BlurSmoothingSec = 0.025f;

        // Outputs: rotate the camera sampling direction by these angles.
        public float YawDeg;
        public float PitchDeg;
        public float RollDeg;
        // Outputs: total smear across one frame, centred on the angles above.
        public float BlurYawDeg;
        public float BlurPitchDeg;
        public float BlurRollDeg;
        // For the debug readout.
        public float SlipDegPerSec;
        public int SaccadeCount;

        enum Phase { Idle, Saccade, Refractory }

        float errYaw, errPitch, errRoll;
        float slipYaw, slipPitch, slipRoll;
        Phase phase;
        float overThresholdTime, phaseTimeLeft;
        float saccadeYaw, saccadePitch;
        float accelMean, bounceVel, bouncePos;

        public void Reset()
        {
            errYaw = errPitch = errRoll = 0f;
            slipYaw = slipPitch = slipRoll = 0f;
            phase = Phase.Idle;
            overThresholdTime = phaseTimeLeft = 0f;
            saccadeYaw = saccadePitch = 0f;
            accelMean = bounceVel = bouncePos = 0f;
            YawDeg = PitchDeg = RollDeg = 0f;
            BlurYawDeg = BlurPitchDeg = BlurRollDeg = 0f;
            SlipDegPerSec = 0f;
        }

        // Rates in degrees per second, verticalAccel in m/s^2 (up positive, gravity removed).
        public void Step(OscillopsiaParams p, float dt,
                         float yawRate, float pitchRate, float rollRate, float verticalAccel)
        {
            if (!(dt > 0f)) return;
            if (dt > MaxStep) dt = MaxStep;
            yawRate = Finite(yawRate);
            pitchRate = Finite(pitchRate);
            rollRate = Finite(rollRate);
            verticalAccel = Finite(verticalAccel);

            float loss = 1f - Clamp(p.vorGain, 0f, 1f);

            // Head movement the reflex fails to cancel.
            float driveYaw = loss * yawRate;
            float drivePitch = loss * pitchRate;
            float driveRoll = loss * p.rollWeight * rollRate;

            // Pursuit pulls the eye back toward the target, but only slowly.
            float k = TwoPi * Clamp(p.pursuitCutoffHz, 0.05f, 3f);
            float pursuitMax = Math.Max(0f, p.pursuitMaxDegPerSec);
            float pursuitYaw = k * errYaw;
            float pursuitPitch = k * errPitch;
            float pursuitMag = Hypot(pursuitYaw, pursuitPitch);
            if (pursuitMag > pursuitMax)
            {
                float s = pursuitMax / pursuitMag;
                pursuitYaw *= s;
                pursuitPitch *= s;
            }
            float pursuitRoll = Clamp(k * errRoll, -pursuitMax, pursuitMax);

            // What is left is the speed the image slides across the retina.
            float vYaw = driveYaw - pursuitYaw;
            float vPitch = drivePitch - pursuitPitch;
            float vRoll = driveRoll - pursuitRoll;
            errYaw += vYaw * dt;
            errPitch += vPitch * dt;
            errRoll += vRoll * dt;

            StepSaccade(p, dt);

            // Past the limit the image just holds; the smear carries the rest.
            float maxErr = Math.Max(0.1f, p.maxErrorDeg);
            float mag = Hypot(errYaw, errPitch);
            if (mag > maxErr)
            {
                float s = maxErr / mag;
                errYaw *= s;
                errPitch *= s;
            }
            errRoll = Clamp(errRoll, -maxErr * 0.5f, maxErr * 0.5f);

            // Vertical bobbing: acceleration -> displacement, with slow drift filtered out.
            accelMean += (verticalAccel - accelMean) * (1f - (float)Math.Exp(-dt / 1.0f));
            float accel = verticalAccel - accelMean;
            float leak = TwoPi * BounceHighPassHz;
            bounceVel += (accel - leak * bounceVel) * dt;
            float bouncePosRate = bounceVel - leak * bouncePos;
            bouncePos = Clamp(bouncePos + bouncePosRate * dt, -0.1f, 0.1f);
            float distance = Math.Max(0.3f, p.viewingDistanceM);
            float bounceScale = loss * Math.Max(0f, p.stepBounce) * Rad2Deg / distance;
            // Head moves up -> line of sight ends up above the target, same as tipping up.
            float bounceDeg = bounceScale * bouncePos;
            float bounceDegPerSec = bounceScale * bouncePosRate;

            // Smear follows the slip speed (not the saccade: vision is suppressed during those).
            float a = 1f - (float)Math.Exp(-dt / BlurSmoothingSec);
            slipYaw += (vYaw - slipYaw) * a;
            slipPitch += (vPitch + bounceDegPerSec - slipPitch) * a;
            slipRoll += (vRoll - slipRoll) * a;
            SlipDegPerSec = Hypot(slipYaw, slipPitch);

            float persistence = Math.Max(0f, p.blurPersistenceSec);
            float blurYaw = slipYaw * persistence;
            float blurPitch = slipPitch * persistence;
            float blurRoll = slipRoll * persistence;
            float maxBlur = Math.Max(0f, p.maxBlurDeg);
            float blurMag = Hypot(blurYaw, blurPitch);
            if (blurMag > maxBlur && blurMag > 0f)
            {
                float s = maxBlur / blurMag;
                blurYaw *= s;
                blurPitch *= s;
            }
            BlurYawDeg = blurYaw;
            BlurPitchDeg = blurPitch;
            BlurRollDeg = Clamp(blurRoll, -maxBlur, maxBlur);

            YawDeg = errYaw;
            PitchDeg = errPitch + bounceDeg;
            RollDeg = errRoll;
        }

        void StepSaccade(OscillopsiaParams p, float dt)
        {
            if (!p.saccades)
            {
                phase = Phase.Idle;
                overThresholdTime = 0f;
                return;
            }

            switch (phase)
            {
                case Phase.Idle:
                    if (Hypot(errYaw, errPitch) > p.saccadeThresholdDeg)
                    {
                        overThresholdTime += dt;
                        if (overThresholdTime >= p.saccadeLatencySec)
                        {
                            float accuracy = Clamp(p.saccadeAccuracy, 0f, 1f);
                            saccadeYaw = errYaw * accuracy;
                            saccadePitch = errPitch * accuracy;
                            phaseTimeLeft = Math.Max(0.001f, p.saccadeDurationSec);
                            phase = Phase.Saccade;
                            SaccadeCount++;
                        }
                    }
                    else
                    {
                        overThresholdTime = 0f;
                    }
                    break;

                case Phase.Saccade:
                {
                    float duration = Math.Max(0.001f, p.saccadeDurationSec);
                    float part = Math.Min(dt, phaseTimeLeft) / duration;
                    errYaw -= saccadeYaw * part;
                    errPitch -= saccadePitch * part;
                    phaseTimeLeft -= dt;
                    if (phaseTimeLeft <= 0f)
                    {
                        phase = Phase.Refractory;
                        phaseTimeLeft = p.saccadeRefractorySec;
                    }
                    break;
                }

                case Phase.Refractory:
                    phaseTimeLeft -= dt;
                    if (phaseTimeLeft <= 0f)
                    {
                        phase = Phase.Idle;
                        overThresholdTime = 0f;
                    }
                    break;
            }
        }

        // Rotation applied to a view direction (x right, y up, z forward) to get the
        // direction to sample from the camera. Row-major 3x3.
        // Positive yaw samples further right, which makes the scene slide left.
        public static void SamplingRotation(float yawDeg, float pitchDeg, float rollDeg, float[] m)
        {
            double y = yawDeg / Rad2Deg, x = pitchDeg / Rad2Deg, z = rollDeg / Rad2Deg;
            float cy = (float)Math.Cos(y), sy = (float)Math.Sin(y);
            float cx = (float)Math.Cos(x), sx = (float)Math.Sin(x);
            float cz = (float)Math.Cos(z), sz = (float)Math.Sin(z);

            // yaw * pitch * roll, each built so that a positive angle moves "forward"
            // (or "up", for roll) toward right / up / right respectively.
            m[0] = cy * cz + sy * sx * sz;
            m[1] = cy * sz - sy * sx * cz;
            m[2] = sy * cx;
            m[3] = -cx * sz;
            m[4] = cx * cz;
            m[5] = sx;
            m[6] = -sy * cz + cy * sx * sz;
            m[7] = -sy * sz - cy * sx * cz;
            m[8] = cy * cx;
        }

        static float Finite(float v)
        {
            return float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
        }

        static float Clamp(float v, float lo, float hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        static float Hypot(float a, float b)
        {
            return (float)Math.Sqrt(a * a + b * b);
        }
    }

    // Turns raw phone gyro readings into head movement.
    //
    // iOS reports rotation about right-handed axes with z pointing out of the screen
    // toward the viewer. Whether x/y follow the screen or the phone's portrait frame
    // depends on engine settings, so this works it out from gravity: while the headset
    // is worn, gravity points down the screen.
    public sealed class SensorFrame
    {
        // Screen-up expressed in the sensor's x/y axes.
        public int UpX = 0;
        public int UpY = 1;

        public void UpdateFromGravity(float gx, float gy)
        {
            float ax = Math.Abs(gx), ay = Math.Abs(gy);
            // Looking steeply up or down, or lying flat: keep the last answer.
            if (Math.Max(ax, ay) < 0.6f) return;
            if (ay >= 2f * ax)
            {
                UpX = 0;
                UpY = gy < 0f ? 1 : -1;
            }
            else if (ax >= 2f * ay)
            {
                UpX = gx < 0f ? 1 : -1;
                UpY = 0;
            }
        }

        public void ToHead(float wx, float wy, float wz,
                           out float yawRight, out float pitchUp, out float rollClockwise)
        {
            float rightX = UpY, rightY = -UpX;
            float aboutRight = wx * rightX + wy * rightY;
            float aboutUp = wx * UpX + wy * UpY;
            // Right-hand rule, camera looking along -z:
            yawRight = -aboutUp;
            pitchUp = aboutRight;
            rollClockwise = -wz;
        }
    }

    // Canned head movement (walking plus an occasional head turn) for trying the
    // effect in the Unity editor or on a phone held in the hand.
    public static class DemoMotion
    {
        const float TwoPi = 6.2831853f;

        public static void Sample(float t, out float yawRate, out float pitchRate,
                                  out float rollRate, out float verticalAccel)
        {
            float step = TwoPi * 1.9f;      // steps per second
            float stride = step * 0.5f;

            // Rates are the derivatives of small head angles (degrees).
            pitchRate = 1.5f * step * (float)Math.Cos(step * t)
                      + 0.4f * 2f * step * (float)Math.Cos(2f * step * t + 0.7f);
            yawRate = 1.2f * stride * (float)Math.Cos(stride * t);
            rollRate = 1.0f * stride * (float)Math.Cos(stride * t + 1.0f);
            // About 2 cm of vertical head travel per step.
            verticalAccel = -0.02f * step * step * (float)Math.Sin(step * t + 0.5f);

            // A quick look to one side, then back, every five seconds.
            float cycle = t % 5f;
            if (cycle < 0.6f)
            {
                float s = (float)Math.Sin(Math.PI * cycle / 0.6f);
                float direction = ((int)(t / 5f) % 2 == 0) ? 1f : -1f;
                yawRate += direction * 160f * s * s;
            }
        }
    }
}
