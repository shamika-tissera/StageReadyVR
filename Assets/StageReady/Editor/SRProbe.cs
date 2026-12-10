// Temporary probe: lists Mesh LOD related editor APIs available in this Unity version.
using System;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;

namespace StageReady.EditorTools
{
    public static class SRProbe
    {
        public static string MeshLod()
        {
            var sb = new StringBuilder();
            var asms = new[] { typeof(Editor).Assembly, typeof(UnityEngine.Mesh).Assembly, typeof(ModelImporter).Assembly };
            foreach (var a in asms.Distinct())
                foreach (var t in a.GetTypes().Where(t => t.Name.IndexOf("Lod", StringComparison.OrdinalIgnoreCase) >= 0 && t.Name.IndexOf("Mesh", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    sb.AppendLine("TYPE " + t.FullName + " (" + a.GetName().Name + ")");
                    foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                        sb.AppendLine("   " + m);
                }
            foreach (var p in typeof(ModelImporter).GetProperties().Where(p => p.Name.IndexOf("lod", StringComparison.OrdinalIgnoreCase) >= 0))
                sb.AppendLine("ModelImporter." + p.Name + " : " + p.PropertyType.Name);
            foreach (var p in typeof(UnityEngine.Mesh).GetProperties().Where(p => p.Name.IndexOf("lod", StringComparison.OrdinalIgnoreCase) >= 0))
                sb.AppendLine("Mesh." + p.Name + " : " + p.PropertyType.Name);
            foreach (var p in typeof(UnityEngine.Renderer).GetProperties().Where(p => p.Name.IndexOf("lod", StringComparison.OrdinalIgnoreCase) >= 0))
                sb.AppendLine("Renderer." + p.Name + " : " + p.PropertyType.Name);
            return sb.ToString();
        }
    }
}
