using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRPaths
    {
        static string P(Transform t) => t.parent ? P(t.parent) + " > " + t.name : t.name;

        public static string Report()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Open scene: " + EditorSceneManager.GetActiveScene().path + " dirty=" + EditorSceneManager.GetActiveScene().isDirty);
            int areas = 0;
            foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
            {
                if (!mb) continue;
                string t = mb.GetType().Name;
                if (t.Contains("TeleportationArea") || t.Contains("TeleportationAnchor")) { if (areas++ < 6) sb.AppendLine($"{t}: {P(mb.transform)}"); continue; }
                if (t.Contains("Provider") || t.Contains("LocomotionMediator") || t.Contains("XROrigin") || t.Contains("TeleportInteractor"))
                    sb.AppendLine($"{t}: {P(mb.transform)}");
            }
            sb.AppendLine("teleport areas total: " + areas);
            foreach (var p in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().Where(p => p.name.Contains("meta") || p.name.Contains("openxr") || p.name.Contains("interaction")))
                sb.AppendLine($"pkg {p.displayName} | {p.name} {p.version} | {p.source}");
            return sb.ToString();
        }
    }
}
