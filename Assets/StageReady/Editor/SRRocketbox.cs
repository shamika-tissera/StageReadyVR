// Stage Ready - realistic people from the Microsoft Rocketbox Avatar Library (MIT licence).
// 30 different rigged adults (business and casual) are posed procedurally (two-bone IK for arms and legs,
// spine lean, relaxed curled fingers, varied hand and leg positions), baked to static meshes and split into
// Body (pivot at the pelvis) and Head (pivot at the neck) so AudienceIdle can make them sway and look around.
// Produces the same SRSamCrowd.Baked records the builders already use.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace StageReady.EditorTools
{
    public static class SRRocketbox
    {
        public const string Folder = SRKit.Root + "/Characters/Rocketbox";
        const string RosterPath = Folder + "/rocketbox_roster.json";

        [Serializable] public class Entry { public string id, name, prefix; public bool female, business, opacity; }
        [Serializable] class RosterFile { public Entry[] items; }

        public static bool Available => File.Exists(Full(RosterPath));
        static string Full(string p) => Path.Combine(Directory.GetParent(Application.dataPath).FullName, p);

        public static Entry[] Roster()
        {
            string json = File.ReadAllText(Full(RosterPath));
            return JsonUtility.FromJson<RosterFile>("{\"items\":" + json + "}").items;
        }

        public enum Style { Audience, AtTable, Standing, Typing }

        /// <summary>
        /// Bakes the requested people. ids == null bakes everyone twice (two different seated poses) for the audience.
        /// </summary>
        public static List<SRSamCrowd.Baked> Bake(float seatTop, IEnumerable<string> ids, int texMax, Style style)
        {
            var roster = Roster();
            var wanted = ids == null ? roster : roster.Where(r => ids.Contains(r.id)).ToArray();
            int posesEach = ids == null ? 2 : 1;
            bool hiPoly = style != Style.Audience;
            var result = new List<SRSamCrowd.Baked>();
            foreach (var e in wanted)
            {
                var src = Import(e);
                if (src == null) continue;
                var mats = Materials(e, texMax);
                for (int k = 0; k < posesEach; k++)
                    result.Add(BakeOne(src, e, seatTop, style, k, hiPoly, mats));
            }
            SRKit.Log.AppendLine($"Rocketbox: arms that could not reach their pose: {s_Overreach}");
            s_Overreach = 0;
            SRKit.Log.AppendLine($"Rocketbox: baked {result.Count} people ({style}, {(hiPoly ? "hipoly" : "midpoly")}); " +
                                 $"tris body~{(result.Count > 0 ? Tris(result[0].body) : 0)} head~{(result.Count > 0 ? Tris(result[0].head) : 0)}");
            return result;
        }

        /// <summary>
        /// A rigged (skinned) board member who types on their laptop: posed with hands on the keyboard, then animated at
        /// runtime by the Typist component (finger taps in bursts, with the typing sound only while typing).
        /// Returns the person root (facing +Z, feet at 0) or null.
        /// </summary>
        public static GameObject BuildTypist(string id, float seatTop, Transform parent, string name, Vector3 pos, Quaternion rot, int texMax)
        {
            if (!Available) return null;
            var e = Roster().FirstOrDefault(r => r.id == id);
            if (e == null) return null;
            var src = Import(e);
            if (!src) return null;
            var mats = Materials(e, texMax);

            var person = new GameObject(name);
            person.transform.SetParent(parent, false);
            person.transform.localPosition = pos; person.transform.localRotation = rot;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(src);
            go.name = e.name + "_Rig";
            var temp = new List<Object>();
            try
            {
                go.transform.position = Vector3.zero; go.transform.rotation = Quaternion.identity;
                var bones = go.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                Transform B(string n) => bones.TryGetValue(n, out var t) ? t : null;
                var smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(x => x.sharedMesh).ToList();
                string token = new[] { "hipoly", "midpoly" }.FirstOrDefault(p => smrs.Any(x => x.name.ToLowerInvariant().Contains(p)));
                var use = token == null ? smrs : smrs.Where(x => x.name.ToLowerInvariant().Contains(token)).ToList();
                foreach (var x in smrs) if (!use.Contains(x)) x.gameObject.SetActive(false);
                var rest = use.SelectMany(x => BakeWorld(x, temp, out _)).ToArray();
                float H = rest.Max(q => q.y) - rest.Min(q => q.y);
                if (H < 1.2f || H > 2.3f) go.transform.localScale *= 1.72f / H;

                var pelvis = B("Bip01 Pelvis");
                Vector3 fwd = Vector3.forward;
                var lf = B("Bip01 L Foot"); var lt = B("Bip01 L Toe0");
                if (lf && lt) { fwd = lt.position - lf.position; fwd.y = 0; fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward; }
                var rnd = new System.Random(e.id.GetHashCode() * 17 + 4242);
                Pose(B, fwd, seatTop, Style.Typing, rnd, e.female, new BodySurface(use, temp));

                // seat placement exactly like the baked people
                var faceRot = Quaternion.FromToRotation(fwd, Vector3.forward);
                Vector3 pv = pelvis.position;
                var posed = use.SelectMany(x => BakeWorld(x, temp, out _)).Select(q => faceRot * (q - pv)).ToArray();
                float contactY = posed.Where(q => Mathf.Abs(q.x) < 0.15f && q.z > -0.16f && q.z < 0.05f && q.y < 0.02f).DefaultIfEmpty(new Vector3(0, -0.12f, 0)).Min(q => q.y);
                var offset = new Vector3(0, seatTop - contactY - 0.015f, -0.04f);

                // fingertips hover ~1 cm above the keys: measure the real lowest finger point and lift the hands to fit
                const float deckY = 0.75f + 0.0135f;            // laptop keyboard deck (table top + base thickness)
                var right = Vector3.Cross(Vector3.up, fwd).normalized;
                for (int it = 0; it < 4; it++)
                {
                    float minY = float.PositiveInfinity;
                    foreach (var x in use)
                    {
                        var pts = BakeWorld(x, temp, out _);
                        var bw = x.sharedMesh.boneWeights;
                        var hb = x.bones.Select(bn => bn && (bn.name.Contains(" Hand") || bn.name.Contains("Finger"))).ToArray();
                        bool IsHand(int i) => i >= 0 && i < hb.Length && hb[i];
                        for (int i = 0; i < pts.Length && i < bw.Length; i++)
                        {
                            var w = bw[i];
                            float hw = (IsHand(w.boneIndex0) ? w.weight0 : 0) + (IsHand(w.boneIndex1) ? w.weight1 : 0) + (IsHand(w.boneIndex2) ? w.weight2 : 0) + (IsHand(w.boneIndex3) ? w.weight3 : 0);
                            if (hw < 0.5f) continue;
                            float y = (faceRot * (pts[i] - pv) + offset).y;
                            if (y < minY) minY = y;
                        }
                    }
                    float delta = deckY + 0.01f - minY;
                    SRKit.Log.AppendLine($"Typist {name}: lowest fingertip {minY:0.000} m, keys at {deckY:0.000} m, lift {delta * 100f:0.0} cm");
                    if (Mathf.Abs(delta) < 0.002f) break;
                    foreach (var sideName in new[] { "L", "R" })
                    {
                        var up = B($"Bip01 {sideName} UpperArm"); var fo = B($"Bip01 {sideName} Forearm"); var hand = B($"Bip01 {sideName} Hand");
                        if (!up || !fo || !hand) continue;
                        float sd = Mathf.Sign(Vector3.Dot(up.position - pv, right));
                        var keep = hand.rotation;
                        TwoBone(up, fo, hand, hand.position + Vector3.up * delta, -fwd * 0.4f + right * sd * 0.9f - Vector3.up * 0.5f);
                        hand.rotation = keep;   // same hand shape, just higher
                    }
                }
                go.transform.SetParent(person.transform, false);
                go.transform.localRotation = faceRot;
                go.transform.localPosition = offset - faceRot * pv;

                // atlas UVs + our materials on the skinned mesh (opaque submesh 0, hair/lashes submesh 1)
                foreach (var x in use)
                {
                    var m = AtlasSkinnedMesh(x, $"RB_{e.id}_{e.name}_Typing_Skinned");
                    SRKit.SaveMesh(m);
                    x.sharedMesh = m;
                    x.sharedMaterials = m.subMeshCount > 1 ? new[] { mats.opaque, mats.cutout } : new[] { mats.opaque };
                    x.updateWhenOffscreen = false;
                    x.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                }

                // typing animation
                var typist = person.AddComponent<StageReady.Typist>();
                typist.hands = new[] { B("Bip01 L Hand"), B("Bip01 R Hand") };
                var fingers = new List<Transform>();
                foreach (var side in new[] { "L", "R" })
                    for (int f = 1; f <= 4; f++) { var t = B($"Bip01 {side} Finger{f}"); if (t) fingers.Add(t); }
                typist.fingers = fingers.ToArray();
                SRKit.Log.AppendLine($"Typist {name}: {e.name}, {fingers.Count} fingers, contact {contactY:0.000}");
                return person;
            }
            finally { foreach (var o in temp) if (o) Object.DestroyImmediate(o); }
        }

        /// <summary>The roster entry a baked person was made from (mesh names are "RB_{id}_{name}_...").</summary>
        public static Entry EntryForMesh(string meshName)
        {
            if (!Available || string.IsNullOrEmpty(meshName) || !meshName.StartsWith("RB_")) return null;
            var parts = meshName.Split('_');
            return parts.Length > 1 ? Roster().FirstOrDefault(r => r.id == parts[1]) : null;
        }

        /// <summary>
        /// A rigged (skinned) seated person with face bones intact, for people who talk, raise a hand or clap
        /// (SRFace / SRBodyLanguage). Same pose rules and seat placement as the baked people.
        /// Returns the person root (facing +Z, feet at 0) or null.
        /// </summary>
        public static GameObject BuildRigged(string id, float seatTop, Transform parent, string name, Vector3 pos, Quaternion rot, int texMax, Style style, int poseVariant)
        {
            if (!Available) return null;
            var e = Roster().FirstOrDefault(r => r.id == id);
            if (e == null) return null;
            var src = Import(e);
            if (!src) return null;
            var mats = Materials(e, texMax);

            var person = new GameObject(name);
            person.transform.SetParent(parent, false);
            person.transform.localPosition = pos; person.transform.localRotation = rot;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(src);
            go.name = e.name + "_Rig";
            var temp = new List<Object>();
            try
            {
                go.transform.position = Vector3.zero; go.transform.rotation = Quaternion.identity;
                var bones = go.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                Transform B(string n) => bones.TryGetValue(n, out var t) ? t : null;
                var smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(x => x.sharedMesh).ToList();
                string token = new[] { "hipoly", "midpoly" }.FirstOrDefault(p => smrs.Any(x => x.name.ToLowerInvariant().Contains(p)));
                var use = token == null ? smrs : smrs.Where(x => x.name.ToLowerInvariant().Contains(token)).ToList();
                foreach (var x in smrs) if (!use.Contains(x)) x.gameObject.SetActive(false);
                var rest = use.SelectMany(x => BakeWorld(x, temp, out _)).ToArray();
                float H = rest.Max(q => q.y) - rest.Min(q => q.y);
                if (H < 1.2f || H > 2.3f) go.transform.localScale *= 1.72f / H;

                var pelvis = B("Bip01 Pelvis");
                Vector3 fwd = Vector3.forward;
                var lf = B("Bip01 L Foot"); var lt = B("Bip01 L Toe0");
                if (lf && lt) { fwd = lt.position - lf.position; fwd.y = 0; fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward; }
                var rnd = new System.Random(e.id.GetHashCode() * 31 + 977 + poseVariant * 7919);
                Pose(B, fwd, seatTop, style, rnd, e.female, new BodySurface(use, temp));

                var faceRot = Quaternion.FromToRotation(fwd, Vector3.forward);
                Vector3 pv = pelvis.position;
                var posed = use.SelectMany(x => BakeWorld(x, temp, out _)).Select(q => faceRot * (q - pv)).ToArray();
                float contactY = posed.Where(q => Mathf.Abs(q.x) < 0.15f && q.z > -0.16f && q.z < 0.05f && q.y < 0.02f).DefaultIfEmpty(new Vector3(0, -0.12f, 0)).Min(q => q.y);
                var offset = new Vector3(0, seatTop - contactY - 0.015f, -0.04f);
                go.transform.SetParent(person.transform, false);
                go.transform.localRotation = faceRot;
                go.transform.localPosition = offset - faceRot * pv;

                foreach (var x in use)
                {
                    var m = AtlasSkinnedMesh(x, $"RB_{e.id}_{e.name}_{style}{poseVariant}_Rigged");
                    SRKit.SaveMesh(m);
                    x.sharedMesh = m;
                    x.sharedMaterials = m.subMeshCount > 1 ? new[] { mats.opaque, mats.cutout } : new[] { mats.opaque };
                    x.updateWhenOffscreen = true;   // arms move outside the rest bounds (hand raise, clapping)
                    x.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                }
                SRKit.Log.AppendLine($"Rigged {name}: {e.name} ({style}), contact {contactY:0.000}");
                return person;
            }
            finally { foreach (var o in temp) if (o) Object.DestroyImmediate(o); }
        }

        /// <summary>Copy of a Rocketbox skinned mesh with UVs remapped to our body|head atlas and 2 submeshes.</summary>
        static Mesh AtlasSkinnedMesh(SkinnedMeshRenderer smr, string name)
        {
            var src = smr.sharedMesh;
            var m = Object.Instantiate(src); m.name = name;
            var uv = src.uv; var uv2 = (Vector2[])uv.Clone();
            var opaque = new List<int>(); var cut = new List<int>();
            for (int sm = 0; sm < src.subMeshCount; sm++)
            {
                var region = Classify(sm < smr.sharedMaterials.Length ? smr.sharedMaterials[sm] : null);
                if (region == Region.Skip) continue;
                var tris = src.GetTriangles(sm);
                if (region == Region.Cutout) { cut.AddRange(tris); continue; }
                opaque.AddRange(tris);
                foreach (int i in tris)
                {
                    var u = new Vector2(Mathf.Repeat(uv[i].x, 1f), Mathf.Repeat(uv[i].y, 1f));
                    uv2[i] = new Vector2((region == Region.Head ? 0.5f : 0f) + u.x * 0.5f, u.y);
                }
            }
            m.uv = uv2;
            m.subMeshCount = cut.Count > 0 ? 2 : 1;
            m.SetTriangles(opaque, 0);
            if (cut.Count > 0) m.SetTriangles(cut, 1);
            m.RecalculateBounds();
            return m;
        }

        static int Tris(Mesh m) { int t = 0; for (int i = 0; i < m.subMeshCount; i++) t += (int)m.GetIndexCount(i) / 3; return t; }

        // ------------------------------------------------------------------ import + materials
        static GameObject Import(Entry e)
        {
            string path = $"{Folder}/{e.name}/{e.name}.fbx";
            var imp = AssetImporter.GetAtPath(path) as ModelImporter;
            if (imp == null) { SRKit.Log.AppendLine("Rocketbox FBX missing: " + path); return null; }
            bool dirty = false;
            if (imp.animationType != ModelImporterAnimationType.Generic) { imp.animationType = ModelImporterAnimationType.Generic; dirty = true; }
            if (imp.importAnimation) { imp.importAnimation = false; dirty = true; }
            if (imp.materialImportMode != ModelImporterMaterialImportMode.ImportStandard) { imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; dirty = true; }
            if (!imp.isReadable) { imp.isReadable = true; dirty = true; }
            if (imp.optimizeGameObjects) { imp.optimizeGameObjects = false; dirty = true; }
            if (imp.importTangents != ModelImporterTangents.CalculateMikk) { imp.importTangents = ModelImporterTangents.CalculateMikk; dirty = true; }
            if (dirty) imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        class Mats { public Material opaque, cutout; }

        static Mats Materials(Entry e, int texMax)
        {
            string d = $"{Folder}/{e.name}";
            var alb = SRPBR.LoadTex($"{d}/{e.name}_albedo.jpg", SRPBR.TexKind.Color, Mathf.Min(2048, texMax * 2));
            var nor = SRPBR.LoadTex($"{d}/{e.name}_normal.jpg", SRPBR.TexKind.Normal, Mathf.Min(2048, texMax * 2));
            var mask = SRPBR.LoadTex($"{d}/{e.name}_mask.png", SRPBR.TexKind.Mask, 1024);
            var op = e.opacity ? SRPBR.LoadTex($"{d}/{e.name}_opacity.png", SRPBR.TexKind.Color, 512) : null;
            if (op) { var ti = (TextureImporter)AssetImporter.GetAtPath($"{d}/{e.name}_opacity.png"); if (!ti.alphaIsTransparency || !ti.mipMapsPreserveCoverage) { ti.alphaIsTransparency = true; ti.mipMapsPreserveCoverage = true; ti.alphaTestReferenceValue = 0.4f; ti.SaveAndReimport(); } }

            var m = Mat($"{d}/M_{e.name}.mat", "M_" + e.name);
            m.SetTexture("_BaseMap", alb); m.SetColor("_BaseColor", Color.white);
            if (nor) { m.SetTexture("_BumpMap", nor); m.SetFloat("_BumpScale", 0.8f); m.EnableKeyword("_NORMALMAP"); }
            if (mask)
            {
                m.SetTexture("_MetallicGlossMap", mask); m.EnableKeyword("_METALLICSPECGLOSSMAP");
                m.SetFloat("_SmoothnessTextureChannel", 0f); m.SetFloat("_Smoothness", 0.85f);
            }
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_EnvironmentReflections", 1f);
            EditorUtility.SetDirty(m);

            // hair cards: Simple Lit (no Fresnel/environment sheen, which made thin strands glow blue-white)
            var c = Mat($"{d}/M_{e.name}_Hair.mat", "M_" + e.name + "_Hair");
            var simple = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (simple) c.shader = simple;
            c.SetTexture("_BaseMap", op ? op : alb); c.SetColor("_BaseColor", new Color(0.92f, 0.92f, 0.92f, 1f));
            c.SetColor("_SpecColor", Color.black); c.DisableKeyword("_SPECULAR_COLOR"); c.DisableKeyword("_SPECGLOSSMAP");
            c.SetFloat("_Smoothness", 0.08f); c.SetFloat("_Metallic", 0f);
            c.SetFloat("_SpecularHighlights", 0f); c.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            c.SetFloat("_EnvironmentReflections", 0f); c.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            c.SetFloat("_AlphaClip", 1f); c.SetFloat("_Cutoff", 0.4f); c.EnableKeyword("_ALPHATEST_ON");
            c.SetFloat("_Cull", 0f); c.doubleSidedGI = true;
            c.SetOverrideTag("RenderType", "TransparentCutout");
            c.renderQueue = (int)RenderQueue.AlphaTest;
            EditorUtility.SetDirty(c);
            return new Mats { opaque = m, cutout = c };
        }

        static Material Mat(string path, string name)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(SRKit.LitShader) { name = name }; AssetDatabase.CreateAsset(m, path); }
            m.shader = SRKit.LitShader; m.enableInstancing = true;
            return m;
        }

        // ------------------------------------------------------------------ bake one posed person
        enum Region { Body, Head, Cutout, Skip }

        static Region Classify(Material m)
        {
            string n = m ? m.name.ToLowerInvariant() : "";
            if (n.Contains("glass")) return Region.Skip;
            if (n.Contains("opacity") || n.Contains("hair") || n.Contains("lash") || n.Contains("alpha")) return Region.Cutout;
            if (n.Contains("head") || n.Contains("face")) return Region.Head;
            return Region.Body;
        }

        static SRSamCrowd.Baked BakeOne(GameObject src, Entry e, float seatTop, Style style, int poseVariant, bool hiPoly, Mats mats)
        {
            var go = (GameObject)Object.Instantiate(src);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.position = Vector3.zero; go.transform.rotation = Quaternion.identity;
            var temp = new List<Object> { go };
            try
            {
                var bones = go.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                // ---- pick one detail level (all LODs live in the same FBX)
                var smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(s => s.sharedMesh).ToList();
                string[] prefs = hiPoly ? new[] { "hipoly", "midpoly_49", "midpoly" } : new[] { "midpoly_49", "midpoly", "hipoly" };
                string token = prefs.FirstOrDefault(p => smrs.Any(s => s.name.ToLowerInvariant().Contains(p)));
                var use = token == null ? smrs : smrs.Where(s => s.name.ToLowerInvariant().Contains(token)).ToList();
                if (e.id == "V01" && poseVariant == 0)
                    SRKit.Log.AppendLine($"Rocketbox {e.name}: meshes [{string.Join(", ", smrs.Select(s => s.name))}] using '{token}', materials [{string.Join(", ", use.SelectMany(s => s.sharedMaterials).Where(m => m).Select(m => m.name).Distinct())}]");

                // ---- real-world size check (Rocketbox imports in metres at ~1.6-1.9 m tall)
                var rest = use.SelectMany(s => BakeWorld(s, temp, out _)).ToArray();
                float H = rest.Max(p => p.y) - rest.Min(p => p.y);
                if (H < 1.2f || H > 2.3f) { go.transform.localScale *= 1.72f / H; }

                Transform B(string n) => bones.TryGetValue(n, out var t) ? t : null;
                var pelvis = B("Bip01 Pelvis") ?? B("Bip02 Pelvis");
                var head = B("Bip01 Head"); var neck = B("Bip01 Neck");
                // facing direction from the feet: heel -> toe
                Vector3 fwd = Vector3.forward;
                var lf = B("Bip01 L Foot"); var lt = B("Bip01 L Toe0");
                if (lf && lt) { fwd = lt.position - lf.position; fwd.y = 0; fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward; }

                var rnd = new System.Random(e.id.GetHashCode() * 31 + poseVariant * 7919 + (int)style);
                // body surface sampler (legs, lap, belly; arms excluded) so hands rest ON the body, never inside it
                var bodySurf = new BodySurface(use, temp);
                Pose(B, fwd, seatTop, style, rnd, e.female, bodySurf);

                // ---- bake posed meshes
                var baked = new List<(SkinnedMeshRenderer s, Vector3[] p, Vector3[] n)>();
                foreach (var s in use) { var pts = BakeWorld(s, temp, out var nn); baked.Add((s, pts, nn)); }

                // ---- place: facing +Z, seat contact on seatTop (or feet on the floor)
                var faceRot = Quaternion.FromToRotation(fwd, Vector3.forward);
                Vector3 pv = pelvis ? pelvis.position : Vector3.up;
                var allPosed = baked.SelectMany(b => b.p).Select(p => faceRot * (p - pv)).ToArray();
                Vector3 offset;
                if (seatTop >= 0)
                {
                    // lowest point directly under the hips (the buttocks), not the thighs sloping towards the knees
                    float contact = allPosed.Where(p => Mathf.Abs(p.x) < 0.15f && p.z > -0.16f && p.z < 0.05f && p.y < 0.02f).DefaultIfEmpty(new Vector3(0, -0.12f, 0)).Min(p => p.y);
                    offset = new Vector3(0, seatTop - contact - 0.015f, -0.04f);   // sinks 1.5 cm into the cushion
                }
                else offset = new Vector3(0, -allPosed.Min(p => p.y), 0);
                Func<Vector3, Vector3> place = p => faceRot * (p - pv) + offset;
                Vector3 pelvisLocal = offset;
                Vector3 neckLocal = head ? place(head.position) : neck ? place(neck.position) : pelvisLocal + Vector3.up * 0.55f;

                // ---- split into Body (pelvis pivot) and Head (neck pivot); hair/lashes go to the cutout submesh
                var body = new Acc(); var hd = new Acc();
                int part = 0;
                foreach (var (smr, pp, nn) in baked)
                {
                    part++;
                    var mesh = smr.sharedMesh;
                    var uv = mesh.uv;
                    var hw = HeadWeights(smr, head);
                    for (int sm = 0; sm < mesh.subMeshCount; sm++)
                    {
                        var region = Classify(sm < smr.sharedMaterials.Length ? smr.sharedMaterials[sm] : null);
                        if (region == Region.Skip) continue;
                        var tris = mesh.GetTriangles(sm);
                        for (int t = 0; t < tris.Length; t += 3)
                        {
                            int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                            // neck seam: triangles that are partly head go into BOTH pieces, so when the head turns the
                            // two necks overlap (like a head turning inside a collar) instead of opening a gap
                            float hmax = Mathf.Max(hw[a], Mathf.Max(hw[b], hw[c])), hmin = Mathf.Min(hw[a], Mathf.Min(hw[b], hw[c]));
                            bool inHead = hmax >= 0.35f, inBody = hmin < 0.9f;
                            int sub = region == Region.Cutout ? 1 : 0;
                            foreach (var (acc, pivot, key) in new[] { (hd, neckLocal, 0L), (body, pelvisLocal, 500_000L) })
                            {
                                if (acc == hd ? !inHead : !inBody) continue;
                            foreach (int idx in new[] { a, b, c })
                            {
                                Vector2 u = uv.Length > idx ? uv[idx] : Vector2.zero;
                                if (region != Region.Cutout)
                                {
                                    // atlas: body texture on the left half, head texture on the right half
                                    u = new Vector2(Mathf.Repeat(u.x, 1f), Mathf.Repeat(u.y, 1f));
                                    u = new Vector2((region == Region.Head ? 0.5f : 0f) + u.x * 0.5f, u.y);
                                }
                                acc.Add(part * 1_000_000L + key + idx, place(pp[idx]) - pivot, faceRot * nn[idx], u, sub);
                            }
                            }
                        }
                    }
                }

                string tag = style == Style.Standing ? "Standing" : style == Style.AtTable ? "Table" : "Seated" + (poseVariant + 1);
                var r = new SRSamCrowd.Baked
                {
                    v = new SRSamCrowd.Variant { id = e.id, formal = e.business },
                    pelvis = pelvisLocal, neck = neckLocal, opaque = mats.opaque, cutout = mats.cutout,
                };
                r.body = body.ToMesh($"RB_{e.id}_{e.name}_{tag}_Body");
                r.head = hd.ToMesh($"RB_{e.id}_{e.name}_{tag}_Head");
                var hb = new Bounds(hd.Positions.Count > 0 ? hd.Positions[0] : Vector3.zero, Vector3.zero);
                foreach (var p in hd.Positions) hb.Encapsulate(p);
                hb.center += neckLocal; r.headBounds = hb;
                SRSamCrowd.GenerateLods(r.body); SRSamCrowd.GenerateLods(r.head);
                SRKit.SaveMesh(r.body); SRKit.SaveMesh(r.head);
                return r;
            }
            finally { foreach (var o in temp) if (o) Object.DestroyImmediate(o); }
        }

        static Vector3[] BakeWorld(SkinnedMeshRenderer smr, List<Object> temp, out Vector3[] normals)
        {
            var m = new Mesh(); temp.Add(m);
            smr.BakeMesh(m, true);
            var M = smr.transform.localToWorldMatrix;
            var v = m.vertices; var n = m.normals;
            // BakeMesh(useScale: true) returns vertices in the renderer's local space including its scale
            var Mn = Matrix4x4.TRS(Vector3.zero, smr.transform.rotation, Vector3.one);
            for (int i = 0; i < v.Length; i++) v[i] = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one).MultiplyPoint3x4(v[i]);
            for (int i = 0; i < n.Length; i++) n[i] = Mn.MultiplyVector(n[i]).normalized;
            normals = n;
            return v;
        }

        static float[] HeadWeights(SkinnedMeshRenderer smr, Transform headBone)
        {
            var bw = smr.sharedMesh.boneWeights;
            // the head bone and everything under it (jaw, eyes, lips, brows, ponytail) moves with the head
            var isHead = smr.bones.Select(b => b && headBone && (b == headBone || b.IsChildOf(headBone))).ToArray();
            bool H(int i) => i >= 0 && i < isHead.Length && isHead[i];
            var w = new float[bw.Length];
            for (int i = 0; i < bw.Length; i++)
            {
                var b = bw[i];
                w[i] = (H(b.boneIndex0) ? b.weight0 : 0) + (H(b.boneIndex1) ? b.weight1 : 0) + (H(b.boneIndex2) ? b.weight2 : 0) + (H(b.boneIndex3) ? b.weight3 : 0);
            }
            return w;
        }

        // ------------------------------------------------------------------ posing
        static void Aim(Transform t, Transform child, Vector3 dir)
        {
            if (!t || !child || dir.sqrMagnitude < 1e-8f) return;
            var cur = child.position - t.position;
            if (cur.sqrMagnitude < 1e-8f) return;
            t.rotation = Quaternion.FromToRotation(cur.normalized, dir.normalized) * t.rotation;
        }

        /// <summary>Two-bone IK: places 'end' at target with the middle joint bending towards 'pole'.</summary>
        static void TwoBone(Transform upper, Transform mid, Transform end, Vector3 target, Vector3 pole)
        {
            if (!upper || !mid || !end) return;
            float a = Vector3.Distance(upper.position, mid.position), b = Vector3.Distance(mid.position, end.position);
            Vector3 root = upper.position;
            Vector3 toT = target - root;
            float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(a - b) + 1e-3f, a + b - 1e-3f);
            Vector3 dir = toT.normalized;
            Vector3 poleDir = Vector3.ProjectOnPlane(pole, dir);
            if (poleDir.sqrMagnitude < 1e-6f) poleDir = Vector3.ProjectOnPlane(Vector3.up, dir);
            poleDir.Normalize();
            float x = (a * a - b * b + d * d) / (2f * d);
            float h = Mathf.Sqrt(Mathf.Max(0f, a * a - x * x));
            Vector3 elbow = root + dir * x + poleDir * h;
            Aim(upper, mid, elbow - upper.position);
            Aim(mid, end, root + dir * d - mid.position);
        }

        /// <summary>Points on the posed body (arms excluded): used to rest hands on the legs and to find the seat contact.</summary>
        class BodySurface
        {
            readonly List<SkinnedMeshRenderer> m_Use; readonly List<Object> m_Temp; List<Vector3> m_Pts;
            public BodySurface(List<SkinnedMeshRenderer> use, List<Object> temp) { m_Use = use; m_Temp = temp; }
            public void Invalidate() => m_Pts = null;
            List<Vector3> Pts()
            {
                if (m_Pts != null) return m_Pts;
                m_Pts = new List<Vector3>();
                foreach (var s in m_Use)
                {
                    var pts = BakeWorld(s, m_Temp, out _);
                    var bw = s.sharedMesh.boneWeights;
                    var arm = s.bones.Select(bn => bn && (bn.name.Contains("Clavicle") || bn.name.Contains("UpperArm") || bn.name.Contains("Forearm") || bn.name.Contains(" Hand") || bn.name.Contains("Finger"))).ToArray();
                    bool A(int i) => i >= 0 && i < arm.Length && arm[i];
                    for (int i = 0; i < pts.Length && i < bw.Length; i++)
                    {
                        var w = bw[i];
                        float aw = (A(w.boneIndex0) ? w.weight0 : 0) + (A(w.boneIndex1) ? w.weight1 : 0) + (A(w.boneIndex2) ? w.weight2 : 0) + (A(w.boneIndex3) ? w.weight3 : 0);
                        if (aw < 0.2f) m_Pts.Add(pts[i]);
                    }
                }
                return m_Pts;
            }
            /// <summary>Highest body point within 4.5 cm (horizontally) of pt and below maxY.</summary>
            public float Top(Vector3 pt, float maxY)
            {
                float best = float.NegativeInfinity;
                foreach (var v in Pts())
                {
                    float dx = v.x - pt.x, dz = v.z - pt.z;
                    if (dx * dx + dz * dz < 0.045f * 0.045f && v.y < maxY && v.y > best) best = v.y;
                }
                return best;
            }
            /// <summary>Lowest point under the hips (the seat contact), as used when the person is placed on the seat.</summary>
            public float SeatContact(Vector3 pelvis, Vector3 fwd)
            {
                var right = Vector3.Cross(Vector3.up, fwd).normalized;
                float best = float.PositiveInfinity;
                foreach (var v in Pts())
                {
                    var d = v - pelvis;
                    float x = Vector3.Dot(d, right), z = Vector3.Dot(d, fwd);
                    if (Mathf.Abs(x) < 0.15f && z > -0.16f && z < 0.05f && d.y < 0.02f && v.y < best) best = v.y;
                }
                return float.IsPositiveInfinity(best) ? pelvis.y - 0.11f : best;
            }
        }

        static void Pose(Func<string, Transform> B, Vector3 fwd, float seatTop, Style style, System.Random rnd, bool female, BodySurface surface = null)
        {
            float R(float lo, float hi) => lo + (float)rnd.NextDouble() * (hi - lo);
            var right = Vector3.Cross(Vector3.up, fwd).normalized;
            var pelvis = B("Bip01 Pelvis");
            if (!pelvis) return;
            bool seated = style != Style.Standing;
            Vector3 P = pelvis.position;
            var palmSign = new Dictionary<string, float>();
            foreach (var s in new[] { "L", "R" })
            {
                var h = B($"Bip01 {s} Hand"); var i1 = B($"Bip01 {s} Finger1"); var i4 = B($"Bip01 {s} Finger4");
                if (!h || !i1 || !i4) { palmSign[s] = 1f; continue; }
                var nrm = Vector3.Cross(i1.position - h.position, i4.position - h.position);
                palmSign[s] = Vector3.Dot(nrm, Vector3.down) >= 0 ? 1f : -1f;
            }
            float seatY = P.y - 0.09f;                   // seat surface under the hip joints
            float floorY = seatY - Mathf.Max(seatTop, 0.42f);

            // ---- spine: lean forward/back a little and turn slightly
            // at the board table: about half lean in with forearms on the table, the rest sit back with hands in the lap
            // board members are listening to a presentation: forearms resting on the table (11), sitting back with
            // hands in the lap (12), or one hand on the table and one in the lap (13). Nobody is frozen mid-typing.
            int tableArms = -1;
            if (style == Style.AtTable) { double rt = rnd.NextDouble(); tableArms = rt < 0.45 ? 11 : rt < 0.75 ? 12 : 13; }
            if (style == Style.Typing) tableArms = 30;
            // audience arm pose is chosen first: hands on the thighs or in the lap need a slight forward lean to reach
            int audArm = -1;
            if (style == Style.Audience) { double ra = rnd.NextDouble(); audArm = ra < 0.4 ? 0 : ra < 0.68 ? 1 : ra < 0.88 ? 2 : 3; }
            float lean = !seated ? R(-2f, 2f) : tableArms == 30 ? R(12f, 15f) : tableArms == 11 ? R(6f, 11f) : tableArms == 12 ? R(-5f, 1f) : tableArms == 13 ? R(2f, 7f)
                       : audArm == 3 ? R(-3f, 4f) : R(8f, 13f);
            float twist = R(-6f, 6f), side = R(-3f, 3f);
            foreach (var (name, k) in new[] { ("Bip01 Spine", 0.4f), ("Bip01 Spine1", 0.35f), ("Bip01 Spine2", 0.25f) })
            {
                var s = B(name); if (!s) continue;
                s.rotation = Quaternion.AngleAxis(lean * k, right) * Quaternion.AngleAxis(twist * k, Vector3.up) * Quaternion.AngleAxis(side * k, fwd) * s.rotation;
            }
            var headB = B("Bip01 Head");
            if (headB) headB.rotation = Quaternion.AngleAxis(R(-4f, 8f), right) * Quaternion.AngleAxis(R(-8f, 8f), Vector3.up) * Quaternion.AngleAxis(R(-5f, 5f), fwd) * headB.rotation;

            // ---- legs
            var thL = B("Bip01 L Thigh"); var caL = B("Bip01 L Calf"); var ftL = B("Bip01 L Foot");
            var thR = B("Bip01 R Thigh"); var caR = B("Bip01 R Calf"); var ftR = B("Bip01 R Foot");
            float sideL = thL ? Mathf.Sign(Vector3.Dot(thL.position - P, right)) : -1f;
            if (seated)
            {
                int legStyle = rnd.Next(female ? 5 : 4);  // 0/1 feet flat, 2 one foot forward, 3 ankles crossed, 4 knees together
                float spread = legStyle == 4 ? 0.075f : R(0.11f, 0.2f);
                float reachL = R(0.5f, 0.6f), reachR = R(0.5f, 0.6f);
                if (legStyle == 2) { if (rnd.Next(2) == 0) reachL += 0.15f; else reachR += 0.15f; }
                Vector3 ankleL = P + fwd * reachL + right * sideL * spread; ankleL.y = floorY + 0.085f;
                Vector3 ankleR = P + fwd * reachR - right * sideL * spread; ankleR.y = floorY + 0.085f;
                if (legStyle == 3) { var mid = (ankleL + ankleR) * 0.5f + fwd * 0.05f; ankleL = mid - right * sideL * 0.02f; ankleR = mid + right * sideL * 0.03f + Vector3.up * 0.03f; }
                // thighs on the seat: aim them forward first so the knees end up at seat height
                Aim(thL, caL, fwd + right * sideL * (spread * 0.5f) - Vector3.up * 0.05f);
                Aim(thR, caR, fwd - right * sideL * (spread * 0.5f) - Vector3.up * 0.05f);
                TwoBone(thL, caL, ftL, ankleL, fwd + Vector3.up * 0.6f);
                TwoBone(thR, caR, ftR, ankleR, fwd + Vector3.up * 0.6f);
            }
            else
            {
                Vector3 aL = (ftL ? ftL.position : P) + right * sideL * 0.02f; aL.y = ftL ? ftL.position.y : 0;
                Vector3 aR = (ftR ? ftR.position : P) - right * sideL * 0.02f + fwd * 0.05f; aR.y = ftR ? ftR.position.y : 0;
                TwoBone(thL, caL, ftL, aL + Vector3.up * 0.01f, fwd);
                TwoBone(thR, caR, ftR, aR + Vector3.up * 0.01f, fwd);
            }
            foreach (var (ft, toe) in new[] { (ftL, B("Bip01 L Toe0")), (ftR, B("Bip01 R Toe0")) })
                if (ft && toe) Aim(ft, toe, fwd - Vector3.up * 0.18f);

            // ---- arms: every hand rests on something real (thigh, lap, armrest, table) with a relaxed, nearly straight wrist
            int armStyle;
            if (style == Style.Standing) armStyle = 20;
            else if (style == Style.AtTable || style == Style.Typing) armStyle = tableArms;
            else armStyle = audArm;
            string lapSide = rnd.Next(2) == 0 ? "L" : "R";      // for the mixed pose: which hand goes to the lap
            string topHand = "";                                // hands never stack on top of each other
            // the table top measured from this person's real seat contact (the pelvis height above the seat differs per person)
            float contact = surface != null ? surface.SeatContact(P, fwd) : P.y - 0.09f;
            float tableWristY = contact + 0.015f /* sinks into the cushion */ + (0.75f - Mathf.Max(seatTop, 0.42f)) + 0.024f /* wrist above the table */;
            float tableUp = tableWristY - P.y;
            float tableFwd = R(0.39f, 0.44f);                   // ~10-15 cm onto the table: forearms rest on its edge
            foreach (var s in new[] { "L", "R" })
            {
                var up = B($"Bip01 {s} UpperArm"); var fo = B($"Bip01 {s} Forearm"); var hand = B($"Bip01 {s} Hand");
                if (!up || !fo || !hand) continue;
                float sd = Mathf.Sign(Vector3.Dot(up.position - P, right));
                var thigh = s == "L" ? thL : thR; var calf = s == "L" ? caL : caR;
                Vector3 hip = thigh ? thigh.position : P + right * sd * 0.1f;
                Vector3 knee = calf ? calf.position : hip + fwd * 0.45f;
                Vector3 along = (knee - hip).normalized;
                int st = armStyle;
                if (st == 2) st = s == lapSide ? 1 : 0;
                if (st == 12) st = 1;                               // board: both hands in the lap
                if (st == 13) st = s == lapSide ? 1 : 11;           // board: one hand in the lap, one on the table
                bool board = style == Style.AtTable || style == Style.Typing;
                float lift = s == topHand ? 0.028f : 0f;

                Vector3 target, handDir, pole = -fwd * 0.8f + right * sd * 0.35f - Vector3.up * 0.5f;
                Vector3 want = -Vector3.up;   // palm direction
                float curl;
                switch (st)
                {
                    case 0:   // hand resting on the thigh, fingers along the leg
                        target = Vector3.Lerp(hip, knee, R(0.45f, 0.58f)) + Vector3.up * 0.11f - right * sd * 0.01f;
                        handDir = along - Vector3.up * 0.3f - right * sd * 0.12f; curl = R(16f, 24f); break;
                    case 1:   // hands loosely together in the lap (closer to the body under a table)
                        target = P + fwd * (board ? R(0.18f, 0.22f) : R(0.25f, 0.29f)) + Vector3.up * (0.12f + lift) + right * sd * R(0.085f, 0.11f);
                        handDir = fwd * 0.45f - right * sd * 0.9f - Vector3.up * 0.25f; curl = R(26f, 34f); break;
                    case 3:   // forearm along the armrest, hand over its front end
                        // armrest top is 17 cm above the seat; measured from this person's real seat contact
                        target = P + fwd * R(0.15f, 0.2f) + right * sd * 0.255f;
                        target.y = contact + 0.015f + 0.17f + 0.028f;
                        handDir = fwd - Vector3.up * 0.4f; curl = R(32f, 40f);
                        pole = -fwd * 0.7f + right * sd * 0.5f - Vector3.up * 0.5f; break;
                    case 10:  // forearms on the table, hands close together but not touching
                        target = P + fwd * tableFwd + right * sd * R(0.095f, 0.12f) + Vector3.up * (tableUp + lift);
                        handDir = fwd * 0.45f - right * sd * 0.9f - Vector3.up * 0.05f; curl = R(22f, 30f);
                        pole = -fwd * 0.4f + right * sd * 0.9f - Vector3.up * 0.5f; break;
                    case 11:  // forearms resting on the table, hands flat, fingers angled slightly inwards
                        target = P + fwd * tableFwd + right * sd * R(0.13f, 0.17f) + Vector3.up * tableUp;
                        handDir = fwd * 0.75f - right * sd * 0.55f - Vector3.up * 0.03f; curl = R(8f, 14f);
                        pole = -fwd * 0.4f + right * sd * 0.9f - Vector3.up * 0.5f; break;
                    case 30:  // typing on the laptop: wrists on the palm rest, fingers arched over the keys
                        target = P + fwd * R(0.42f, 0.44f) + right * sd * R(0.07f, 0.09f) + Vector3.up * (tableUp + 0.016f);
                        handDir = fwd - right * sd * 0.18f - Vector3.up * 0.12f; curl = R(30f, 36f);
                        pole = -fwd * 0.4f + right * sd * 0.9f - Vector3.up * 0.5f; break;
                    default:  // standing: arms hanging relaxed, palms towards the legs
                        target = up.position - Vector3.up * 0.55f + fwd * 0.06f + right * sd * 0.03f;
                        handDir = -Vector3.up + fwd * 0.12f - right * sd * 0.05f; curl = R(22f, 30f);
                        pole = -fwd + right * sd * 0.3f; want = -right * sd; break;
                }
                // hands on the thighs or in the lap sit ON the measured surface of this person's legs (not inside them)
                void OnLegs()
                {
                    if ((st == 0 || st == 1) && surface != null)
                    {
                        // only thigh/lap level counts as support: hands never climb onto the belly
                        float sy = surface.Top(target, P.y + (st == 1 ? 0.13f : 0.17f));
                        if (!float.IsNegativeInfinity(sy)) target.y = sy + 0.03f + lift;
                    }
                }
                OnLegs();
                float reach = Vector3.Distance(up.position, fo.position) + Vector3.Distance(fo.position, hand.position);
                // out of reach: slide the hand back towards the body along its support (leg or table), keeping contact
                for (int it = 0; it < (st == 1 ? 3 : 8) && Vector3.Distance(up.position, target) > reach * 0.97f && (st == 0 || st == 1 || st == 11 || st == 30); it++)
                {
                    target -= fwd * 0.025f;
                    OnLegs();
                }
                if (s_DimLog++ == 0) SRKit.Log.AppendLine($"Rocketbox arm: upper {Vector3.Distance(up.position, fo.position):0.00} m, forearm {Vector3.Distance(fo.position, hand.position):0.00} m, shoulder above pelvis {up.position.y - P.y:0.00} m");
                // never lock the arm straight: if the pose is out of reach, stop the hand just short with the elbow bent
                if (Vector3.Distance(up.position, target) > reach * 0.96f)
                {
                    s_Overreach++;
                    target = up.position + (target - up.position).normalized * reach * 0.96f;
                }
                TwoBone(up, fo, hand, target, pole);

                // wrist: follow the forearm and bend at most 30 degrees towards the wanted direction
                var mid = B($"Bip01 {s} Finger2"); var idx = B($"Bip01 {s} Finger1"); var pinky = B($"Bip01 {s} Finger4");
                Vector3 fore = (hand.position - fo.position).normalized;
                Vector3 dir = Vector3.RotateTowards(fore, handDir.normalized, 30f * Mathf.Deg2Rad, 0f);
                if (mid) Aim(hand, mid, dir);
                if (mid && idx && pinky)
                {
                    Vector3 axis = (mid.position - hand.position).normalized;
                    float ps = palmSign[s];
                    Vector3 palm = Vector3.Cross(idx.position - hand.position, pinky.position - hand.position).normalized * ps;
                    Vector3 a = Vector3.ProjectOnPlane(palm, axis), b = Vector3.ProjectOnPlane(want, axis);
                    if (a.sqrMagnitude > 1e-6f && b.sqrMagnitude > 1e-6f)
                    {
                        float ang = Mathf.Clamp(Vector3.SignedAngle(a, b, axis), -100f, 100f); // forearm twist stays in a human range
                        hand.rotation = Quaternion.AngleAxis(ang, axis) * hand.rotation;
                        palm = Vector3.Cross(idx.position - hand.position, pinky.position - hand.position).normalized * ps;
                    }
                    // relaxed curl: knuckles bend less than the finger tips, little finger curls most
                    for (int f = 1; f <= 4; f++)
                    {
                        string[] segs = { $"Bip01 {s} Finger{f}", $"Bip01 {s} Finger{f}1", $"Bip01 {s} Finger{f}2" };
                        for (int k = 0; k < segs.Length; k++)
                        {
                            var t = B(segs[k]); if (!t || t.childCount == 0) continue;
                            var d = t.GetChild(0).position - t.position;
                            var ax = Vector3.Cross(d, palm);
                            float c = (curl + (f - 1) * 3f) * (k == 0 ? 0.75f : k == 1 ? 0.9f : 0.45f);
                            if (ax.sqrMagnitude > 1e-8f) t.rotation = Quaternion.AngleAxis(c, ax.normalized) * t.rotation;
                        }
                    }
                    var th = B($"Bip01 {s} Finger0");
                    if (th && th.childCount > 0)
                    {
                        var d = th.GetChild(0).position - th.position;
                        var ax = Vector3.Cross(d, palm);
                        if (ax.sqrMagnitude > 1e-8f) th.rotation = Quaternion.AngleAxis(12f, ax.normalized) * th.rotation;
                    }
                }
            }
        }

        static int s_Overreach, s_DimLog;

        // ------------------------------------------------------------------ mesh accumulator (opaque submesh 0, cutout submesh 1)
        class Acc
        {
            readonly Dictionary<long, int>[] map = { new Dictionary<long, int>(), new Dictionary<long, int>() };
            public readonly List<Vector3> Positions = new List<Vector3>();
            readonly List<Vector3> nrm = new List<Vector3>();
            readonly List<Vector2> uvs = new List<Vector2>();
            readonly List<int>[] tris = { new List<int>(), new List<int>() };
            public void Add(long key, Vector3 p, Vector3 n, Vector2 uv, int sub)
            {
                if (!map[sub].TryGetValue(key, out int i)) { i = Positions.Count; Positions.Add(p); nrm.Add(n); uvs.Add(uv); map[sub][key] = i; }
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
