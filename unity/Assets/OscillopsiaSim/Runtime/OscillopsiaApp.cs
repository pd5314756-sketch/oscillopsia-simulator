// The whole app in one component: reads the phone's motion sensors and rear camera,
// runs the oscillopsia model, draws the split-screen view, and shows a settings panel.
// Add it to an empty GameObject in an empty scene (the Oscillopsia menu does this).

using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace OscillopsiaSim
{
    [DisallowMultipleComponent]
    public class OscillopsiaApp : MonoBehaviour
    {
        [Serializable]
        public class Settings
        {
            public OscillopsiaParams sim = new OscillopsiaParams();
            public bool effectOn = true;
            public bool demoMotion = false;

            // Headset fit.
            public bool splitScreen = true;
            public float lensSeparationMm = 62f;
            public float lensFocalMm = 40f;
            public float verticalOffsetMm = 0f;
            public float distortion = 0.6f;

            // Camera.
            public string cameraName = "";
            public float cameraFovDeg = 0f;     // 0 = choose from the camera type
            public float zoom = 1f;
            public int cameraWidth = 0;         // 0 = choose the picture size automatically
            public int cameraHeight = 0;

            // Motion sensors.
            public float latencyMs = 50f;
            public bool invertYaw = false;
            public bool invertPitch = false;
            public bool invertRoll = false;
            public bool showReadout = false;
        }

        public Settings settings = new Settings();

        const string PrefsKey = "OscillopsiaSim.Settings.v1";
        const float Gravity = 9.81f;
        const float UltraWideFovDeg = 104f;
        const float WideFovDeg = 66f;
        const float MaxLatencyShiftDeg = 8f;
        const float DoubleTapSec = 0.4f;

        readonly OscillopsiaModel model = new OscillopsiaModel();
        readonly SensorFrame sensorFrame = new SensorFrame();
        readonly ViewGeometry geometry = new ViewGeometry();
        readonly float[] rot0 = new float[9];
        readonly float[] rot1 = new float[9];

        Material material;
        Mesh quadMesh;
        Camera viewCamera;
        Transform quad;
        Texture2D testPattern;

        WebCamTexture webcam;
        WebCamDevice[] devices = new WebCamDevice[0];
        int deviceIndex = -1;
        static readonly Resolution[] FallbackSizes =
        {
            new Resolution { width = 1280, height = 720 },
            new Resolution { width = 1920, height = 1080 },
            new Resolution { width = 1440, height = 1080 },
            new Resolution { width = 640, height = 480 }
        };
        Resolution[] pictureSizes = FallbackSizes;
        bool cameraReady;
        bool cameraAllowed;
        float autoFovDeg = WideFovDeg;
        int cameraFrames;
        float cameraFps;
        float fpsClock;
        int screenFrames;
        float screenFps;

        bool inputOk;
        bool hasGyro;
        Quaternion lastAttitude;
        bool haveAttitude;
        float attitudeSumDeg, rateSum;
        float rateToDeg = Mathf.Rad2Deg;
        float headYaw, headPitch, headRoll;

        bool panelOpen = true;
        int tab;
        float lastTapTime = -10f;
        bool effectBeforeTap;
        string toast = "";
        float toastUntil;
        string problem = "";
        string readout = "";
        float readoutClock;

        GUIStyle labelStyle, valueStyle, buttonStyle, hintStyle, titleStyle, hudStyle, sliderStyle, thumbStyle;

        // ---------------------------------------------------------------- lifecycle

        IEnumerator Start()
        {
            LoadSettings();
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            BuildRig();
            SetOrientationLock(false);

            inputOk = ProbeInput();
            if (inputOk)
            {
                Input.compensateSensors = true;
                if (SystemInfo.supportsGyroscope)
                {
                    Input.gyro.enabled = true;
                    Input.gyro.updateInterval = 0.01f;
                    hasGyro = true;
                }
            }
            else
            {
                problem = "Motion and touch input are switched off in this project.\n" +
                          "In Unity: Edit > Project Settings > Player > Active Input Handling > Both.";
            }

            yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
            cameraAllowed = Application.HasUserAuthorization(UserAuthorization.WebCam);
            if (cameraAllowed)
            {
                StartCamera(false);
            }
            else if (problem.Length == 0)
            {
                problem = "Camera access was refused. Allow it in the Settings app under Privacy > Camera.";
            }
        }

        static bool ProbeInput()
        {
            try
            {
                return Input.touchCount >= 0;
            }
            catch (InvalidOperationException)
            {
                return false;   // project is set to the new Input System only
            }
        }

        void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                SaveSettings();
            }
            else if (webcam != null && !webcam.isPlaying)
            {
                webcam.Play();
            }
        }

        void OnDestroy()
        {
            StopCamera();
            if (material != null) Destroy(material);
            if (quadMesh != null) Destroy(quadMesh);
            if (testPattern != null) Destroy(testPattern);
        }

        // ---------------------------------------------------------------- drawing rig

        // One full-screen rectangle in front of its own camera. This draws the same way
        // in the Built-in and Universal render pipelines.
        void BuildRig()
        {
            Shader shader = Resources.Load<Shader>("OscillopsiaStereo");
            if (shader == null) shader = Shader.Find("OscillopsiaSim/StereoPassthrough");
            if (shader == null)
            {
                problem = "OscillopsiaStereo.shader is missing from a Resources folder.";
                return;
            }
            material = new Material(shader);

            var cameraObject = new GameObject("Oscillopsia Camera");
            cameraObject.transform.SetParent(transform, false);
            viewCamera = cameraObject.AddComponent<Camera>();
            viewCamera.orthographic = true;
            viewCamera.orthographicSize = 0.5f;
            viewCamera.nearClipPlane = 0.1f;
            viewCamera.farClipPlane = 10f;
            viewCamera.clearFlags = CameraClearFlags.SolidColor;
            viewCamera.backgroundColor = Color.black;
            viewCamera.depth = 100f;
            viewCamera.allowHDR = false;
            viewCamera.allowMSAA = false;
            viewCamera.useOcclusionCulling = false;

            quadMesh = new Mesh();
            quadMesh.name = "Oscillopsia Screen";
            quadMesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f)
            };
            quadMesh.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f)
            };
            quadMesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };

            var quadObject = new GameObject("Oscillopsia Screen");
            quad = quadObject.transform;
            quad.SetParent(cameraObject.transform, false);
            quad.localPosition = new Vector3(0f, 0f, 1f);
            quadObject.AddComponent<MeshFilter>().sharedMesh = quadMesh;
            var quadRenderer = quadObject.AddComponent<MeshRenderer>();
            quadRenderer.sharedMaterial = material;
            quadRenderer.shadowCastingMode = ShadowCastingMode.Off;
            quadRenderer.receiveShadows = false;
            quadRenderer.lightProbeUsage = LightProbeUsage.Off;
            quadRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        // Shown until the camera delivers a picture (and in the editor without a webcam).
        Texture2D TestPattern()
        {
            if (testPattern != null) return testPattern;
            const int w = 320, h = 180;
            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool check = ((x / 20) + (y / 20)) % 2 == 0;
                    byte v = check ? (byte)200 : (byte)70;
                    var c = new Color32(v, v, v, 255);
                    if (x % 20 == 0 || y % 20 == 0) c = new Color32(20, 20, 20, 255);
                    if (Mathf.Abs(x - w / 2) < 2 || Mathf.Abs(y - h / 2) < 2) c = new Color32(220, 40, 40, 255);
                    if (y > h - 12) c = new Color32(60, 120, 220, 255);   // blue strip marks the top
                    pixels[y * w + x] = c;
                }
            }
            testPattern = new Texture2D(w, h, TextureFormat.RGBA32, false);
            testPattern.wrapMode = TextureWrapMode.Clamp;
            testPattern.SetPixels32(pixels);
            testPattern.Apply(false, true);
            return testPattern;
        }

        // ---------------------------------------------------------------- camera

        void StartCamera(bool next)
        {
            StopCamera();
            devices = WebCamTexture.devices ?? new WebCamDevice[0];
            if (devices.Length == 0)
            {
                deviceIndex = -1;
                return;
            }

            if (next && deviceIndex >= 0)
            {
                deviceIndex = (deviceIndex + 1) % devices.Length;
            }
            else
            {
                deviceIndex = -1;
                for (int i = 0; i < devices.Length; i++)
                {
                    if (devices[i].name == settings.cameraName) deviceIndex = i;
                }
                if (deviceIndex < 0)
                {
                    int best = int.MinValue;
                    for (int i = 0; i < devices.Length; i++)
                    {
                        int score = CameraScore(devices[i]);
                        if (score > best)
                        {
                            best = score;
                            deviceIndex = i;
                        }
                    }
                }
            }

            WebCamDevice device = devices[deviceIndex];
            settings.cameraName = device.name;
            autoFovDeg = IsUltraWide(device) ? UltraWideFovDeg : WideFovDeg;
            if (next)
            {
                settings.cameraWidth = 0;   // picture sizes differ from camera to camera
                settings.cameraHeight = 0;
            }
            pictureSizes = device.availableResolutions;
            if (pictureSizes == null || pictureSizes.Length == 0) pictureSizes = FallbackSizes;
            int width = settings.cameraWidth, height = settings.cameraHeight;
            if (width <= 0 || height <= 0) ChoosePictureSize(pictureSizes, out width, out height);
            // 60 pictures a second if the camera can: a slow camera adds lag.
            webcam = new WebCamTexture(device.name, width, height, 60);
            webcam.wrapMode = TextureWrapMode.Clamp;
            webcam.Play();
        }

        // A squarer (4:3) picture uses the whole camera sensor, so it sees further up and
        // down than widescreen does. Take the smallest one that is still reasonably sharp;
        // if the phone only offers a tiny one, stay with widescreen.
        static void ChoosePictureSize(Resolution[] sizes, out int width, out int height)
        {
            width = 1280;
            height = 720;
            long bestArea = long.MaxValue;
            foreach (Resolution size in sizes)
            {
                bool squarish = size.width <= size.height * 1.45f;
                if (!squarish || size.height < 700 || size.height > 1600) continue;
                long area = (long)size.width * size.height;
                if (area < bestArea)
                {
                    bestArea = area;
                    width = size.width;
                    height = size.height;
                }
            }
        }

        // Steps through the sizes the camera offers, then back to automatic.
        void NextPictureSize()
        {
            int current = -1;
            for (int i = 0; i < pictureSizes.Length; i++)
            {
                if (pictureSizes[i].width == settings.cameraWidth && pictureSizes[i].height == settings.cameraHeight) current = i;
            }
            int nextIndex = settings.cameraWidth <= 0 ? 0 : current + 1;
            if (nextIndex >= pictureSizes.Length)
            {
                settings.cameraWidth = 0;
                settings.cameraHeight = 0;
            }
            else
            {
                settings.cameraWidth = pictureSizes[nextIndex].width;
                settings.cameraHeight = pictureSizes[nextIndex].height;
            }
            StartCamera(false);
        }

        void StopCamera()
        {
            cameraReady = false;
            if (webcam == null) return;
            webcam.Stop();
            Destroy(webcam);
            webcam = null;
        }

        // The ultra-wide rear camera is the one wanted: it is the only one that comes
        // close to filling a headset's field of view. Names are checked as well as the
        // reported type because the type is not always reported correctly.
        static int CameraScore(WebCamDevice device)
        {
            if (device.isFrontFacing) return -10;
            string name = (device.name ?? "").ToLowerInvariant();
            int score = 0;
            if (name.Contains("ultra")) score += 4;
            if (device.kind == WebCamKind.UltraWideAngle) score += 2;
            if (name.Contains("dual") || name.Contains("triple")) score -= 3;
            if (device.kind == WebCamKind.Telephoto || name.Contains("tele")) score -= 5;
            if (device.kind == WebCamKind.ColorAndDepth || name.Contains("depth")) score -= 2;
            return score;
        }

        static bool IsUltraWide(WebCamDevice device)
        {
            string name = (device.name ?? "").ToLowerInvariant();
            if (name.Contains("dual") || name.Contains("triple")) return false;
            return name.Contains("ultra") || device.kind == WebCamKind.UltraWideAngle;
        }

        // ---------------------------------------------------------------- per frame

        void Update()
        {
            float dt = Time.unscaledDeltaTime;

            HandleTaps();
            CountFrames(dt);

            bool realMotion = ReadHeadMotion(dt, out float verticalAccel);
            if (settings.effectOn)
            {
                model.Step(settings.sim, dt, headYaw, headPitch, headRoll, verticalAccel);
            }
            else
            {
                model.Reset();
            }

            // The camera picture is always slightly old, which on its own makes the world
            // lag behind a head turn. Shifting by "speed x delay" cancels most of that, so
            // the only instability left is the simulated one.
            float delay = realMotion ? Mathf.Clamp(settings.latencyMs, 0f, 200f) * 0.001f : 0f;
            float yaw = model.YawDeg + Mathf.Clamp(headYaw * delay, -MaxLatencyShiftDeg, MaxLatencyShiftDeg);
            float pitch = model.PitchDeg + Mathf.Clamp(headPitch * delay, -MaxLatencyShiftDeg, MaxLatencyShiftDeg);
            float roll = model.RollDeg + Mathf.Clamp(headRoll * delay, -MaxLatencyShiftDeg, MaxLatencyShiftDeg);

            OscillopsiaModel.SamplingRotation(
                yaw - 0.5f * model.BlurYawDeg, pitch - 0.5f * model.BlurPitchDeg, roll - 0.5f * model.BlurRollDeg, rot0);
            OscillopsiaModel.SamplingRotation(
                yaw + 0.5f * model.BlurYawDeg, pitch + 0.5f * model.BlurPitchDeg, roll + 0.5f * model.BlurRollDeg, rot1);

            UpdateView();
            UpdateReadout(dt);
        }

        // Fills headYaw/headPitch/headRoll (degrees per second). Returns false when the
        // movement is the canned demo rather than the wearer's own.
        bool ReadHeadMotion(float dt, out float verticalAccel)
        {
            if (!hasGyro || settings.demoMotion)
            {
                DemoMotion.Sample(Time.unscaledTime, out headYaw, out headPitch, out headRoll, out verticalAccel);
                return false;
            }

            Gyroscope gyro = Input.gyro;
            Vector3 rate = gyro.rotationRateUnbiased;
            Vector3 gravity = gyro.gravity;
            Vector3 userAccel = gyro.userAcceleration;

            // The rate should be in radians per second. Check it against how far the
            // phone's reported orientation actually moved, in case it is in degrees.
            Quaternion attitude = gyro.attitude;
            if (haveAttitude)
            {
                float moved = Quaternion.Angle(lastAttitude, attitude);
                float rateMag = rate.magnitude;
                if (moved > 0.05f && moved < 30f && rateMag > 0.0001f)
                {
                    attitudeSumDeg += moved;
                    rateSum += rateMag * dt;
                }
                if (attitudeSumDeg > 60f && rateSum > 0f)
                {
                    rateToDeg = attitudeSumDeg / rateSum < 8f ? 1f : Mathf.Rad2Deg;
                    attitudeSumDeg *= 0.5f;
                    rateSum *= 0.5f;
                }
            }
            lastAttitude = attitude;
            haveAttitude = true;

            sensorFrame.UpdateFromGravity(gravity.x, gravity.y);
            sensorFrame.ToHead(rate.x * rateToDeg, rate.y * rateToDeg, rate.z * rateToDeg,
                               out headYaw, out headPitch, out headRoll);
            if (settings.invertYaw) headYaw = -headYaw;
            if (settings.invertPitch) headPitch = -headPitch;
            if (settings.invertRoll) headRoll = -headRoll;

            // iOS reports "user acceleration" with the sign flipped (and in units of g):
            // moving the phone up reads as a push toward the ground.
            verticalAccel = Gravity * Vector3.Dot(userAccel, gravity);
            return true;
        }

        void UpdateView()
        {
            if (material == null) return;

            if (webcam != null && !cameraReady && webcam.didUpdateThisFrame && webcam.width > 100)
            {
                cameraReady = true;
            }
            Texture picture = cameraReady ? (Texture)webcam : TestPattern();

            geometry.ScreenWidthPx = Screen.width;
            geometry.ScreenHeightPx = Screen.height;
            geometry.ScreenWidthMm = ScreenWidthMm();
            geometry.Split = settings.splitScreen;
            geometry.LensSeparationMm = settings.lensSeparationMm;
            geometry.LensFocalMm = settings.lensFocalMm;
            geometry.VerticalOffsetMm = settings.verticalOffsetMm;
            geometry.DistortionStrength = settings.distortion;
            geometry.CameraFovDeg = settings.cameraFovDeg > 0f ? settings.cameraFovDeg : autoFovDeg;
            geometry.CameraWidthPx = picture.width;
            geometry.CameraHeightPx = picture.height;
            geometry.CameraRotationDeg = cameraReady ? webcam.videoRotationAngle : 0;
            geometry.CameraMirrored = cameraReady && webcam.videoVerticallyMirrored;
            geometry.Zoom = settings.zoom;
            geometry.Compute();

            material.mainTexture = picture;
            material.SetVector("_OscScreen", new Vector4(Screen.width, Screen.height, 0f, 0f));
            material.SetVector("_EyeCenters", new Vector4(
                geometry.EyeCenters[0], geometry.EyeCenters[1], geometry.EyeCenters[2], geometry.EyeCenters[3]));
            material.SetVector("_TanPerUV", new Vector4(geometry.TanPerUV[0], geometry.TanPerUV[1], 0f, 0f));
            material.SetVector("_Distortion", new Vector4(geometry.Distortion[0], geometry.Distortion[1], 0f, 0f));
            material.SetVector("_CamScale", new Vector4(geometry.CamScale[0], geometry.CamScale[1], 0f, 0f));
            material.SetVector("_CamRot", new Vector4(
                geometry.CamRot[0], geometry.CamRot[1], geometry.CamRot[2], geometry.CamRot[3]));
            material.SetFloat("_CamFlipV", geometry.CamFlipV);
            material.SetFloat("_Split", geometry.Split ? 1f : 0f);
            material.SetVector("_Rot0X", new Vector4(rot0[0], rot0[1], rot0[2], 0f));
            material.SetVector("_Rot0Y", new Vector4(rot0[3], rot0[4], rot0[5], 0f));
            material.SetVector("_Rot0Z", new Vector4(rot0[6], rot0[7], rot0[8], 0f));
            material.SetVector("_Rot1X", new Vector4(rot1[0], rot1[1], rot1[2], 0f));
            material.SetVector("_Rot1Y", new Vector4(rot1[3], rot1[4], rot1[5], 0f));
            material.SetVector("_Rot1Z", new Vector4(rot1[6], rot1[7], rot1[8], 0f));

            if (quad != null && viewCamera != null)
            {
                quad.localScale = new Vector3(viewCamera.aspect, 1f, 1f);
            }
        }

        // Physical width of the screen, needed to line the two images up with the lenses.
        static float ScreenWidthMm()
        {
            float dpi = Screen.dpi;
            if (Application.isMobilePlatform && dpi > 50f)
            {
                return Screen.width / dpi * 25.4f;
            }
            return 145f;    // in the editor: pretend to be a typical phone
        }

        void CountFrames(float dt)
        {
            screenFrames++;
            if (webcam != null && webcam.didUpdateThisFrame) cameraFrames++;
            fpsClock += dt;
            if (fpsClock >= 1f)
            {
                screenFps = screenFrames / fpsClock;
                cameraFps = cameraFrames / fpsClock;
                screenFrames = 0;
                cameraFrames = 0;
                fpsClock = 0f;
            }
        }

        void UpdateReadout(float dt)
        {
            if (!settings.showReadout) return;
            readoutClock += dt;
            if (readoutClock < 0.2f) return;
            readoutClock = 0f;
            string cameraLine = cameraReady
                ? string.Format("camera {0}x{1} at {2:0} fps", webcam.width, webcam.height, cameraFps)
                : "camera not running";
            string motionLine = hasGyro && !settings.demoMotion
                ? string.Format("sensors: {0}, axes up=({1},{2})", rateToDeg > 1f ? "rad/s" : "deg/s",
                                sensorFrame.UpX, sensorFrame.UpY)
                : "demo movement";
            readout = string.Format(
                "{0}   screen {1:0} fps\n{2}\nhead  right {3,5:0}  up {4,5:0}  tilt {5,5:0}  deg/s\n" +
                "image offset {6:0.0} / {7:0.0} deg   slip {8:0} deg/s   jumps {9}",
                cameraLine, screenFps, motionLine, headYaw, headPitch, headRoll,
                model.YawDeg, model.PitchDeg, model.SlipDegPerSec, model.SaccadeCount);
        }

        // ---------------------------------------------------------------- touch

        // With the panel closed (phone in the headset): one tap switches the simulation
        // on or off for comparison, a double tap brings the settings back.
        void HandleTaps()
        {
            if (!inputOk || panelOpen) return;
            if (!Input.GetMouseButtonDown(0)) return;

            float now = Time.unscaledTime;
            if (now - lastTapTime < DoubleTapSec)
            {
                settings.effectOn = effectBeforeTap;
                lastTapTime = -10f;
                OpenPanel();
                return;
            }
            lastTapTime = now;
            effectBeforeTap = settings.effectOn;
            settings.effectOn = !settings.effectOn;
            ShowToast(settings.effectOn ? "Simulation ON" : "Simulation OFF", 1.5f);
        }

        void OpenPanel()
        {
            panelOpen = true;
            SetOrientationLock(false);
        }

        void ClosePanel()
        {
            panelOpen = false;
            lastTapTime = -10f;
            SaveSettings();
            SetOrientationLock(true);
            ShowToast("Tap: simulation on / off\nDouble-tap: settings", 5f);
        }

        // Either landscape direction is fine while setting up, but once the phone is in
        // the headset the picture must not flip when the wearer looks down.
        static void SetOrientationLock(bool locked)
        {
            if (!Application.isMobilePlatform) return;
            if (locked)
            {
                ScreenOrientation current = Screen.orientation;
                if (current == ScreenOrientation.LandscapeLeft || current == ScreenOrientation.LandscapeRight)
                {
                    Screen.orientation = current;
                }
            }
            else
            {
                Screen.autorotateToPortrait = false;
                Screen.autorotateToPortraitUpsideDown = false;
                Screen.autorotateToLandscapeLeft = true;
                Screen.autorotateToLandscapeRight = true;
                Screen.orientation = ScreenOrientation.AutoRotation;
            }
        }

        void ShowToast(string text, float seconds)
        {
            toast = text;
            toastUntil = Time.unscaledTime + seconds;
        }

        // ---------------------------------------------------------------- settings

        void LoadSettings()
        {
            string json = PlayerPrefs.GetString(PrefsKey, "");
            if (json.Length == 0) return;
            try
            {
                JsonUtility.FromJsonOverwrite(json, settings);
            }
            catch (Exception)
            {
                settings = new Settings();
            }
            if (settings.sim == null) settings.sim = new OscillopsiaParams();
        }

        void SaveSettings()
        {
            PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(settings));
            PlayerPrefs.Save();
        }

        // ---------------------------------------------------------------- on-screen panel

        const float PanelHeight = 450f;
        const float RowHeight = 46f;

        void OnGUI()
        {
            float scale = Screen.height / PanelHeight;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = Screen.width / scale;
            BuildStyles();

            if (!panelOpen)
            {
                DrawHeadsUp(width);
                return;
            }

            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.DrawTexture(new Rect(0f, 0f, width, PanelHeight), Texture2D.whiteTexture);
            GUI.color = Color.white;

            // Keep clear of the notch and rounded corners.
            Rect safe = Screen.safeArea;
            float left = safe.xMin / scale + 12f;
            float right = (Screen.width - safe.xMax) / scale + 12f;
            GUILayout.BeginArea(new Rect(left, 8f, width - left - right, PanelHeight - 16f));

            GUILayout.BeginHorizontal(GUILayout.Height(RowHeight));
            GUILayout.Label("Oscillopsia simulator", titleStyle, GUILayout.Width(230f), GUILayout.Height(RowHeight));
            tab = GUILayout.Toolbar(tab, new[] { "Simulation", "Headset fit", "Camera & motion" },
                                    buttonStyle, GUILayout.Height(RowHeight - 6f));
            GUILayout.Space(16f);
            if (GUILayout.Button("START", buttonStyle, GUILayout.Width(130f), GUILayout.Height(RowHeight - 6f)))
            {
                ClosePanel();
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);

            if (problem.Length > 0) GUILayout.Label(problem, hintStyle);

            if (tab == 0) DrawSimulationTab();
            else if (tab == 1) DrawHeadsetTab();
            else DrawCameraTab();

            GUILayout.EndArea();
        }

        void DrawSimulationTab()
        {
            OscillopsiaParams sim = settings.sim;

            GUILayout.BeginHorizontal(GUILayout.Height(RowHeight));
            GUILayout.Label("Preset", labelStyle, GUILayout.Width(250f), GUILayout.Height(RowHeight));
            if (PresetButton("Healthy")) sim.vorGain = 1f;
            if (PresetButton("Mild")) sim.vorGain = 0.6f;
            if (PresetButton("Moderate")) sim.vorGain = 0.35f;
            if (PresetButton("Severe")) sim.vorGain = 0.1f;
            GUILayout.EndHorizontal();

            sim.vorGain = Slider("Balance reflex remaining", sim.vorGain * 100f, 0f, 100f, 5f, "{0:0} %") / 100f;
            sim.blurPersistenceSec = Slider("Blur when moving", sim.blurPersistenceSec * 1000f, 0f, 100f, 5f, "{0:0} ms") / 1000f;
            sim.saccadeThresholdDeg = Slider("Jump back after drifting", sim.saccadeThresholdDeg, 0.5f, 8f, 0.5f, "{0:0.0} deg");
            sim.stepBounce = Slider("Bounce with each step", sim.stepBounce, 0f, 3f, 0.25f, "x {0:0.00}");
            sim.pursuitCutoffHz = Slider("Steady for movements slower than", sim.pursuitCutoffHz, 0.2f, 3f, 0.1f, "{0:0.0} Hz");

            GUILayout.BeginHorizontal(GUILayout.Height(RowHeight));
            settings.effectOn = Toggle(settings.effectOn, settings.effectOn ? "Simulation: ON" : "Simulation: OFF");
            sim.saccades = Toggle(sim.saccades, "Jumps (catch-up eye movements)");
            settings.demoMotion = Toggle(settings.demoMotion, "Demo: pretend to walk");
            GUILayout.EndHorizontal();

            GUILayout.Label("Tune these until the picture matches what you see. " +
                            "\"Demo\" moves the picture by itself, for showing on a phone held in the hand.", hintStyle);
        }

        void DrawHeadsetTab()
        {
            settings.splitScreen = Toggle(settings.splitScreen,
                settings.splitScreen ? "Two images, for a headset" : "One image, no headset");
            settings.lensSeparationMm = Slider("Distance between lens centres", settings.lensSeparationMm, 50f, 75f, 0.5f, "{0:0.0} mm");
            settings.lensFocalMm = Slider("Lens strength (world size)", settings.lensFocalMm, 25f, 60f, 1f, "{0:0} mm");
            settings.distortion = Slider("Straighten curved edges", settings.distortion, 0f, 1.5f, 0.05f, "{0:0.00}");
            settings.verticalOffsetMm = Slider("Move picture up / down", settings.verticalOffsetMm, -10f, 10f, 0.5f, "{0:0.0} mm");
            GUILayout.Label(string.Format(
                "Screen measured as {0:0} mm wide. Seeing double: change the lens distance. " +
                "World looks too big: lower the lens strength number; too small: raise it. " +
                "Door frames bend inward at the edges: raise the straightening; bulge outward: lower it.",
                ScreenWidthMm()), hintStyle);
        }

        void DrawCameraTab()
        {
            GUILayout.BeginHorizontal(GUILayout.Height(RowHeight));
            string cameraLabel = !cameraAllowed ? "No camera access"
                : deviceIndex < 0 ? "No camera found"
                : cameraReady ? string.Format("{0}  ({1}x{2}, {3:0} fps)", settings.cameraName, webcam.width, webcam.height, cameraFps)
                : settings.cameraName + "  (starting)";
            GUILayout.Label(cameraLabel, labelStyle, GUILayout.Height(RowHeight));
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Next camera", buttonStyle, GUILayout.Width(150f), GUILayout.Height(RowHeight - 6f)) && cameraAllowed)
            {
                StartCamera(true);
            }
            string sizeText = settings.cameraWidth > 0 ? "Next picture size" : "Picture size: auto";
            if (GUILayout.Button(sizeText, buttonStyle, GUILayout.Width(190f), GUILayout.Height(RowHeight - 6f)) && cameraAllowed)
            {
                NextPictureSize();
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal(GUILayout.Height(RowHeight));
            float fov = settings.cameraFovDeg > 0f ? settings.cameraFovDeg : autoFovDeg;
            float newFov = SliderCore("Camera field of view", fov, 40f, 130f, 1f,
                                      settings.cameraFovDeg > 0f ? "{0:0} deg" : "{0:0} auto");
            if (Mathf.Abs(newFov - fov) > 0.01f) settings.cameraFovDeg = newFov;
            if (GUILayout.Button("Auto", buttonStyle, GUILayout.Width(70f), GUILayout.Height(RowHeight - 6f)))
            {
                settings.cameraFovDeg = 0f;
            }
            GUILayout.EndHorizontal();

            settings.zoom = Slider("Zoom (1 = life size, less = wider)", settings.zoom, 0.5f, 2.5f, 0.05f, "x {0:0.00}");
            settings.latencyMs = Slider("Camera delay correction", settings.latencyMs, 0f, 150f, 5f, "{0:0} ms");

            GUILayout.BeginHorizontal(GUILayout.Height(RowHeight));
            GUILayout.Label("Reverse direction", labelStyle, GUILayout.Width(170f), GUILayout.Height(RowHeight));
            settings.invertYaw = Toggle(settings.invertYaw, "Left / right");
            settings.invertPitch = Toggle(settings.invertPitch, "Up / down");
            settings.invertRoll = Toggle(settings.invertRoll, "Tilt");
            settings.showReadout = Toggle(settings.showReadout, "Show numbers");
            GUILayout.EndHorizontal();

            GUILayout.Label("Squarer picture sizes (such as 1440x1080) see further up and down than widescreen ones. " +
                            "Delay correction: choose the Healthy preset, shake your head gently, and pick the value where " +
                            "the world swims least. If the world follows your head instead of sliding against it, " +
                            "reverse that direction.", hintStyle);
        }

        bool PresetButton(string text)
        {
            return GUILayout.Button(text, buttonStyle, GUILayout.Height(RowHeight - 6f));
        }

        bool Toggle(bool value, string text, float width = 0f)
        {
            return width > 0f
                ? GUILayout.Toggle(value, text, buttonStyle, GUILayout.Width(width), GUILayout.Height(RowHeight - 6f))
                : GUILayout.Toggle(value, text, buttonStyle, GUILayout.Height(RowHeight - 6f));
        }

        float Slider(string label, float value, float min, float max, float step, string format)
        {
            GUILayout.BeginHorizontal(GUILayout.Height(RowHeight));
            value = SliderCore(label, value, min, max, step, format);
            GUILayout.EndHorizontal();
            return value;
        }

        float SliderCore(string label, float value, float min, float max, float step, string format)
        {
            GUILayout.Label(label, labelStyle, GUILayout.Width(250f), GUILayout.Height(RowHeight));
            if (GUILayout.Button("-", buttonStyle, GUILayout.Width(50f), GUILayout.Height(RowHeight - 6f))) value -= step;
            GUILayout.BeginVertical(GUILayout.Height(RowHeight));
            GUILayout.Space((RowHeight - 30f) * 0.5f);
            value = GUILayout.HorizontalSlider(value, min, max, sliderStyle, thumbStyle);
            GUILayout.EndVertical();
            if (GUILayout.Button("+", buttonStyle, GUILayout.Width(50f), GUILayout.Height(RowHeight - 6f))) value += step;
            value = Mathf.Clamp(value, min, max);
            GUILayout.Label(string.Format(format, value), valueStyle, GUILayout.Width(95f), GUILayout.Height(RowHeight));
            return value;
        }

        // Messages while the panel is closed, repeated in front of each eye.
        void DrawHeadsUp(float width)
        {
            string text = "";
            if (problem.Length > 0) text = problem;
            else if (Time.unscaledTime < toastUntil) text = toast;
            if (settings.showReadout && readout.Length > 0) text = text.Length > 0 ? text + "\n" + readout : readout;
            if (text.Length == 0) return;

            int eyes = settings.splitScreen ? 2 : 1;
            for (int eye = 0; eye < eyes; eye++)
            {
                float centre = (settings.splitScreen ? geometry.EyeCenters[eye * 2] : 0.5f) * width;
                var box = new Rect(centre - 190f, PanelHeight * 0.5f - 70f, 380f, 140f);
                GUI.color = new Color(0f, 0f, 0f, 0.55f);
                GUI.DrawTexture(box, Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(box, text, hudStyle);
            }
        }

        void BuildStyles()
        {
            if (labelStyle != null) return;
            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 17, alignment = TextAnchor.MiddleLeft, wordWrap = false };
            labelStyle.normal.textColor = Color.white;
            valueStyle = new GUIStyle(labelStyle) { alignment = TextAnchor.MiddleRight };
            titleStyle = new GUIStyle(labelStyle) { fontSize = 20, fontStyle = FontStyle.Bold };
            hintStyle = new GUIStyle(labelStyle) { fontSize = 14, wordWrap = true, alignment = TextAnchor.UpperLeft };
            hintStyle.normal.textColor = new Color(0.85f, 0.85f, 0.85f);
            hudStyle = new GUIStyle(labelStyle) { fontSize = 13, wordWrap = true, alignment = TextAnchor.MiddleCenter };
            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 16 };
            sliderStyle = new GUIStyle(GUI.skin.horizontalSlider) { fixedHeight = 30f };
            thumbStyle = new GUIStyle(GUI.skin.horizontalSliderThumb) { fixedHeight = 30f, fixedWidth = 34f };
        }
    }
}
