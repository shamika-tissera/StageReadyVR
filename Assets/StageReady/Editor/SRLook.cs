// Stage Ready - photographic lighting pass, run after a scene is built:
//  * HDRI sky (Poly Haven, CC0) for the sky seen through the windows, ambient light and reflections
//  * baked global illumination (bounce light, soft shadows, ambient occlusion) in lightmaps
//  * light probes so the audience and handheld props pick up the baked light
//  * box-projected reflection probes for glossy floors, wood and metal
//  * a post-processing volume (tonemapping, gentle bloom, colour grading) tuned for Quest 2
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;

namespace StageReady.EditorTools
{
    public static class SRLook
    {
        public const string SettingsFolder = SRKit.Root + "/Settings";
        public const string HdriFolder = SRKit.TexturesFolder + "/HDRI";

        // ------------------------------------------------------------------ sky
        public static Material HdriSky(string hdri, float exposure, float rotation, Color tint)
        {
            string path = $"{HdriFolder}/{hdri}.hdr";
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) { SRKit.Log.AppendLine("Missing HDRI " + path); return null; }
            if (imp.textureShape != TextureImporterShape.TextureCube || imp.maxTextureSize != 2048)
            {
                imp.textureShape = TextureImporterShape.TextureCube;
                var ts = new TextureImporterSettings(); imp.ReadTextureSettings(ts);
                ts.cubemapConvolution = TextureImporterCubemapConvolution.None;
                ts.generateCubemap = TextureImporterGenerateCubemap.AutoCubemap;
                imp.SetTextureSettings(ts);
                imp.maxTextureSize = 2048;
                imp.mipmapEnabled = true;
                imp.SaveAndReimport();
            }
            var cube = AssetDatabase.LoadAssetAtPath<Cubemap>(path);
            var m = SRKit.Custom("M_Skybox_" + hdri, "Skybox/Cubemap", x =>
            {
                x.SetTexture("_Tex", cube);
                x.SetFloat("_Exposure", exposure);
                x.SetFloat("_Rotation", rotation);
                x.SetColor("_Tint", tint);
            });
            RenderSettings.skybox = m;
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 1f;
            return m;
        }

