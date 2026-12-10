// Stage Ready - one-off project helpers.
// EnableXRSimulator: imports the XR Interaction Toolkit's "XR Interaction Simulator" sample (official Unity sample)
// and turns on "Use XR Interaction Simulator in scenes", so you can test in Play mode with keyboard + mouse.
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager.UI;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRSetup
    {
        [MenuItem("Stage Ready/Enable XR Simulator (play without headset)", priority = 80)]
        static void Menu() { Debug.Log(ImportSimulatorSample()); Debug.Log(LinkSimulator()); }


        /// <summary>Saves a copy of every open scene that has unsaved changes into Scenes/Backups (nothing is overwritten).</summary>
        public static string BackupOpenScenes()
        {
            var log = new System.Text.StringBuilder();
            SRKit.EnsureFolder(SRKit.ScenesFolder + "/Backups");
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            {
                var sc = EditorSceneManager.GetSceneAt(i);
                if (!sc.isDirty || string.IsNullOrEmpty(sc.name)) { log.AppendLine($"{sc.name}: no unsaved changes"); continue; }
                string path = $"{SRKit.ScenesFolder}/Backups/{sc.name}_unsaved_{System.DateTime.Now:yyyyMMdd_HHmm}.unity";
                bool ok = EditorSceneManager.SaveScene(sc, path, true);
                log.AppendLine($"{sc.name}: unsaved changes copied to {path} ({ok})");
            }
            return log.ToString();
        }

        public static string ImportSimulatorSample()
        {
            var pkg = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.unity.xr.interaction.toolkit/package.json");
            if (pkg == null) return "XR Interaction Toolkit package not found.";
            var samples = Sample.FindByPackage(pkg.name, pkg.version).ToList();
            var sim = samples.FirstOrDefault(s => s.displayName.Contains("Interaction Simulator"));
            if (string.IsNullOrEmpty(sim.displayName)) sim = samples.FirstOrDefault(s => s.displayName.Contains("Device Simulator"));
            if (string.IsNullOrEmpty(sim.displayName))
                return "No simulator sample found. Samples: " + string.Join(", ", samples.Select(s => s.displayName));
            if (sim.isImported) return $"Sample '{sim.displayName}' already imported at {sim.importPath}";
            bool ok = sim.Import(Sample.ImportOptions.HideImportWindow);
            AssetDatabase.Refresh();
            return $"Imported sample '{sim.displayName}' ({pkg.version}): {ok} -> {sim.importPath}";
        }

        public static string LinkSimulator()
        {
            // pick the simulator itself (not its "... UI" overlay prefab)
            var candidates = AssetDatabase.FindAssets("t:Prefab Simulator").Select(AssetDatabase.GUIDToAssetPath).ToList();
            string pick = candidates.FirstOrDefault(p => System.IO.Path.GetFileNameWithoutExtension(p) == "XR Interaction Simulator")
                          ?? candidates.FirstOrDefault(p => System.IO.Path.GetFileNameWithoutExtension(p) == "XR Device Simulator");
            var prefabGuid = pick != null ? AssetDatabase.AssetPathToGUID(pick) : null;
            if (prefabGuid == null) return "Simulator prefab not found yet (import may still be running).";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(prefabGuid));

            var settingsGuid = AssetDatabase.FindAssets("XRDeviceSimulatorSettings").FirstOrDefault();
            if (settingsGuid == null) return "XRDeviceSimulatorSettings asset not found.";
            var settings = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(settingsGuid));
            var so = new SerializedObject(settings);
            so.FindProperty("m_AutomaticallyInstantiateSimulatorPrefab").boolValue = true;
            so.FindProperty("m_AutomaticallyInstantiateInEditorOnly").boolValue = true;
            var useClassic = so.FindProperty("m_UseClassic");
            if (useClassic != null) useClassic.boolValue = prefab.name.Contains("Device Simulator");
            so.FindProperty("m_SimulatorPrefab").objectReferenceValue = prefab;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            return $"XR simulator enabled in Play mode (editor only) using '{AssetDatabase.GetAssetPath(prefab)}'.";
        }
    }
}
