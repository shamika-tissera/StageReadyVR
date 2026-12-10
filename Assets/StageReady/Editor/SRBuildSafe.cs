// Stage Ready - bridge helpers: build the headset app only when no open scene has unsaved changes
// (SRBuildApk.BuildDemo closes the open scenes without asking), then install it and run the headset test.
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace StageReady.EditorTools
{
    public static class SRBuildSafe
    {
        /// <summary>The open scenes and whether they have unsaved changes.</summary>
        public static string OpenScenes()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                sb.AppendLine($"{(string.IsNullOrEmpty(s.path) ? "(untitled)" : s.path)} dirty={s.isDirty} loaded={s.isLoaded}");
            }
            sb.AppendLine("playing=" + EditorApplication.isPlaying);
            return sb.ToString();
        }

        static bool AnyDirty()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) return true;
            return false;
        }

        /// <summary>Builds Builds/StageReady.apk (menu + both rooms) unless a scene has unsaved changes.</summary>
        public static string BuildDemoIfClean()
        {
            if (EditorApplication.isPlaying) return "NOT BUILT: leave Play mode first.";
            if (AnyDirty()) return "NOT BUILT: an open scene has unsaved changes (save or discard them first).\n" + OpenScenes();
            return SRBuildApk.BuildDemo();
        }

        /// <summary>Installs Builds/StageReady.apk over the current app (keeps its Slides folder) and starts the headset test.</summary>
        public static string InstallAndTest() => SRBuildApk.InstallOnHeadset() + "\n" + SRHeadset.RunAutoTestHallBoard();

        internal static string QuickAdb(string args, int timeoutMs = 8000)
        {
            string sdk = UnityEditor.EditorPrefs.GetString("AndroidSdkRoot");
            if (string.IsNullOrEmpty(sdk))
                sdk = System.IO.Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer", "SDK");
            var psi = new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(sdk, "platform-tools", "adb.exe"), args)
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                var o = p.StandardOutput.ReadToEndAsync();
                var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return "(timed out)"; }
                return (o.Result + e.Result).Trim();
            }
        }

        /// <summary>True when a headset is plugged in and authorised for USB debugging; never waits for one.</summary>
        internal static bool HeadsetReady(out string state)
        {
            state = QuickAdb("devices");
            foreach (var line in state.Split('\n'))
            {
                var l = line.Trim();
                if (l.Length == 0 || l.StartsWith("List of devices")) continue;
                if (l.EndsWith("\tdevice") || l.EndsWith(" device")) return true;
            }
            return false;
        }

        /// <summary>Copies the SDK's grab scoring sources into isdk_src/ (how GrabInteractor picks between nearby props).</summary>
        public static string CopyGrabScoreSources()
        {
            string project = System.IO.Directory.GetParent(UnityEngine.Application.dataPath).FullName;
            var sb = new StringBuilder();
            string dst = System.IO.Path.Combine(project, "isdk_src");
            System.IO.Directory.CreateDirectory(dst);
            foreach (var pkg in System.IO.Directory.GetDirectories(System.IO.Path.Combine(project, "Library", "PackageCache"), "com.meta.xr.sdk.interaction*"))
                foreach (var name in new[] { "GrabPoseHelper.cs", "GrabPoseScore.cs", "Collisions.cs", "HandGrabInteractor.cs", "HandGrabInteractable.cs", "BestHoverInteractorGroup.cs", "InteractorGroup.cs", "PokeInteractable.cs", "PokeInteractor.cs", "BestSelectInteractorGroup.cs" })
                    foreach (var f in System.IO.Directory.GetFiles(pkg, name, System.IO.SearchOption.AllDirectories))
                    {
                        System.IO.File.Copy(f, System.IO.Path.Combine(dst, name), true);
                        sb.AppendLine(name + "  <- " + f.Substring(project.Length));
                    }
            return "copied to isdk_src:\n" + sb;
        }

        /// <summary>
        /// For every grabbable prop in both rooms: its colliders, and which other props' colliders contain its grab point
        /// (where a hand closing on it would also be inside a neighbour). Writes StageReady.grab-overlaps.txt.
        /// </summary>
        public static string GrabOverlapsReport()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            if (AnyDirty()) return "NOT RUN: unsaved changes.\n" + OpenScenes();
            var sb = new StringBuilder();
            foreach (var path in new[] { "Assets/StageReady/Scenes/ConferenceHall.unity", "Assets/StageReady/Scenes/BoardRoom.unity" })
            {
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                sb.AppendLine("== " + path);
                var gis = UnityEngine.Object.FindObjectsByType<Oculus.Interaction.GrabInteractable>(UnityEngine.FindObjectsInactive.Include);
                var all = new System.Collections.Generic.List<(string owner, UnityEngine.Collider[] cols)>();
                foreach (var gi in gis)
                {
                    var gb = gi.GetComponentInParent<Oculus.Interaction.Grabbable>();
                    var owner = gb ? gb.transform : gi.transform;
                    var cols = gi.Colliders ?? new UnityEngine.Collider[0];
                    if (cols.Length == 0)
                    {
                        // Colliders is filled at runtime from the rigidbody; in the editor read them from the prop
                        var rb = gi.GetComponentInParent<UnityEngine.Rigidbody>();
                        cols = rb ? rb.GetComponentsInChildren<UnityEngine.Collider>(true) : owner.GetComponentsInChildren<UnityEngine.Collider>(true);
                    }
                    all.Add((owner.name, cols));
                    sb.AppendLine($"{owner.name}  pos={owner.position.ToString("F3")} rot={owner.eulerAngles.ToString("F0")} interactable={gi.name}");
                    foreach (var c in cols)
                    {
                        string shape = c is UnityEngine.BoxCollider bc ? $"box {bc.size.ToString("F3")} c={bc.center.ToString("F3")} lossy={c.transform.lossyScale.ToString("F3")}" : c.GetType().Name;
                        sb.AppendLine($"    {c.name}: {shape} trigger={c.isTrigger} enabled={c.enabled} bounds c={c.bounds.center.ToString("F3")} size={c.bounds.size.ToString("F3")}");
                    }
                    var rend = owner.GetComponentInChildren<UnityEngine.Renderer>();
                    if (rend) sb.AppendLine($"    renderer bounds c={rend.bounds.center.ToString("F3")} size={rend.bounds.size.ToString("F3")}");
                }
                foreach (var a in all)
                {
                    if (a.cols.Length == 0) continue;
                    var b = a.cols[0].bounds; foreach (var c in a.cols) b.Encapsulate(c.bounds);
                    var p = b.center;
                    var inside = new System.Collections.Generic.List<string>();
                    foreach (var o in all)
                    {
                        if (o.owner == a.owner) continue;
                        foreach (var c in o.cols)
                        {
                            if (!c || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                            if (c is UnityEngine.MeshCollider mc && !mc.convex) continue;
                            if ((c.ClosestPoint(p) - p).sqrMagnitude < 1e-8f) { inside.Add(o.owner); break; }
                            float gap = (c.ClosestPoint(p) - p).magnitude;
                            if (gap < 0.04f) { inside.Add($"{o.owner} ({gap * 100f:0.0} cm away)"); break; }
                        }
                    }
                    if (inside.Count > 0) sb.AppendLine($"!! grab point of {a.owner} is inside / within 4 cm of: {string.Join(", ", inside)}");
                }
                sb.AppendLine();
            }
            EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            string project = System.IO.Directory.GetParent(UnityEngine.Application.dataPath).FullName;
            System.IO.File.WriteAllText(System.IO.Path.Combine(project, "StageReady.grab-overlaps.txt"), sb.ToString());
            return sb.ToString();
        }

        /// <summary>
        /// The hall's three cue cards were a 6 mm-offset stack with two cards in the same plane: they flickered and a hand
        /// closing on one took a neighbour. Lays them out as a slightly fanned stack on the podium top: card 3 at the
        /// bottom, card 1 on top, each 2.4 mm above the one below and 5 cm to the side, so every card shows a strip you
        /// can take. Saves the scene.
        /// </summary>
        public static string FanCueCards()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            if (AnyDirty()) return "NOT RUN: unsaved changes.\n" + OpenScenes();
            var scene = EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            var cards = new UnityEngine.Transform[3];
            foreach (var g in UnityEngine.Object.FindObjectsByType<Oculus.Interaction.Grabbable>(UnityEngine.FindObjectsInactive.Include))
                for (int i = 0; i < 3; i++) if (g.name == "CueCard_" + (i + 1)) cards[i] = g.transform;
            for (int i = 0; i < 3; i++) if (!cards[i]) return "CueCard_" + (i + 1) + " not found";

            bool IsCard(UnityEngine.Collider c) { foreach (var t in cards) if (c.transform.IsChildOf(t)) return true; return false; }
            UnityEngine.Physics.SyncTransforms();
            var centre = (cards[0].position + cards[1].position + cards[2].position) / 3f;
            var hits = UnityEngine.Physics.RaycastAll(centre + UnityEngine.Vector3.up * 0.3f, UnityEngine.Vector3.down, 0.6f, ~0, UnityEngine.QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            float top = float.NaN; string surface = "";
            foreach (var h in hits) if (!IsCard(h.collider)) { top = h.point.y; surface = h.collider.name; break; }
            if (float.IsNaN(top)) return "no podium top found under the cards";

            var sb = new StringBuilder($"podium top y={top:F4} ({surface}), stack centre {centre.ToString("F3")}\n");
            for (int i = 0; i < 3; i++)
            {
                var t = cards[i];
                var bc = t.GetComponentInChildren<UnityEngine.BoxCollider>();
                float half = bc ? bc.size.y * 0.5f * t.lossyScale.y : 0.001f;
                float under = bc ? -bc.center.y * t.lossyScale.y : 0f;          // pivot height above the card's middle
                int level = 2 - i;                                                // card 3 = 0 (bottom), card 1 = 2 (top)
                var pos = new UnityEngine.Vector3(centre.x + (1 - i) * 0.05f, top + half + under + level * (2f * half + 0.0004f), centre.z + (i - 1) * 0.006f);
                Undo.RecordObject(t, "Fan cue cards");
                sb.AppendLine($"{t.name}: {t.position.ToString("F4")} -> {pos.ToString("F4")}");
                t.position = pos;
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine("saved " + scene.path);
            return sb.ToString();
        }

        /// <summary>
        /// Thin cards stacked as physics bodies sink into each other (PhysX can't rest 1.6 mm boxes on one another
        /// cleanly), so the cue cards rest kinematic exactly where they were placed and become normal physics bodies
        /// the first time you let go of one (the Grab building block's Grabbable: Throw When Unselected +
        /// Force Kinematic Disabled). Continuous collision so a dropped card can't fall through the podium. Saves the scene.
        /// </summary>
        public static string CueCardsRestUntilPicked()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            if (AnyDirty()) return "NOT RUN: unsaved changes.\n" + OpenScenes();
            var scene = EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            var sb = new StringBuilder();
            int n = 0;
            foreach (var g in UnityEngine.Object.FindObjectsByType<Oculus.Interaction.Grabbable>(UnityEngine.FindObjectsInactive.Include))
            {
                if (!g.name.StartsWith("CueCard_")) continue;
                var rb = g.GetComponent<UnityEngine.Rigidbody>();
                if (!rb) rb = g.GetComponentInParent<UnityEngine.Rigidbody>();
                var so = new SerializedObject(g);
                var thr = so.FindProperty("_throwWhenUnselected");
                var force = so.FindProperty("_forceKinematicDisabled");
                var kin = so.FindProperty("_kinematicWhileSelected");
                if (thr == null || force == null) return "Grabbable fields not found (SDK changed?)";
                sb.Append($"{g.name}: kinematic {(rb ? rb.isKinematic.ToString() : "no rigidbody")} gravity {(rb ? rb.useGravity.ToString() : "-")} collision {(rb ? rb.collisionDetectionMode.ToString() : "-")}, throw {thr.boolValue}, forceKinematicDisabled {force.boolValue}, kinematicWhileSelected {(kin != null ? kin.boolValue.ToString() : "?")}");
                thr.boolValue = true;
                force.boolValue = true;
                if (kin != null) kin.boolValue = true;
                so.ApplyModifiedProperties();
                if (rb)
                {
                    Undo.RecordObject(rb, "Cue cards rest until picked");
                    rb.isKinematic = true;
                    rb.useGravity = true;
                    rb.interpolation = UnityEngine.RigidbodyInterpolation.Interpolate;
                    rb.collisionDetectionMode = UnityEngine.CollisionDetectionMode.ContinuousSpeculative;
                    EditorUtility.SetDirty(rb);
                }
                EditorUtility.SetDirty(g);
                sb.AppendLine($"  ->  kinematic {(rb ? rb.isKinematic.ToString() : "-")}, collision {(rb ? rb.collisionDetectionMode.ToString() : "-")}, throw True, forceKinematicDisabled True");
                n++;
            }
            if (n == 0) return "no cue cards found";
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine("saved " + scene.path);
            return sb.ToString();
        }

        /// <summary>The open scene's root objects (to see what an unexpected unsaved change added).</summary>
        public static string RootObjects()
        {
            var sb = new StringBuilder(OpenScenes());
            var s = SceneManager.GetActiveScene();
            foreach (var go in s.GetRootGameObjects()) sb.AppendLine($"  {go.name}{(go.hideFlags != UnityEngine.HideFlags.None ? " (" + go.hideFlags + ")" : "")}");
            return sb.ToString();
        }

        /// <summary>Reloads the Conference Hall from disk, dropping unsaved changes (only when the sole change is a stray test runner).</summary>
        public static string DiscardStrayTestRunner()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            var s = SceneManager.GetActiveScene();
            var stray = new System.Collections.Generic.List<string>();
            foreach (var go in s.GetRootGameObjects()) if (go.name == "SR_AutoTest") stray.Add(go.name + (go.GetComponent<SRAutoTest>() ? "" : " (empty)"));
            if (stray.Count == 0) return "NOT DONE: no stray test runner in the scene; unsaved changes left alone.\n" + RootObjects();
            string names = string.Join(", ", stray);
            EditorSceneManager.OpenScene(s.path, OpenSceneMode.Single);
            return $"reloaded {s.path} from disk (dropped stray test runner: {names})\n" + OpenScenes();
        }

        /// <summary>Checks that the ISDK teleport wizard types are found through Unity's type cache.</summary>
        public static string WizardTypesFound()
        {
            var sb = new StringBuilder();
            foreach (var n in new[] { "Oculus.Interaction.Editor.QuickActions.TeleportWizard", "Oculus.Interaction.Editor.QuickActions.QuickActionsWizard" })
            {
                System.Type t = null;
                foreach (var x in TypeCache.GetTypesDerivedFrom<UnityEngine.ScriptableObject>()) if (x.FullName == n) { t = x; break; }
                sb.AppendLine($"{n}: {(t != null ? "found in " + t.Assembly.GetName().Name : "NOT FOUND")}");
            }
            return sb.ToString();
        }

        /// <summary>
        /// While the app runs on the headset (no restart): the app's interaction log, the last Unity log lines and a
        /// screenshot, into HeadsetLive/.
        /// </summary>
        public static string HeadsetLive()
        {
            if (!HeadsetReady(out var state)) return "no headset ready\n" + state;
            string project = System.IO.Directory.GetParent(UnityEngine.Application.dataPath).FullName;
            string dir = System.IO.Path.Combine(project, "HeadsetLive");
            System.IO.Directory.CreateDirectory(dir);
            const string pkg = "com.stageready.app";
            var sb = new StringBuilder();
            sb.AppendLine("pid: " + QuickAdb("shell pidof " + pkg));
            sb.AppendLine("top: " + QuickAdb("shell dumpsys activity activities | grep -m 2 -E \"mResumedActivity|topResumedActivity\""));
            string inter = QuickAdb($"shell cat /sdcard/Android/data/{pkg}/files/interaction-log.txt", 20000);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "interaction-log.txt"), inter);
            string log = QuickAdb("logcat -d -v time -s Unity:V", 30000);
            var lines = log.Split('\n');
            int from = System.Math.Max(0, lines.Length - 600);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "unity-log.txt"), string.Join("\n", lines, from, lines.Length - from));
            sb.AppendLine($"interaction log {inter.Length} chars, unity log {lines.Length} lines (last {lines.Length - from} saved)");
            sb.AppendLine("screencap: " + QuickAdb("shell screencap -p /sdcard/sr_live.png", 15000) + QuickAdb($"pull /sdcard/sr_live.png \"{System.IO.Path.Combine(dir, "screen.png")}\"", 15000));
            return sb.ToString();
        }

        static void DumpSerialized(StringBuilder sb, UnityEngine.Object o, string indent, UnityEngine.Transform frame)
        {
            if (!o) return;
            var so = new SerializedObject(o);
            var it = so.GetIterator();
            bool enter = true;
            while (it.NextVisible(enter))
            {
                enter = false;
                if (it.name == "m_Script") continue;
                string v;
                switch (it.propertyType)
                {
                    case SerializedPropertyType.ObjectReference:
                        var r = it.objectReferenceValue;
                        v = r ? $"{r.name} ({r.GetType().Name})" : "null"; break;
                    case SerializedPropertyType.Float: v = it.floatValue.ToString("0.####"); break;
                    case SerializedPropertyType.Integer: v = it.intValue.ToString(); break;
                    case SerializedPropertyType.Boolean: v = it.boolValue.ToString(); break;
                    case SerializedPropertyType.Enum: v = it.enumValueIndex >= 0 && it.enumValueIndex < it.enumDisplayNames.Length ? it.enumDisplayNames[it.enumValueIndex] : it.enumValueIndex.ToString(); break;
                    case SerializedPropertyType.Vector3: v = it.vector3Value.ToString("F4"); break;
                    case SerializedPropertyType.Vector2: v = it.vector2Value.ToString("F4"); break;
                    case SerializedPropertyType.Generic: v = it.isArray ? $"[{it.arraySize}]" : "{...}"; enter = it.isArray || it.hasVisibleChildren; break;
                    default: v = it.propertyType.ToString(); break;
                }
                sb.AppendLine($"{indent}{it.propertyPath} = {v}");
            }
            if (o is UnityEngine.Component c && frame)
            {
                var t = c.transform;
                sb.AppendLine($"{indent}(on {t.name}: local to button pos {frame.InverseTransformPoint(t.position).ToString("F4")}, " +
                              $"fwd {frame.InverseTransformDirection(t.forward).ToString("F2")}, scale {t.lossyScale.ToString("F3")})");
            }
        }

        /// <summary>
        /// Every poke button in both rooms: the PokeInteractable's settings, its surface (plane, clipper) in the
        /// button's own frame, and where the visible cap is; plus the rig's poke interactors. StageReady.poke-setup.txt.
        /// </summary>
        public static string PokeSetupReport()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            if (AnyDirty()) return "NOT RUN: unsaved changes.\n" + OpenScenes();
            var sb = new StringBuilder();
            foreach (var path in new[] { "Assets/StageReady/Scenes/ConferenceHall.unity", "Assets/StageReady/Scenes/BoardRoom.unity" })
            {
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                sb.AppendLine("== " + path);
                bool first = true;
                foreach (var pi in UnityEngine.Object.FindObjectsByType<Oculus.Interaction.PokeInteractable>(UnityEngine.FindObjectsInactive.Include))
                {
                    var button = pi.transform.parent ? pi.transform.parent : pi.transform;
                    sb.AppendLine($"-- {button.name}/{pi.name} active={pi.gameObject.activeInHierarchy} enabled={pi.enabled} pos {button.position.ToString("F3")} rot {button.eulerAngles.ToString("F0")}");
                    foreach (UnityEngine.Transform ch in button)
                    {
                        var rend = ch.GetComponent<UnityEngine.Renderer>();
                        sb.AppendLine($"     child {ch.name}: local pos {ch.localPosition.ToString("F4")} scale {ch.localScale.ToString("F4")} {(rend ? "renderer " + (rend.enabled ? "on" : "off") : "")} active={ch.gameObject.activeSelf}");
                    }
                    if (!first) { sb.AppendLine("     (settings as above)"); continue; }
                    DumpSerialized(sb, pi, "     ", button);
                    var seen = new System.Collections.Generic.HashSet<UnityEngine.Object>();
                    var so = new SerializedObject(pi);
                    var it = so.GetIterator();
                    while (it.Next(true))
                        if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue is UnityEngine.Component rc && rc && seen.Add(rc) && rc.gameObject != pi.gameObject)
                        {
                            sb.AppendLine($"   >> {it.propertyPath} -> {rc.name} ({rc.GetType().Name})");
                            DumpSerialized(sb, rc, "        ", button);
                            var so2 = new SerializedObject(rc);
                            var it2 = so2.GetIterator();
                            while (it2.Next(true))
                                if (it2.propertyType == SerializedPropertyType.ObjectReference && it2.objectReferenceValue is UnityEngine.Component rc2 && rc2 && seen.Add(rc2))
                                {
                                    sb.AppendLine($"      >> {it2.propertyPath} -> {rc2.name} ({rc2.GetType().Name})");
                                    DumpSerialized(sb, rc2, "           ", button);
                                }
                        }
                    // same-object components (surface parts often sit next to the interactable)
                    foreach (var comp in pi.GetComponentsInChildren<UnityEngine.Component>(true))
                        if (comp && !(comp is UnityEngine.Transform) && comp != pi && seen.Add(comp))
                        {
                            sb.AppendLine($"   .. {comp.name} ({comp.GetType().Name})");
                            DumpSerialized(sb, comp, "        ", button);
                        }
                    first = false;
                }
                if (path.Contains("ConferenceHall"))
                    foreach (var ip in UnityEngine.Object.FindObjectsByType<Oculus.Interaction.PokeInteractor>(UnityEngine.FindObjectsInactive.Include))
                    {
                        sb.AppendLine($"-- interactor {ip.transform.parent?.name}/{ip.name}");
                        DumpSerialized(sb, ip, "     ", null);
                    }
                sb.AppendLine();
            }
            EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            string project = System.IO.Directory.GetParent(UnityEngine.Application.dataPath).FullName;
            System.IO.File.WriteAllText(System.IO.Path.Combine(project, "StageReady.poke-setup.txt"), sb.ToString());
            return $"wrote StageReady.poke-setup.txt ({sb.Length} chars)";
        }

        /// <summary>
        /// The Poke building block's surface sits on a child scaled 0.05, so its clip box (in that child's units) gave a
        /// pokeable patch of about 6 x 4 mm in the middle of each button, 1.2 cm behind the visible cap: real fingertips and
        /// controller tips missed it. Puts every poke surface on its cap's front face and clips it to the whole cap. Saves.
        /// </summary>
        public static string FixPokeAreas()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            if (AnyDirty()) return "NOT RUN: unsaved changes.\n" + OpenScenes();
            var sb = new StringBuilder();
            foreach (var path in new[] { "Assets/StageReady/Scenes/ConferenceHall.unity", "Assets/StageReady/Scenes/BoardRoom.unity", "Assets/StageReady/Scenes/MainMenu.unity" })
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                sb.AppendLine("== " + path);
                int n = 0;
                foreach (var pi in UnityEngine.Object.FindObjectsByType<Oculus.Interaction.PokeInteractable>(UnityEngine.FindObjectsInactive.Include))
                {
                    var button = pi.transform.parent;
                    var cap = button ? button.Find("Cap") : null;
                    if (!cap) { sb.AppendLine($"  skip {pi.name}: no Cap next to it"); continue; }
                    var surfObj = new SerializedObject(pi).FindProperty("_surfacePatch")?.objectReferenceValue as UnityEngine.Component;
                    var clipper = surfObj ? surfObj.GetComponent("BoundsClipper") : null;
                    if (!surfObj || !clipper) { sb.AppendLine($"  skip {button.name}: no clipped surface"); continue; }
                    var st = surfObj.transform;
                    var cso = new SerializedObject(clipper);
                    var size = cso.FindProperty("_size");
                    var pos = cso.FindProperty("_position");
                    UnityEngine.Vector3 lossy = st.lossyScale;
                    UnityEngine.Vector3 before = new UnityEngine.Vector3(size.vector3Value.x * lossy.x, size.vector3Value.y * lossy.y, 0f);
                    float beforeDepth = button.InverseTransformPoint(st.position).z;

                    // front face of the cap, in the button's frame (buttons face the user along their -Z)
                    UnityEngine.Vector3 c = cap.localPosition, s = cap.localScale;
                    UnityEngine.Vector3 faceLocal = new UnityEngine.Vector3(c.x, c.y, c.z - s.z * 0.5f);
                    Undo.RecordObject(st, "Fix poke areas");
                    st.position = button.TransformPoint(faceLocal);
                    st.rotation = button.rotation;
                    UnityEngine.Vector3 capWorld = cap.lossyScale;
                    size.vector3Value = new UnityEngine.Vector3(capWorld.x / lossy.x, capWorld.y / lossy.y, size.vector3Value.z);
                    pos.vector3Value = UnityEngine.Vector3.zero;
                    cso.ApplyModifiedProperties();
                    EditorUtility.SetDirty(st);
                    EditorUtility.SetDirty(clipper);

                    UnityEngine.Vector3 after = new UnityEngine.Vector3(size.vector3Value.x * lossy.x, size.vector3Value.y * lossy.y, 0f);
                    sb.AppendLine($"  {button.name}: poke area {before.x * 100f:0.0} x {before.y * 100f:0.0} cm at {beforeDepth * 100f:0.0} cm -> " +
                                  $"{after.x * 100f:0.0} x {after.y * 100f:0.0} cm at {button.InverseTransformPoint(st.position).z * 100f:0.0} cm (cap {capWorld.x * 100f:0.0} x {capWorld.y * 100f:0.0} cm, face at {faceLocal.z * 100f:0.0} cm)");
                    n++;
                }
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                sb.AppendLine($"  {n} buttons fixed, saved");
            }
            EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            return sb.ToString();
        }

        /// <summary>Installs Builds/StageReady.apk and starts the app normally (no automated test).</summary>
        public static string InstallAndLaunch()
        {
            if (!HeadsetReady(out var state)) return "NOT INSTALLED: no headset ready.\n" + state;
            const string pkg = "com.stageready.app";
            var sb = new StringBuilder(SRBuildApk.InstallOnHeadset());
            QuickAdb($"shell rm -f /sdcard/Android/data/{pkg}/files/autotest.txt");
            QuickAdb($"shell am force-stop {pkg}");
            QuickAdb("logcat -c");
            sb.AppendLine("launch: " + QuickAdb($"shell am start -n {pkg}/com.unity3d.player.UnityPlayerGameActivity", 20000));
            QuickAdb("shell am broadcast -a com.oculus.vrpowermanager.automation_disable");
            return sb.ToString();
        }

        /// <summary>Lists connected headsets (returns at once, even with none).</summary>
        public static string Devices()
        {
            bool ok = HeadsetReady(out var state);
            return (ok ? "HEADSET READY\n" : "NO HEADSET READY (plug the Quest in by USB, put it on, and accept 'Allow USB debugging')\n") + state;
        }

        /// <summary>Installs and runs the headset test only if a headset is ready, so the bridge never hangs on adb.</summary>
        public static string InstallAndTestIfConnected()
        {
            if (!HeadsetReady(out var state)) return "NOT INSTALLED: no headset ready.\n" + state;
            return InstallAndTest();
        }

        /// <summary>Copies the Meta Interaction SDK grab sources into isdk_src/ (reference for the grab test probes).</summary>
        public static string CopyGrabSources()
        {
            string project = System.IO.Directory.GetParent(UnityEngine.Application.dataPath).FullName;
            var pkgs = System.IO.Directory.GetDirectories(System.IO.Path.Combine(project, "Library", "PackageCache"), "com.meta.xr.sdk.interaction@*");
            if (pkgs.Length == 0) return "Interaction SDK package not found";
            string dst = System.IO.Path.Combine(project, "isdk_src");
            System.IO.Directory.CreateDirectory(dst);
            var sb = new StringBuilder();
            foreach (var name in new[] { "GrabInteractor.cs", "GrabInteractable.cs", "DistanceGrabInteractor.cs", "DistanceGrabInteractable.cs",
                                         "DistantCandidateComputer.cs", "DistanceHandGrabInteractor.cs", "DistanceHandGrabInteractable.cs",
                                         "HandGrabInteractor.cs", "Grabbable.cs", "GrabFreeTransformer.cs", "OneGrabFreeTransformer.cs",
                                         "ConicalFrustum.cs", "DistantPointDetector.cs", "MoveTowardsTargetProvider.cs", "IMovement.cs" })
                foreach (var f in System.IO.Directory.GetFiles(pkgs[0], name, System.IO.SearchOption.AllDirectories))
                {
                    System.IO.File.Copy(f, System.IO.Path.Combine(dst, name), true);
                    sb.AppendLine(name);
                }
            return "copied to isdk_src:\n" + sb;
        }

        /// <summary>
        /// Every Meta Interaction SDK building block in the Hall and Board Room (grab, distance grab, poke, ray) with
        /// what it fires: the persistent listeners of its InteractableUnityEventWrapper. Writes StageReady.interactions-report.txt.
        /// </summary>
        public static string InteractionsReport()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            if (AnyDirty()) return "NOT RUN: an open scene has unsaved changes.\n" + OpenScenes();
            var sb = new StringBuilder();
            foreach (var path in new[] { "Assets/StageReady/Scenes/ConferenceHall.unity", "Assets/StageReady/Scenes/BoardRoom.unity" })
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                sb.AppendLine("== " + scene.name);
                var all = new System.Collections.Generic.List<UnityEngine.Transform>();
                foreach (var root in scene.GetRootGameObjects()) all.AddRange(root.GetComponentsInChildren<UnityEngine.Transform>(true));
                var kinds = new System.Collections.Generic.Dictionary<string, int>();
                foreach (var t in all)
                {
                    if (!t.name.StartsWith("[BuildingBlock]")) continue;
                    var comps = t.GetComponents<UnityEngine.MonoBehaviour>();
                    string types = string.Join(", ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(comps, c => c && c.GetType().Name.EndsWith("Interactable")), c => c.GetType().Name));
                    if (types.Length == 0) continue;
                    string owner = t.parent ? t.parent.name : "(root)";
                    string key = t.name + " | " + types;
                    kinds[key] = kinds.TryGetValue(key, out int k) ? k + 1 : 1;
                    sb.AppendLine($"-- {Path(t)}  [{types}] active={t.gameObject.activeInHierarchy}");
                    var grabbable = t.GetComponentInParent<Oculus.Interaction.Grabbable>(true);
                    if (grabbable)
                    {
                        var rb = grabbable.GetComponent<UnityEngine.Rigidbody>();
                        sb.AppendLine($"     grabbable {grabbable.name}: rigidbody={(rb ? (rb.isKinematic ? "kinematic" : "dynamic") + (rb.useGravity ? "+gravity" : "") : "none")}");
                    }
                    foreach (var w in t.GetComponents<Oculus.Interaction.InteractableUnityEventWrapper>())
                        foreach (var f in w.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
                        {
                            if (!typeof(UnityEngine.Events.UnityEventBase).IsAssignableFrom(f.FieldType)) continue;
                            var ev = (UnityEngine.Events.UnityEventBase)f.GetValue(w);
                            if (ev == null) continue;
                            for (int i = 0; i < ev.GetPersistentEventCount(); i++)
                            {
                                var target = ev.GetPersistentTarget(i);
                                string tn = target is UnityEngine.Component c2 ? c2.gameObject.name + "." + c2.GetType().Name : target ? target.name : "null";
                                sb.AppendLine($"     {f.Name.TrimStart('_')} -> {tn}.{ev.GetPersistentMethodName(i)}");
                            }
                        }
                }
                sb.AppendLine("   counts:");
                foreach (var kv in kinds) sb.AppendLine($"     {kv.Value} x {kv.Key}");
                // the rig's interactors (what you hold)
                var rigInteractors = new System.Collections.Generic.SortedSet<string>();
                foreach (var t in all)
                    foreach (var c in t.GetComponents<UnityEngine.MonoBehaviour>())
                        if (c && c.GetType().Name.EndsWith("Interactor") && t.GetComponentInParent<OVRCameraRig>(true))
                            rigInteractors.Add($"{c.GetType().Name} ({t.name})");
                sb.AppendLine("   rig interactors: " + string.Join("; ", rigInteractors));
            }
            string file = System.IO.Path.Combine(System.IO.Directory.GetParent(UnityEngine.Application.dataPath).FullName, "StageReady.interactions-report.txt");
            System.IO.File.WriteAllText(file, sb.ToString());
            return "written " + file;
        }

        static string Path(UnityEngine.Transform t) => t.parent ? Path(t.parent) + "/" + t.name : t.name;

        /// <summary>
        /// Turns on hand tracking for the headset build (Meta project config: Controllers and Hands). It was
        /// "Controllers Only", so the app never asked the Quest for hand tracking and your real fingers could not
        /// poke the buttons (the hand interactors in the rig had no hand data).
        /// </summary>
        public static string EnableHandTracking()
        {
            var cfg = OVRProjectConfig.CachedProjectConfig;
            if (!cfg) return "OVRProjectConfig not found";
            string before = cfg.handTrackingSupport.ToString();
            cfg.handTrackingSupport = OVRProjectConfig.HandTrackingSupport.ControllersAndHands;
            OVRProjectConfig.CommitProjectConfig(cfg);
            AssetDatabase.SaveAssets();
            return $"hand tracking support: {before} -> {OVRProjectConfig.CachedProjectConfig.handTrackingSupport} (frequency {cfg.handTrackingFrequency})";
        }

        /// <summary>
        /// The rig's interactor groups in the Conference Hall: each group's interactors in priority order, and the
        /// active-state conditions on the hand ray / poke interactors. Writes StageReady.rig-groups.txt.
        /// </summary>
        public static string RigGroupsReport()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            if (AnyDirty()) return "NOT RUN: an open scene has unsaved changes.\n" + OpenScenes();
            var scene = EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            var sb = new StringBuilder();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var mb in root.GetComponentsInChildren<UnityEngine.MonoBehaviour>(true))
                {
                    if (!mb) continue;
                    string tn = mb.GetType().Name;
                    bool group = tn.Contains("InteractorGroup");
                    bool watch = mb.transform.name.Contains("HandRayInteractor") || mb.transform.name.Contains("HandPokeInteractor") ||
                                 mb.transform.name.Contains("DistanceHandGrabInteractor") || mb.transform.name.Contains("ActiveStatesTrackers") ||
                                 (mb.transform.parent && mb.transform.parent.name == "ActiveStatesTrackers");
                    if (!group && !(watch && (tn.Contains("ActiveState") || tn.EndsWith("Interactor")))) continue;
                    sb.AppendLine($"{Path(mb.transform)} [{tn}] enabled={mb.enabled} active={mb.gameObject.activeInHierarchy}");
                    var so = new SerializedObject(mb);
                    var it = so.GetIterator();
                    bool enter = true;
                    while (it.NextVisible(enter))
                    {
                        enter = it.propertyType == SerializedPropertyType.Generic && it.depth < 3;
                        if (it.name == "m_Script") continue;
                        if (it.propertyType == SerializedPropertyType.ObjectReference)
                        {
                            var o = it.objectReferenceValue;
                            string v = o is UnityEngine.Component c ? $"{c.gameObject.name} ({c.GetType().Name})" : o ? o.name : "null";
                            sb.AppendLine($"     {it.propertyPath} = {v}");
                        }
                        else if (it.propertyType == SerializedPropertyType.Enum)
                            sb.AppendLine($"     {it.propertyPath} = {(it.enumValueIndex >= 0 && it.enumValueIndex < it.enumDisplayNames.Length ? it.enumDisplayNames[it.enumValueIndex] : it.enumValueIndex.ToString())}");
                        else if (it.propertyType == SerializedPropertyType.Boolean || it.propertyType == SerializedPropertyType.Float || it.propertyType == SerializedPropertyType.Integer)
                        {
                            if (tn.Contains("Group") || tn.Contains("ActiveState"))
                                sb.AppendLine($"     {it.propertyPath} = {(it.propertyType == SerializedPropertyType.Boolean ? it.boolValue.ToString() : it.propertyType == SerializedPropertyType.Float ? it.floatValue.ToString("0.###") : it.intValue.ToString())}");
                        }
                    }
                }
            string file = System.IO.Path.Combine(System.IO.Directory.GetParent(UnityEngine.Application.dataPath).FullName, "StageReady.rig-groups.txt");
            System.IO.File.WriteAllText(file, sb.ToString());
            return "written " + file;
        }

        /// <summary>The hand-tracking lines of the Android manifest(s) the last build generated.</summary>
        public static string BuiltManifestHandTracking()
        {
            string project = System.IO.Directory.GetParent(UnityEngine.Application.dataPath).FullName;
            var sb = new StringBuilder();
            sb.AppendLine("config: " + (OVRProjectConfig.CachedProjectConfig ? OVRProjectConfig.CachedProjectConfig.handTrackingSupport.ToString() : "?"));
            foreach (var dir in new[] { System.IO.Path.Combine(project, "Library", "Bee", "Android"), System.IO.Path.Combine(project, "Temp") })
            {
                if (!System.IO.Directory.Exists(dir)) continue;
                foreach (var f in System.IO.Directory.GetFiles(dir, "AndroidManifest.xml", System.IO.SearchOption.AllDirectories))
                {
                    if (f.Contains("intermediates") && !f.Contains("merged_manifest")) continue;
                    var lines = System.Linq.Enumerable.Where(System.IO.File.ReadAllLines(f), l => l.ToLower().Contains("handtracking") || l.Contains("HAND_TRACKING"));
                    sb.AppendLine($"{f.Substring(project.Length)}  ({System.IO.File.GetLastWriteTime(f):HH:mm})");
                    foreach (var l in lines) sb.AppendLine("    " + l.Trim());
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Puts SRGroundShadow on every blob shadow (a renderer using M_BlobShadow) that belongs to a grabbable prop
        /// in the Hall and Board Room, so the shadow stays on the surface when the prop is picked up. Saves both scenes.
        /// </summary>
        public static string InstallGroundShadows()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            if (AnyDirty()) return "NOT RUN: an open scene has unsaved changes.\n" + OpenScenes();
            var sb = new StringBuilder();
            foreach (var path in new[] { "Assets/StageReady/Scenes/ConferenceHall.unity", "Assets/StageReady/Scenes/BoardRoom.unity" })
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                int added = 0, already = 0;
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var r in root.GetComponentsInChildren<UnityEngine.Renderer>(true))
                    {
                        if (!r.GetComponentInParent<Oculus.Interaction.Grabbable>(true)) continue;
                        bool blob = false;
                        foreach (var m in r.sharedMaterials) if (m && m.name.StartsWith("M_BlobShadow")) blob = true;
                        if (!blob) continue;
                        if (r.GetComponent<StageReady.SRGroundShadow>()) { already++; continue; }
                        Undo.AddComponent<StageReady.SRGroundShadow>(r.gameObject);
                        sb.AppendLine($"   + {Path(r.transform)}");
                        added++;
                    }
                if (added > 0) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); }
                sb.AppendLine($"== {scene.name}: added {added}, already had it {already}{(added > 0 ? ", saved" : "")}");
            }
            return sb.ToString();
        }

        /// <summary>
        /// How each grabbable prop is drawn and shadowed: every renderer under it (mesh, materials, shaders, shadow
        /// casting), anything named like a shadow, and the scene's lights' shadow settings. Writes StageReady.prop-shadows.txt.
        /// </summary>
        public static string PropShadowsReport()
        {
            if (EditorApplication.isPlaying) return "leave Play mode first";
            if (AnyDirty()) return "NOT RUN: an open scene has unsaved changes.\n" + OpenScenes();
            var sb = new StringBuilder();
            var pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            sb.AppendLine("pipeline: " + (pipeline ? pipeline.name : "built-in") + "  quality: " + UnityEngine.QualitySettings.names[UnityEngine.QualitySettings.GetQualityLevel()]);
            if (pipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp)
                sb.AppendLine($"URP: main light shadows={urp.supportsMainLightShadows} additional light shadows={urp.supportsAdditionalLightShadows} shadow distance={urp.shadowDistance} soft={urp.supportsSoftShadows}");
            foreach (var path in new[] { "Assets/StageReady/Scenes/ConferenceHall.unity", "Assets/StageReady/Scenes/BoardRoom.unity" })
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                sb.AppendLine("== " + scene.name);
                var all = new System.Collections.Generic.List<UnityEngine.Transform>();
                foreach (var root in scene.GetRootGameObjects()) all.AddRange(root.GetComponentsInChildren<UnityEngine.Transform>(true));
                foreach (var t in all)
                {
                    var l = t.GetComponent<UnityEngine.Light>();
                    if (l && l.enabled && t.gameObject.activeInHierarchy)
                        sb.AppendLine($"   light {t.name}: {l.type} {l.lightmapBakeType} shadows={l.shadows} intensity={l.intensity:0.##}");
                }
                foreach (var g in System.Linq.Enumerable.Distinct(System.Linq.Enumerable.Select(
                             System.Linq.Enumerable.Where(all, t => t.GetComponent<Oculus.Interaction.Grabbable>()), t => t)))
                {
                    var rb = g.GetComponent<UnityEngine.Rigidbody>();
                    sb.AppendLine($"-- {Path(g)}  pos={g.position} rb={(rb ? (rb.isKinematic ? "kinematic" : "dynamic") : "none")}");
                    foreach (var c in g.GetComponentsInChildren<UnityEngine.Transform>(true))
                    {
                        var r = c.GetComponent<UnityEngine.Renderer>();
                        string comps = string.Join(",", System.Linq.Enumerable.Select(c.GetComponents<UnityEngine.Component>(), x => x ? x.GetType().Name : "missing"));
                        if (!r && c != g && !c.name.ToLower().Contains("shadow")) continue;
                        string rinfo = "";
                        if (r)
                        {
                            var mf = c.GetComponent<UnityEngine.MeshFilter>();
                            rinfo = $" mesh={(mf && mf.sharedMesh ? mf.sharedMesh.name : "-")} cast={r.shadowCastingMode} receive={r.receiveShadows} mats=" +
                                    string.Join(" | ", System.Linq.Enumerable.Select(r.sharedMaterials, m => m ? $"{m.name} ({(m.shader ? m.shader.name : "no shader")}, queue {m.renderQueue})" : "null"));
                        }
                        sb.AppendLine($"     {c.name} local={c.localPosition} scale={c.localScale} active={c.gameObject.activeSelf} [{comps}]{rinfo}");
                    }
                }
                // anything else in the scene that looks like a fake shadow
                foreach (var t in all)
                    if (t.name.ToLower().Contains("shadow") && !t.GetComponentInParent<Oculus.Interaction.Grabbable>())
                        sb.AppendLine($"   other shadow object: {Path(t)}");
            }
            string file = System.IO.Path.Combine(System.IO.Directory.GetParent(UnityEngine.Application.dataPath).FullName, "StageReady.prop-shadows.txt");
            System.IO.File.WriteAllText(file, sb.ToString());
            return "written " + file;
        }

        /// <summary>Opens the Conference Hall and enters Play mode (for the PlayTest bridge calls), unless a scene has unsaved changes.</summary>
        public static string PlayMainMenu()
        {
            if (EditorApplication.isPlaying) return "already in Play mode";
            if (AnyDirty()) return "NOT STARTED: an open scene has unsaved changes.\n" + OpenScenes();
            EditorSceneManager.OpenScene("Assets/StageReady/Scenes/MainMenu.unity", OpenSceneMode.Single);
            EditorApplication.isPlaying = true;
            return "entering Play mode in the Main Menu";
        }

        public static string PlayHall()
        {
            if (EditorApplication.isPlaying) return "already in Play mode";
            if (AnyDirty()) return "NOT STARTED: an open scene has unsaved changes.\n" + OpenScenes();
            EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            EditorApplication.isPlaying = true;
            return "entering Play mode in the Conference Hall";
        }
    }
}
