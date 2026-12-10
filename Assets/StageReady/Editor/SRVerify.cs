// Stage Ready - checks a saved scene against the assignment rubric and reports what satisfies each item.
// Menu: Stage Ready > Verify Current Scene. Also run by the bridge after builds.
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRVerify
    {
        [MenuItem("Stage Ready/Verify Current Scene", priority = 60)]
        static void Menu() => Debug.Log(VerifyActiveScene());

        public static string VerifyHall() { EditorSceneManager.OpenScene(ConferenceHallBuilder.ScenePath); return VerifyActiveScene(); }
        public static string VerifyBoardRoom() { EditorSceneManager.OpenScene(BoardRoomBuilder.ScenePath); return VerifyActiveScene(); }

        public static string VerifyActiveScene()
        {
            var sb = new StringBuilder();
            var scene = EditorSceneManager.GetActiveScene();
            var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name.StartsWith("Environment_"));
            sb.AppendLine($"=== Verify {scene.path} ===");
            if (!root) { sb.AppendLine("FAIL: no Environment_ root"); return sb.ToString(); }
            Transform G(string n) => root.transform.Find(n);
            foreach (var n in new[] { "01_Background", "02_Contextual", "03_Fundamental", "04_Interactables", "05_Lighting", "06_Movers", "07_Audio", "08_Effects", "XR_Start" })
                sb.AppendLine($"{(G(n) ? "ok " : "MISSING")} {n}: {(G(n) ? G(n).GetComponentsInChildren<Transform>(true).Length - 1 : 0)} objects");

            // 1 background
            bool sky = RenderSettings.skybox != null;
            int skyline = G("01_Background").GetComponentsInChildren<MeshRenderer>(true).Count(r => r.gameObject.layer == LayerMask.NameToLayer("Outdoor"));
            sb.AppendLine($"[1] Skybox: {(sky ? RenderSettings.skybox.name : "NONE")}; outdoor skyline renderers: {skyline}");
            // 2/3 contextual + fundamental
            int ctx = G("02_Contextual").GetComponentsInChildren<MeshRenderer>(true).Length;
            var fund = G("03_Fundamental").GetComponentsInChildren<Collider>(true).Select(c => c.name).Distinct().ToArray();
            int nonStatic = G("02_Contextual").GetComponentsInChildren<MeshRenderer>(true).Count(r => !r.gameObject.isStatic);
            sb.AppendLine($"[2] Contextual renderers: {ctx} (non-static: {nonStatic})");
            sb.AppendLine($"[3] Fundamental objects with colliders: {fund.Length} -> {string.Join(", ", fund.Take(40))}");
            // 4 interactables
            var grabs = G("04_Interactables").GetComponentsInChildren<Rigidbody>(true);
            foreach (var rb in grabs)
            {
                var mf = rb.GetComponent<MeshFilter>();
                var b = (mf && mf.sharedMesh) ? mf.sharedMesh.bounds.size : Vector3.zero;
                bool xr = rb.GetComponents<Component>().Any(c => c && c.GetType().Name == "XRGrabInteractable");
                bool col = rb.GetComponent<Collider>();
                sb.AppendLine($"[4] {rb.name}: mass {rb.mass} kg, size {b.x * 100:0.#}x{b.y * 100:0.#}x{b.z * 100:0.#} cm, collider {(col ? "yes" : "NO")}, XRGrabInteractable {(xr ? "yes" : "NO")}");
            }
            // 5 lights
            var lights = root.GetComponentsInChildren<Light>(true);
            sb.AppendLine($"[5] Lights: {lights.Count(l => l.type == LightType.Directional)} directional, {lights.Count(l => l.type == LightType.Point)} point, {lights.Count(l => l.type == LightType.Spot)} spot");
            // 6 movers
            var movers = root.GetComponentsInChildren<MonoBehaviour>(true)
                .Where(m => m && (m is MovingHeadLight || m is WaypointMover || m is AudienceIdle || m is Spinner || m is SlideCarousel || m is LightingCue || m is CueLight))
                .GroupBy(m => m.GetType().Name).Select(g => $"{g.Key} x{g.Count()} ({string.Join(", ", g.Select(m => m.name).Distinct().Take(6))})");
            sb.AppendLine("[6] Scripts: " + string.Join("; ", movers));
            // 7 audio
            var audio = root.GetComponentsInChildren<AudioSource>(true);
            foreach (var a in audio)
                sb.AppendLine($"[7] {a.name}: clip {(a.clip ? a.clip.name : "NONE")}, spatialBlend {a.spatialBlend}, rolloff {a.rolloffMode}, loop {a.loop}, starts {(a.playOnAwake || a.GetComponent<AudioRandomStart>() ? "yes" : "no (on cue)")}");
            // 8 extra features
            var ps = root.GetComponentsInChildren<ParticleSystem>(true);
            sb.AppendLine($"[8] Particle systems: {string.Join(", ", ps.Select(p => $"{p.name} (max {p.main.maxParticles})"))}");
            var led = root.GetComponentsInChildren<Renderer>(true).Where(r => r.sharedMaterial && r.sharedMaterial.shader.name == "StageReady/LEDScreen").Select(r => r.name);
            sb.AppendLine($"[8] Animated LEDScreen shader on: {string.Join(", ", led)}");
            // XR
            var xrOrigin = G("XR_Start").GetComponentsInChildren<Component>(true).FirstOrDefault(c => c && c.GetType().Name == "XROrigin");
            sb.AppendLine($"[XR] XR Origin: {(xrOrigin ? xrOrigin.name + " at " + xrOrigin.transform.position.ToString("F2") + " yaw " + xrOrigin.transform.eulerAngles.y.ToString("F0") : "none")}");
            // Missing scripts / materials
            int missingMat = root.GetComponentsInChildren<Renderer>(true).Count(r => r.sharedMaterials.Any(m => m == null));
            int missingMesh = root.GetComponentsInChildren<MeshFilter>(true).Count(f => f.sharedMesh == null);
            sb.AppendLine($"[check] renderers with missing materials: {missingMat}; mesh filters with missing meshes: {missingMesh}");
            sb.AppendLine($"[check] total mesh renderers: {root.GetComponentsInChildren<MeshRenderer>(true).Length}");
            sb.AppendLine("[build settings] " + string.Join(" | ", EditorBuildSettings.scenes.Select((s, i) => $"{i}: {s.path}")));
            return sb.ToString();
        }

        /// <summary>Lists plants and decorations whose bounds cut into furniture (bridge check).</summary>
        public static string AuditOverlaps()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var path in new[] { ConferenceHallBuilder.ScenePath, BoardRoomBuilder.ScenePath })
            {
                EditorSceneManager.OpenScene(path);
                sb.AppendLine("== " + System.IO.Path.GetFileNameWithoutExtension(path));
                var all = Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude);
                var decor = all.Where(t => t.parent && (t.name.Contains("Plant") || t.name.Contains("Succulent") || t.name.Contains("Vase") || t.name.Contains("Clipboard") || t.name.Contains("Stationery"))
                                           && t.GetComponentsInChildren<Renderer>().Length > 0 && !(t.parent.name.Contains("Plant") || t.parent.name.Contains("Succulent") || t.parent.name.Contains("Vase"))).ToList();
                int issues = 0;
                foreach (var d in decor)
                {
                    var db = SRProps.Bounds(d.gameObject);
                    var core = new Bounds(db.center, new Vector3(db.size.x * 0.7f, db.size.y * 0.9f, db.size.z * 0.7f)); // leaves are sparse at the edges
                    foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
                    {
                        if (!r.enabled || r.transform.IsChildOf(d)) continue;
                        string n = r.name;
                        var b = r.bounds;
                        if (b.size.x > 3f || b.size.z > 3f || b.size.y > 2.6f) continue;               // floors, walls, ceilings, big tables
                        if (n.Contains("Floor") || n.Contains("Wall") || n.Contains("Skirting") || n.Contains("Carpet") || n.Contains("Stage_Deck") || n.Contains("Riser")) continue;
                        // it is fine for a prop to stand on top of furniture: only count real interpenetration
                        bool any = core.Intersects(b);
                        if (!any) continue;
                        float top = b.max.y;
                        if (db.min.y >= top - 0.02f) continue;
                        float ox = Mathf.Min(core.max.x, b.max.x) - Mathf.Max(core.min.x, b.min.x);
                        float oz = Mathf.Min(core.max.z, b.max.z) - Mathf.Max(core.min.z, b.min.z);
                        float oy = Mathf.Min(core.max.y, b.max.y) - Mathf.Max(core.min.y, b.min.y);
                        if (ox < 0.03f || oz < 0.03f || oy < 0.03f) continue;
                        sb.AppendLine($"  OVERLAP {d.name} x {r.name}: {ox:0.00} x {oy:0.00} x {oz:0.00} m");
                        issues++;
                    }
                }
                sb.AppendLine($"  {decor.Count} decorations checked, {issues} overlaps");
            }
            return sb.ToString();
        }

        /// <summary>Reports any small prop still floating or sunk (bridge check, does not change anything).</summary>
        public static string AuditPropGaps()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var path in new[] { ConferenceHallBuilder.ScenePath, BoardRoomBuilder.ScenePath })
            {
                var scene = EditorSceneManager.OpenScene(path);
                sb.AppendLine("== " + System.IO.Path.GetFileNameWithoutExtension(path));
                int n = 0;
                foreach (var go in scene.GetRootGameObjects())
                    foreach (var line in SRProps.SettleSmallProps(go.transform, false, 0.004f)) { sb.AppendLine("  " + line); n++; }
                // scanned multi-part props (pencil set, clipboard): every piece against the surface under it
                foreach (var go in scene.GetRootGameObjects())
                    foreach (var grp in go.GetComponentsInChildren<Transform>().Where(t => t.name == "Table_Stationery" || t.name == "StageManager_Clipboard"))
                    {
                        var others = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude)
                            .Where(r => !r.transform.IsChildOf(grp) && r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly && (r.bounds.size.x > 0.6f || r.bounds.size.z > 0.6f)).ToList();
                        var cols = new System.Collections.Generic.List<MeshCollider>();
                        foreach (var r in others) { var mf = r.GetComponent<MeshFilter>(); if (mf && mf.sharedMesh) { var c = r.gameObject.AddComponent<MeshCollider>(); c.sharedMesh = mf.sharedMesh; cols.Add(c); } }
                        Physics.SyncTransforms();
                        foreach (var r in grp.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled && r.name != "BlobShadow"))
                        {
                            var b = r.bounds; float best = float.NegativeInfinity;
                            foreach (var h in Physics.RaycastAll(new Vector3(b.center.x, b.max.y + 0.3f, b.center.z), Vector3.down, 2f))
                                if (h.collider is MeshCollider mc && cols.Contains(mc) && h.point.y > best) best = h.point.y;
                            float gap = b.min.y - best;
                            sb.AppendLine($"  {grp.name}/{r.name}: {(gap >= 0 ? "above" : "below")} surface by {Mathf.Abs(gap) * 1000f:0} mm");
                            if (Mathf.Abs(gap) > 0.004f) n++;
                        }
                        foreach (var c in cols) Object.DestroyImmediate(c);
                    }
                sb.AppendLine($"  {n} props off their surface by more than 4 mm");
            }
            return sb.ToString();
        }
    }
}
