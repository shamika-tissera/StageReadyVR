// Stage Ready - read-only audit of the three scenes (rig, locomotion, audio, Q&A, stage layout).
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StageReady.EditorTools
{
    public static class SRAudit
    {
        static readonly string[] Scenes =
        {
            "Assets/StageReady/Scenes/MainMenu.unity",
            "Assets/StageReady/Scenes/ConferenceHall.unity",
            "Assets/StageReady/Scenes/BoardRoom.unity",
        };

        static string P(Transform t)
        {
            var s = t.name;
            while (t.parent) { t = t.parent; s = t.name + "/" + s; }
            return s;
        }

        static string V(Vector3 v) => $"({v.x:0.00},{v.y:0.00},{v.z:0.00})";

        public static string Report()
        {
            var sb = new StringBuilder();
            foreach (var path in Scenes)
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                try { ReportScene(scene, sb); }
                catch (System.Exception e) { sb.AppendLine("ERROR " + e); }
                EditorSceneManager.CloseScene(scene, true);
            }
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.audit.txt"), sb.ToString());
            return "written StageReady.audit.txt (" + sb.Length + " chars)";
        }

        static void ReportScene(Scene scene, StringBuilder sb)
        {
            sb.AppendLine("################ " + scene.name);
            var roots = scene.GetRootGameObjects();
            var all = roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();
            var comps = roots.SelectMany(r => r.GetComponentsInChildren<Component>(true)).Where(c => c).ToList();

            sb.AppendLine("Roots: " + string.Join(", ", roots.Select(r => r.name + (r.activeSelf ? "" : "(off)"))));

            // rig and locomotion related components
            var keys = new[] { "Locomot", "Teleport", "Turn", "Interactor", "OVRCameraRig", "OVRManager", "CharacterController", "XROrigin", "Snap", "Move", "Hmd", "Controller" };
            var byType = comps.Where(c => keys.Any(k => c.GetType().Name.Contains(k)))
                .GroupBy(c => c.GetType().FullName).OrderBy(g => g.Key);
            sb.AppendLine("-- rig/locomotion component types:");
            foreach (var g in byType)
            {
                var first = g.First();
                bool active = first.gameObject.activeInHierarchy;
                sb.AppendLine($"  {g.Key} x{g.Count()}  e.g. {P(first.transform)} active={active}");
            }

            var rig = comps.FirstOrDefault(c => c.GetType().Name == "OVRCameraRig");
            if (rig)
            {
                sb.AppendLine("-- Camera rig: " + P(rig.transform) + " pos " + V(rig.transform.position) + " rotY " + rig.transform.eulerAngles.y.ToString("0"));
                foreach (var c in rig.GetComponents<Component>()) sb.AppendLine("   comp " + c.GetType().Name);
                var cc = rig.GetComponentInParent<CharacterController>();
                sb.AppendLine("   CharacterController on rig/parent: " + (cc ? P(cc.transform) : "none"));
            }
            Physics.SyncTransforms();
            // floor under the rig
            if (rig && Physics.Raycast(rig.transform.position + Vector3.up * 1.5f, Vector3.down, out var hit, 10f, ~0, QueryTriggerInteraction.Ignore))
                sb.AppendLine("   floor under rig: " + P(hit.collider.transform) + " y=" + hit.point.y.ToString("0.00"));

            // interesting objects with positions
            sb.AppendLine("-- layout:");
            foreach (var t in all.Where(t => System.Text.RegularExpressions.Regex.IsMatch(t.name, "^(Stage|Backstage|Podium|Lectern|Stairs|Door|StageDoor|Floor|PlayerStart|Spawn|Start)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Take(60))
            {
                var r = t.GetComponent<Renderer>(); var col = t.GetComponent<Collider>();
                string b = r ? " rb " + V(r.bounds.min) + "-" + V(r.bounds.max) : col ? " cb " + V(col.bounds.min) + "-" + V(col.bounds.max) : "";
                sb.AppendLine($"   {P(t)} pos {V(t.position)}{b} col={(col ? col.GetType().Name + (col.isTrigger ? "(trigger)" : "") + " layer " + LayerMask.LayerToName(t.gameObject.layer) : "none")}");
            }

            // cues
            foreach (var lc in comps.OfType<LightingCue>())
                sb.AppendLine($"-- LightingCue {P(lc.transform)} trigger={(lc.triggerPoint ? P(lc.triggerPoint) + " " + V(lc.triggerPoint.position) : "none")} r={lc.triggerRadius} murmurs={lc.crowdMurmur?.Length}");
            foreach (var cl in comps.OfType<CueLight>())
                sb.AppendLine($"-- CueLight {P(cl.transform)} {V(cl.transform.position)} r={cl.triggerRadius}");
            foreach (var m in comps.OfType<AudienceMood>())
                sb.AppendLine($"-- AudienceMood {P(m.transform)} showCue={(m.showCue ? m.showCue.name : "none")} restless={(m.restlessMurmur ? m.restlessMurmur.name : "none")}");
            foreach (var q in comps.OfType<AI.AudienceQA>())
                sb.AppendLine($"-- AudienceQA {P(q.transform)} askers={q.askers?.Length} applause={(q.applause ? q.applause.name : "none")}");
            foreach (var q in comps.OfType<AI.BoardroomQA>())
                sb.AppendLine($"-- BoardroomQA {P(q.transform)} members={q.members?.Length}");
            foreach (var m in comps.OfType<SRMenu>())
                sb.AppendLine($"-- SRMenu {P(m.transform)} mode={m.mode} panel={(m.panel ? m.panel.name : "none")}");
            foreach (var n in comps.OfType<NavigationDemo>())
                sb.AppendLine($"-- NavigationDemo {P(n.transform)} other={n.otherScene}");

            // audio
            sb.AppendLine("-- audio:");
            foreach (var a in comps.OfType<AudioSource>())
            {
                var rs = a.GetComponent<AudioRandomStart>();
                sb.AppendLine($"   {P(a.transform)} {V(a.transform.position)} clip={(a.clip ? a.clip.name : "-")} vol={a.volume:0.00} loop={a.loop} awake={a.playOnAwake} randomStart={(rs ? rs.playOnStart.ToString() : "-")} 3D={a.spatialBlend:0.0} max={a.maxDistance:0}");
            }

            // anything else with a MonoBehaviour from our namespace
            sb.AppendLine("-- StageReady components:");
            foreach (var g in comps.Where(c => c.GetType().Namespace != null && c.GetType().Namespace.StartsWith("StageReady")).GroupBy(c => c.GetType().Name).OrderBy(g => g.Key))
                sb.AppendLine($"   {g.Key} x{g.Count()} e.g. {P(g.First().transform)}");

            // missing scripts
            int missing = 0;
            foreach (var t in all) foreach (var c in t.GetComponents<Component>()) if (!c) missing++;
            sb.AppendLine("-- missing scripts: " + missing);
        }

        /// <summary>Performance-related facts for each practice scene + Android quality / OVRManager settings.</summary>
        public static string Perf()
        {
            var sb = new StringBuilder();
            sb.AppendLine(SRBuildApk.CheckAndroid());
            foreach (var path in Scenes)
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                try
                {
                    sb.AppendLine("################ " + scene.name);
                    var roots = scene.GetRootGameObjects();
                    var lights = roots.SelectMany(r => r.GetComponentsInChildren<Light>(true)).ToList();
                    sb.AppendLine($"lights total {lights.Count}, active {lights.Count(l => l.isActiveAndEnabled)}");
                    foreach (var l in lights.Where(l => l.isActiveAndEnabled))
                        sb.AppendLine($"   {P(l.transform)} {l.type} mode={l.lightmapBakeType} shadows={l.shadows} int={l.intensity:0.00} range={l.range:0}");
                    var rends = roots.SelectMany(r => r.GetComponentsInChildren<Renderer>(false)).Where(r => r.enabled).ToList();
                    long tris = 0;
                    foreach (var mf in roots.SelectMany(r => r.GetComponentsInChildren<MeshFilter>(false)))
                        if (mf.sharedMesh && mf.GetComponent<Renderer>() && mf.GetComponent<Renderer>().enabled) tris += mf.sharedMesh.triangles.LongLength / 3;
                    foreach (var sk in roots.SelectMany(r => r.GetComponentsInChildren<SkinnedMeshRenderer>(false)))
                        if (sk.sharedMesh) tris += sk.sharedMesh.triangles.LongLength / 3;
                    sb.AppendLine($"renderers {rends.Count} (skinned {rends.OfType<SkinnedMeshRenderer>().Count()}), tris ~{tris / 1000}k, static {rends.Count(r => r.gameObject.isStatic)}");
                    sb.AppendLine($"materials distinct {rends.SelectMany(r => r.sharedMaterials).Where(m => m).Distinct().Count()}, shaders: {string.Join(", ", rends.SelectMany(r => r.sharedMaterials).Where(m => m).Select(m => m.shader.name).Distinct())}");
                    sb.AppendLine($"particle systems {roots.SelectMany(r => r.GetComponentsInChildren<ParticleSystem>(false)).Count()}, reflection probes {roots.SelectMany(r => r.GetComponentsInChildren<ReflectionProbe>(false)).Count()}");
                    sb.AppendLine($"lightmaps {LightmapSettings.lightmaps.Length}");
                    var ovr = roots.SelectMany(r => r.GetComponentsInChildren<OVRManager>(true)).FirstOrDefault();
                    if (ovr) sb.AppendLine($"OVRManager trackingOrigin={ovr.trackingOriginType} ");
                    // floor under each start/test point, ignoring the player rig
                    Physics.SyncTransforms();
                    var rig = roots.SelectMany(r => r.GetComponentsInChildren<OVRCameraRig>(true)).FirstOrDefault();
                    if (rig)
                    {
                        var hits = Physics.RaycastAll(rig.transform.position + Vector3.up * 1.5f, Vector3.down, 20f, ~0, QueryTriggerInteraction.Ignore)
                            .Where(h => !h.collider.transform.IsChildOf(rig.transform)).OrderBy(h => h.distance).ToList();
                        sb.AppendLine("floor under start: " + (hits.Count > 0 ? P(hits[0].collider.transform) + " y=" + hits[0].point.y.ToString("0.00") : "NONE"));
                    }
                    var ccs = roots.SelectMany(r => r.GetComponentsInChildren<Collider>(true)).Where(c => c.GetType().Name == "CapsuleCollider" && c.name == "PlayerController").ToList();
                    foreach (var c in ccs) { var cap = (CapsuleCollider)c; sb.AppendLine($"PlayerController capsule h={cap.height} r={cap.radius} center={V(cap.center)}"); }
                    var tele = roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Where(t => t.name == "ISDK_TeleportInteraction").Select(t => t.parent ? t.parent.name : "?").ToList();
                    sb.AppendLine("teleport surfaces on: " + string.Join(", ", tele));
                }
                catch (System.Exception e) { sb.AppendLine("ERROR " + e); }
                EditorSceneManager.CloseScene(scene, true);
            }
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.perf.txt"), sb.ToString());
            return "written StageReady.perf.txt";
        }

        /// <summary>Where the triangles and draw calls go in the Conference Hall and Board Room.</summary>
        public static string Tris()
        {
            var sb = new StringBuilder();
            foreach (var path in Scenes.Skip(1))
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                try
                {
                    sb.AppendLine("################ " + scene.name);
                    var groups = new Dictionary<string, long[]>();
                    var meshes = new Dictionary<string, long[]>();
                    foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(false)))
                    {
                        if (!r.enabled) continue;
                        Mesh m = r is SkinnedMeshRenderer sk ? sk.sharedMesh : r.GetComponent<MeshFilter>() ? r.GetComponent<MeshFilter>().sharedMesh : null;
                        long t = m ? m.triangles.LongLength / 3 : 0;
                        string g = P(r.transform); var parts = g.Split('/'); g = string.Join("/", parts.Take(Mathf.Min(3, parts.Length - 1)));
                        if (!groups.TryGetValue(g, out var a)) groups[g] = a = new long[2];
                        a[0] += t; a[1] += r.sharedMaterials.Length;
                        string mn = m ? m.name : "(none)";
                        if (!meshes.TryGetValue(mn, out var b)) meshes[mn] = b = new long[2];
                        b[0] += t; b[1]++;
                    }
                    sb.AppendLine("by group (tris, submeshes):");
                    foreach (var kv in groups.OrderByDescending(k => k.Value[0]).Take(25)) sb.AppendLine($"   {kv.Value[0] / 1000}k  {kv.Value[1]}  {kv.Key}");
                    sb.AppendLine("by mesh (tris total, count):");
                    foreach (var kv in meshes.OrderByDescending(k => k.Value[0]).Take(25)) sb.AppendLine($"   {kv.Value[0] / 1000}k  x{kv.Value[1]}  {kv.Key}");
                }
                catch (System.Exception e) { sb.AppendLine("ERROR " + e); }
                EditorSceneManager.CloseScene(scene, true);
            }
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.tris.txt"), sb.ToString());
            return "written StageReady.tris.txt";
        }

        /// <summary>Colliders around the spots where the walking test got stuck.</summary>
        public static string Colliders()
        {
            var sb = new StringBuilder();
            var spots = new[] {
                ("BoardRoom", new Vector3(-3.1f, 1.0f, -2.8f), new Vector3(0.8f, 0.9f, 1.0f)),
                ("ConferenceHall", new Vector3(10.3f, 2.0f, -5.8f), new Vector3(0.8f, 0.8f, 0.8f)),
            };
            foreach (var (name, c, half) in spots)
            {
                var scene = EditorSceneManager.OpenScene($"Assets/StageReady/Scenes/{name}.unity", OpenSceneMode.Additive);
                Physics.SyncTransforms();
                sb.AppendLine($"== {name} around {V(c)} +-{V(half)}");
                foreach (var col in Physics.OverlapBox(c, half, Quaternion.identity, ~0, QueryTriggerInteraction.Collide))
                {
                    if (col.gameObject.scene != scene) continue;
                    sb.AppendLine($"   {P(col.transform)} {col.GetType().Name}{(col.isTrigger ? " trigger" : "")} b {V(col.bounds.min)}-{V(col.bounds.max)} rb={(col.attachedRigidbody ? (col.attachedRigidbody.isKinematic ? "kin" : "dyn") : "-")} active={col.gameObject.activeInHierarchy}");
                }
                EditorSceneManager.CloseScene(scene, true);
            }
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.colliders.txt"), sb.ToString());
            return sb.ToString();
        }

        /// <summary>Floor heights around the stage door and the stage wings, plus where the walls / props are.</summary>
        public static string Geometry()
        {
            var sb = new StringBuilder();
            var hall = EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            Physics.SyncTransforms();
            sb.AppendLine("== hall floor height map x 7..13.8 (cols), z -12..1 (rows, top = -12); '.'=no floor, digits = height*10");
            for (float z = -12f; z <= 1.01f; z += 0.4f)
            {
                var line = new StringBuilder($"{z,6:0.0} ");
                for (float x = 7f; x <= 13.81f; x += 0.2f)
                {
                    var hits = Physics.RaycastAll(new Vector3(x, 4.3f, z), Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore).Where(h => h.normal.y > 0.6f).OrderBy(h => h.distance).ToList();
                    line.Append(hits.Count == 0 ? '.' : (char)('0' + Mathf.Clamp(Mathf.RoundToInt(hits[0].point.y * 10f), 0, 39) % 10));
                }
                sb.AppendLine(line.ToString());
            }
            sb.AppendLine("== renderers in x 8..14, z -12..0 (stage right / door)");
            foreach (var r in hall.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(false)))
            {
                var b = r.bounds;
                if (b.max.x < 8f || b.min.x > 14f || b.max.z < -12f || b.min.z > 0f || b.size.magnitude > 40f) continue;
                if (r.GetComponentInParent<OVRCameraRig>()) continue;
                sb.AppendLine($"   {P(r.transform)} {V(b.min)}-{V(b.max)} col={(r.GetComponent<Collider>() ? "y" : "n")}");
            }
            sb.AppendLine("== hall named");
            foreach (var t in hall.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)))
                if (System.Text.RegularExpressions.Regex.IsMatch(t.name, "Podium|Lectern|Confidence|Monitor|StartDisc|Backstage_Wall|Stage_BackWall|CueLight|SpeakerSpot|Screen", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && t.GetComponent<Renderer>())
                    sb.AppendLine($"   {P(t)} pos {V(t.position)} b {V(t.GetComponent<Renderer>().bounds.min)}-{V(t.GetComponent<Renderer>().bounds.max)} fwd {V(t.forward)}");
            var board = EditorSceneManager.OpenScene("Assets/StageReady/Scenes/BoardRoom.unity", OpenSceneMode.Single);
            sb.AppendLine("== board named");
            foreach (var t in board.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)))
                if (System.Text.RegularExpressions.Regex.IsMatch(t.name, "Table|Screen|Door|Wall|Corridor|Presenter|Credenza|Cabinet|Clicker|Laptop_Presenter|Whiteboard|TV|Display", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && t.GetComponent<Renderer>())
                    sb.AppendLine($"   {P(t)} pos {V(t.position)} b {V(t.GetComponent<Renderer>().bounds.min)}-{V(t.GetComponent<Renderer>().bounds.max)} fwd {V(t.forward)}");
            var rig = Object.FindAnyObjectByType<OVRCameraRig>();
            if (rig) sb.AppendLine($"board rig {V(rig.transform.position)} yaw {rig.transform.eulerAngles.y:0}");
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.geometry.txt"), sb.ToString());
            return "written StageReady.geometry.txt";
        }

        /// <summary>The interaction rig: which interactors exist and whether they are on.</summary>
        public static string Rig()
        {
            var sb = new StringBuilder();
            var hall = EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            var rig = Object.FindAnyObjectByType<OVRCameraRig>();
            foreach (var t in rig.GetComponentsInChildren<Transform>(true))
            {
                int depth = 0; for (var p = t; p != rig.transform; p = p.parent) depth++;
                if (depth > 7) continue;
                var comps = t.GetComponents<MonoBehaviour>().Where(m => m).Select(m => m.GetType().Name).Where(n => n.Contains("Interactor") || n.Contains("Group") || n.Contains("Locomot")).ToList();
                if (comps.Count == 0 && depth > 4) continue;
                sb.AppendLine(new string(' ', depth * 2) + t.name + (t.gameObject.activeSelf ? "" : " (off)") + (comps.Count > 0 ? "  [" + string.Join(", ", comps) + "]" : ""));
            }
            sb.AppendLine("== slide screens and their ray / poke");
            foreach (var c in Object.FindObjectsByType<SlideCarousel>(FindObjectsInactive.Include))
                sb.AppendLine($"   {P(c.transform)} mySlides={c.useMySlides} screens={c.screens?.Length} ray={(c.GetComponentInChildren<Oculus.Interaction.RayInteractable>(true) ? "y" : "n")} pos {V(c.transform.position)}");
            foreach (var b in Object.FindObjectsByType<SRButtonFeedback>(FindObjectsInactive.Include))
                sb.AppendLine($"   button {P(b.transform)} pos {V(b.transform.position)} poke={(b.GetComponentInChildren<Oculus.Interaction.PokeInteractable>(true) ? "y" : "n")} ray={(b.GetComponentInChildren<Oculus.Interaction.RayInteractable>(true) ? "y" : "n")}");
            foreach (var h in Object.FindObjectsByType<HeldDeviceInput>(FindObjectsInactive.Include))
                sb.AppendLine($"   held {P(h.transform)} pos {V(h.transform.position)}");
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.rig.txt"), sb.ToString());
            return "written StageReady.rig.txt";
        }
    }
}
