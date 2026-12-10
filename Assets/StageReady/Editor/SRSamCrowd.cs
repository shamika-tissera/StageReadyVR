// Stage Ready - turns the MakeHuman "Sam" character (CC0) into many different-looking people.
//
// For each variant in Characters/Sam/sam_variants.json this:
//   1. reshapes the face (head size, face/jaw width, chin, nose, cheeks, brow, forehead) and body
//      (belly/weight, shoulders) with smooth deformation fields on the rest-pose mesh,
//   2. poses the skeleton seated (or standing) and bakes it to a static mesh,
//   3. drops hidden skin under the clothes, teeth and tongue,
//   4. splits it into Body (pivot at the pelvis) and Head (pivot at the neck) so AudienceIdle can move them,
//   5. remaps all UVs into that variant's texture atlas (skin tone, beard, hair/eye/brow colour, outfit),
//   6. generates Mesh LODs when the Unity version supports it, so far-away people are cheap on Quest 2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace StageReady.EditorTools
{
    public static class SRSamCrowd
    {
        public const string Folder = SRKit.Root + "/Characters/Sam";
        public const string FbxPath = Folder + "/Source/sam.fbx";
        public const string JsonPath = Folder + "/sam_variants.json";

        [Serializable]
        public class Variant
        {
            public string id, atlas, skin, hair, beard, eyes, shirt, jeans, shoes;
            public bool formal, bald;
            public float headScale = 1, faceWidth = 1, jawWidth = 1, chin, noseLength, noseWidth = 1, cheeks, brow, forehead = 1, bodyWeight, shoulders = 1;
        }
        [Serializable] class VariantFile { public Variant[] variants; }

        public class Baked
        {
            public Variant v;
            public Mesh body, head;
            public Vector3 pelvis, neck;            // pivots in person space (feet on y = 0, facing +Z)
            public Material opaque, cutout;
            public Bounds headBounds;   // in person space
            public Mesh[] bodyLods, headLods;   // fallback LODs (null when Unity's Mesh LOD is used)
            public Material[] Materials(Mesh m) => m.subMeshCount > 1 ? new[] { opaque, cutout } : new[] { opaque };
        }

        enum Part { Skin, Clothes, Hair, Eyes, Brows, Shoes, Skip }
        static readonly Dictionary<Part, Rect> Cells = new Dictionary<Part, Rect>
        {
            { Part.Skin, new Rect(0f, 0.5f, 0.5f, 0.5f) }, { Part.Clothes, new Rect(0.5f, 0.5f, 0.5f, 0.5f) },
            { Part.Hair, new Rect(0f, 0f, 0.5f, 0.5f) }, { Part.Shoes, new Rect(0.5f, 0.25f, 0.25f, 0.25f) },
            { Part.Eyes, new Rect(0.75f, 0.25f, 0.25f, 0.25f) }, { Part.Brows, new Rect(0.5f, 0f, 0.25f, 0.25f) },
        };
        const float AtlasPad = 4f / 1024f;

        public static bool Available => File.Exists(FullPath(FbxPath)) && File.Exists(FullPath(JsonPath));
        static string FullPath(string p) => Path.Combine(Directory.GetParent(Application.dataPath).FullName, p);

        /// <summary>Test helper: rebuild the board room with LOD Group fallback instead of Mesh LOD.</summary>
        public static string BuildBoardRoomWithoutMeshLod()
        {
            UseMeshLod = false;
            try { return BoardRoomBuilder.BuildAndCapture(); } finally { UseMeshLod = true; }
        }

        public static Variant[] LoadVariants()
            => JsonUtility.FromJson<VariantFile>(File.ReadAllText(FullPath(JsonPath))).variants;

        static Part Classify(string name)
        {
            name = name.ToLowerInvariant();
            if (name.Contains("teeth") || name.Contains("tongue")) return Part.Skip;
            if (name.Contains("eyebrow")) return Part.Brows;
            if (name.Contains("high-poly") || name.Contains("highpoly") || name.Contains("eye")) return Part.Eyes;
            if (name.Contains("short02") || name.Contains("hair")) return Part.Hair;
            if (name.Contains("shoe")) return Part.Shoes;
            if (name.Contains("casualsuit") || name.Contains("suit") || name.Contains("cloth")) return Part.Clothes;
            if (name.Contains("male_muscle") || name.Contains("body") || name.Contains("human")) return Part.Skin;
            return Part.Skip;
        }

        static void ConfigureImport()
        {
            var imp = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
            if (imp == null) return;
            bool dirty = false;
            if (imp.animationType != ModelImporterAnimationType.Generic) { imp.animationType = ModelImporterAnimationType.Generic; dirty = true; }
            if (imp.importAnimation) { imp.importAnimation = false; dirty = true; }
            if (imp.materialImportMode != ModelImporterMaterialImportMode.None) { imp.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
            if (!imp.isReadable) { imp.isReadable = true; dirty = true; }
            if (imp.optimizeGameObjects) { imp.optimizeGameObjects = false; dirty = true; }
            // The MakeHuman export carries flat (per-face) normals, which look speckled; let Unity smooth them.
            if (imp.importNormals != ModelImporterNormals.Calculate || Mathf.Abs(imp.normalSmoothingAngle - 80f) > 0.1f)
            {
                imp.importNormals = ModelImporterNormals.Calculate;
                imp.normalCalculationMode = ModelImporterNormalCalculationMode.AreaAndAngleWeighted;
                imp.normalSmoothingAngle = 80f;
                imp.importTangents = ModelImporterTangents.CalculateMikk;
                dirty = true;
            }
            if (dirty) imp.SaveAndReimport();
        }

        // ------------------------------------------------------------------ public entry
        /// <summary>Bakes the requested variants (all if ids == null). seatTop &lt; 0 = standing.</summary>
        public static List<Baked> Bake(float seatTop, IEnumerable<string> ids = null, int atlasMaxSize = 512, bool atTable = false)
        {
            // Realistic scanned-quality people (Microsoft Rocketbox) replace the Sam variants when they are imported.
            if (SRRocketbox.Available)
                return SRRocketbox.Bake(seatTop, ids, atlasMaxSize,
                    seatTop < 0 ? SRRocketbox.Style.Standing : atTable ? SRRocketbox.Style.AtTable : SRRocketbox.Style.Audience);
            ConfigureImport();
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (!src) throw new Exception("Sam FBX not found at " + FbxPath);
            var all = LoadVariants();
            var wanted = ids == null ? all : all.Where(v => ids.Contains(v.id)).ToArray();
            var result = new List<Baked>();
            foreach (var v in wanted) result.Add(BakeOne(src, v, seatTop, atlasMaxSize));
            SRKit.Log.AppendLine($"Sam: baked {result.Count} variants ({(seatTop < 0 ? "standing" : "seated")}); " +
                                 $"Mesh LOD {(s_LodMethod != null ? "on (" + (result.Count > 0 ? result[0].body.lodCount : 0) + " levels)" : "not available")}; tris body~{(result.Count > 0 ? TriCount(result[0].body) : 0)} head~{(result.Count > 0 ? TriCount(result[0].head) : 0)}");
            return result;
        }

        static int TriCount(Mesh m) { int t = 0; for (int i = 0; i < m.subMeshCount; i++) t += (int)m.GetIndexCount(i) / 3; return t; }

        // ------------------------------------------------------------------ per variant
        static Baked BakeOne(GameObject src, Variant v, float seatTop, int atlasMaxSize)
        {
            var go = (GameObject)Object.Instantiate(src);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.position = Vector3.zero; go.transform.rotation = Quaternion.identity;
            var temp = new List<Object> { go };
            try
            {
                var smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var bones = go.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());

                // --- rest-pose data in root space
                var parts = new List<(SkinnedMeshRenderer smr, Part part)>();
                foreach (var smr in smrs)
                {
                    var p = Classify(smr.sharedMesh ? smr.sharedMesh.name + " " + smr.name : smr.name);
                    if (p == Part.Skip || smr.sharedMesh == null) { smr.enabled = false; continue; }
                    parts.Add((smr, p));
                }
                // --- normalise to real-world size (the FBX's units can import at the wrong scale): 1.80 m tall
                var rest = new Dictionary<SkinnedMeshRenderer, Vector3[]>();
                {
                    var probe = parts.SelectMany(p => BakeRoot(p.smr, temp, out _)).ToArray();
                    float h0 = probe.Max(p => p.y) - probe.Min(p => p.y);
                    if (h0 > 0.01f && Mathf.Abs(h0 - 1.8f) > 0.05f) go.transform.localScale *= 1.8f / h0;
                }
                foreach (var (smr, _) in parts) rest[smr] = BakeRoot(smr, temp, out _);

                // --- landmarks: head (vertices weighted to the head bone), forward direction, body height
                var skin = parts.First(p => p.part == Part.Skin).smr;
                var skinW = HeadNeckWeights(skin, out var headOnly);
                var headPts = rest[skin].Where((p, i) => headOnly[i] > 0.5f).ToArray();
                var hb = Bounds(headPts);
                var eyesSmr = parts.FirstOrDefault(p => p.part == Part.Eyes).smr;
                Vector3 eyeC = eyesSmr ? Bounds(rest[eyesSmr]).center : hb.center + Vector3.forward;
                Vector3 fwd = eyeC - hb.center; fwd.y = 0; fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
                float bodyTop = rest.Values.SelectMany(a => a).Max(p => p.y);
                float bodyBot = rest.Values.SelectMany(a => a).Min(p => p.y);
                float H = bodyTop - bodyBot;
                var neckBone = bones.TryGetValue("neck_01", out var nb) ? nb : null;
                Vector3 neckPivot = neckBone ? neckBone.position : hb.center - Vector3.up * hb.extents.y;

                // --- morph every mesh with the same smooth deformation field
                foreach (var (smr, part) in parts)
                {
                    var mesh = Object.Instantiate(smr.sharedMesh); temp.Add(mesh);
                    var verts = mesh.vertices;
                    var rp = rest[smr];
                    // world displacement -> mesh space: undo the renderer rotation and the overall world scale of the rig
                    float worldScale = go.transform.lossyScale.x;
                    var toMesh = Matrix4x4.TRS(Vector3.zero, Quaternion.Inverse(smr.transform.rotation), Vector3.one / Mathf.Max(worldScale, 1e-6f));
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Vector3 p = rp[i];
                        Vector3 q = Morph(p, v, hb, fwd, neckPivot, bodyBot, H);
                        verts[i] += toMesh.MultiplyVector(q - p);
                    }
                    mesh.vertices = verts;
                    smr.sharedMesh = mesh;
                }

                // --- hidden skin under clothes/shoes (rest pose)
                var covers = parts.Where(p => p.part == Part.Clothes || p.part == Part.Shoes).ToList();
                var hidden = HiddenSkin(skin, rest[skin], covers.Select(c => (c.smr, rest[c.smr])).ToList());

                // --- pose and bake
                Pose(bones, fwd, seatTop);
                var baked = new Dictionary<SkinnedMeshRenderer, (Vector3[] p, Vector3[] n)>();
                foreach (var (smr, _) in parts) { var pts = BakeRoot(smr, temp, out var nrm); baked[smr] = (pts, nrm); }

                // --- place: seat contact at seatTop (or feet on the floor), pelvis slightly back, facing +Z
                var pelvis = bones.TryGetValue("pelvis", out var pb) ? pb.position : Vector3.up;
                var faceRot = Quaternion.FromToRotation(fwd, Vector3.forward);
                Vector3 offset;
                var allPosed = baked.Values.SelectMany(b => b.p).Select(p => faceRot * (p - pelvis)).ToArray();
                if (seatTop >= 0)
                {
                    var bodyPosed = baked[skin].p.Concat(covers.SelectMany(c => baked[c.smr].p)).Select(p => faceRot * (p - pelvis));
                    float contact = bodyPosed.Where(p => Mathf.Abs(p.x) < 0.2f && p.z > -0.16f && p.z < 0.3f && p.y < 0.05f).DefaultIfEmpty(Vector3.zero).Min(p => p.y);
                    offset = new Vector3(0, seatTop - contact, -0.05f);
                }
                else offset = new Vector3(0, -allPosed.Min(p => p.y), 0);
                Func<Vector3, Vector3> place = p => faceRot * (p - pelvis) + offset;
                Vector3 pelvisLocal = offset;
                Vector3 neckLocal = neckBone ? place(neckBone.position) : pelvisLocal + Vector3.up * 0.55f;

                // --- build Body and Head meshes (opaque submesh 0, cutout submesh 1)
                var body = new MeshAcc(); var head = new MeshAcc();
                int partIndex = 0;
                foreach (var (smr, part) in parts)
                {
                    partIndex++;
                    var mesh = smr.sharedMesh;
                    var (pp, nn) = baked[smr];
                    var uv = mesh.uv;
                    float[] w = part == Part.Skin ? skinW : null;   // clothes and shoes always stay on the body
                    bool allHead = part == Part.Hair || part == Part.Eyes || part == Part.Brows;
                    bool cutout = part == Part.Hair || part == Part.Brows;
                    var cell = Cells[part];
                    for (int sm = 0; sm < mesh.subMeshCount; sm++)
                    {
                        var tris = mesh.GetTriangles(sm);
                        for (int t = 0; t < tris.Length; t += 3)
                        {
                            int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                            if (part == Part.Skin && hidden[a] && hidden[b] && hidden[c]) continue;
                            bool toHead = allHead || (w != null && ((w[a] >= 0.35f ? 1 : 0) + (w[b] >= 0.35f ? 1 : 0) + (w[c] >= 0.35f ? 1 : 0)) >= 2);
                            var acc = toHead ? head : body;
                            Vector3 pivot = toHead ? neckLocal : pelvisLocal;
                            foreach (int idx in new[] { a, b, c })
                            {
                                Vector2 u = uv.Length > idx ? uv[idx] : Vector2.zero;
                                u = new Vector2(Mathf.Clamp01(u.x), Mathf.Clamp01(u.y));
                                var au = new Vector2(cell.x + AtlasPad + u.x * (cell.width - 2 * AtlasPad), cell.y + AtlasPad + u.y * (cell.height - 2 * AtlasPad));
                                acc.Add(partIndex * 1_000_000L + idx, place(pp[idx]) - pivot, faceRot * nn[idx], au, cutout ? 1 : 0);
                            }
                        }
                    }
                }

                if (v.id == "V01" || v.id == "V14")
                {
                    var all = Bounds(baked.Values.SelectMany(b => b.p).Select(place));
                    SRKit.Log.AppendLine($"Sam {v.id}: rest height {H:0.00} m, baked size {all.size.x:0.00} x {all.size.y:0.00} x {all.size.z:0.00} m, pelvis {pelvisLocal}, neck {neckLocal}");
                }
                var r = new Baked { v = v, pelvis = pelvisLocal, neck = neckLocal };
                r.body = body.ToMesh($"Sam_{v.id}_{(seatTop < 0 ? "Standing" : "Seated")}_Body");
                r.head = head.ToMesh($"Sam_{v.id}_{(seatTop < 0 ? "Standing" : "Seated")}_Head");
                var hbPosed = Bounds(head.Positions); hbPosed.center += neckLocal;
                r.headBounds = hbPosed;
                GenerateLods(r.body); GenerateLods(r.head);
                SRKit.SaveMesh(r.body); SRKit.SaveMesh(r.head);
                if (s_LodMethod == null)
                {
                    r.bodyLods = new[] { ClusterLod(r.body, 0.012f), ClusterLod(r.body, 0.03f) };
                    r.headLods = new[] { ClusterLod(r.head, 0.008f), ClusterLod(r.head, 0.02f) };
                    foreach (var lm in r.bodyLods.Concat(r.headLods)) SRKit.SaveMesh(lm);
                }
                MakeMaterials(r, atlasMaxSize);
                return r;
            }
            finally
            {
                foreach (var o in temp) if (o) Object.DestroyImmediate(o);
            }
        }

        // ------------------------------------------------------------------ helpers
        static Vector3[] BakeRoot(SkinnedMeshRenderer smr, List<Object> temp, out Vector3[] normals)
        {
            var m = new Mesh(); temp.Add(m);
            // Without useScale the baked vertices already carry the bones' world scale (measured: applying the
            // renderer's full matrix on top scales twice), so only the renderer's position and rotation are applied.
            smr.BakeMesh(m, false);
            var t = smr.transform;
            var M = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
            var v = m.vertices; var n = m.normals;
            for (int i = 0; i < v.Length; i++) v[i] = M.MultiplyPoint3x4(v[i]);
            for (int i = 0; i < n.Length; i++) n[i] = (t.rotation * n[i]).normalized;
            normals = n;
            return v;
        }

        static float[] HeadNeckWeights(SkinnedMeshRenderer smr, out float[] headOnly)
        {
            var bw = smr.sharedMesh.boneWeights;
            var names = smr.bones.Select(b => b ? b.name : "").ToArray();
            var w = new float[bw.Length]; headOnly = new float[bw.Length];
            for (int i = 0; i < bw.Length; i++)
            {
                var b = bw[i];
                void Acc(int bi, float wt, float[] wArr, float[] hArr, int vi)
                {
                    if (bi < 0 || bi >= names.Length || wt <= 0) return;
                    if (names[bi] == "head") { wArr[vi] += wt; hArr[vi] += wt; }
                    else if (names[bi] == "neck_01") wArr[vi] += wt;
                }
                Acc(b.boneIndex0, b.weight0, w, headOnly, i); Acc(b.boneIndex1, b.weight1, w, headOnly, i);
                Acc(b.boneIndex2, b.weight2, w, headOnly, i); Acc(b.boneIndex3, b.weight3, w, headOnly, i);
            }
            return w;
        }

        static Bounds Bounds(IEnumerable<Vector3> pts)
        {
            bool first = true; var b = new Bounds();
            foreach (var p in pts) { if (first) { b = new Bounds(p, Vector3.zero); first = false; } else b.Encapsulate(p); }
            return b;
        }

        static float G(Vector3 n, Vector3 c, Vector3 s)
        {
            var d = new Vector3((n.x - c.x) / s.x, (n.y - c.y) / s.y, (n.z - c.z) / s.z);
            return Mathf.Exp(-d.sqrMagnitude);
        }
        static float Smooth(float e0, float e1, float x) { float t = Mathf.Clamp01((x - e0) / (e1 - e0)); return t * t * (3 - 2 * t); }

        /// <summary>Smooth face/body deformation field (all meshes use the same field, so clothes and hair follow).</summary>
        static Vector3 Morph(Vector3 p, Variant v, Bounds hb, Vector3 fwd, Vector3 neckPivot, float bodyBot, float H)
        {
            var right = Vector3.Cross(Vector3.up, fwd);
            Vector3 c = hb.center, e = hb.extents;
            Vector3 rel = p - c;
            // normalised head coordinates: x = sideways, y = up, z = forward (face)
            var n = new Vector3(Vector3.Dot(rel, right) / e.x, rel.y / e.y, Vector3.Dot(rel, fwd) / e.z);
            float headW = Smooth(-1.25f, -0.95f, n.y) * Smooth(2.2f, 1.6f, Mathf.Abs(n.x));
            Vector3 q = p;
            if (headW > 0f)
            {
                float side = Mathf.Sign(n.x);
                Vector3 d = Vector3.zero;
                // face width (cheeks + lower face) and jaw width
                float fw = G(n, new Vector3(0, -0.4f, 0.5f), new Vector3(1.4f, 0.55f, 0.8f));
                float jw = G(n, new Vector3(0, -0.78f, 0.0f), new Vector3(1.5f, 0.28f, 0.9f));
                float sx = Vector3.Dot(rel, right);
                d += right * sx * ((v.faceWidth - 1f) * fw + (v.jawWidth - 1f) * jw);
                // chin length / projection
                d += (Vector3.down * 0.6f + fwd * 0.8f) * (v.chin * 0.009f * G(n, new Vector3(0, -0.95f, 0.65f), new Vector3(0.38f, 0.22f, 0.45f)));
                // nose length (projection) and width
                float nose = G(n, new Vector3(0, -0.3f, 1.0f), new Vector3(0.2f, 0.22f, 0.28f));
                d += fwd * (v.noseLength * 0.007f * nose);
                d += right * sx * ((v.noseWidth - 1f) * G(n, new Vector3(0, -0.34f, 0.95f), new Vector3(0.22f, 0.14f, 0.22f)));
                // cheek fullness
                d += right * side * (v.cheeks * 0.005f * G(new Vector3(Mathf.Abs(n.x), n.y, n.z), new Vector3(0.62f, -0.42f, 0.45f), new Vector3(0.3f, 0.3f, 0.38f)));
                // brow ridge
                d += fwd * (v.brow * 0.004f * G(n, new Vector3(0, 0.2f, 0.82f), new Vector3(0.65f, 0.12f, 0.25f)));
                // forehead height (stretches the top of the head, so hair follows)
                if (n.y > 0.15f) d += Vector3.up * ((p.y - (c.y + 0.15f * e.y)) * (v.forehead - 1f) * Smooth(0.15f, 0.4f, n.y));
                q = p + d * headW;
                // overall head size about the neck
                q = Vector3.Lerp(q, neckPivot + (q - neckPivot) * v.headScale, headW);
            }
            // body: belly/weight and shoulder width (normalised body height)
            float hN = (p.y - bodyBot) / H;
            float lateral = Mathf.Abs(Vector3.Dot(p - new Vector3(c.x, p.y, c.z), right));
            float front = Vector3.Dot(p - new Vector3(c.x, p.y, c.z), fwd);
            float belly = Mathf.Exp(-Mathf.Pow((hN - 0.56f) / 0.075f, 2)) * Smooth(0.24f, 0.14f, lateral);
            q += fwd * (v.bodyWeight * 0.055f * belly * Smooth(-0.06f, 0.06f, front));
            q += right * (Mathf.Sign(Vector3.Dot(p - new Vector3(c.x, p.y, c.z), right)) * v.bodyWeight * 0.02f * Mathf.Exp(-Mathf.Pow((hN - 0.55f) / 0.08f, 2)) * Smooth(0.24f, 0.12f, lateral));
            float shoulderBand = Mathf.Exp(-Mathf.Pow((hN - 0.8f) / 0.06f, 2));
            float lat = Vector3.Dot(p - new Vector3(c.x, p.y, c.z), right);
            q += right * (Mathf.Sign(lat) * Mathf.Min(Mathf.Abs(lat), 0.22f) * (v.shoulders - 1f) * shoulderBand);
            return q;
        }

        /// <summary>Skin vertices covered by clothing: a short ray along the normal hits a cloth triangle.</summary>
        static bool[] HiddenSkin(SkinnedMeshRenderer skin, Vector3[] skinPts, List<(SkinnedMeshRenderer smr, Vector3[] pts)> covers)
        {
            var tris = new List<(Vector3 a, Vector3 b, Vector3 c)>();
            foreach (var (smr, pts) in covers)
            {
                var m = smr.sharedMesh;
                for (int sm = 0; sm < m.subMeshCount; sm++)
                {
                    var t = m.GetTriangles(sm);
                    for (int i = 0; i < t.Length; i += 3) tris.Add((pts[t[i]], pts[t[i + 1]], pts[t[i + 2]]));
                }
            }
            const float cell = 0.06f;
            var grid = new Dictionary<Vector3Int, List<int>>();
            for (int i = 0; i < tris.Count; i++)
            {
                var (a, b, c) = tris[i];
                var mn = Vector3.Min(a, Vector3.Min(b, c)); var mx = Vector3.Max(a, Vector3.Max(b, c));
                var i0 = Vector3Int.FloorToInt(mn / cell); var i1 = Vector3Int.FloorToInt(mx / cell);
                for (int x = i0.x; x <= i1.x; x++) for (int y = i0.y; y <= i1.y; y++) for (int z = i0.z; z <= i1.z; z++)
                {
                    var k = new Vector3Int(x, y, z);
                    if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
                    l.Add(i);
                }
            }
            var normals = skin.sharedMesh.normals;
            var M = skin.transform;
            var hidden = new bool[skinPts.Length];
            for (int i = 0; i < skinPts.Length; i++)
            {
                Vector3 o = skinPts[i];
                Vector3 d = (M.rotation * normals[i]).normalized;
                const float maxD = 0.05f;
                var seen = new HashSet<int>();
                bool hit = false;
                for (float s = 0; s <= maxD && !hit; s += cell * 0.5f)
                {
                    var k = Vector3Int.FloorToInt((o + d * s) / cell);
                    if (!grid.TryGetValue(k, out var l)) continue;
                    foreach (int ti in l)
                    {
                        if (!seen.Add(ti)) continue;
                        var (a, b, c) = tris[ti];
                        if (Ray(o - d * 0.004f, d, a, b, c, maxD)) { hit = true; break; }
                    }
                }
                hidden[i] = hit;
            }
            return hidden;
        }

        static bool Ray(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, float maxT)
        {
            Vector3 e1 = b - a, e2 = c - a, p = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-9f) return false;
            float inv = 1f / det; Vector3 s = o - a;
            float u = Vector3.Dot(s, p) * inv; if (u < 0 || u > 1) return false;
            Vector3 q = Vector3.Cross(s, e1);
            float w = Vector3.Dot(d, q) * inv; if (w < 0 || u + w > 1) return false;
            float t = Vector3.Dot(e2, q) * inv;
            return t > 0 && t < maxT;
        }

        /// <summary>Seated (or standing when seatTop &lt; 0) pose, built from world-space aim directions.</summary>
        static void Pose(Dictionary<string, Transform> bones, Vector3 fwd, float seatTop)
        {
            Transform B(string n) => bones.TryGetValue(n, out var t) ? t : null;
            var right = Vector3.Cross(Vector3.up, fwd);
            var pelvis = B("pelvis");
            float Side(Transform t) => pelvis ? Mathf.Sign(Vector3.Dot(t.position - pelvis.position, right)) : 1f;
            void Aim(string bone, string child, Vector3 dir)
            {
                var t = B(bone); var c = B(child);
                if (!t || !c) return;
                var cur = (c.position - t.position).normalized;
                t.rotation = Quaternion.FromToRotation(cur, dir.normalized) * t.rotation;
            }
            bool seated = seatTop >= 0;
            foreach (var s in new[] { "l", "r" })
            {
                var thigh = B("thigh_" + s); if (!thigh) continue;
                float sd = Side(thigh);
                if (seated)
                {
                    Aim("thigh_" + s, "calf_" + s, fwd - Vector3.up * 0.12f + right * sd * 0.06f);
                    var calf = B("calf_" + s); var foot = B("foot_" + s);
                    if (calf && foot && pelvis)
                    {
                        // aim the shin so the ankle sits ~9 cm above the floor (floor relative to the seat contact)
                        float L = Vector3.Distance(calf.position, foot.position);
                        float hipToSeat = 0.11f;                         // pelvis joint above the seat contact
                        float floorY = pelvis.position.y - hipToSeat - seatTop;
                        float cy = Mathf.Clamp((floorY + 0.09f - calf.position.y) / L, -1f, -0.55f);
                        float cz = Mathf.Sqrt(1f - cy * cy);
                        Aim("calf_" + s, "foot_" + s, fwd * cz + Vector3.up * cy);
                    }
                    Aim("foot_" + s, "ball_" + s, fwd - Vector3.up * 0.3f);
                }
                Aim("upperarm_" + s, "lowerarm_" + s, seated ? (-Vector3.up + fwd * 0.22f + right * sd * 0.13f) : (-Vector3.up + right * sd * 0.12f + fwd * 0.04f));
                Aim("lowerarm_" + s, "hand_" + s, seated ? (fwd - Vector3.up * 0.42f - right * sd * 0.16f) : (-Vector3.up + fwd * 0.28f));
                Aim("hand_" + s, "middle_01_" + s, seated ? (fwd - Vector3.up * 0.55f - right * sd * 0.05f) : (-Vector3.up + fwd * 0.1f));
            }
        }

        // ------------------------------------------------------------------ materials
        static void MakeMaterials(Baked r, int maxSize)
        {
            var tex = SRKit.Tex($"{Folder}/Atlases/{r.v.atlas}.png", true, r.v.formal ? 1024 : maxSize);   // board-room people get sharper faces
            r.opaque = SRKit.Lit($"M_Sam_{r.v.id}", Color.white, 0.28f, 0f, tex);
            var cut = SRKit.Lit($"M_Sam_{r.v.id}_HairCutout", Color.white, 0.2f, 0f, tex);
            cut.SetFloat("_AlphaClip", 1f);
            cut.SetFloat("_Cutoff", 0.45f);
            cut.SetFloat("_Cull", 0f);
            cut.EnableKeyword("_ALPHATEST_ON");
            cut.SetOverrideTag("RenderType", "TransparentCutout");
            cut.renderQueue = (int)RenderQueue.AlphaTest;
            cut.doubleSidedGI = true;
            EditorUtility.SetDirty(cut);
            r.cutout = cut;
        }

        // ------------------------------------------------------------------ Mesh LOD (Unity 6.2+)
        /// <summary>Use Unity's built-in Mesh LOD (Unity 6.2+). When false, LOD Group fallback meshes are made instead.</summary>
        public static bool UseMeshLod = true;
        static MethodInfo s_LodMethod;
        static bool s_LodChecked;
        public static void GenerateLods(Mesh mesh)
        {
            if (!UseMeshLod) { s_LodMethod = null; s_LodChecked = false; return; }
            if (!s_LodChecked)
            {
                s_LodChecked = true;
                var t = typeof(Editor).Assembly.GetType("UnityEditor.MeshLodUtility");
                s_LodMethod = t?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .Where(m => m.Name == "GenerateMeshLods" && m.GetParameters().Length >= 1 && m.GetParameters()[0].ParameterType == typeof(Mesh))
                    .OrderBy(m => m.GetParameters().Length).FirstOrDefault();   // GenerateMeshLods(Mesh, int maxLods)
            }
            if (s_LodMethod == null) return;
            try
            {
                var ps = s_LodMethod.GetParameters();
                var args = new object[ps.Length];
                args[0] = mesh;
                for (int i = 1; i < ps.Length; i++)
                {
                    if (ps[i].ParameterType == typeof(int)) args[i] = 6;           // up to 6 LOD levels
                    else args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : (ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null);
                }
                s_LodMethod.Invoke(null, args);
            }
            catch (Exception e) { SRKit.Log.AppendLine("Mesh LOD generation failed: " + (e.InnerException ?? e).Message); s_LodMethod = null; }
        }


        // ------------------------------------------------------------------ fallback LOD: vertex clustering
        /// <summary>Simplifies a mesh by merging vertices in a grid of the given cell size (keeps UV seams and submeshes).</summary>
        public static Mesh ClusterLod(Mesh src, float cell)
        {
            var v = src.vertices; var n = src.normals; var uv = src.uv;
            var outV = new List<Vector3>(); var outN = new List<Vector3>(); var outUV = new List<Vector2>(); var counts = new List<int>();
            var map = new Dictionary<(int, int, int, int, int, int), int>();
            var remap = new int[src.subMeshCount][];
            var subs = new List<int>[src.subMeshCount];
            for (int sm = 0; sm < src.subMeshCount; sm++)
            {
                var t = src.GetTriangles(sm);
                subs[sm] = new List<int>();
                var local = new Dictionary<int, int>();
                foreach (int vi in t)
                {
                    if (!local.TryGetValue(vi, out int ci))
                    {
                        var p = v[vi];
                        var key = (Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell), Mathf.FloorToInt(p.z / cell),
                                   Mathf.FloorToInt(uv[vi].x * 64f), Mathf.FloorToInt(uv[vi].y * 64f), sm);
                        if (!map.TryGetValue(key, out ci))
                        {
                            ci = outV.Count; map[key] = ci;
                            outV.Add(Vector3.zero); outN.Add(Vector3.zero); outUV.Add(Vector2.zero); counts.Add(0);
                        }
                        outV[ci] += p; outN[ci] += n[vi]; outUV[ci] += uv[vi]; counts[ci]++;
                        local[vi] = ci;
                    }
                }
                for (int i = 0; i < t.Length; i += 3)
                {
                    int a = local[t[i]], b = local[t[i + 1]], c = local[t[i + 2]];
                    if (a == b || b == c || a == c) continue;
                    subs[sm].Add(a); subs[sm].Add(b); subs[sm].Add(c);
                }
            }
            for (int i = 0; i < outV.Count; i++)
            {
                outV[i] /= counts[i]; outUV[i] /= counts[i];
                outN[i] = outN[i].sqrMagnitude > 1e-12f ? outN[i].normalized : Vector3.up;
            }
            var m = new Mesh { name = src.name + $"_LOD{(cell < 0.015f ? 1 : 2)}" };
            m.SetVertices(outV); m.SetNormals(outN); m.SetUVs(0, outUV);
            m.subMeshCount = src.subMeshCount;
            for (int sm = 0; sm < src.subMeshCount; sm++) m.SetTriangles(subs[sm], sm);
            m.RecalculateBounds();
            return m;
        }

        // ------------------------------------------------------------------ mesh accumulator
        class MeshAcc
        {
            readonly Dictionary<long, int>[] map = { new Dictionary<long, int>(), new Dictionary<long, int>() };
            public readonly List<Vector3> Positions = new List<Vector3>();
            readonly List<Vector3> nrm = new List<Vector3>();
            readonly List<Vector2> uvs = new List<Vector2>();
            readonly List<int>[] tris = { new List<int>(), new List<int>() };
            public void Add(long key, Vector3 p, Vector3 n, Vector2 uv, int sub)
            {
                if (!map[sub].TryGetValue(key, out int i))
                {
                    i = Positions.Count; Positions.Add(p); nrm.Add(n); uvs.Add(uv); map[sub][key] = i;
                }
                tris[sub].Add(i);
            }
            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name, indexFormat = Positions.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                m.SetVertices(Positions); m.SetNormals(nrm); m.SetUVs(0, uvs);
                m.subMeshCount = tris[1].Count > 0 ? 2 : 1;
                m.SetTriangles(tris[0], 0);
                if (tris[1].Count > 0) m.SetTriangles(tris[1], 1);
                m.RecalculateBounds(); m.RecalculateTangents();
                return m;
            }
        }
    }
}
