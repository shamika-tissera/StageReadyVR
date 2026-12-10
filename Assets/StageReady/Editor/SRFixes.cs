// Stage Ready - one-off scene fixes and the Play mode test entry points for the bridge.
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRFixes
    {
        const string MainMenu = "Assets/StageReady/Scenes/MainMenu.unity";

        /// <summary>The main menu was playing the crowd murmur loop: a menu should be quiet.</summary>
        public static string QuietMainMenu()
        {
            var scene = EditorSceneManager.OpenScene(MainMenu, OpenSceneMode.Single);
            int n = 0;
            foreach (var a in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<AudioSource>(true)))
            {
                if (!a.loop || !a.playOnAwake) continue;
                a.playOnAwake = false;
                a.Stop();
                a.enabled = false;
                n++;
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return $"Main menu: switched off {n} looping sound(s)";
        }

        public static string OpenMainMenu()
        {
            EditorSceneManager.OpenScene(MainMenu, OpenSceneMode.Single);
            return "opened MainMenu";
        }

        // ---- Play mode (the bridge only runs calls with PlayTest in the name while playing)
        public static string PlayTestRunHall() => SRAutoTest.Start("hall");
        public static string PlayTestRunBoard() => SRAutoTest.Start("board");
        public static string PlayTestRunAll() => SRAutoTest.Start("menu hall board");
        public static string PlayTestReport() => SRAutoTest.Report();

        /// <summary>Copies files out of the newest project backup zip into Temp_Restore/ (same relative paths).</summary>
        public static string RestoreScriptsFromBackup()
        {
            string project = System.IO.Directory.GetParent(Application.dataPath).FullName;
            string home = System.IO.Directory.GetParent(project).FullName;
            var zip = System.IO.Directory.GetFiles(home, "StageReady_backup_*.zip").OrderByDescending(System.IO.File.GetLastWriteTimeUtc).FirstOrDefault();
            if (zip == null) return "no backup zip in " + home;
            string outDir = System.IO.Path.Combine(project, "Temp_Restore");
            System.IO.Directory.CreateDirectory(outDir);
            var sb = new System.Text.StringBuilder("from " + zip + "\n");
            using (var z = System.IO.Compression.ZipFile.OpenRead(zip))
                foreach (var e in z.Entries)
                {
                    string n = e.FullName.Replace('\\', '/');
                    if (!n.EndsWith("Scripts/PptxRenderer.cs")) continue;
                    string dst = System.IO.Path.Combine(outDir, System.IO.Path.GetFileName(n));
                    using (var src = e.Open()) using (var f = System.IO.File.Create(dst)) src.CopyTo(f);
                    sb.AppendLine(n + " -> " + dst + " (" + new System.IO.FileInfo(dst).Length + " bytes)");
                }
            return sb.ToString();
        }

        /// <summary>Board room: the doorway between the corridor and the room had no floor (a gap under the door).</summary>
        public static string FixFloors()
        {
            var sb = new System.Text.StringBuilder();
            var scene = EditorSceneManager.OpenScene("Assets/StageReady/Scenes/BoardRoom.unity", OpenSceneMode.Single);
            var all = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList();
            var corridor = all.FirstOrDefault(t => t.name == "Corridor_Floor");
            var carpet = all.FirstOrDefault(t => t.name == "Floor_Carpet");
            var old = all.FirstOrDefault(t => t.name == "Door_Threshold");
            if (old) Object.DestroyImmediate(old.gameObject);
            if (corridor && carpet)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = "Door_Threshold";
                go.transform.SetParent(carpet.parent, true);
                // carpet / corridor tops are at y 0; the wall opening is x -3.2..-3.0, z -3.3..-2.3
                go.transform.position = new Vector3(-3.1f, -0.1f, -2.8f);
                go.transform.rotation = Quaternion.identity;
                go.transform.localScale = new Vector3(0.24f, 0.2f, 1.04f);
                var mr = go.GetComponent<MeshRenderer>();
                mr.sharedMaterial = corridor.GetComponent<MeshRenderer>().sharedMaterial;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(corridor.gameObject));
                go.layer = corridor.gameObject.layer;
                sb.AppendLine("Board room: filled the doorway floor gap");
            }
            else sb.AppendLine("Board room: floors not found");
            var cam = Object.FindAnyObjectByType<OVRCameraRig>()?.transform.Find("TrackingSpace/CenterEyeAnchor")?.GetComponent<Camera>();
            sb.AppendLine($"board camera clear={cam?.clearFlags} skybox={(RenderSettings.skybox ? RenderSettings.skybox.name : "none")}");
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            var hall = EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            cam = Object.FindAnyObjectByType<OVRCameraRig>()?.transform.Find("TrackingSpace/CenterEyeAnchor")?.GetComponent<Camera>();
            sb.AppendLine($"hall camera clear={cam?.clearFlags} skybox={(RenderSettings.skybox ? RenderSettings.skybox.name : "none")}");
            return sb.ToString();
        }
    }
}
