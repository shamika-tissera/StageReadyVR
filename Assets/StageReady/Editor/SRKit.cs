// Stage Ready - shared helpers for the scene builders: assets, materials, objects, lights,
// audio, XR hookups and project setup. Everything created here is a normal saved asset or
// GameObject, so built scenes do not depend on these scripts.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace StageReady.EditorTools
{
    public enum Col { None, Box, Mesh, Capsule }

    public static class SRKit
    {
        public const string Root = "Assets/StageReady";
        public const string MaterialsFolder = Root + "/Materials";
        public const string TexturesFolder = Root + "/Textures";
        public const string GeneratedFolder = Root + "/Generated";
        public const string ScenesFolder = Root + "/Scenes";

        public static StringBuilder Log = new StringBuilder();

        // ------------------------------------------------------------------ folders
        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        // ------------------------------------------------------------------ mesh container asset
        static Mesh s_MeshContainer;
        static string s_MeshAssetPath;
        static readonly Dictionary<string, Mesh> s_MeshCache = new Dictionary<string, Mesh>();
        static int s_MeshCount;

        /// <summary>All generated meshes for a scene go into one asset file (fast and tidy).</summary>
        public static void BeginMeshAsset(string sceneKey)
        {
            EnsureFolder(GeneratedFolder);
            s_MeshAssetPath = $"{GeneratedFolder}/{sceneKey}_Meshes.asset";
            AssetDatabase.DeleteAsset(s_MeshAssetPath);
            s_MeshContainer = null;
            s_MeshCache.Clear();
            s_MeshCount = 0;
        }

        public static void EndMeshAsset()
        {
            AssetDatabase.SaveAssets();
            Log.AppendLine($"Saved {s_MeshCount} generated meshes to {s_MeshAssetPath}");
        }

        public static Mesh SaveMesh(Mesh mesh, bool lightmapUVs = false)
        {
            if (lightmapUVs && mesh.vertexCount > 0)
            {
                try { Unwrapping.GenerateSecondaryUVSet(mesh); } catch (Exception e) { Log.AppendLine("UV2 failed for " + mesh.name + ": " + e.Message); }
            }
            if (s_MeshContainer == null)
            {
                s_MeshContainer = mesh;
                AssetDatabase.CreateAsset(mesh, s_MeshAssetPath);
            }
            else
            {
                AssetDatabase.AddObjectToAsset(mesh, s_MeshContainer);
            }
            s_MeshCount++;
            return mesh;
        }

        /// <summary>Build (or reuse) a mesh by key.</summary>
        public static Mesh CachedMesh(string key, Func<SRMeshBuilder, SRMeshBuilder> build, bool lightmapUVs = false)
        {
            if (s_MeshCache.TryGetValue(key, out var m)) return m;
            var b = build(new SRMeshBuilder());
            m = SaveMesh(b.ToMesh(key), lightmapUVs);
            s_MeshCache[key] = m;
            return m;
        }

        // ------------------------------------------------------------------ textures
        public static Texture2D Tex(string fileName, bool clamp = false, int maxSize = 1024, bool point = false, bool mips = true)
        {
            string path = fileName.StartsWith("Assets/") ? fileName : $"{TexturesFolder}/{fileName}";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) { Log.AppendLine("Missing texture: " + path); return null; }
            bool changed = false;
            if (importer.maxTextureSize != maxSize) { importer.maxTextureSize = maxSize; changed = true; }
            var wrap = clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            if (importer.wrapMode != wrap) { importer.wrapMode = wrap; changed = true; }
            var filter = point ? FilterMode.Point : FilterMode.Trilinear;
            if (importer.filterMode != filter) { importer.filterMode = filter; changed = true; }
            if (importer.mipmapEnabled != mips) { importer.mipmapEnabled = mips; changed = true; }
            if (!point && importer.anisoLevel != 4) { importer.anisoLevel = 4; changed = true; }
            if (point && importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; changed = true; }
            if (changed) importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        public static Texture2D[] Slides(string subFolder)
        {
            string folder = $"{Root}/Slides/{subFolder}";
            return AssetDatabase.FindAssets("t:Texture2D", new[] { folder })
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p)
                .Select(p => Tex(p, true)).Where(t => t).ToArray();
        }

        /// <summary>Writes a small palette PNG (16x16 colours) used to colour the low-poly people.</summary>
        public static Texture2D PaletteTexture(Color[] colors, string name)
        {
            var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            for (int i = 0; i < 256; i++) tex.SetPixel(i % 16, i / 16, i < colors.Length ? colors[i] : Color.magenta);
            tex.Apply();
            string path = $"{TexturesFolder}/{name}.png";
            File.WriteAllBytes(Path.Combine(Directory.GetParent(Application.dataPath).FullName, path), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return Tex(path, false, 16, true, false);
        }

        public static Vector2 PaletteUV(int index) => new Vector2((index % 16 + 0.5f) / 16f, (index / 16 + 0.5f) / 16f);

        // ------------------------------------------------------------------ materials
        static Shader s_Lit, s_Unlit;
        public static Shader LitShader => s_Lit ? s_Lit : (s_Lit = Shader.Find("Universal Render Pipeline/Lit"));
        public static Shader UnlitShader => s_Unlit ? s_Unlit : (s_Unlit = Shader.Find("Universal Render Pipeline/Unlit"));

        static Material GetOrCreateMaterial(string name, Shader shader)
        {
            EnsureFolder(MaterialsFolder);
            string path = $"{MaterialsFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }
            mat.enableInstancing = true;
            return mat;
        }

        /// <summary>URP Lit material (opaque).</summary>
        public static Material Lit(string name, Color color, float smoothness = 0.3f, float metallic = 0f,
            Texture tex = null, Color? emission = null, Texture emissionTex = null)
        {
            var m = GetOrCreateMaterial(name, LitShader);
            m.SetColor("_BaseColor", color);
            m.SetTexture("_BaseMap", tex);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Surface", 0f);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
                m.SetTexture("_EmissionMap", emissionTex);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            }
            else
            {
                m.DisableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", Color.black);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }
            SRPBR.Apply(m);
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>URP Unlit material (signs, glowing strips, screens that ignore lighting).</summary>
        public static Material Unlit(string name, Color color, Texture tex = null)
        {
            var m = GetOrCreateMaterial(name, UnlitShader);
            m.SetColor("_BaseColor", color);
            m.SetTexture("_BaseMap", tex);
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>Material using one of the Stage Ready shaders.</summary>
        public static Material Custom(string name, string shaderName, Action<Material> setup = null)
        {
            var shader = Shader.Find(shaderName);
            if (shader == null) { Log.AppendLine("Shader not found: " + shaderName + " (using Unlit)"); shader = UnlitShader; }
            var m = GetOrCreateMaterial(name, shader);
            setup?.Invoke(m);
            EditorUtility.SetDirty(m);
            return m;
        }

        // ------------------------------------------------------------------ objects
        public static Transform Group(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        public const StaticEditorFlags StaticFlags = StaticEditorFlags.BatchingStatic | StaticEditorFlags.ContributeGI |
                                                     StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic |
                                                     StaticEditorFlags.ReflectionProbeStatic;

        public static void MakeStatic(GameObject go, bool recursive = true)
        {
            GameObjectUtility.SetStaticEditorFlags(go, StaticFlags);
            if (!recursive) return;
            foreach (Transform c in go.transform) MakeStatic(c.gameObject);
        }

        /// <summary>Creates a GameObject with a mesh, materials and an optional collider.</summary>
        public static GameObject MeshObject(string name, Transform parent, Mesh mesh, Material[] mats,
            Vector3 position, Quaternion rotation, bool isStatic = true, Col collider = Col.Box)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = rotation;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            switch (collider)
            {
                case Col.Box:
                    var bc = go.AddComponent<BoxCollider>();
                    bc.center = mesh.bounds.center; bc.size = mesh.bounds.size;
                    break;
                case Col.Mesh:
                    go.AddComponent<MeshCollider>().sharedMesh = mesh;
                    break;
                case Col.Capsule:
                    var cc = go.AddComponent<CapsuleCollider>();
                    cc.center = mesh.bounds.center;
                    var s = mesh.bounds.size;
                    int dir = s.x >= s.y && s.x >= s.z ? 0 : (s.y >= s.z ? 1 : 2);
                    cc.direction = dir;
                    cc.height = dir == 0 ? s.x : dir == 1 ? s.y : s.z;
                    cc.radius = 0.5f * (dir == 0 ? Mathf.Max(s.y, s.z) : dir == 1 ? Mathf.Max(s.x, s.z) : Mathf.Max(s.x, s.y));
                    break;
            }
            if (isStatic) MakeStatic(go, false);
            return go;
        }

        public static GameObject MeshObject(string name, Transform parent, Mesh mesh, Material mat,
            Vector3 position, Quaternion rotation, bool isStatic = true, Col collider = Col.Box)
            => MeshObject(name, parent, mesh, new[] { mat }, position, rotation, isStatic, collider);

        /// <summary>Box with world-scaled UVs. Pivot at the box centre.</summary>
        public static GameObject Box(string name, Transform parent, Vector3 center, Vector3 size, Material mat,
            float uvMeters = 1f, bool isStatic = true, Col collider = Col.Box, Quaternion? rotation = null,
            SRMeshBuilder.Faces faces = SRMeshBuilder.Faces.All)
        {
            string key = $"Box_{size.x:0.###}x{size.y:0.###}x{size.z:0.###}_uv{uvMeters:0.##}_f{(int)faces}";
            var mesh = CachedMesh(key, b => { b.uvMeters = uvMeters; b.Box(Vector3.zero, size, null, faces); return b; }, isStatic);
            return MeshObject(name, parent, mesh, mat, center, rotation ?? Quaternion.identity, isStatic, collider);
        }

        public static GameObject BoxMinMax(string name, Transform parent, Vector3 min, Vector3 max, Material mat,
            float uvMeters = 1f, bool isStatic = true, Col collider = Col.Box, SRMeshBuilder.Faces faces = SRMeshBuilder.Faces.All)
            => Box(name, parent, (min + max) * 0.5f, max - min, mat, uvMeters, isStatic, collider, null, faces);

        /// <summary>Single-sided quad (e.g. signs, screens). Normal = facing direction.</summary>
        public static GameObject QuadObject(string name, Transform parent, Vector3 center, Vector3 facing, float w, float h,
            Material mat, bool isStatic = true)
        {
            string key = $"Quad_{w:0.###}x{h:0.###}";
            var mesh = CachedMesh(key, b => { b.Quad(Vector3.zero, Vector3.back, Vector3.up, w, h); return b; });
            // Mesh faces -Z; rotate so it faces 'facing'.
            var rot = Quaternion.LookRotation(-facing.normalized, Vector3.up);
            var go = MeshObject(name, parent, mesh, mat, center, rot, isStatic, Col.None);
            return go;
        }

        public static GameObject Built(string name, Transform parent, Vector3 position, Quaternion rotation, Material[] mats,
            Func<SRMeshBuilder, SRMeshBuilder> build, bool isStatic = true, Col collider = Col.Box, string meshKey = null)
        {
            var mesh = CachedMesh(meshKey ?? (name + "_" + Guid.NewGuid().ToString("N").Substring(0, 6)), build, isStatic);
            return MeshObject(name, parent, mesh, mats, position, rotation, isStatic, collider);
        }

        // ------------------------------------------------------------------ lights
        public static Light AddLight(string name, Transform parent, LightType type, Vector3 position, Quaternion rotation,
            Color color, float intensity, float range = 10f, float spotAngle = 40f, LightmapBakeType bake = LightmapBakeType.Realtime)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = rotation;
            var l = go.AddComponent<Light>();
            l.type = type;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            if (type == LightType.Spot) { l.spotAngle = spotAngle; l.innerSpotAngle = spotAngle * 0.6f; }
            l.shadows = LightShadows.None;
            l.lightmapBakeType = bake;
            return l;
        }

        public static Quaternion LookFrom(Vector3 from, Vector3 to) => Quaternion.LookRotation((to - from).normalized, Vector3.up);

        // ------------------------------------------------------------------ audio
        public static AudioClip Clip(string file)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{Root}/Audio/{file}");
            if (!clip) Log.AppendLine("Missing audio clip: " + file);
            return clip;
        }

        public static AudioSource AddAudio(string name, Transform parent, Vector3 position, AudioClip clip, float volume,
            bool loop, bool playOnStart, float minDistance = 2f, float maxDistance = 25f, bool randomStart = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var a = go.AddComponent<AudioSource>();
            a.clip = clip;
            a.volume = volume;
            a.loop = loop;
            a.spatialBlend = 1f;               // fully 3D
            a.rolloffMode = AudioRolloffMode.Logarithmic;
            a.minDistance = minDistance;
            a.maxDistance = maxDistance;
            a.dopplerLevel = 0f;
            a.spread = 60f;
            a.playOnAwake = false;
            if (playOnStart)
            {
                if (loop && randomStart) go.AddComponent<AudioRandomStart>().playOnStart = true;
                else a.playOnAwake = true;
            }
            return a;
        }

        // ------------------------------------------------------------------ XR
        static Type FindType(string typeName)
        {
            return TypeCache.GetTypesDerivedFrom<Component>().FirstOrDefault(t => t.Name == typeName && !t.IsAbstract);
        }

        public static bool HasXRI => FindType("XRGrabInteractable") != null;

        /// <summary>Rigidbody + XRGrabInteractable (if the XR Interaction Toolkit is installed), else tag "Interactable".</summary>
        public static Component MakeGrabbable(GameObject go, float massKg)
        {
            var rb = go.GetComponent<Rigidbody>();
            if (!rb) rb = go.AddComponent<Rigidbody>();
            rb.mass = massKg;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            GameObjectUtility.SetStaticEditorFlags(go, 0);
            var grabType = FindType("XRGrabInteractable");
            if (grabType == null)
            {
                EnsureTag("Interactable");
                go.tag = "Interactable";
                return rb;
            }
            var grab = go.GetComponent(grabType);
            if (!grab) grab = go.AddComponent(grabType);
            return grab;
        }

        /// <summary>Adds a persistent listener to the interactable's Activate (trigger press) event.</summary>
        public static void OnActivate(Component interactable, UnityAction action)
        {
            if (interactable == null) return;
            var prop = interactable.GetType().GetProperty("activated");
            if (prop?.GetValue(interactable) is UnityEventBase evt)
            {
                UnityEventTools.AddVoidPersistentListener(evt, action);
                EditorUtility.SetDirty(interactable);
            }
        }

        /// <summary>Makes a floor teleportable with the template's Teleport interaction layer.</summary>
        public static void MakeTeleportFloor(GameObject go)
        {
            var t = FindType("TeleportationArea");
            if (t == null || go.GetComponent<Collider>() == null) return;
            var area = go.GetComponent(t);
            if (!area) area = go.AddComponent(t);
            var so = new SerializedObject(area);
            var bits = so.FindProperty("m_InteractionLayers.m_Bits");
            int teleportLayer = TeleportInteractionLayer();
            if (bits != null && teleportLayer >= 0)
            {
                bits.uintValue = 1u << teleportLayer;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            var colliders = so.FindProperty("m_Colliders");
            if (colliders != null)
            {
                colliders.arraySize = 1;
                colliders.GetArrayElementAtIndex(0).objectReferenceValue = go.GetComponent<Collider>();
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        static int s_TeleportLayer = -2;
        static int TeleportInteractionLayer()
        {
            if (s_TeleportLayer != -2) return s_TeleportLayer;
            s_TeleportLayer = -1;
            var guid = AssetDatabase.FindAssets("InteractionLayerSettings t:ScriptableObject").FirstOrDefault();
            if (guid == null) return s_TeleportLayer;
            var asset = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid));
            var names = new SerializedObject(asset).FindProperty("m_LayerNames");
            if (names == null) return s_TeleportLayer;
            for (int i = 0; i < names.arraySize; i++)
                if (names.GetArrayElementAtIndex(i).stringValue == "Teleport") { s_TeleportLayer = i; break; }
            return s_TeleportLayer;
        }

        /// <summary>
        /// Copies the template's existing XR setup (XR Origin rig, EventSystem, Hands Permissions Manager)
        /// from Assets/Scenes/SampleScene.unity into the active scene under 'parent'. The rig is placed
        /// at the start point. Nothing in the template is modified.
        /// </summary>
        public static GameObject CopyXRSetup(Transform parent, string samplePath = "Assets/Scenes/SampleScene.unity")
        {
            if (!File.Exists(Path.Combine(Directory.GetParent(Application.dataPath).FullName, samplePath)))
            {
                Log.AppendLine("No template SampleScene found - adding a desktop fly camera instead.");
                return null;
            }
            Scene active = SceneManager.GetActiveScene();
            Scene sample = EditorSceneManager.OpenScene(samplePath, OpenSceneMode.Additive);
            GameObject rig = null;
            try
            {
                foreach (var root in sample.GetRootGameObjects())
                {
                    bool isRig = root.GetComponentsInChildren<Component>(true).Any(c => c && c.GetType().Name == "XROrigin");
                    bool keep = isRig || root.GetComponent<UnityEngine.EventSystems.EventSystem>() || root.name.Contains("Permissions");
                    if (!keep) continue;

                    GameObject copy;
                    if (PrefabUtility.IsAnyPrefabInstanceRoot(root))
                    {
                        var asset = PrefabUtility.GetCorrespondingObjectFromSource(root);
                        copy = (GameObject)PrefabUtility.InstantiatePrefab(asset, active);
                        // keep the template's own overrides, except references to objects in the sample scene
                        var mods = PrefabUtility.GetPropertyModifications(root)?
                            .Where(m => m.objectReference == null || EditorUtility.IsPersistent(m.objectReference))
                            .ToArray();
                        if (mods != null) PrefabUtility.SetPropertyModifications(copy, mods);
                    }
                    else
                    {
                        copy = Object.Instantiate(root);
                        SceneManager.MoveGameObjectToScene(copy, active);
                    }
                    copy.name = root.name;
                    copy.transform.SetParent(parent, false);
                    copy.transform.localPosition = Vector3.zero;
                    copy.transform.localRotation = Quaternion.identity;
                    if (isRig) rig = copy;
                    Log.AppendLine($"Copied template XR object '{root.name}'" + (isRig ? " (XR Origin rig)" : ""));
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(sample, true);
                SceneManager.SetActiveScene(active);
            }
            return rig;
        }

        // ------------------------------------------------------------------ project setup
        public static void EnsureTag(string tag)
        {
            var tm = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var tags = tm.FindProperty("tags");
            for (int i = 0; i < tags.arraySize; i++) if (tags.GetArrayElementAtIndex(i).stringValue == tag) return;
            tags.InsertArrayElementAtIndex(tags.arraySize);
            tags.GetArrayElementAtIndex(tags.arraySize - 1).stringValue = tag;
            tm.ApplyModifiedPropertiesWithoutUndo();
        }

        public static int EnsureLayer(string layerName)
        {
            int existing = LayerMask.NameToLayer(layerName);
            if (existing >= 0) return existing;
            var tm = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tm.FindProperty("layers");
            for (int i = 8; i < layers.arraySize; i++)
            {
                var p = layers.GetArrayElementAtIndex(i);
                if (string.IsNullOrEmpty(p.stringValue))
                {
                    p.stringValue = layerName;
                    tm.ApplyModifiedPropertiesWithoutUndo();
                    Log.AppendLine($"Added layer '{layerName}' at index {i}");
                    return i;
                }
            }
            return 0;
        }

        public static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }

        /// <summary>
        /// The template's Performance URP Config (used by Quest/Android and the editor) has additional
        /// lights turned off, which would hide every point and spot light. Turn them on (per pixel, 4 per object).
        /// </summary>
        public static void ConfigureRenderPipeline()
        {
            var assets = new HashSet<RenderPipelineAsset>();
            if (GraphicsSettings.defaultRenderPipeline) assets.Add(GraphicsSettings.defaultRenderPipeline);
            for (int i = 0; i < QualitySettings.count; i++)
            {
                var a = QualitySettings.GetRenderPipelineAssetAt(i);
                if (a) assets.Add(a);
            }
            foreach (var a in assets)
            {
                var so = new SerializedObject(a);
                var mode = so.FindProperty("m_AdditionalLightsRenderingMode");
                var limit = so.FindProperty("m_AdditionalLightsPerObjectLimit");
                bool changed = false;
                if (mode != null && mode.intValue == 0) { mode.intValue = 1; changed = true; } // 1 = Per Pixel
                if (limit != null && limit.intValue < 4) { limit.intValue = 4; changed = true; }
                if (changed)
                {
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(a);
                    Log.AppendLine($"URP asset '{a.name}': additional lights set to Per Pixel, 4 per object.");
                }
            }
            AssetDatabase.SaveAssets();
        }

        public static void AddScenesToBuildSettings(params string[] scenePathsInOrder)
        {
            var list = EditorBuildSettings.scenes.ToList();
            foreach (var p in scenePathsInOrder) list.RemoveAll(s => s.path == p);
            var ours = scenePathsInOrder.Where(p => File.Exists(Path.Combine(Directory.GetParent(Application.dataPath).FullName, p)))
                .Select(p => new EditorBuildSettingsScene(p, true));
            // Stage Ready scenes first (hall, then board room), keep the template's scenes after them.
            EditorBuildSettings.scenes = ours.Concat(list).ToArray();
        }
    }
}
