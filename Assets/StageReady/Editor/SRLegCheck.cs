// Stage Ready - checks that seated people's legs don't go into seats, armrests, tables or chairs.
// Renders "slice" views with an orthographic camera whose near/far planes keep only a thin slab of the room:
//   - top-down slices at thigh / knee height (thighs against seat dividers, armrests, table legs),
//   - side slices through one seat column or one board chair (shins and feet against the row in front, the table).
// PNGs go to <project>/StageReadyScreenshots/legs/.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace StageReady.EditorTools
{
    public static class SRLegCheck
    {
        const string Hall = "Assets/StageReady/Scenes/ConferenceHall.unity";
        const string Board = "Assets/StageReady/Scenes/BoardRoom.unity";
        // ConferenceHallBuilder layout: rows face -Z, row i at z 3 + i, raised 0.13 m per row; seats 0.55 m apart from the aisle
        const float RowZ0 = 3f, RowRise = 0.13f, AisleHalf = 0.85f, SeatPitch = 0.55f;
        static float RowZ(int i) => RowZ0 + i;
        static float RowH(int i) => i * RowRise;
        static float SeatX(int side, int j) => side * (AisleHalf + SeatPitch * (j + 0.5f));

        struct Slice { public string name; public Vector3 pos; public Vector3 dir; public Vector3 up; public float height, near, far; }

        static bool AnyDirty()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) return true;
            return false;
        }

        [MenuItem("Stage Ready/People/Leg Check Shots", priority = 400)]
        static void Menu() => Debug.Log(Shots());

        public static string Shots()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            var log = new StringBuilder();

            // ---- Conference Hall (opened next to whatever is open, rendered on its own, closed again: nothing else changes)
            var hall = new List<Slice>();
            // top slices: one half-row each (18 seats = 9.9 m wide), the slab from 0.38 to 0.72 m above that row's floor
            foreach (int i in new[] { 0, 1, 2, 4, 7, 11 })
                foreach (int side in new[] { -1, 1 })
                    hall.Add(new Slice
                    {
                        name = $"hall_top_row{i + 1:00}_{(side < 0 ? "L" : "R")}",
                        pos = new Vector3(side * (AisleHalf + SeatPitch * 9f), RowH(i) + 0.72f, RowZ(i) - 0.35f),
                        dir = Vector3.down, up = Vector3.back, height = 5.6f, near = 0.001f, far = 0.34f,
                    });
            foreach (int side in new[] { -1, 1 })
                foreach (int j in new[] { 0, 1, 2, 4, 7 })
                    foreach (int r0 in new[] { 0, 5 })
                    {
                        float x = SeatX(side, j);
                        hall.Add(new Slice
                        {
                            name = $"hall_side_{(side < 0 ? "L" : "R")}{j + 1:00}_rows{r0 + 1:00}-{r0 + 5:00}",
                            pos = new Vector3(x + 0.25f, RowH(r0 + 2) + 0.75f, RowZ(r0 + 2)),
                            dir = Vector3.left, up = Vector3.up, height = 2.4f, near = 0.001f, far = 0.5f,
                        });
                    }
            log.Append(RenderIn(Hall, hall));

            // ---- Board Room: chairs at x = +-(TableW/2 + 0.3), z = -1.75, -0.65, 0.45, 1.55; the CEO at the far end
            var board = new List<Slice>
            {
                new Slice { name = "board_top_knees", pos = new Vector3(0f, 0.73f, 0.1f), dir = Vector3.down, up = Vector3.forward, height = 5.6f, near = 0.001f, far = 0.33f },
                new Slice { name = "board_top_seats", pos = new Vector3(0f, 0.56f, 0.1f), dir = Vector3.down, up = Vector3.forward, height = 5.6f, near = 0.001f, far = 0.2f },
            };
            foreach (float z in new[] { -1.75f, -0.65f, 0.45f, 1.55f })
                board.Add(new Slice { name = $"board_side_z{z:+0.00;-0.00}", pos = new Vector3(0f, 0.8f, z - 0.3f), dir = Vector3.forward, up = Vector3.up, height = 1.9f, near = 0.001f, far = 0.6f });
            board.Add(new Slice { name = "board_side_ceo", pos = new Vector3(0.3f, 0.8f, 2.4f), dir = Vector3.left, up = Vector3.up, height = 1.9f, near = 0.001f, far = 0.6f });
            log.Append(RenderIn(Board, board));
            return log.ToString();
        }

        /// <summary>Reloads the Main Menu scene from disk, dropping its unsaved changes (approved by the user on 2026-12-02).</summary>
        public static string ReloadMainMenuFromDisk()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            const string menu = "Assets/StageReady/Scenes/MainMenu.unity";
            var s = SceneManager.GetSceneByPath(menu);
            bool was = s.IsValid() && s.isDirty;
            EditorSceneManager.OpenScene(menu, OpenSceneMode.Single);
            return $"reloaded {menu} from disk (had unsaved changes: {was})\n" + SRBuildSafe.OpenScenes();
        }

        /// <summary>Enters Play mode with the open scene as it is (nothing is saved or discarded; Unity restores it afterwards).</summary>
        public static string PlayAsIs()
        {
            if (EditorApplication.isPlaying) return "already in Play mode";
            EditorApplication.isPlaying = true;
            return "entering Play mode in " + SceneManager.GetActiveScene().path;
        }

        // ------------------------------------------------------------------ close-ups of named people
        /// <summary>
        /// Side, front and top slices through each person named in &lt;project&gt;/StageReady.leg-shots.txt (one root name
        /// per line, e.g. Person_R03L13 or BoardMember_02), to legs/closeup_&lt;name&gt;_side|front|top.png.
        /// </summary>
        public static string PersonShots()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            string list = System.IO.Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.leg-shots.txt");
            if (!File.Exists(list)) return "no " + list;
            var names = new HashSet<string>();
            foreach (var l in File.ReadAllLines(list)) if (l.Trim().Length > 0) names.Add(l.Trim());
            var sb = new StringBuilder();
            foreach (var path in new[] { Hall, Board })
            {
                var scene = SceneManager.GetSceneByPath(path);
                bool opened = false;
                if (!scene.IsValid() || !scene.isLoaded) { scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive); opened = true; }
                try
                {
                    var slices = new List<Slice>();
                    foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude))
                    {
                        if (t.gameObject.scene != scene || !names.Contains(t.name)) continue;
                        Bounds b = default; bool any = false;
                        foreach (var r in t.GetComponentsInChildren<Renderer>()) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
                        if (!any) continue;
                        Vector3 c = new Vector3(t.position.x, b.min.y + 0.5f, t.position.z);
                        Vector3 fwd = t.forward; fwd.y = 0; fwd.Normalize();
                        Vector3 right = Vector3.Cross(Vector3.up, fwd);
                        // side: a slab through the middle of the person (their left leg and the seat), seen from their right
                        slices.Add(new Slice { name = $"closeup_{t.name}_side", pos = c + fwd * 0.25f + right * 0.03f, dir = -right, up = Vector3.up, height = 1.3f, near = 0.001f, far = 0.16f });
                        // front: everything from 70 cm in front of them back to the seat, seen from the front
                        slices.Add(new Slice { name = $"closeup_{t.name}_front", pos = c + fwd * 0.75f, dir = -fwd, up = Vector3.up, height = 1.3f, near = 0.001f, far = 1.05f });
                        // top: thigh height, seen from above
                        slices.Add(new Slice { name = $"closeup_{t.name}_top", pos = c + Vector3.up * 0.22f + fwd * 0.25f, dir = Vector3.down, up = fwd, height = 1.3f, near = 0.001f, far = 0.3f });
                    }
                    if (slices.Count > 0) sb.Append(Render(scene, slices, 1200, 900));
                }
                finally { if (opened && !scene.isDirty) EditorSceneManager.CloseScene(scene, true); }
            }
            return sb.Length > 0 ? sb.ToString() : "none of the names found";
        }

        // ------------------------------------------------------------------ measured check
        [MenuItem("Stage Ready/People/Leg Penetration Report", priority = 401)]
        static void MenuPen() => Debug.Log(Penetration());

        /// <summary>
        /// Every seated person's body against the furniture around them: a body point counts as "inside" when, from it,
        /// most of six rays first meet the inside of the same object. Points up to 2.5 cm in are allowed (people sink a
        /// little into a cushion). Written to StageReady.leg-check.txt as well.
        /// </summary>
        public static string Penetration()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            var sb = new StringBuilder();
            sb.Append(PenetrationIn(Hall));
            sb.Append(PenetrationIn(Board));
            try { File.WriteAllText(System.IO.Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.leg-check.txt"), sb.ToString()); } catch { }
            return sb.ToString();
        }

        const float Allowed = 0.025f;

        static string PenetrationIn(string path)
        {
            var scene = SceneManager.GetSceneByPath(path);
            bool opened = false;
            if (!scene.IsValid() || !scene.isLoaded) { scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive); opened = true; }
            var sb = new StringBuilder($"== {System.IO.Path.GetFileNameWithoutExtension(path)}\n");
            var preview = EditorSceneManager.NewPreviewScene();
            bool backfaces = Physics.queriesHitBackfaces;
            var temp = new List<Mesh>();
            try
            {
                // people: Rocketbox meshes (static baked ones and rigged ones)
                var people = new List<(string name, Vector3[] verts)>();
                Bounds all = default; bool any = false;
                foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
                {
                    if (r.gameObject.scene != scene) continue;
                    Mesh mesh = null; Matrix4x4 m = r.transform.localToWorldMatrix;
                    if (r is SkinnedMeshRenderer smr && smr.sharedMesh && smr.sharedMesh.name.StartsWith("RB_"))
                    {
                        mesh = new Mesh(); temp.Add(mesh);
                        try { smr.BakeMesh(mesh, true); } catch { continue; }
                        m = Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one);
                    }
                    else if (r is MeshRenderer)
                    {
                        var mf = r.GetComponent<MeshFilter>();
                        if (mf && mf.sharedMesh && mf.sharedMesh.name.StartsWith("RB_")) mesh = mf.sharedMesh;
                    }
                    if (!mesh) continue;
                    Vector3[] v;
                    try { v = mesh.vertices; } catch { continue; }
                    if (v == null || v.Length == 0) continue;
                    var w = new Vector3[(v.Length + 1) / 2];
                    for (int i = 0, k = 0; i < v.Length; i += 2, k++) w[k] = m.MultiplyPoint3x4(v[i]);
                    people.Add((PathOf(r.transform), w));
                    foreach (var p in w) { if (!any) { all = new Bounds(p, Vector3.zero); any = true; } else all.Encapsulate(p); }
                }
                sb.AppendLine($"people meshes: {people.Count}");
                if (people.Count == 0) return sb.ToString();
                all.Expand(0.5f);

                // furniture: every other mesh near the people, copied into a private physics scene
                var labels = new Dictionary<Collider, (string name, Mesh mesh)>();
                foreach (var mf in Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude))
                {
                    if (mf.gameObject.scene != scene || !mf.sharedMesh || mf.sharedMesh.name.StartsWith("RB_")) continue;
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (!mr || !mr.enabled || !mr.bounds.Intersects(all)) continue;
                    string ln = mf.name.ToLowerInvariant(); bool notFurniture = false;
                    foreach (var k in s_NotFurniture) if (ln.Contains(k)) { notFurniture = true; break; }
                    if (notFurniture) continue;
                    var go = new GameObject(mf.name);
                    SceneManager.MoveGameObjectToScene(go, preview);
                    go.transform.SetPositionAndRotation(mf.transform.position, mf.transform.rotation);
                    go.transform.localScale = mf.transform.lossyScale;
                    var mc = go.AddComponent<MeshCollider>();
                    try { mc.sharedMesh = mf.sharedMesh; } catch { Object.DestroyImmediate(go); continue; }
                    if (!mc.sharedMesh) { Object.DestroyImmediate(go); continue; }
                    labels[mc] = (PathOf(mf.transform), mf.sharedMesh);
                }
                sb.AppendLine($"furniture meshes checked: {labels.Count}");
                var phys = preview.GetPhysicsScene();
                Physics.queriesHitBackfaces = true;
                var dirs = new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };

                int bad = 0;
                var byThing = new Dictionary<string, int>();
                foreach (var (name, verts) in people)
                {
                    float floor = float.MaxValue; foreach (var p in verts) floor = Mathf.Min(floor, p.y);
                    var hits = new Dictionary<string, (int n, float depth, float h)>();
                    foreach (var p in verts)
                    {
                        Collider first = null; int votes = 0; float depth = float.MaxValue; int tri = -1;
                        foreach (var d in dirs)
                        {
                            if (!phys.Raycast(p, d, out var hit, 2f, ~0, QueryTriggerInteraction.Ignore)) continue;
                            if (Vector3.Dot(hit.normal, d) <= 0f) continue;        // front face first: outside along this ray
                            if (first == null) first = hit.collider;
                            if (hit.collider != first) continue;
                            votes++;
                            if (hit.distance < depth) { depth = hit.distance; tri = hit.triangleIndex; }
                        }
                        if (votes < 4 || depth <= Allowed || first == null) continue;
                        var (lname, mesh) = labels[first];
                        string part = lname + Sub(mesh, tri);
                        float h = p.y - floor;
                        hits[part] = hits.TryGetValue(part, out var o) ? (o.n + 1, Mathf.Max(o.depth, depth), Mathf.Min(o.h, h)) : (1, depth, h);
                    }
                    if (hits.Count == 0) continue;
                    bad++;
                    sb.AppendLine($"  {name}");
                    foreach (var kv in hits)
                    {
                        string where = kv.Value.h < 0.15f ? "feet" : kv.Value.h < 0.42f ? "lower legs" : kv.Value.h < 0.75f ? "thighs / hips" : "upper body";
                        sb.AppendLine($"     into {kv.Key}: {kv.Value.n} points, up to {kv.Value.depth * 100f:0} cm deep, from {where} ({kv.Value.h:0.00} m up)");
                        string key = Kind(kv.Key) + " / " + where;
                        byThing[key] = byThing.TryGetValue(key, out var c) ? c + 1 : 1;
                    }
                }
                sb.AppendLine($"people going into something (> {Allowed * 100f:0.0} cm): {bad} of {people.Count}");
                foreach (var kv in byThing) sb.AppendLine($"  {kv.Key}: {kv.Value}");
            }
            finally
            {
                Physics.queriesHitBackfaces = backfaces;
                EditorSceneManager.ClosePreviewScene(preview);
                foreach (var m in temp) Object.DestroyImmediate(m);
                if (opened && !scene.isDirty) EditorSceneManager.CloseScene(scene, true);
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ fix: the smallest nudge per person
        [MenuItem("Stage Ready/People/Fix Legs Going Into Seats", priority = 402)]
        static void MenuFix() => Debug.Log(FixPenetration());

        const float FixTolerance = 0.02f;   // after the fix nothing may be more than 2 cm inside (a cushion gives a little)

        class Person
        {
            public Transform root;
            public Vector3[] local;          // body points in the root's local space
            public int[] near;               // the points close to furniture (the only ones that can go in)
            public Matrix4x4 parent;
            public Vector3 pos, scale; public Quaternion rot;
        }

        /// <summary>
        /// Moves each seated person who goes into a seat, armrest, chair or table by the smallest amount that clears it:
        /// up to 3 cm up, a few cm forward / back or sideways, or a few percent narrower. Saves the two room scenes and
        /// writes what it did to StageReady.leg-fix.txt.
        /// </summary>
        public static string FixPenetration()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            var sb = new StringBuilder();
            sb.Append(FixIn(Hall, false));
            sb.Append(FixIn(Board, true));
            try { File.WriteAllText(System.IO.Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.leg-fix.txt"), sb.ToString()); } catch { }
            return sb.ToString();
        }

        static string FixIn(string path, bool board)
        {
            var scene = SceneManager.GetSceneByPath(path);
            bool opened = false;
            if (!scene.IsValid() || !scene.isLoaded) { scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive); opened = true; }
            if (scene.isDirty) return $"== {path}: NOT RUN, the scene has unsaved changes\n";
            var sb = new StringBuilder($"== {System.IO.Path.GetFileNameWithoutExtension(path)}\n");
            var preview = EditorSceneManager.NewPreviewScene();
            bool backfaces = Physics.queriesHitBackfaces;
            var temp = new List<Mesh>();
            int moved = 0, clean = 0, still = 0;
            try
            {
                // people, grouped by their root (the child of Audience_Seated / BoardMembers_Seated)
                var groups = new Dictionary<Transform, List<Vector3>>();
                Bounds all = default; bool any = false;
                foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
                {
                    if (r.gameObject.scene != scene) continue;
                    Mesh mesh = null; Matrix4x4 m = r.transform.localToWorldMatrix;
                    if (r is SkinnedMeshRenderer smr && smr.sharedMesh && smr.sharedMesh.name.StartsWith("RB_"))
                    {
                        mesh = new Mesh(); temp.Add(mesh);
                        try { smr.BakeMesh(mesh, true); } catch { continue; }
                        m = Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one);
                    }
                    else if (r is MeshRenderer)
                    {
                        var mf = r.GetComponent<MeshFilter>();
                        if (mf && mf.sharedMesh && mf.sharedMesh.name.StartsWith("RB_")) mesh = mf.sharedMesh;
                    }
                    if (!mesh) continue;
                    var root = PersonRoot(r.transform);
                    if (!root) continue;
                    Vector3[] v;
                    try { v = mesh.vertices; } catch { continue; }
                    if (!groups.TryGetValue(root, out var list)) groups[root] = list = new List<Vector3>();
                    for (int i = 0; i < v.Length; i += 2)
                    {
                        var w = m.MultiplyPoint3x4(v[i]);
                        list.Add(root.InverseTransformPoint(w));
                        if (!any) { all = new Bounds(w, Vector3.zero); any = true; } else all.Encapsulate(w);
                    }
                }
                if (groups.Count == 0) return sb.AppendLine("no people").ToString();
                all.Expand(0.5f);
                var phys = BuildFurniture(scene, preview, all, out int furniture);
                Physics.queriesHitBackfaces = true;

                // candidate nudges in the person's own frame (x right, y up, z forward), cheapest first
                var cands = new List<(Vector3 d, float sx, float cost)>();
                float[] dys = { 0f, 0.01f, 0.02f, 0.03f };
                float[] dzs = board ? new[] { 0f, -0.02f, 0.02f, -0.04f, -0.06f } : new[] { 0f, 0.02f, 0.04f, 0.06f };
                float[] dxs = { 0f, 0.015f, -0.015f, 0.03f, -0.03f };
                float[] sxs = board ? new[] { 1f, 0.96f } : new[] { 1f, 0.96f, 0.92f };
                foreach (var dy in dys) foreach (var dz in dzs) foreach (var dx in dxs) foreach (var sx in sxs)
                    cands.Add((new Vector3(dx, dy, dz), sx, dy * 4f + Mathf.Abs(dz) + Mathf.Abs(dx) * 2f + (1f - sx) * 3f));
                cands.Sort((a, b) => a.cost.CompareTo(b.cost));

                foreach (var kv in groups)
                {
                    var p = new Person { root = kv.Key, local = kv.Value.ToArray() };
                    var t = p.root;
                    p.parent = t.parent ? t.parent.localToWorldMatrix : Matrix4x4.identity;
                    p.pos = t.localPosition; p.rot = t.localRotation; p.scale = t.localScale;
                    // the points that could touch furniture with a nudge of up to ~7 cm
                    var near = new List<int>();
                    var mat0 = Placed(p, Vector3.zero, 1f);
                    for (int i = 0; i < p.local.Length; i++)
                        if (phys.OverlapSphere(mat0.MultiplyPoint3x4(p.local[i]), 0.08f, s_Overlap, ~0, QueryTriggerInteraction.Ignore) > 0
                            || Inside(phys, mat0.MultiplyPoint3x4(p.local[i])) > 0f)
                            near.Add(i);
                    p.near = near.ToArray();
                    float before = Score(phys, p, Vector3.zero, 1f, float.MaxValue);
                    if (before <= 0f) { clean++; continue; }

                    (Vector3 d, float sx, float score) best = (Vector3.zero, 1f, before);
                    bool found = false;
                    foreach (var c in cands)
                    {
                        if (Score(phys, p, c.d, c.sx, 0f) <= 0f) { best = (c.d, c.sx, 0f); found = true; break; }
                    }
                    if (!found)
                        foreach (var c in cands)
                        {
                            float sc = Score(phys, p, c.d, c.sx, best.score);
                            if (sc < best.score * 0.999f) best = (c.d, c.sx, sc);
                        }
                    if (best.d == Vector3.zero && Mathf.Approximately(best.sx, 1f)) { still++; sb.AppendLine($"  {t.name}: no nudge helps (score {before:0.000})"); continue; }
                    Undo.RecordObject(t, "Fix legs going into seats");
                    t.localPosition = p.pos + p.rot * Vector3.Scale(best.d, Vector3.one);
                    t.localScale = new Vector3(p.scale.x * best.sx, p.scale.y, p.scale.z);
                    EditorUtility.SetDirty(t);
                    moved++;
                    if (!found) still++;
                    sb.AppendLine($"  {t.name}: up {best.d.y * 100f:0} cm, forward {best.d.z * 100f:0} cm, side {best.d.x * 100f:0.#} cm, width x{best.sx:0.00}" +
                                  (found ? "" : $"  (better, not fully clear: {before:0.000} -> {best.score:0.000})"));
                }
                sb.AppendLine($"people: {groups.Count}, already clear: {clean}, nudged: {moved}, not fully clear: {still} (furniture meshes: {furniture})");
                if (moved > 0) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); sb.AppendLine("saved " + path); }
            }
            finally
            {
                Physics.queriesHitBackfaces = backfaces;
                EditorSceneManager.ClosePreviewScene(preview);
                foreach (var m in temp) Object.DestroyImmediate(m);
                if (opened && !scene.isDirty) EditorSceneManager.CloseScene(scene, true);
            }
            return sb.ToString();
        }

        static Transform PersonRoot(Transform t)
        {
            for (var x = t; x && x.parent; x = x.parent)
                if (x.parent.name == "Audience_Seated" || x.parent.name == "BoardMembers_Seated") return x;
            return null;
        }

        static Matrix4x4 Placed(Person p, Vector3 d, float sx) =>
            p.parent * Matrix4x4.TRS(p.pos + p.rot * d, p.rot, new Vector3(p.scale.x * sx, p.scale.y, p.scale.z));

        /// <summary>How far the person is inside furniture beyond the tolerance (sum of cm); stops early above 'limit'.</summary>
        static float Score(PhysicsScene phys, Person p, Vector3 d, float sx, float limit)
        {
            var m = Placed(p, d, sx);
            float s = 0f;
            foreach (int i in p.near)
            {
                float depth = Inside(phys, m.MultiplyPoint3x4(p.local[i]));
                if (depth > FixTolerance) { s += depth - FixTolerance; if (s > limit) return s; }
            }
            return s;
        }

        static readonly Collider[] s_Overlap = new Collider[4];
        static readonly Vector3[] s_Dirs = { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };

        /// <summary>Depth inside a furniture mesh (0 = outside): most of six rays first meet the inside of the same object.</summary>
        static float Inside(PhysicsScene phys, Vector3 p)
        {
            Collider first = null; int votes = 0; float depth = float.MaxValue;
            foreach (var d in s_Dirs)
            {
                if (!phys.Raycast(p, d, out var hit, 2f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (Vector3.Dot(hit.normal, d) <= 0f) continue;
                if (first == null) first = hit.collider;
                if (hit.collider != first) continue;
                votes++;
                depth = Mathf.Min(depth, hit.distance);
            }
            return votes >= 4 ? depth : 0f;
        }

        static readonly string[] s_NotFurniture = { "shaft", "beam", "haze", "dust", "steam", "glass", "light", "screen" };

        /// <summary>Copies of the furniture meshes near the people, with mesh colliders, in a private physics scene.</summary>
        static PhysicsScene BuildFurniture(Scene scene, Scene preview, Bounds near, out int count)
        {
            count = 0;
            foreach (var mf in Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude))
            {
                if (mf.gameObject.scene != scene || !mf.sharedMesh || mf.sharedMesh.name.StartsWith("RB_")) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (!mr || !mr.enabled || !mr.bounds.Intersects(near)) continue;
                string n = mf.name.ToLowerInvariant();
                bool skip = false; foreach (var k in s_NotFurniture) if (n.Contains(k)) { skip = true; break; }
                if (skip) continue;
                var go = new GameObject(mf.name);
                SceneManager.MoveGameObjectToScene(go, preview);
                go.transform.SetPositionAndRotation(mf.transform.position, mf.transform.rotation);
                go.transform.localScale = mf.transform.lossyScale;
                var mc = go.AddComponent<MeshCollider>();
                try { mc.sharedMesh = mf.sharedMesh; } catch { Object.DestroyImmediate(go); continue; }
                if (!mc.sharedMesh) { Object.DestroyImmediate(go); continue; }
                count++;
            }
            return preview.GetPhysicsScene();
        }

        static string PathOf(Transform t) => t.parent ? PathOf(t.parent) + "/" + t.name : t.name;

        /// <summary>Which submesh a triangle is in (seat rows: 0 cushion + back, 1 shell + side panels, 2 armrests).</summary>
        static string Sub(Mesh mesh, int tri)
        {
            if (!mesh || tri < 0 || mesh.subMeshCount < 2) return "";
            int start = 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                int n = (int)mesh.GetIndexCount(s) / 3;
                if (tri < start + n) return $" [sub {s}]";
                start += n;
            }
            return "";
        }

        static string Kind(string part)
        {
            string p = part.ToLowerInvariant();
            if (p.Contains("seatrow")) return p.Contains("[sub 2]") ? "armrest" : p.Contains("[sub 1]") ? "seat shell / side panel" : "seat cushion / back";
            if (p.Contains("chair")) return "chair";
            if (p.Contains("table")) return "table";
            if (p.Contains("riser") || p.Contains("floor")) return "floor";
            return System.IO.Path.GetFileName(part.Split(' ')[0]);
        }

        /// <summary>Opens the scene additively (if it isn't open), renders only that scene, closes it again if we opened it.</summary>
        static string RenderIn(string path, List<Slice> slices)
        {
            var scene = SceneManager.GetSceneByPath(path);
            bool opened = false;
            if (!scene.IsValid() || !scene.isLoaded) { scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive); opened = true; }
            try { return Render(scene, slices); }
            finally { if (opened && !scene.isDirty) EditorSceneManager.CloseScene(scene, true); }
        }

        static string Render(Scene scene, List<Slice> slices, int width = 1600, int height = 900)
        {
            var log = new StringBuilder();
            string folder = System.IO.Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReadyScreenshots", "legs");
            Directory.CreateDirectory(folder);
            var go = new GameObject("~LegCheckCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.12f, 0.13f, 0.16f);
            cam.allowMSAA = true;
            cam.scene = scene;   // only this scene's objects
            var data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                foreach (var v in slices)
                {
                    go.transform.SetPositionAndRotation(v.pos, Quaternion.LookRotation(v.dir, v.up));
                    cam.orthographicSize = v.height * 0.5f;
                    cam.nearClipPlane = v.near;
                    cam.farClipPlane = v.far;
                    cam.targetTexture = rt;
                    var request = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
                    else cam.Render();
                    var prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prev;
                    string file = System.IO.Path.Combine(folder, v.name + ".png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    log.AppendLine(file);
                }
            }
            finally
            {
                cam.targetTexture = null;
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
            }
            return log.ToString();
        }
    }
}
