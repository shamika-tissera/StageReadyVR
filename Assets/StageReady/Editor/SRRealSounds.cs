// Stage Ready - real recorded sounds (Freesound, CC0) instead of the synthesised placeholders.
// The room sounds were replaced file for file in Assets/StageReady/Audio, so the scenes keep their references.
// The poke buttons used the backstage cue chime as their click: ApplyButtonClicks points them at button_click.wav.
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StageReady.EditorTools
{
    public static class SRRealSounds
    {
        const string ClickPath = "Assets/StageReady/Audio/button_click.wav";
        static readonly string[] Scenes =
        {
            "Assets/StageReady/Scenes/ConferenceHall.unity",
            "Assets/StageReady/Scenes/BoardRoom.unity",
            "Assets/StageReady/Scenes/MainMenu.unity",
        };

        [MenuItem("Stage Ready/Sounds/Use the Real Button Click", priority = 300)]
        static void Menu() => Debug.Log(ApplyButtonClicks());

        [MenuItem("Stage Ready/Sounds/Sound Report", priority = 301)]
        static void MenuReport() => Debug.Log(Report());

        static bool AnyDirty()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) return true;
            return false;
        }

        /// <summary>Every poke button (SRButtonFeedback) in the three scenes plays the recorded button click. Saves.</summary>
        public static string ApplyButtonClicks()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            if (AnyDirty()) return "NOT RUN: an open scene has unsaved changes.\n" + SRBuildSafe.OpenScenes();
            AssetDatabase.Refresh();
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(ClickPath);
            if (!clip) return "NOT RUN: " + ClickPath + " is not imported";
            var sb = new StringBuilder();
            foreach (var path in Scenes)
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                int n = 0;
                foreach (var fb in Object.FindObjectsByType<SRButtonFeedback>(FindObjectsInactive.Include))
                {
                    var src = fb.clickSound ? fb.clickSound : fb.GetComponent<AudioSource>();
                    if (!src) continue;
                    Undo.RecordObject(src, "Real button click");
                    src.clip = clip;
                    EditorUtility.SetDirty(src);
                    if (!fb.clickSound) { Undo.RecordObject(fb, "Real button click"); fb.clickSound = src; EditorUtility.SetDirty(fb); }
                    n++;
                }
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                sb.AppendLine($"{path}: {n} button(s) now use {System.IO.Path.GetFileName(ClickPath)}");
            }
            return sb.ToString();
        }

        /// <summary>Every AudioSource in the three scenes and the clip it plays (read only).</summary>
        public static string Report()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            if (AnyDirty()) return "NOT RUN: unsaved changes.\n" + SRBuildSafe.OpenScenes();
            var sb = new StringBuilder();
            foreach (var path in Scenes)
            {
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                sb.AppendLine("== " + path);
                foreach (var a in Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include))
                {
                    var c = a.clip;
                    string info = c ? $"{c.name} {c.length:0.0}s {c.frequency}Hz ch{c.channels}" : "(no clip)";
                    sb.AppendLine($"  {a.name}: {info} vol {a.volume:0.00} loop {a.loop} 3D {a.spatialBlend:0.0}");
                }
            }
            return sb.ToString();
        }
    }
}
