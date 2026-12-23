// Per-pixel maths for the split-screen passthrough view.
// Kept free of Unity includes so it can be compiled and checked on its own.
#ifndef OSCILLOPSIA_CORE_INCLUDED
#define OSCILLOPSIA_CORE_INCLUDED

#define OSC_BLUR_TAPS 12

// The camera texture has no mip levels, so always read level 0.
// (A test harness may supply its own texture declaration and OSC_SAMPLE.)
#ifndef OSC_SAMPLE
sampler2D _MainTex;
#define OSC_SAMPLE(uv) tex2Dlod(_MainTex, float4(uv, 0.0, 0.0))
#endif

float4 _OscScreen;      // xy = screen size in pixels
float4 _EyeCenters;     // xy = left lens centre, zw = right lens centre (screen uv)
float4 _TanPerUV;       // xy = tangent of the viewing angle per unit of screen uv
float4 _Distortion;     // x = k1, y = k2 of the headset lens
float4 _CamScale;       // xy = camera image uv per unit tangent
float4 _CamRot;         // 2x2 (m00, m01, m10, m11): upright image -> texture orientation
float4 _Rot0X, _Rot0Y, _Rot0Z;   // sampling rotation at one end of the smear (rows)
float4 _Rot1X, _Rot1Y, _Rot1Z;   // ...and at the other end
float _CamFlipV;
float _Split;           // 1 = one image per eye, 0 = single flat image

float2 OscCameraUV(float3 dir)
{
    // Pinhole projection, then turn into the camera texture's own orientation.
    float2 t = dir.xy / max(dir.z, 0.05);
    float2 upright = t * _CamScale.xy;
    float2 uv = float2(dot(_CamRot.xy, upright), dot(_CamRot.zw, upright)) + 0.5;
    uv.y = lerp(uv.y, 1.0 - uv.y, _CamFlipV);
    return uv;
}

float4 OscillopsiaFrag(float2 screenUV)
{
    // Which eye is this pixel for, and where is it relative to that lens?
    float rightEye = step(0.5, screenUV.x) * _Split;
    float2 centre = lerp(_EyeCenters.xy, _EyeCenters.zw, rightEye);
    float2 p = (screenUV - centre) * _TanPerUV.xy;

    // The lens magnifies more toward its edge, so a pixel further out is seen at a
    // steeper angle than its position alone suggests.
    float r2 = dot(p, p);
    p *= 1.0 + _Distortion.x * r2 + _Distortion.y * r2 * r2;

    // Direction this pixel is seen in (x right, y up, z forward), pushed off target
    // by the gaze error. Two rotations bracket the smear for this frame.
    float3 d = float3(p, 1.0);
    float3 d0 = float3(dot(_Rot0X.xyz, d), dot(_Rot0Y.xyz, d), dot(_Rot0Z.xyz, d));
    float3 d1 = float3(dot(_Rot1X.xyz, d), dot(_Rot1Y.xyz, d), dot(_Rot1Z.xyz, d));
    float2 uv0 = OscCameraUV(d0);
    float2 uv1 = OscCameraUV(d1);

    // A little per-pixel jitter turns banding in the smear into fine grain.
    float2 px = screenUV * _OscScreen.xy;
    float jitter = frac(52.9829189 * frac(dot(px, float2(0.06711056, 0.00583715))));

    float3 sum = float3(0.0, 0.0, 0.0);
    for (int i = 0; i < OSC_BLUR_TAPS; i++)
    {
        float2 uv = lerp(uv0, uv1, (i + jitter) / OSC_BLUR_TAPS);
        // Fade to black just inside the edge of what the camera can see.
        float2 edge = min(uv, 1.0 - uv);
        float inside = saturate(min(edge.x, edge.y) * 60.0);
        sum += OSC_SAMPLE(uv).rgb * inside;
    }
    return float4(sum / OSC_BLUR_TAPS, 1.0);
}

#endif
