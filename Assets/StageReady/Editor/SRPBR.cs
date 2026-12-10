// Stage Ready - photographic (PBR) material library.
// Real scanned materials from ambientCG (CC0) are layered onto the builders' materials by name:
// colour map, OpenGL normal map and a packed mask (R metallic, G ambient occlusion, A smoothness).
// SRKit.Lit() calls Apply() for every material it creates, so the builders do not need to change.
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRPBR
    {
        public const string PbrFolder = SRKit.TexturesFolder + "/PBR";

        public class Spec
        {
            public string id;            // ambientCG asset id (folder under Textures/PBR)
            public Color tint = Color.white;
            public float scale = 1f;      // texture repeats per builder UV unit
            public float normal = 1f;     // normal map strength
            public float smooth = 1f;     // multiplier on the mask's smoothness
            public float metallic = 0f;   // used when the asset has no metal map
            public float ao = 1f;         // occlusion strength
            public bool keepBase;         // keep the builder's own colour texture (only add relief)
            public Spec(string id) { this.id = id; }
        }

        static Spec S(string id, Color tint, float scale = 1f, float normal = 1f, float smooth = 1f, float ao = 1f, bool keepBase = false)
            => new Spec(id) { tint = tint, scale = scale, normal = normal, smooth = smooth, ao = ao, keepBase = keepBase };

        static Color C(float r, float g, float b) => new Color(r, g, b, 1f);

        /// <summary>Builder material name -> scanned material. Scale = builder metres-per-UV / real metres per texture tile.</summary>
        public static readonly Dictionary<string, Spec> Table = new Dictionary<string, Spec>
        {
            // ---- conference hall
            ["M_Carpet_Red"] = S("Carpet016", C(0.62f, 0.13f, 0.14f), 1.5f / 0.9f, 1.2f, 0.6f),
            ["M_Wood_StageFloor"] = S("WoodFloor064", C(0.92f, 0.86f, 0.8f), 2.4f / 2.2f, 1f, 0.75f),
            ["M_Wood_WallPanel"] = S("Wood066", C(0.95f, 0.9f, 0.86f), 1.2f / 1.6f, 0.8f, 0.7f),
            ["M_Wood_Rail"] = S("Wood066", C(0.9f, 0.84f, 0.8f), 1f / 1.2f, 0.8f, 0.8f),
            ["M_Door_Wood"] = S("Wood066", C(0.92f, 0.86f, 0.82f), 1f, 0.8f, 0.7f),
            ["M_Podium_Wood"] = S("Wood066", C(1.05f, 1f, 0.95f), 1f, 0.7f, 0.85f),
            ["M_Plaster_Wall"] = S("PaintedPlaster017", C(0.93f, 0.87f, 0.79f), 2f / 2.5f, 0.5f, 0.4f),
            ["M_Ceiling_Acoustic"] = S("Fabric030", C(0.16f, 0.16f, 0.17f), 1.2f / 0.6f, 0.8f, 0.3f),
            ["M_Curtain_RedVelvet"] = S("Fabric026", Color.white, 3f, 0.9f, 0.55f, 1f, true),
            ["M_Seat_Fabric"] = S("Fabric026", C(0.85f, 0.42f, 0.42f), 2f, 1f, 0.5f),
            ["M_Acoustic_Panel"] = S("Fabric030", C(0.55f, 0.2f, 0.22f), 2f / 0.7f, 1f, 0.4f),
            ["M_Chair_Fabric"] = S("Fabric030", C(0.22f, 0.22f, 0.25f), 3f, 1f, 0.4f),
            ["M_Couch_Fabric"] = S("Fabric030", C(0.42f, 0.47f, 0.6f), 3f, 1f, 0.4f),
            ["M_Backstage_Floor"] = S("Concrete047A", C(0.72f, 0.72f, 0.74f), 2f / 2f, 1f, 0.9f),
            ["M_Backstage_Wall"] = S("Plaster001", C(0.6f, 0.61f, 0.64f), 2f / 2.5f, 0.35f, 0.4f),
            ["M_Metal_Brushed"] = S("Metal032", C(0.95f, 0.95f, 0.97f), 1f, 0.4f, 1f),
            ["M_Truss_Aluminium"] = S("Metal032", C(0.9f, 0.9f, 0.92f), 1f, 0.4f, 0.9f),
            ["M_Laser_Body"] = S("Metal032", C(0.9f, 0.9f, 0.92f), 2f, 0.3f, 1f),
            // ---- board room
            ["M_BR_Carpet_Grey"] = S("Carpet012", C(0.95f, 0.95f, 0.98f), 1.5f / 0.9f, 1.2f, 0.6f),
            ["M_BR_Ceiling_Tile"] = S("OfficeCeiling001", C(0.97f, 0.97f, 0.97f), 1.2f / 3.6f, 0.8f, 0.6f),
            ["M_BR_Wall_Paint"] = S("Plaster001", C(0.86f, 0.85f, 0.82f), 2f / 2.5f, 0.3f, 0.4f),
            ["M_BR_Wood_FeatureWall"] = S("Wood049", C(0.95f, 0.9f, 0.84f), 1f, 0.8f, 0.7f),
            ["M_BR_Table_Walnut"] = S("Wood051", C(1.1f, 1.02f, 0.96f), 1f, 0.6f, 1.25f),
            ["M_BR_Chair_Leather"] = S("Leather026", C(0.75f, 0.75f, 0.78f), 2f, 0.8f, 0.85f),
            ["M_BR_Cabinet_White"] = S("Wood049", C(1f, 0.95f, 0.9f), 1f, 0.6f, 0.75f),
            ["M_BR_Laptop_Aluminium"] = S("Metal032", C(0.95f, 0.95f, 0.97f), 2f, 0.25f, 1f),
        };

        public static int Applied;

        /// <summary>Upgrade a material if a scanned material is registered for its name. Safe to call repeatedly.</summary>
        public static void Apply(Material m)
        {
            if (m == null || !Table.TryGetValue(m.name, out var s)) return;
            string dir = $"{PbrFolder}/{s.id}";
            var col = LoadTex($"{dir}/{s.id}_Color.jpg", TexKind.Color);
            var nor = LoadTex($"{dir}/{s.id}_Normal.png", TexKind.Normal);
            var mask = LoadTex($"{dir}/{s.id}_MAOS.png", TexKind.Mask);
            if (col == null && nor == null) { SRKit.Log.AppendLine($"PBR textures missing for {m.name} ({s.id})"); return; }

            if (!s.keepBase && col != null)
            {
                m.SetTexture("_BaseMap", col);
                m.SetColor("_BaseColor", s.tint);
            }
            var scale = new Vector2(s.scale, s.scale);
            m.SetTextureScale("_BaseMap", scale);
            if (nor != null)
            {
                m.SetTexture("_BumpMap", nor);
                m.SetFloat("_BumpScale", s.normal);
                m.EnableKeyword("_NORMALMAP");
            }
            if (mask != null)
            {
                m.SetTexture("_MetallicGlossMap", mask);
                m.EnableKeyword("_METALLICSPECGLOSSMAP");
                m.SetFloat("_SmoothnessTextureChannel", 0f);
                m.SetFloat("_Smoothness", Mathf.Clamp01(s.smooth));
                m.SetTexture("_OcclusionMap", mask);
                m.SetFloat("_OcclusionStrength", s.ao);
                m.EnableKeyword("_OCCLUSIONMAP");
            }
            EditorUtility.SetDirty(m);
            Applied++;
        }

        public enum TexKind { Color, Normal, Mask }

        public static Texture2D LoadTex(string path, TexKind kind, int maxSize = 1024)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) return null;
            bool changed = false;
            var type = kind == TexKind.Normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (imp.textureType != type) { imp.textureType = type; changed = true; }
            bool srgb = kind == TexKind.Color;
            if (imp.sRGBTexture != srgb) { imp.sRGBTexture = srgb; changed = true; }
            if (kind == TexKind.Mask && imp.alphaSource != TextureImporterAlphaSource.FromInput) { imp.alphaSource = TextureImporterAlphaSource.FromInput; changed = true; }
            if (imp.maxTextureSize != maxSize) { imp.maxTextureSize = maxSize; changed = true; }
            if (imp.wrapMode != TextureWrapMode.Repeat) { imp.wrapMode = TextureWrapMode.Repeat; changed = true; }
            if (imp.anisoLevel != 4) { imp.anisoLevel = 4; changed = true; }
            if (imp.mipmapEnabled == false) { imp.mipmapEnabled = true; changed = true; }
            if (changed) imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ------------------------------------------------------------------ asset delivery
        /// <summary>Unpacks the asset zips Claude copied to "Claude outputs/import" into Assets/StageReady.</summary>
        public static string ExtractImportZips()
        {
            var log = new System.Text.StringBuilder();
            string project = Directory.GetParent(Application.dataPath).FullName;
            string inbox = Path.Combine(project, "Claude outputs", "import");
            if (!Directory.Exists(inbox)) return "No import folder.";
            var map = new Dictionary<string, string>
            {
                ["PBR"] = "Assets/StageReady/Textures/PBR",
                ["Models"] = "Assets/StageReady/Models",
                ["HDRI"] = "Assets/StageReady/Textures/HDRI",
                ["Rocketbox"] = "Assets/StageReady/Characters/Rocketbox",
            };
            int n = 0;
            foreach (var zipPath in Directory.GetFiles(inbox, "*.zip"))
            {
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    foreach (var e in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(e.Name)) continue;
                        string full = e.FullName.Replace('\\', '/');
                        int slash = full.IndexOf('/');
                        if (slash < 0 || !map.TryGetValue(full.Substring(0, slash), out var dest)) continue;
                        string target = Path.Combine(project, dest, full.Substring(slash + 1));
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        e.ExtractToFile(target, true);
                        n++;
                    }
                }
                File.Delete(zipPath);
                log.AppendLine("Unpacked " + Path.GetFileName(zipPath));
            }
            AssetDatabase.Refresh();
            log.AppendLine($"{n} files extracted.");
            return log.ToString();
        }

        /// <summary>Re-applies the PBR table to every material in the Materials folder (no rebuild needed).</summary>
        public static string ApplyToAllMaterials()
        {
            Applied = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { SRKit.MaterialsFolder }))
                Apply(AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid)));
            AssetDatabase.SaveAssets();
            return $"PBR applied to {Applied} materials.";
        }
    }
}