        // ------------------------------------------------------------------ light modes
        /// <summary>
        /// Lights a script drives (dimming cue, cue light, moving heads) stay live; everything else is baked,
        /// which gives soft shadows and bounce light for free at run time on Quest.
        /// </summary>
        public static string ClassifyLights(Transform root, float bakedIntensityScale = 1f)
        {
            var referenced = new HashSet<Light>();
            foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                var so = new SerializedObject(mb);
                var it = so.GetIterator();
                while (it.Next(true))
                    if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue is Light l) referenced.Add(l);
            }
            int baked = 0, mixed = 0, rt = 0;
            foreach (var l in root.GetComponentsInChildren<Light>(true))
            {
                bool moves = l.GetComponentInParent<MovingHeadLight>() != null || l.GetComponentInParent<WaypointMover>() != null;
                if (moves) { l.lightmapBakeType = LightmapBakeType.Realtime; rt++; continue; }
                if (l.type == LightType.Directional || referenced.Contains(l))
                {
                    l.lightmapBakeType = LightmapBakeType.Mixed; mixed++;
                }
                else
                {
                    l.lightmapBakeType = LightmapBakeType.Baked; baked++;
                    l.intensity *= bakedIntensityScale; // bounce light makes baked rooms brighter than direct-only lighting
                }
                // Soft baked shadows (do not cost anything at run time).
                // Baked lights get soft shadows in the lightmap; live (mixed) lights stay shadowless for Quest.
                l.shadows = l.lightmapBakeType == LightmapBakeType.Baked ? LightShadows.Soft : LightShadows.None;
                l.shapeRadius = l.type == LightType.Directional ? 0f : 0.08f;
                l.shadowAngle = l.type == LightType.Directional ? 1.5f : 0f;
            }
            return $"Lights: {baked} baked, {mixed} mixed (script-driven), {rt} realtime (moving).";
        }

        /// <summary>
        /// Keeps the lightmaps small and correct: glass, light beams and the distant outdoor city do not take part
        /// in the bake (they would block sunlight or waste lightmap space); they are lit by probes/ambient instead.
        /// Meshes without lightmap UVs also fall back to light probes.
        /// </summary>
        public static string PrepareGI(Transform root, int outdoorLayer)
        {
            int excluded = 0, probeLit = 0, lightmapped = 0;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var go = r.gameObject;
                var flags = GameObjectUtility.GetStaticEditorFlags(go);
                if ((flags & StaticEditorFlags.ContributeGI) == 0) continue;
                bool transparentOrFx = r.sharedMaterials.Any(m => m && (m.shader.name.StartsWith("StageReady/") && !m.shader.name.Contains("LEDScreen")
                                                                       || m.renderQueue >= 2450 || m.shader.name.Contains("Unlit")));
                bool outdoor = go.layer == outdoorLayer;
                if (transparentOrFx || outdoor)
                {
                    GameObjectUtility.SetStaticEditorFlags(go, flags & ~StaticEditorFlags.ContributeGI);
                    r.receiveGI = ReceiveGI.LightProbes;
                    excluded++;
                    continue;
                }
                var mf = r.GetComponent<MeshFilter>();
                bool hasUV2 = mf && mf.sharedMesh && mf.sharedMesh.uv2 != null && mf.sharedMesh.uv2.Length > 0;
                if (!hasUV2 || r.receiveGI == ReceiveGI.LightProbes) { r.receiveGI = ReceiveGI.LightProbes; probeLit++; }
                else { r.receiveGI = ReceiveGI.Lightmaps; lightmapped++; }
            }
            return $"GI: {lightmapped} lightmapped, {probeLit} probe-lit static, {excluded} excluded (glass/FX/outdoor).";
        }

        // ------------------------------------------------------------------ probes
        public static int LightProbeGrid(Transform parent, string name, Bounds area, Vector3 step, float[] heightsAboveFloor, float floorY = 0f,
            System.Func<Vector3, float> floorAt = null)
        {
            Physics.SyncTransforms();
            var pts = new List<Vector3>();
            for (float x = area.min.x; x <= area.max.x + 0.001f; x += step.x)
            for (float z = area.min.z; z <= area.max.z + 0.001f; z += step.z)
            {
                float fy = floorAt != null ? floorAt(new Vector3(x, 0, z)) : floorY;
                foreach (var h in heightsAboveFloor)
                {
                    var p = new Vector3(x, fy + h, z);
                    if (p.y > area.max.y) continue;
                    if (Physics.CheckSphere(p, 0.05f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    pts.Add(p);
                }
            }
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var g = go.AddComponent<LightProbeGroup>();
            g.probePositions = pts.Select(p => go.transform.InverseTransformPoint(p)).ToArray();
            return pts.Count;
        }

        public static ReflectionProbe ReflectionProbe(Transform parent, string name, Vector3 center, Vector3 size, int importance = 1,
            int resolution = 128, float intensity = 1f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            var p = go.AddComponent<ReflectionProbe>();
            p.mode = ReflectionProbeMode.Baked;
            p.size = size;
            p.boxProjection = true;
            p.importance = importance;
            p.resolution = resolution;
            p.intensity = intensity;
            p.hdr = true;
            p.blendDistance = 0.5f;
            p.nearClipPlane = 0.1f;
            p.farClipPlane = 200f;
            return p;
        }

        // ------------------------------------------------------------------ post-processing
        public static VolumeProfile PostProfile(string name, float exposure, float contrast, float saturation, float temperature,
            float bloom, float vignette)
        {
            SRKit.EnsureFolder(SettingsFolder);
            string path = $"{SettingsFolder}/PP_{name}.asset";
            AssetDatabase.DeleteAsset(path);
            var p = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(p, path);
            T Add<T>() where T : VolumeComponent { var c = p.Add<T>(true); c.name = typeof(T).Name; AssetDatabase.AddObjectToAsset(c, p); return c; }

            var tm = Add<Tonemapping>(); tm.mode.Override(TonemappingMode.Neutral);
            var ca = Add<ColorAdjustments>();
            ca.postExposure.Override(exposure); ca.contrast.Override(contrast); ca.saturation.Override(saturation);
            var wb = Add<WhiteBalance>(); wb.temperature.Override(temperature);
            var bl = Add<Bloom>(); bl.intensity.Override(bloom); bl.threshold.Override(1.05f); bl.scatter.Override(0.55f);
            bl.highQualityFiltering.Override(false);
            var vg = Add<Vignette>(); vg.intensity.Override(vignette); vg.smoothness.Override(0.45f);
            EditorUtility.SetDirty(p);
            AssetDatabase.SaveAssets();
            return p;
        }

        public static void GlobalVolume(Transform parent, VolumeProfile profile)
        {
            var go = new GameObject("PostProcessing_GlobalVolume");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<Volume>();
            v.isGlobal = true;
            v.priority = 1;
            v.sharedProfile = profile;
        }

        /// <summary>Turns on post-processing for the template rig's camera(s).</summary>
        public static int EnableCameraPost(Transform root)
        {
            int n = 0;
            foreach (var cam in root.GetComponentsInChildren<Camera>(true))
            {
                var d = cam.GetComponent<UniversalAdditionalCameraData>() ?? cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
                d.renderPostProcessing = true;
                d.antialiasing = AntialiasingMode.None; // MSAA from the URP asset is used in VR
                n++;
            }
            return n;
        }

        // ------------------------------------------------------------------ baking
        public static LightingSettings LightingSettingsFor(string key, float texelsPerUnit, int maxSize, int indirectSamples = 256)
        {
            SRKit.EnsureFolder(SettingsFolder);
            string path = $"{SettingsFolder}/LS_{key}.lighting";
            var ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(path);
            if (ls == null) { ls = new LightingSettings { name = "LS_" + key }; AssetDatabase.CreateAsset(ls, path); }
            ls.bakedGI = true;
            ls.realtimeGI = false;
            ls.mixedBakeMode = MixedLightingMode.IndirectOnly;
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            ls.lightmapResolution = texelsPerUnit;
            ls.lightmapPadding = 2;
            ls.lightmapMaxSize = maxSize;
            ls.lightmapCompression = LightmapCompression.NormalQuality;
            ls.directSampleCount = 32;
            ls.indirectSampleCount = indirectSamples;
            ls.environmentSampleCount = 128;
            ls.maxBounces = 3;
            ls.ao = true;
            ls.aoMaxDistance = 0.8f;
            ls.aoExponentIndirect = 1f;
            ls.aoExponentDirect = 0f;
            ls.directionalityMode = LightmapsMode.NonDirectional;
            ls.filteringMode = LightingSettings.FilterMode.Auto;
            ls.albedoBoost = 1.2f;
            ls.indirectScale = 1f;
            EditorUtility.SetDirty(ls);
            AssetDatabase.SaveAssets();
            Lightmapping.lightingSettings = ls;
            return ls;
        }

        /// <summary>Bakes the open scene (blocking) and saves it.</summary>
        public static string BakeOpenScene()
        {
            var sw = Stopwatch.StartNew();
            Lightmapping.Clear();
            bool ok = Lightmapping.Bake();
            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return $"Bake {(ok ? "finished" : "FAILED")} in {sw.Elapsed.TotalSeconds:0}s: {LightmapSettings.lightmaps.Length} lightmaps, " +
                   $"{(LightmapSettings.lightProbes ? LightmapSettings.lightProbes.count : 0)} light probes.";
        }
    }
}
