// Works out where each eye's image sits on the phone screen and how screen pixels
// map onto the camera picture. No Unity dependencies, so it can be tested on its own.

using System;

namespace OscillopsiaSim
{
    public sealed class ViewGeometry
    {
        // Inputs: the phone.
        public float ScreenWidthPx = 2556f;
        public float ScreenHeightPx = 1179f;
        public float ScreenWidthMm = 141f;

        // Inputs: the headset.
        public bool Split = true;
        public float LensSeparationMm = 62f;
        public float LensFocalMm = 40f;
        public float VerticalOffsetMm = 0f;
        public float DistortionStrength = 0.6f;

        // Inputs: the camera. Field of view is across the long side of the picture.
        public float CameraFovDeg = 104f;
        public float CameraWidthPx = 1280f;
        public float CameraHeightPx = 720f;
        public int CameraRotationDeg = 0;     // clockwise turn needed to show the picture upright
        public bool CameraMirrored = false;
        public float Zoom = 1f;

        // Outputs, in the form the shader wants.
        public readonly float[] EyeCenters = new float[4];
        public readonly float[] TanPerUV = new float[2];
        public readonly float[] Distortion = new float[2];
        public readonly float[] CamScale = new float[2];
        public readonly float[] CamRot = new float[4];
        public float CamFlipV;

        // Lens profile of the Google Cardboard v2 viewer at strength 1.
        const float K1 = 0.34f;
        const float K2 = 0.55f;
        // Without a headset, show this much of the camera's width so there is room to shift.
        const float FlatFill = 0.8f;

        public void Compute()
        {
            float aspect = ScreenHeightPx / Math.Max(1f, ScreenWidthPx);
            float widthMm = Math.Max(1f, ScreenWidthMm);
            float heightMm = widthMm * aspect;

            // Camera: half-angle tangents along the picture's long and short sides.
            float fov = Clamp(CameraFovDeg, 20f, 150f);
            float tanLong = (float)Math.Tan(fov * Math.PI / 360.0);
            float tanShort = tanLong * CameraHeightPx / Math.Max(1f, CameraWidthPx);
            int quarterTurns = (((CameraRotationDeg + 45) / 90) % 4 + 4) % 4;
            bool sideways = (quarterTurns & 1) == 1;
            float tanX = sideways ? tanShort : tanLong;
            float tanY = sideways ? tanLong : tanShort;
            float zoom = Clamp(Zoom, 0.25f, 4f);
            CamScale[0] = 0.5f / (tanX * zoom);
            CamScale[1] = 0.5f / (tanY * zoom);

            // Showing the texture turned clockwise by N quarter turns means looking it
            // up through the opposite (counter-clockwise) turn.
            switch (quarterTurns)
            {
                case 0: Set(CamRot, 1, 0, 0, 1); break;
                case 1: Set(CamRot, 0, -1, 1, 0); break;
                case 2: Set(CamRot, -1, 0, 0, -1); break;
                default: Set(CamRot, 0, 1, -1, 0); break;
            }
            CamFlipV = CameraMirrored ? 1f : 0f;

            if (Split)
            {
                float half = 0.5f * LensSeparationMm / widthMm;
                float cy = 0.5f + VerticalOffsetMm / heightMm;
                Set(EyeCenters, 0.5f - half, cy, 0.5f + half, cy);
                // A point r millimetres from the lens axis is seen at atan(r / focal length).
                float focal = Math.Max(5f, LensFocalMm);
                TanPerUV[0] = widthMm / focal;
                TanPerUV[1] = heightMm / focal;
                float strength = Math.Max(0f, DistortionStrength);
                Distortion[0] = K1 * strength;
                Distortion[1] = K2 * strength;
            }
            else
            {
                Set(EyeCenters, 0.5f, 0.5f, 0.5f, 0.5f);
                TanPerUV[0] = 2f * tanX * zoom * FlatFill;
                TanPerUV[1] = TanPerUV[0] * aspect;
                Distortion[0] = 0f;
                Distortion[1] = 0f;
            }
        }

        static void Set(float[] v, float a, float b, float c, float d)
        {
            v[0] = a; v[1] = b; v[2] = c; v[3] = d;
        }

        static float Clamp(float v, float lo, float hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }
    }
}
