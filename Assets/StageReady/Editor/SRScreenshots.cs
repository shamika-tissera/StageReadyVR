// Stage Ready - renders PNG check shots from fixed camera positions into
// <project>/StageReadyScreenshots/ using a temporary camera and a RenderTexture.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace StageReady.EditorTools
{
    public static class SRScreenshots
    {
        public struct View
        {
            public string name; public Vector3 position; public Vector3 lookAt; public float fov;
            public View(string n, Vector3 p, Vector3 l, float f) { name = n; position = p; lookAt = l; fov = f; }
        }

        public static readonly View[] HallViews =
        {
            new View("Hall_01_SpeakerView_Podium", new Vector3(4.2f, 2.75f, -2.9f), new Vector3(1.5f, 2.2f, 12f), 80f),
            new View("Hall_02_AudienceView_Stage", new Vector3(-0.4f, 2.3f, 10.6f), new Vector3(0.5f, 3.6f, -5f), 70f),
            new View("Hall_03_Backstage_Start", new Vector3(2f, 2.75f, -10.3f), new Vector3(10.3f, 2.4f, -7f), 85f),
            new View("Hall_04_Wide_Overview", new Vector3(11.5f, 7.6f, 21f), new Vector3(-1.5f, 1.2f, -2f), 72f),
            new View("Hall_05_Windows_Skyline", new Vector3(5f, 3.8f, 13f), new Vector3(-13f, 6.6f, 9f), 75f),
            new View("Hall_06_Podium_Props", new Vector3(4.95f, 2.75f, -1.45f), new Vector3(4.2f, 2.2f, -2.25f), 55f),
            new View("Hall_07_Backstage_Door", new Vector3(5.2f, 2.6f, -11.2f), new Vector3(9.5f, 2.2f, -7.2f), 80f),
            new View("Hall_08_Audience_Faces", new Vector3(-0.2f, 2.0f, 1.6f), new Vector3(-2.2f, 1.0f, 5.5f), 55f),
            new View("Hall_09_StageManager", new Vector3(5.6f, 2.7f, -9.6f), new Vector3(7.2f, 2.2f, -8.2f), 45f),
            new View("Hall_10_GreenRoom", new Vector3(5.3f, 2.6f, -8.4f), new Vector3(5.3f, 1.4f, -11.6f), 70f),
            new View("Hall_11_StageCorner_Plant", new Vector3(6.5f, 2.6f, 1.5f), new Vector3(9.3f, 1.8f, -0.9f), 60f),
            new View("Hall_12_Seated_Side", new Vector3(0.05f, 1.2f, 3.05f), new Vector3(-2.6f, 0.75f, 3.05f), 55f),
            new View("Hall_13_Hands_FrontRows", new Vector3(-1.6f, 1.35f, 1.2f), new Vector3(-2.6f, 0.75f, 3.6f), 55f),
            new View("Hall_14_Makeup_Counter", new Vector3(0.4f, 2.6f, -9.0f), new Vector3(-0.95f, 1.9f, -10.2f), 55f),
            new View("Hall_15_Hands_Close", new Vector3(-1.2f, 1.05f, 2.1f), new Vector3(-1.7f, 0.65f, 3.1f), 55f),
            new View("Hall_16_Hands_Close_R", new Vector3(1.2f, 1.05f, 2.1f), new Vector3(1.7f, 0.65f, 3.1f), 55f),
        };

        public static readonly View[] BoardRoomViews =
        {
            new View("Board_01_PresenterView", new Vector3(0f, 1.65f, -3.7f), new Vector3(0f, 1.1f, 3f), 80f),
            new View("Board_02_CEO_View", new Vector3(0f, 1.45f, 2.85f), new Vector3(0f, 1.3f, -4f), 75f),
            new View("Board_03_Corridor_Start", new Vector3(-6.6f, 1.65f, -2.8f), new Vector3(-3f, 1.3f, -2.8f), 85f),
            new View("Board_04_Wide_Overview", new Vector3(2.75f, 2.8f, -4.3f), new Vector3(-1.2f, 0.7f, 1.8f), 80f),
            new View("Board_05_Window_Skyline", new Vector3(-1.5f, 1.6f, 1.5f), new Vector3(1f, 2.2f, 30f), 75f),
            new View("Board_06_Table_Props", new Vector3(0.9f, 1.4f, -3.3f), new Vector3(0.1f, 0.75f, -2.1f), 60f),
            new View("Board_07_Faces_Left", new Vector3(0.35f, 1.35f, -1.2f), new Vector3(-1.2f, 1.15f, 0.2f), 55f),
            new View("Board_08_Faces_Right", new Vector3(-0.35f, 1.35f, -1.2f), new Vector3(1.2f, 1.15f, 0.2f), 55f),
            new View("Board_09_Credenza", new Vector3(0.2f, 1.45f, 1.3f), new Vector3(-3f, 0.7f, 1.3f), 60f),
            new View("Board_10_Clock", new Vector3(1.4f, 1.9f, -2.4f), new Vector3(3f, 2.3f, -2.4f), 45f),
            new View("Board_11_Seated_Side", new Vector3(-1.25f, 0.95f, -3.3f), new Vector3(-1.2f, 0.65f, -1.75f), 55f),
            new View("Board_12_Laptop_Closeup", new Vector3(0.35f, 1.2f, -1.55f), new Vector3(-0.6f, 0.8f, -1.75f), 55f),
            new View("Board_13_Hands_Closeup", new Vector3(-0.25f, 1.2f, -2.35f), new Vector3(0.62f, 0.8f, -1.6f), 55f),
            new View("Board_14_Credenza_Closeup", new Vector3(-0.9f, 1.35f, 1.35f), new Vector3(-2.55f, 0.75f, 1.35f), 60f),
            new View("Board_15_Corner_Plant", new Vector3(0.6f, 1.6f, -1.6f), new Vector3(2.6f, 0.7f, -3.6f), 60f),
            new View("Board_16_Stationery", new Vector3(0.55f, 1.12f, 0.35f), new Vector3(0.05f, 0.76f, 0.9f), 50f),
            new View("Board_17_Hands_Left", new Vector3(0.1f, 1.15f, -0.2f), new Vector3(-0.55f, 0.78f, 0.45f), 50f),
            new View("Board_18_Typist_Side", new Vector3(-0.55f, 0.84f, -1.12f), new Vector3(-0.58f, 0.78f, -0.65f), 45f),
            new View("Board_19_Typist_Front", new Vector3(-0.1f, 1.0f, -0.65f), new Vector3(-0.6f, 0.77f, -0.65f), 50f),
        };

        public static string CaptureHall() => Capture(HallViews);
        public static string CaptureBoardRoom() => Capture(BoardRoomViews);

        [MenuItem("Stage Ready/Capture Check Screenshots (current scene)", priority = 50)]
        static void MenuCapture()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            Debug.Log(Capture(scene.Contains("Board") ? BoardRoomViews : HallViews));
        }

        public static string Capture(IEnumerable<View> views, int width = 1280, int height = 720)
        {
            var log = new StringBuilder();
            string folder = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReadyScreenshots");
            Directory.CreateDirectory(folder);

            // Let particles show up in edit mode.
            foreach (var ps in Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Exclude))
                if (ps.main.prewarm || ps.main.maxParticles > 0) ps.Simulate(12f, true, true);

            var go = new GameObject("~StageReadyScreenshotCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.nearClipPlane = 0.03f;
            cam.farClipPlane = 1500f;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.allowMSAA = true;
            var data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                foreach (var v in views)
                {
                    go.transform.position = v.position;
                    go.transform.rotation = Quaternion.LookRotation(v.lookAt - v.position, Vector3.up);
                    cam.fieldOfView = v.fov;
                    cam.targetTexture = rt;

                    var request = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
                    else cam.Render();

                    var prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prev;
                    string file = Path.Combine(folder, v.name + ".png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    log.AppendLine("Screenshot: " + file);
                }
            }
            finally
            {
                cam.targetTexture = null;
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
            }
            return log.ToString();
        }
    }
}
