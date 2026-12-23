// Adds an "Oscillopsia" menu that creates the scene and applies the iPhone build
// settings the app needs, so nothing has to be wired up by hand.

using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OscillopsiaSim.EditorTools
{
    public static class OscillopsiaSetup
    {
        const string ScenePath = "Assets/Oscillopsia.unity";
        const string CameraReason =
            "The camera shows the world in front of you inside the headset, with simulated oscillopsia applied.";

        [MenuItem("Oscillopsia/Set Up Scene and iPhone Settings")]
        public static void SetUp()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            // A scene holding nothing but the simulator; it builds its own camera at run time.
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var simulator = new GameObject("Oscillopsia Simulator");
            simulator.AddComponent<OscillopsiaApp>();
            simulator.AddComponent<AudioListener>();    // only to keep Unity from warning that none exists
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                EditorUtility.DisplayDialog("Oscillopsia", "Could not save " + ScenePath + ".", "OK");
                return;
            }

            // Make it the scene the app starts in, keeping any others after it.
            var scenes = new List<EditorBuildSettingsScene> { new EditorBuildSettingsScene(ScenePath, true) };
            foreach (EditorBuildSettingsScene existing in EditorBuildSettings.scenes)
            {
                if (existing.path != ScenePath) scenes.Add(existing);
            }
            EditorBuildSettings.scenes = scenes.ToArray();

            // iOS refuses camera access (and closes the app) without a stated reason.
            PlayerSettings.iOS.cameraUsageDescription = CameraReason;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.statusBarHidden = true;
            PlayerSettings.iOS.requiresFullScreen = true;
            PlayerSettings.iOS.hideHomeButton = true;
            PlayerSettings.accelerometerFrequency = 100;

            bool inputChanged = EnableClassicInput();
            AssetDatabase.SaveAssets();

            string message =
                "Created " + ScenePath + " and applied the iPhone settings.\n\n" +
                "Press Play to preview with canned movement.\n\n" +
                "To put it on a phone: File > Build Settings (or Build Profiles) > iOS > Switch Platform > Build, " +
                "then open the result in Xcode on a Mac, choose your signing team, and run it on the iPhone.";
            if (inputChanged)
            {
                message += "\n\nActive Input Handling was changed to \"Both\" so the motion sensors can be read. " +
                           "Restart the Unity editor for that to take effect.";
            }
            EditorUtility.DisplayDialog("Oscillopsia", message, "OK");
        }

        // The app reads the gyroscope through Unity's classic input API. Projects made
        // from recent templates switch that API off; turn it back on alongside the new one.
        static bool EnableClassicInput()
        {
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (assets == null || assets.Length == 0) return false;
            var player = new SerializedObject(assets[0]);
            SerializedProperty handler = player.FindProperty("activeInputHandler");
            if (handler == null || handler.intValue != 1) return false;   // 0 = classic, 2 = both
            handler.intValue = 2;
            player.ApplyModifiedProperties();
            return true;
        }

        // Offer the setup once, the first time the project is opened with these files in it.
        [InitializeOnLoadMethod]
        static void OfferSetupOnce()
        {
            EditorApplication.delayCall += () =>
            {
                string key = "OscillopsiaSim.SetupOffered." + Application.dataPath;
                if (File.Exists(ScenePath) || EditorPrefs.GetBool(key, false)) return;
                EditorPrefs.SetBool(key, true);
                if (EditorUtility.DisplayDialog("Oscillopsia",
                        "Create the simulator scene and apply the iPhone build settings now?\n\n" +
                        "You can also do this later from the Oscillopsia menu.", "Set up", "Not now"))
                {
                    SetUp();
                }
            };
        }
    }
}
