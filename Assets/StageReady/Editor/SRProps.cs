// Stage Ready - scanned furniture and props from Poly Haven (CC0).
// Configures each FBX import (lightmap UVs, URP materials built from the 1K texture sets, Mesh LOD)
// and places instances in the scenes.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace StageReady.EditorTools
{
    public static class SRProps
    {
        public const string ModelsFolder = SRKit.Root + "/Models";
        static readonly Dictionary<string, GameObject> s_Cache = new Dictionary<string, GameObject>();

        public static bool Has(string name) => File.Exists(Path.Combine(Directory.GetParent(Application.dataPath).FullName, $"{ModelsFolder}/{name}/{name}.fbx"));

        /// <summary>Imports (once) and returns the model asset.</summary>
        public static GameObject Model(string name)
        {
            if (s_Cache.TryGetValue(name, out var cached) && cached) return cached;
            string path = $"{ModelsFolder}/{name}/{name}.fbx";
            var imp = AssetImporter.GetAtPath(path) as ModelImporter;
            if (imp == null) { SRKit.Log.AppendLine("Missing model " + path); return null; }

            bool changed = false;
            if (!imp.generateSecondaryUV) { imp.generateSecondaryUV = true; changed = true; }
            if (imp.importAnimation) { imp.importAnimation = false; changed = true; }
            if (imp.animationType != ModelImporterAnimationType.None) { imp.animationType = ModelImporterAnimationType.None; changed = true; }
            if (imp.importCameras || imp.importLights) { imp.importCameras = false; imp.importLights = false; changed = true; }
            if (imp.materialImportMode != ModelImporterMaterialImportMode.ImportStandard) { imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; changed = true; }
            // Unity 6.2+ Mesh LOD: lighter versions are stored automatically for distant instances.
            var so = new SerializedObject(imp);
            var lod = so.FindProperty("m_GenerateMeshLods");
            if (lod != null && !lod.boolValue) { lod.boolValue = true; so.ApplyModifiedPropertiesWithoutUndo(); changed = true; }
            if (changed) imp.SaveAndReimport();

            // Remap every embedded material to a URP Lit material built from the matching texture set.
            var embedded = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Material>().Select(m => m.name).Distinct().ToList();
            var remapped = false;
            foreach (var mName in embedded)
            {
                var mat = BuildMaterial(name, mName);
                if (mat == null) continue;
                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), mName);
                var existing = imp.GetExternalObjectMap();
                if (!existing.TryGetValue(id, out var cur) || cur != mat) { imp.AddRemap(id, mat); remapped = true; }
            }
            if (remapped) imp.SaveAndReimport();

            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            s_Cache[name] = go;
            return go;
        }

        static Material BuildMaterial(string model, string fbxMaterial)
        {
            string tdir = $"{ModelsFolder}/{model}/textures";
            var diffs = Directory.Exists(Path.Combine(Directory.GetParent(Application.dataPath).FullName, tdir))
                ? AssetDatabase.FindAssets("_diff_1k", new[] { tdir }).Select(AssetDatabase.GUIDToAssetPath).ToList()
                : new List<string>();
            if (diffs.Count == 0) return null;
            // Texture set prefix = file name before "_diff_1k". Pick the set whose prefix best matches the FBX material name.
            string Prefix(string p) => Path.GetFileNameWithoutExtension(p).Replace("_diff_1k", "");
            string fm = fbxMaterial.ToLowerInvariant();
            var best = diffs.OrderByDescending(p =>
            {
                string pre = Prefix(p).ToLowerInvariant();
                if (fm == pre) return 1000;
                string part = pre.StartsWith(model.ToLowerInvariant()) ? pre.Substring(model.Length).Trim('_') : pre;
                return (part.Length > 0 && fm.Contains(part) ? 100 + part.Length : 0) + (fm.Contains(model.ToLowerInvariant()) ? 1 : 0);
            }).First();
            string set = Prefix(best);

            SRKit.EnsureFolder($"{ModelsFolder}/{model}/Materials");
            string matPath = $"{ModelsFolder}/{model}/Materials/M_{set}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(SRKit.LitShader) { name = "M_" + set }; AssetDatabase.CreateAsset(mat, matPath); }
            mat.shader = SRKit.LitShader;
            mat.enableInstancing = true;
            var col = SRPBR.LoadTex($"{tdir}/{set}_diff_1k.jpg", SRPBR.TexKind.Color);
            var nor = SRPBR.LoadTex($"{tdir}/{set}_nor_gl_1k.jpg", SRPBR.TexKind.Normal);
            var mask = SRPBR.LoadTex($"{tdir}/{set}_maos_1k.png", SRPBR.TexKind.Mask);
            mat.SetTexture("_BaseMap", col);
            mat.SetColor("_BaseColor", Color.white);
            if (nor) { mat.SetTexture("_BumpMap", nor); mat.SetFloat("_BumpScale", 1f); mat.EnableKeyword("_NORMALMAP"); }
            if (mask)
            {
                mat.SetTexture("_MetallicGlossMap", mask); mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                mat.SetFloat("_SmoothnessTextureChannel", 0f); mat.SetFloat("_Smoothness", 1f);
                mat.SetTexture("_OcclusionMap", mask); mat.EnableKeyword("_OCCLUSIONMAP"); mat.SetFloat("_OcclusionStrength", 1f);
            }
            else { mat.SetFloat("_Smoothness", set.Contains("leaves") ? 0.45f : 0.3f); mat.SetFloat("_Metallic", 0f); }
            // Glass parts (e.g. the clock face cover): transparent.
            if (set.Contains("glass"))
            {
                mat.SetFloat("_Surface", 1f); mat.SetFloat("_Blend", 0f);
                mat.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.15f));
                mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f); mat.renderQueue = (int)RenderQueue.Transparent;
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>Places a model. If 'height' > 0 it is uniformly scaled to that height (metres).</summary>
        public static GameObject Place(string model, string name, Transform parent, Vector3 pos, float yaw, float height = 0f,
            bool isStatic = true, bool collider = true)
        {
            var asset = Model(model);
            if (asset == null) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * asset.transform.localRotation; // keep the FBX axis correction
            var b = Bounds(go);
            if (height > 0f && b.size.y > 0.001f)
            {
                go.transform.localScale *= height / b.size.y;
                b = Bounds(go);
            }
            // Sit on the floor: move so the bottom of the bounds is at pos.y.
            go.transform.position += new Vector3(0f, go.transform.parent.TransformPoint(pos).y - b.min.y, 0f);
            Material firstGood = null;
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
                foreach (var m in r.sharedMaterials)
                    if (m && m.name.StartsWith("M_")) { firstGood = m; break; }
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
            {
                // small props (pencils, cups, vases...) cast shadows: without a contact shadow they look like they float
                var rb0 = r.bounds;
                r.shadowCastingMode = Mathf.Max(rb0.size.x, rb0.size.z) < 0.6f && rb0.size.y < 0.6f ? ShadowCastingMode.On : ShadowCastingMode.Off;
                // Scanned props are lit by light probes (their small parts do not always unwrap for lightmaps)
                // but still bounce light into the lightmaps around them.
                r.receiveGI = ReceiveGI.LightProbes;
                var mf = r.GetComponent<MeshFilter>();
                var mesh = mf ? mf.sharedMesh : null;
                if (mesh != null && (mesh.normals == null || mesh.normals.Length == 0)) { r.enabled = false; continue; } // stray curve objects
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] != null && mats[i].name.StartsWith("M_")) continue;
                    bool glass = (mesh && mesh.name.ToLowerInvariant().Contains("glass")) || r.name.ToLowerInvariant().Contains("glass");
                    if (glass) { r.enabled = false; break; } // thin cover glass only adds murky reflections in VR
                    mats[i] = firstGood;
                }
                r.sharedMaterials = mats;
            }
            if (isStatic) SRKit.MakeStatic(go);
            if (collider)
            {
                b = Bounds(go);
                var bc = go.AddComponent<BoxCollider>();
                bc.center = go.transform.InverseTransformPoint(b.center);
                var ls = go.transform.lossyScale;
                bc.size = new Vector3(b.size.x / ls.x, b.size.y / ls.y, b.size.z / ls.z);
            }
            return go;
        }

        static Material GlassMaterial()
        {
            var m = SRKit.Custom("M_Prop_Glass", "StageReady/Glass", x =>
            {
                x.SetColor("_Color", new Color(0.85f, 0.9f, 0.95f, 0.06f));
                x.SetColor("_EdgeColor", new Color(1f, 1f, 1f, 0.15f));
            });
            return m;
        }

        /// <summary>
        /// Rests a small prop on the real top surface of a piece of furniture: keeps it inside the furniture's footprint
        /// and drops it until its base touches the highest surface found under it (ray-cast against the actual mesh).
        /// </summary>
        public static bool SitOn(GameObject prop, GameObject support, float margin = 0.04f)
        {
            if (!prop || !support) return false;
            var temp = new List<MeshCollider>();
            foreach (var mf in support.GetComponentsInChildren<MeshFilter>())
            {
                if (!mf.sharedMesh || mf.GetComponent<MeshCollider>()) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr && !mr.enabled) continue;
                var mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                temp.Add(mc);
            }
            Physics.SyncTransforms();
            var sb = Bounds(support); var pb = Bounds(prop);
            Vector3 c = pb.center;
            float ex = Mathf.Max(0f, sb.extents.x - pb.extents.x - margin), ez = Mathf.Max(0f, sb.extents.z - pb.extents.z - margin);
            c.x = Mathf.Clamp(c.x, sb.center.x - ex, sb.center.x + ex);
            c.z = Mathf.Clamp(c.z, sb.center.z - ez, sb.center.z + ez);
            float best = float.NegativeInfinity;
            float rx = pb.extents.x * 0.6f, rz = pb.extents.z * 0.6f;
            foreach (var o in new[] { Vector2.zero, new Vector2(rx, rz), new Vector2(-rx, rz), new Vector2(rx, -rz), new Vector2(-rx, -rz) })
            {
                var from = new Vector3(c.x + o.x, sb.max.y + 0.3f, c.z + o.y);
                foreach (var h in Physics.RaycastAll(from, Vector3.down, sb.size.y + 0.6f, ~0, QueryTriggerInteraction.Ignore))
                    if (h.collider is MeshCollider m && temp.Contains(m) && h.point.y > best) best = h.point.y;
            }
            foreach (var t in temp) Object.DestroyImmediate(t);
            if (float.IsNegativeInfinity(best)) return false;
            prop.transform.position += new Vector3(c.x - pb.center.x, best - pb.min.y + 0.001f, c.z - pb.center.z);
            return true;
        }

        /// <summary>
        /// Drops every separate piece of a multi-part prop (e.g. a set of pencils, erasers and a sharpener) onto the
        /// support, or onto another piece it lies on, so nothing floats.
        /// </summary>
        public static int SitOnParts(GameObject group, GameObject support)
        {
            if (!group || !support) return 0;
            var temp = new List<MeshCollider>();
            void AddCol(MeshFilter mf) { if (!mf.sharedMesh || mf.GetComponent<MeshCollider>()) return; var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; temp.Add(mc); }
            foreach (var mf in support.GetComponentsInChildren<MeshFilter>()) AddCol(mf);
            var parts = group.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled).ToList();
            // (pieces rest on the support itself: they do not catch on a neighbour's rim)
            parts.Sort((a, b) => a.bounds.min.y.CompareTo(b.bounds.min.y));   // lowest first, so stacked pieces land on them
            int moved = 0;
            foreach (var r in parts)
            {
                var own = r.GetComponent<MeshCollider>();
                if (own) own.enabled = false;
                Physics.SyncTransforms();
                var b = r.bounds;
                float best = float.NegativeInfinity;
                foreach (var h in Physics.RaycastAll(new Vector3(b.center.x, b.max.y + 0.3f, b.center.z), Vector3.down, 2f, ~0, QueryTriggerInteraction.Ignore))
                    if (h.collider is MeshCollider m && temp.Contains(m) && h.point.y > best) best = h.point.y;
                if (own) own.enabled = true;
                if (float.IsNegativeInfinity(best)) continue;
                float dy = best - b.min.y + 0.0005f;
                if (Mathf.Abs(dy) > 0.001f) { r.transform.position += new Vector3(0f, dy, 0f); moved++; }
            }
            foreach (var t in temp) Object.DestroyImmediate(t);
            Physics.SyncTransforms();
            return moved;
        }

        static readonly string[] s_NotProps = { "BoardMember", "Person_", "StageManager", "XR", "Audience", "Plant", "Succulent", "Vase", "Steam", "Light", "Lamp", "Probe", "Headset", "Sign", "Artwork", "Screen", "Window", "Clock", "BlobShadow", "Moving", "Truss", "Fixture", "Yoke", "Speaker", "Mount", "Camera", "Drone", "Helicopter" };

        static bool Excluded(Transform t)
        {
            for (var x = t; x; x = x.parent)
                foreach (var n in s_NotProps) if (x.name.Contains(n)) return true;
            return false;
        }

        /// <summary>
        /// Measures (and optionally fixes) how far every small loose prop sits above or below the surface under it:
        /// cups, glasses, laptops, notepads, pens, clickers, cue cards, bottles... Returns one line per prop that is off.
        /// </summary>
        public static List<string> SettleSmallProps(Transform root, bool apply, float tolerance = 0.003f)
        {
            var report = new List<string>();
            var all = root.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled && r.shadowCastingMode != ShadowCastingMode.ShadowsOnly && r.GetComponent<MeshFilter>() && r.GetComponent<MeshFilter>().sharedMesh).ToList();
            bool Small(Renderer r) { var b = r.bounds; return Mathf.Max(b.size.x, b.size.z) < 0.6f && b.size.y < 0.45f; }
            // loose props only live on floors, tables, counters and the podium: never up in the rig or on the ceiling
            bool Low(Renderer r) => r.bounds.min.y < 2.6f;
            var props = all.Where(r => Small(r) && Low(r) && !Excluded(r.transform) && !PrefabUtility.IsPartOfPrefabInstance(r.gameObject)
                                       && !(r.transform.parent && r.transform.parent.GetComponent<MeshRenderer>())).ToList();
            var temp = new List<MeshCollider>();
            var ownCol = new Dictionary<Renderer, MeshCollider>();
            foreach (var r in all)
            {
                bool isProp = props.Contains(r);
                if (!isProp && Small(r) && Excluded(r.transform)) continue;         // people, plants etc. are not surfaces
                var mf = r.GetComponent<MeshFilter>();
                var mc = r.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                temp.Add(mc);
                if (isProp) ownCol[r] = mc;
            }
            Physics.SyncTransforms();
            props.Sort((a, b) => a.bounds.min.y.CompareTo(b.bounds.min.y));
            foreach (var r in props)
            {
                var b = r.bounds;
                if (ownCol.TryGetValue(r, out var own)) own.enabled = false;
                float best = float.NegativeInfinity;
                float rx = b.extents.x * 0.6f, rz = b.extents.z * 0.6f;
                foreach (var o in new[] { Vector2.zero, new Vector2(rx, rz), new Vector2(-rx, rz), new Vector2(rx, -rz), new Vector2(-rx, -rz) })
                    foreach (var h in Physics.RaycastAll(new Vector3(b.center.x + o.x, b.max.y + 0.01f, b.center.z + o.y), Vector3.down, b.size.y + 0.35f, ~0, QueryTriggerInteraction.Ignore))
                        if (h.collider is MeshCollider m && temp.Contains(m) && h.point.y <= b.min.y + 0.12f && h.point.y > best) best = h.point.y;
                if (own) own.enabled = true;
                if (float.IsNegativeInfinity(best)) continue;          // nothing under it (wall-mounted etc.)
                float gap = b.min.y - best;
                if (gap > 0.25f) continue;                              // held up on purpose (shelf above etc.)
                if (Mathf.Abs(gap) > tolerance)
                {
                    report.Add($"{r.name}: {(gap > 0 ? "floating" : "sunk")} {Mathf.Abs(gap) * 100f:0.0} cm");
                    if (apply) { r.transform.position -= new Vector3(0f, gap - 0.0005f, 0f); Physics.SyncTransforms(); }
                }
            }
            foreach (var t in temp) Object.DestroyImmediate(t);
            Physics.SyncTransforms();
            return report;
        }

        /// <summary>
        /// Baked contact shadows for small props that can be picked up (cups, glasses, clicker, bottles...): they are not
        /// static, so the lightmapper would ignore them and they would look like they hover. A static shadow-only copy at
        /// the same spot puts their shadow into the baked lighting.
        /// </summary>
        static Material BlobMaterial()
        {
            var m = SRKit.Unlit("M_BlobShadow", new Color(0f, 0f, 0f, 0.62f), SRKit.Tex("T_BlobShadow.png", true, 128));
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)RenderQueue.Transparent - 10;
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>Soft dark patch on the surface right under a small prop, fitted to its footprint, so it reads as resting there.</summary>
        static void AddBlob(MeshRenderer r)
        {
            var mf = r.GetComponent<MeshFilter>();
            if (!mf || !mf.sharedMesh) return;
            // footprint: principal axes of the mesh projected on the ground (fits a pencil lying diagonally)
            var verts = mf.sharedMesh.vertices;
            if (verts.Length == 0) return;
            var M = r.transform.localToWorldMatrix;
            int step = Mathf.Max(1, verts.Length / 600);
            var pts = new List<Vector2>();
            for (int i = 0; i < verts.Length; i += step) { var w = M.MultiplyPoint3x4(verts[i]); pts.Add(new Vector2(w.x, w.z)); }
            Vector2 c = Vector2.zero; foreach (var p in pts) c += p; c /= pts.Count;
            float sxx = 0, szz = 0, sxz = 0;
            foreach (var p in pts) { var d = p - c; sxx += d.x * d.x; szz += d.y * d.y; sxz += d.x * d.y; }
            float ang = 0.5f * Mathf.Atan2(2f * sxz, sxx - szz);
            var ax = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)); var az = new Vector2(-ax.y, ax.x);
            float minA = float.MaxValue, maxA = float.MinValue, minB = float.MaxValue, maxB = float.MinValue;
            foreach (var p in pts) { float a = Vector2.Dot(p, ax), b = Vector2.Dot(p, az); minA = Mathf.Min(minA, a); maxA = Mathf.Max(maxA, a); minB = Mathf.Min(minB, b); maxB = Mathf.Max(maxB, b); }
            Vector2 mid = ax * (minA + maxA) * 0.5f + az * (minB + maxB) * 0.5f;
            float w0 = maxA - minA, h0 = maxB - minB;
            var go = new GameObject("BlobShadow");
            go.transform.position = new Vector3(mid.x, r.bounds.min.y + 0.0012f, mid.y);
            go.transform.rotation = Quaternion.Euler(90f, -ang * Mathf.Rad2Deg, 0f);
            go.transform.localScale = new Vector3(w0 * 1.45f + 0.04f, h0 * 1.45f + 0.04f, 1f);
            go.transform.SetParent(r.transform, true);
            go.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            var br = go.AddComponent<MeshRenderer>();
            br.sharedMaterial = BlobMaterial();
            br.shadowCastingMode = ShadowCastingMode.Off; br.receiveShadows = false;
            br.lightProbeUsage = LightProbeUsage.Off; br.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        public static int AddContactShadows(Transform root)
        {
            var group = new GameObject("ContactShadows (baked, shadow-only)").transform;
            group.SetParent(root, false);
            int n = 0;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.enabled || r.transform.IsChildOf(group)) continue;
                var b = r.bounds;
                bool small = Mathf.Max(b.size.x, b.size.z) < 0.6f && b.size.y < 0.45f && b.min.y < 2.6f;
                if (!small || Excluded(r.transform)) continue;
                r.shadowCastingMode = ShadowCastingMode.On;
                AddBlob(r);
                if (r.gameObject.isStatic) continue;            // static props already cast baked shadows
                var mf = r.GetComponent<MeshFilter>();
                if (!mf || !mf.sharedMesh) continue;
                var proxy = new GameObject("Shadow_" + r.name);
                proxy.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                proxy.transform.localScale = r.transform.lossyScale;
                proxy.transform.SetParent(group, true);
                proxy.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                var pr = proxy.AddComponent<MeshRenderer>();
                pr.sharedMaterials = r.sharedMaterials;
                pr.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                pr.receiveGI = ReceiveGI.LightProbes;
                SRKit.MakeStatic(proxy);
                n++;
            }
            return n;
        }

        public static Transform FindDeep(Transform root, string name)
        {
            if (!root) return null;
            foreach (Transform t in root)
            {
                if (t.name == name) return t;
                var r = FindDeep(t, name);
                if (r) return r;
            }
            return null;
        }

        public static Bounds Bounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>Imports every model once (bridge helper) and reports sizes.</summary>
        public static string ImportAll()
        {
            var log = new System.Text.StringBuilder();
            foreach (var dir in Directory.GetDirectories(Path.Combine(Directory.GetParent(Application.dataPath).FullName, ModelsFolder)))
            {
                string n = Path.GetFileName(dir);
                var go = Model(n);
                if (go == null) { log.AppendLine(n + ": missing"); continue; }
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(go);
                var b = Bounds(inst);
                int tris = inst.GetComponentsInChildren<MeshFilter>().Sum(f => f.sharedMesh ? f.sharedMesh.triangles.Length / 3 : 0);
                var mats = inst.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials).Where(m => m).Select(m => m.name).Distinct();
                log.AppendLine($"{n}: size {b.size.x:0.00}x{b.size.y:0.00}x{b.size.z:0.00} m, {tris} tris, mats [{string.Join(", ", mats)}]");
                Object.DestroyImmediate(inst);
            }
            AssetDatabase.SaveAssets();
            return log.ToString();
        }
    }
}
