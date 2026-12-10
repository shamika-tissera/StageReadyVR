// Stage Ready - scene report for the slide / display / interaction fixes (round 3).
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using System.Reflection;
using System.Threading.Tasks;
using Oculus.Interaction;
using Oculus.Interaction.HandGrab;
using UnityEditor.Events;

namespace StageReady.EditorTools
{
    public static class SRFixes3
    {
        const string Hall = "Assets/StageReady/Scenes/ConferenceHall.unity";
        const string Board = "Assets/StageReady/Scenes/BoardRoom.unity";
        static string P(Transform t) => t.parent ? P(t.parent) + "/" + t.name : t.name;

        static void Near(StringBuilder sb, UnityEngine.SceneManagement.Scene s, string label, Bounds box)
        {
            sb.AppendLine($"  near {label} {box.center} size {box.size}:");
            foreach (var r in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true)))
            {
                if (!r || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r.bounds.size.x > 6f || r.bounds.size.z > 6f) continue;   // floors / long walls
                if (r.bounds.Intersects(box)) sb.AppendLine($"     {P(r.transform)}  {r.bounds.center} size {r.bounds.size}");
            }
            foreach (var c in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Collider>(true)))
            {
                if (!c || !c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy) continue;
                if (c.bounds.Intersects(box) && (c.bounds.size.x > 6f || c.bounds.size.z > 6f))
                    sb.AppendLine($"     [big collider] {P(c.transform)}  {c.bounds.center} size {c.bounds.size}");
            }
        }

        public static string Buttons()
        {
            var sb = new StringBuilder();
            foreach (var path in new[] { Hall, Board })
            {
                var s = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                sb.AppendLine("== " + s.name);
                foreach (var t in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Where(x => x.name.StartsWith("SR_PokeButton")))
                {
                    sb.AppendLine($" {P(t)} pos {t.position.ToString("F3")} local {t.localPosition.ToString("F3")} rot {t.eulerAngles.ToString("F1")} scale {t.lossyScale.ToString("F3")} rect={t is RectTransform}");
                    foreach (Transform c in t)
                    {
                        sb.AppendLine($"    {c.name} pos {c.position.ToString("F3")} local {c.localPosition.ToString("F3")} comps={string.Join(",", c.GetComponents<Component>().Select(k => k.GetType().Name))}");
                        foreach (Transform cc in c) sb.AppendLine($"       {cc.name} pos {cc.position.ToString("F3")} local {cc.localPosition.ToString("F3")} comps={string.Join(",", cc.GetComponents<Component>().Select(k => k.GetType().Name))}");
                    }
                }
            }
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.buttons.txt"), sb.ToString());
            return sb.ToString();
        }

        public static string Report()
        {
            var sb = new StringBuilder();
            foreach (var path in new[] { Hall, Board })
            {
                var s = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                Physics.SyncTransforms();
                sb.AppendLine("== " + s.name);
                var all = s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MonoBehaviour>(true)).Where(m => m).ToList();
                foreach (var c in all.OfType<SlideCarousel>())
                    sb.AppendLine($"  carousel {P(c.transform)} mine={c.useMySlides} sec={c.secondsPerSlide} slides={(c.slides != null ? c.slides.Length : 0)} screens={string.Join(",", (c.screens ?? new Renderer[0]).Where(r => r).Select(r => r.name))} active={c.gameObject.activeInHierarchy}");
                // every persistent UnityEvent call into a SlideCarousel or LightingCue
                foreach (var mb in all)
                {
                    var so = new SerializedObject(mb);
                    var it = so.GetIterator();
                    while (it.NextVisible(true))
                    {
                        if (it.propertyType != SerializedPropertyType.ObjectReference || it.name != "m_Target") continue;
                        var target = it.objectReferenceValue;
                        if (!(target is SlideCarousel) && !(target is LightingCue) && !(target is StageReady.AI.BoardroomQA)) continue;
                        var call = it.propertyPath.Replace("m_Target", "m_MethodName");
                        var mp = so.FindProperty(call);
                        sb.AppendLine($"  event {P(mb.transform)} [{mb.GetType().Name}].{it.propertyPath.Split('.')[0]} -> {((Component)target).name}.{(mp != null ? mp.stringValue : "?")}");
                    }
                }
                // XRI vs ISDK on the rig
                var rig = Object.FindAnyObjectByType<OVRCameraRig>();
                if (rig)
                {
                    var xri = rig.GetComponentsInChildren<MonoBehaviour>(true).Where(m => m && m.GetType().Namespace != null && m.GetType().Namespace.StartsWith("UnityEngine.XR.Interaction")).ToList();
                    sb.AppendLine($"  rig XRI components: {xri.Count} {string.Join(",", xri.Select(m => m.GetType().Name).Distinct())}");
                }
                var xriMgr = all.Where(m => m.GetType().Name == "XRInteractionManager").ToList();
                sb.AppendLine($"  XRInteractionManager: {xriMgr.Count}");
                foreach (var t in new[] { "Locomotor", "LocomotionControllerInteractorGroup", "MicroGesturesLocomotionHandInteractorGroup" })
                    foreach (var tr in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Where(x => x.name == t))
                        sb.AppendLine($"  {P(tr)} comps={string.Join(",", tr.GetComponentsInChildren<MonoBehaviour>(true).Where(m => m).Select(m => m.GetType().Name).Distinct())}");

                if (s.name == "ConferenceHall")
                {
                    Near(sb, s, "backstage wall board", new Bounds(new Vector3(3.4f, 2.75f, -7.3f), new Vector3(1.6f, 1.0f, 0.4f)));
                    Near(sb, s, "podium far edge", new Bounds(new Vector3(4.2f, 2.42f, -1.97f), new Vector3(0.6f, 0.4f, 0.12f)));
                    if (Physics.Raycast(new Vector3(3.4f, 2.75f, -9f), Vector3.forward, out var h, 5f)) sb.AppendLine($"  wall ray hit {h.collider.name} at {h.point}");
                }
                else
                {
                    Near(sb, s, "corridor south wall", new Bounds(new Vector3(-5.0f, 1.5f, -3.6f), new Vector3(1.4f, 0.9f, 0.3f)));
                    Near(sb, s, "table presenter end", new Bounds(new Vector3(-0.47f, 0.88f, -2.3f), new Vector3(0.4f, 0.3f, 0.2f)));
                    if (Physics.Raycast(new Vector3(-5f, 1.5f, -2.8f), Vector3.back, out var h, 3f)) sb.AppendLine($"  wall ray hit {h.collider.name} at {h.point}");
                }
                // props: which ones would fall (nothing under them)
                foreach (var rb in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Rigidbody>(true)))
                {
                    if (rb.isKinematic || !rb.useGravity || rb.GetComponentInParent<OVRCameraRig>()) continue;
                    var col = rb.GetComponentInChildren<Collider>();
                    if (!col) { sb.AppendLine($"  prop {P(rb.transform)} NO COLLIDER"); continue; }
                    var b = col.bounds;
                    bool hit = Physics.Raycast(b.center, Vector3.down, out var gh, 3f, ~0, QueryTriggerInteraction.Ignore) && gh.collider != col;
                    // the ray can hit the prop's own other colliders: start just below it
                    if (!hit || gh.collider.attachedRigidbody == rb)
                        hit = Physics.Raycast(new Vector3(b.center.x, b.min.y - 0.005f, b.center.z), Vector3.down, out gh, 3f, ~0, QueryTriggerInteraction.Ignore);
                    sb.AppendLine($"  prop {P(rb.transform)} bottom {b.min.y:0.000} support {(hit ? gh.collider.name + " @" + gh.point.y.ToString("0.000") : "NONE")}");
                }
            }
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.report3.txt"), sb.ToString());
            return "written StageReady.report3.txt";
        }

        // ------------------------------------------------------------------ Meta Interaction SDK only, on every prop
        static readonly StringBuilder s_Up = new StringBuilder();
        static string UpLog => Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.isdk-upgrade.txt");
        static void U(string line) { s_Up.AppendLine(line); File.WriteAllText(UpLog, s_Up.ToString()); }

        /// <summary>
        /// Every prop uses the Meta Interaction SDK only: props that had just the old XR Interaction Toolkit grab get
        /// the SDK's Grab (or Distance Grab) building block, the old XRI grab components are removed, and the
        /// confidence monitor gets a Ray so you can change slides by pointing at the screen in front of you.
        /// Runs async (building blocks install asynchronously); progress in StageReady.isdk-upgrade.txt.
        /// </summary>
        public static string IsdkUpgrade()
        {
            s_Up.Clear();
            U("ISDK upgrade started " + System.DateTime.Now);
            RunUpgrade();
            return "started - see StageReady.isdk-upgrade.txt";
        }

        static async void RunUpgrade()
        {
            try
            {
                await Upgrade(Hall, new[] { "CueCard_2", "CueCard_3" }, new[] { "WaterBottle_Backstage" }, "ConfidenceMonitor_Screen");
                await Upgrade(Board, new[] { "WaterGlass_02", "WaterGlass_03", "WaterGlass_04" }, new string[0], null);
                U("ALL DONE");
            }
            catch (System.Exception e) { U("FAILED: " + e); }
        }

        static string Const(string name) => (string)typeof(SRInteractions).GetField(name, BindingFlags.NonPublic | BindingFlags.Static).GetRawConstantValue();

        static Task Call(string method, params object[] args) =>
            (Task)typeof(SRInteractions).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);

        static async Task Upgrade(string path, string[] grab, string[] distance, string extraRayScreen)
        {
            var s = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            U("== " + s.name);
            foreach (var n in grab) await Call("AddToProp", s, n, Const("BlockGrab"), typeof(HandGrabInteractable), "Grab Interaction");
            foreach (var n in distance) await Call("AddToProp", s, n, Const("BlockDistanceGrab"), typeof(DistanceHandGrabInteractable), "Distance Grab");

            // remove the XR Interaction Toolkit grab parts from every prop that now has the SDK
            int removed = 0;
            foreach (var g in s.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Grabbable>(true)).Select(gr => gr.GetComponentInParent<Rigidbody>()).Where(rb => rb).Distinct())
            {
                foreach (var mb in g.GetComponents<MonoBehaviour>())
                {
                    if (!mb) continue;
                    var ns = mb.GetType().Namespace ?? "";
                    if (!ns.StartsWith("UnityEngine.XR.Interaction")) continue;
                    U($"  {P(g.transform)}: removed {mb.GetType().Name}");
                    Object.DestroyImmediate(mb);
                    removed++;
                }
            }
            U($"  removed {removed} XRI components");

            if (extraRayScreen != null)
            {
                var screen = s.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == extraRayScreen);
                var carousel = s.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<SlideCarousel>(true)).FirstOrDefault();
                if (screen && carousel && !screen.GetComponentInChildren<RayInteractable>(true))
                {
                    if (!screen.GetComponent<Collider>())
                    {
                        var mf = screen.GetComponent<MeshFilter>();
                        var b = mf && mf.sharedMesh ? mf.sharedMesh.bounds : new Bounds(Vector3.zero, Vector3.one);
                        var bc = screen.gameObject.AddComponent<BoxCollider>();
                        bc.center = b.center;
                        bc.size = new Vector3(b.size.x, b.size.y, Mathf.Max(b.size.z, 0.02f));
                        bc.isTrigger = true;
                    }
                    await Call("InstallBlock", Const("BlockRay"), screen.gameObject);
                    var ray = screen.GetComponentInChildren<RayInteractable>(true);
                    if (ray)
                    {
                        var w = (InteractableUnityEventWrapper)typeof(SRInteractions).GetMethod("Wrap", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { ray });
                        UnityEventTools.AddPersistentListener(w.WhenSelect, carousel.Next);
                        EditorUtility.SetDirty(w);
                        U($"  Ray Interaction on {screen.name} -> {carousel.name}.Next");
                    }
                    else U("  WARNING: no RayInteractable on " + screen.name);
                }
                else U($"  ray screen: {(screen ? "already has a ray" : "not found")}");
            }
            EditorSceneManager.MarkSceneDirty(s);
            EditorSceneManager.SaveScene(s);
            U("  saved " + s.name);
        }

        /// <summary>Play mode: pictures of the guide board, the presenter display and the stage wing in the open scene.</summary>
        public static string PlayTestShots()
        {
            var name = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            var views = name == "BoardRoom"
                ? new[]
                {
                    new SRScreenshots.View("Disp_Board_Presenter", new Vector3(0f, 1.62f, -3.55f), new Vector3(0f, 0.95f, -1.98f), 48f),
                    new SRScreenshots.View("Disp_Board_PresenterWide", new Vector3(0f, 1.62f, -3.55f), new Vector3(0f, 1.15f, 0f), 85f),
                    new SRScreenshots.View("Disp_Board_Guide", new Vector3(-5.0f, 1.62f, -2.1f), new Vector3(-5.0f, 1.5f, -3.7f), 62f),
                    new SRScreenshots.View("Disp_Board_Start", new Vector3(-6.6f, 1.62f, -2.8f), new Vector3(-3.2f, 1.4f, -2.8f), 90f),
                }
                : new[]
                {
                    new SRScreenshots.View("Disp_Hall_Presenter", new Vector3(4.2f, 2.75f, -2.85f), new Vector3(4.1f, 2.42f, -1.96f), 48f),
                    new SRScreenshots.View("Disp_Hall_PresenterWide", new Vector3(4.2f, 2.75f, -2.85f), new Vector3(3.0f, 2.0f, 6f), 90f),
                    new SRScreenshots.View("Disp_Hall_Guide", new Vector3(3.7f, 2.7f, -9.1f), new Vector3(3.7f, 2.6f, -7.15f), 62f),
                    new SRScreenshots.View("Disp_Hall_Start", new Vector3(2f, 2.75f, -10.3f), new Vector3(10.3f, 2.4f, -7f), 90f),
                    new SRScreenshots.View("Disp_Hall_Wing", new Vector3(10.2f, 2.8f, -6.2f), new Vector3(12.2f, 1.1f, -3.5f), 80f),
                };
            return SRScreenshots.Capture(views, 960, 540);
        }

        public static string PlayTestDisplayInfo()
        {
            var sb = new StringBuilder();
            foreach (var n in new[] { "SR_GuideBoard", "SR_PresenterDisplay", "QaMount", "AudienceAI_HUD", "BoardAI_HUD" })
            {
                var g = GameObject.Find(n);
                sb.AppendLine(g ? $"{n}: pos {g.transform.position.ToString("F3")} fwd {g.transform.forward.ToString("F2")} active {g.activeInHierarchy} parent {(g.transform.parent ? g.transform.parent.name : "-")}" : n + ": not found");
            }
            if (Physics.Raycast(new Vector3(3.7f, 2.6f, -9.0f), Vector3.forward, out var h, 6f, ~0, QueryTriggerInteraction.Ignore))
                sb.AppendLine($"hall wall ray: {P(h.collider.transform)} at {h.point.ToString("F3")} normal {h.normal.ToString("F2")}");
            foreach (var c in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
                if ((c.transform.position - new Vector3(4.2f, 2.5f, -2.4f)).magnitude < 1.5f) sb.AppendLine($"  canvas near podium: {P(c.transform)} {c.transform.position.ToString("F2")}");
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
                if ((r.bounds.center - new Vector3(3.5f, 2.4f, -2.5f)).magnitude < 0.7f && r.bounds.size.x < 3f) sb.AppendLine($"  renderer: {P(r.transform)} {r.bounds.center.ToString("F2")} {r.bounds.size.ToString("F2")} mat {(r.sharedMaterial ? r.sharedMaterial.name : "-")}");
            var box = new Bounds(new Vector3(3.55f, 2.45f, -2.4f), new Vector3(0.5f, 0.5f, 0.5f));
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
                if (r.bounds.Intersects(box) && r.bounds.size.x < 3f) sb.AppendLine($"  near podium left: {P(r.transform)} {r.bounds.center.ToString("F2")} mat {(r.sharedMaterial ? r.sharedMaterial.name : "-")}");
            return sb.ToString();
        }

        public static string RayBlocks()
        {
            var sb = new StringBuilder();
            foreach (var path in new[] { Hall, Board })
            {
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                sb.AppendLine("== " + path);
                sb.Append(PlayTestRayBlocks());
            }
            return sb.ToString();
        }

        public static string PlayTestRayBlocks()
        {
            var sb = new StringBuilder();
            foreach (var ri in Object.FindObjectsByType<RayInteractable>(FindObjectsInactive.Include))
            {
                var root = ri.transform.parent ? ri.transform.parent : ri.transform;
                sb.AppendLine($"{P(root)}  lossy {root.lossyScale.ToString("F2")}");
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    var r = t.GetComponent<Renderer>();
                    sb.AppendLine($"   {t.name} active={t.gameObject.activeInHierarchy} pos {t.position.ToString("F2")} lossy {t.lossyScale.ToString("F2")} {(r ? "renderer " + r.GetType().Name + " mat " + (r.sharedMaterial ? r.sharedMaterial.name + "/" + r.sharedMaterial.shader.name : "-") + " bounds " + r.bounds.size.ToString("F2") : "")}");
                }
            }
            return sb.ToString();
        }

        /// <summary>The SDK's ray block brings a red debug quad: hide every one of them (the screen itself is the target).</summary>
        public static string HideDebugVisuals()
        {
            var sb = new StringBuilder();
            foreach (var path in new[] { Hall, Board })
            {
                var s = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                int n = 0;
                foreach (var t in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)))
                    if ((t.name == "InteractableDebugVisual" || t.name == "DebugVisuals") && t.gameObject.activeSelf) { t.gameObject.SetActive(false); n++; sb.AppendLine("  hid " + P(t)); }
                EditorSceneManager.MarkSceneDirty(s);
                EditorSceneManager.SaveScene(s);
                sb.AppendLine($"{s.name}: hid {n}");
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ why rays / pokes don't hit
        static string Refs(Object o, int depth)
        {
            var sb = new StringBuilder();
            var so = new SerializedObject(o);
            var it = so.GetIterator();
            bool enter = true;
            while (it.NextVisible(enter))
            {
                enter = false;
                if (it.propertyType == SerializedPropertyType.ObjectReference)
                {
                    var r = it.objectReferenceValue;
                    string where = r is Component c ? P(c.transform) + $" [{c.GetType().Name}]" + (c is Behaviour b ? $" enabled={b.enabled}" : "") + (c is Collider col ? $" enabled={col.enabled} trigger={col.isTrigger} active={col.gameObject.activeInHierarchy} bounds={col.bounds.size.ToString("F2")}" : "") + $" goActive={c.gameObject.activeInHierarchy}" : (r ? r.name : "null");
                    sb.AppendLine($"{new string(' ', depth * 3)}{it.propertyPath} -> {where}");
                    if (depth < 2 && r is MonoBehaviour mb && !(r is Transform)) sb.Append(Refs(mb, depth + 1));
                }
                else if (it.propertyType == SerializedPropertyType.Vector3 || it.propertyType == SerializedPropertyType.Enum || it.propertyType == SerializedPropertyType.Boolean || it.propertyType == SerializedPropertyType.Float)
                    sb.AppendLine($"{new string(' ', depth * 3)}{it.propertyPath} = {(it.propertyType == SerializedPropertyType.Vector3 ? it.vector3Value.ToString("F3") : it.propertyType == SerializedPropertyType.Enum ? (it.enumValueIndex >= 0 && it.enumValueIndex < it.enumDisplayNames.Length ? it.enumDisplayNames[it.enumValueIndex] : it.enumValueIndex.ToString()) : it.propertyType == SerializedPropertyType.Boolean ? it.boolValue.ToString() : it.floatValue.ToString("0.###"))}");
            }
            return sb.ToString();
        }

        /// <summary>Edit mode: what every ray / poke interactable is wired to (surfaces, colliders), both scenes.</summary>
        public static string IsdkDump()
        {
            var sb = new StringBuilder();
            foreach (var path in new[] { Hall, Board })
            {
                var s = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                sb.AppendLine("== " + s.name);
                var seen = new System.Collections.Generic.HashSet<string>();
                foreach (var mb in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MonoBehaviour>(true)))
                {
                    if (mb && mb.GetComponentInParent<OVRCameraRig>(true) == null && mb.transform.root.name.Contains("Camera Rig") == false && (mb is RayInteractor || mb is PokeInteractor))
                    { }
                    if (mb && (mb is RayInteractor || mb is PokeInteractor) && P(mb.transform).Contains("Right") && seen.Add(mb.GetType().Name + P(mb.transform)))
                    {
                        sb.AppendLine($"-- RIG {P(mb.transform)} [{mb.GetType().Name}] enabled={mb.enabled}");
                        sb.Append(Refs(mb, 1));
                        continue;
                    }
                    if (!(mb is RayInteractable) && !(mb is PokeInteractable)) continue;
                    string n = P(mb.transform);
                    if (n.Contains("Person_") || n.Contains("Asker")) continue;   // people: same template
                    sb.AppendLine($"-- {n} [{mb.GetType().Name}] enabled={mb.enabled} active={mb.gameObject.activeInHierarchy}");
                    sb.Append(Refs(mb, 1));
                }
            }
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.isdk-dump.txt"), sb.ToString());
            return "written StageReady.isdk-dump.txt";
        }

        /// <summary>Play mode: cast a ray from your eyes at every ray target, and test every poke surface, with the SDK's own surface code.</summary>
        public static string PlayTestIsdk()
        {
            var sb = new StringBuilder();
            var cam = new GameObject("~eye").transform;
            cam.position = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "BoardRoom" ? new Vector3(0f, 1.6f, -3.5f) : new Vector3(4.2f, 2.7f, -2.85f);
            sb.AppendLine("eye " + cam.position);
            foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude))
            {
                if (!(mb is RayInteractable) && !(mb is PokeInteractable)) continue;
                string n = P(mb.transform);
                if (n.Contains("Person_")) continue;
                var view = mb as IInteractableView;
                sb.Append($"{n} [{mb.GetType().Name}] state={(view != null ? view.State.ToString() : "?")}");
                var surfProp = mb.GetType().GetProperty(mb is RayInteractable ? "Surface" : "SurfacePatch");
                var surf = surfProp != null ? surfProp.GetValue(mb) : null;
                sb.Append($" surface={(surf is Component sc ? P(sc.transform) + "[" + sc.GetType().Name + "]" : surf == null ? "NULL" : surf.GetType().Name)}");
                var rend = mb.GetComponentInParent<Renderer>();
                Vector3 target = rend ? rend.bounds.center : mb.transform.position;
                if (surf != null && cam)
                {
                    var ray = new Ray(cam.position, (target - cam.position).normalized);
                    var m = surf.GetType().GetMethods().FirstOrDefault(x => x.Name == "Raycast" && x.GetParameters().Length == 3);
                    if (m != null)
                    {
                        var args = new object[] { ray, null, 0f };
                        bool hit = (bool)m.Invoke(surf, args);
                        sb.Append($" rayFromEyes hit={hit}");
                        if (hit) { var h = args[1]; var pt = h.GetType().GetProperty("Point")?.GetValue(h) ?? h.GetType().GetField("Point")?.GetValue(h); var dist = h.GetType().GetProperty("Distance")?.GetValue(h) ?? h.GetType().GetField("Distance")?.GetValue(h); sb.Append($" at {pt} dist {dist}"); }
                        // and from straight in front of the surface
                        var fwd = mb.transform.forward;
                        var ray2 = new Ray(target - fwd * 1.0f, fwd);
                        args = new object[] { ray2, null, 0f };
                        sb.Append($" front(-fwd) hit={(bool)m.Invoke(surf, args)}");
                        args = new object[] { new Ray(target + fwd * 1.0f, -fwd), null, 0f };
                        sb.Append($" back(+fwd) hit={(bool)m.Invoke(surf, args)}");
                    }
                    else sb.Append(" (no Raycast method)");
                }
                sb.AppendLine();
            }
            Object.DestroyImmediate(cam.gameObject);
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.isdk-play.txt"), sb.ToString());
            return sb.ToString();
        }

        public static string CopyIsdkSources()
        {
            string root = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library", "PackageCache");
            string dst = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "isdk_src");
            Directory.CreateDirectory(dst);
            var names = new[] { "RayInteractor.cs", "RayInteractable.cs", "Interactor.cs", "PokeInteractor.cs", "PokeInteractable.cs", "ColliderSurface.cs", "PlaneSurface.cs", "ClippedPlaneSurface.cs", "BestHoverInteractorGroup.cs", "InteractorGroup.cs", "Interactable.cs", "ControllerSelector.cs", "HandGrabInteractable.cs", "Grabbable.cs" };
            var sb = new StringBuilder();
            foreach (var d in Directory.GetDirectories(root, "com.meta.xr.sdk.interaction*"))
                foreach (var f in Directory.GetFiles(d, "*.cs", SearchOption.AllDirectories))
                    if (names.Contains(Path.GetFileName(f))) { File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true); sb.AppendLine(f); }
            return sb.ToString();
        }

        public static string PlayTestGroups()
        {
            var sb = new StringBuilder();
            foreach (var g in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
            {
                if (!g || !g.GetType().Name.Contains("InteractorGroup") || !P(g.transform).Contains("Right")) continue;
                sb.AppendLine($"{P(g.transform)} [{g.GetType().Name}] active={g.isActiveAndEnabled}");
                var so = new SerializedObject(g);
                var list = so.FindProperty("_interactors");
                if (list != null) for (int i = 0; i < list.arraySize; i++) { var r = list.GetArrayElementAtIndex(i).objectReferenceValue as Component; sb.AppendLine($"   [{i}] {(r ? r.name + " (" + r.GetType().Name + ")" : "null")}"); }
                var cmp = so.FindProperty("_interactorCandidateComparer");
                if (cmp != null) sb.AppendLine("   comparer: " + (cmp.objectReferenceValue ? cmp.objectReferenceValue.GetType().Name : "none"));
            }
            return sb.ToString();
        }

        public static string HeldDump()
        {
            var sb = new StringBuilder();
            foreach (var path in new[] { Hall, Board })
            {
                var s = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                sb.AppendLine("== " + s.name);
                foreach (var mb in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MonoBehaviour>(true)))
                {
                    if (!mb) continue;
                    var n = mb.GetType().Name;
                    if (n != "HeldDeviceInput" && n != "LaserPointer" && n != "Grabbable" && n != "GrabInteractable" && n != "HandGrabInteractable" && n != "DistanceGrabInteractable" && n != "DistanceHandGrabInteractable") continue;
                    if (!(P(mb.transform).Contains("Clicker") || P(mb.transform).Contains("Laser"))) continue;
                    sb.AppendLine($"-- {P(mb.transform)} [{n}] enabled={mb.enabled}");
                    sb.Append(Refs(mb, 1));
                    var so = new SerializedObject(mb);
                    foreach (var ev in new[] { "onPrimaryDown", "onPrimaryUp", "onSecondary" })
                    {
                        var p = so.FindProperty(ev + ".m_PersistentCalls.m_Calls");
                        if (p == null) continue;
                        for (int i = 0; i < p.arraySize; i++)
                        {
                            var c = p.GetArrayElementAtIndex(i);
                            var t = c.FindPropertyRelative("m_Target").objectReferenceValue;
                            sb.AppendLine($"   {ev}[{i}] -> {(t ? t.name + "." : "null.")}{c.FindPropertyRelative("m_MethodName").stringValue}");
                        }
                    }
                }
            }
            return sb.ToString();
        }

        public static string PlayTestSelectors()
        {
            var sb = new StringBuilder();
            foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
            {
                if (!mb || !P(mb.transform).Contains("Right") || !P(mb.transform).Contains("Interactors/")) continue;
                if (mb.GetType().Name != "ControllerSelector" && mb.GetType().Name != "ControllerPointerPose") continue;
                sb.AppendLine($"{P(mb.transform).Replace("[BuildingBlock] Camera Rig/[BuildingBlock] OVRComprehensiveInteractionRig/ComprehensiveInteractorsRight/Interactors/", "")} [{mb.GetType().Name}]");
                sb.Append(Refs(mb, 1));
            }
            var poke = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include).Where(t => t.name == "PokeLocation" || t.name == "ControllerPointerPose");
            foreach (var t in poke) sb.AppendLine($"{P(t)} local {t.localPosition.ToString("F3")} parent {t.parent.name}");
            return sb.ToString();
        }

        /// <summary>The podium / table buttons also take the ray (point + trigger), like the menu buttons do.</summary>
        public static string ButtonRays()
        {
            s_Up.Clear();
            U("Button rays started " + System.DateTime.Now);
            RunButtonRays();
            return "started - see StageReady.isdk-upgrade.txt";
        }

        static async void RunButtonRays()
        {
            try
            {
                foreach (var path in new[] { Hall, Board })
                {
                    var s = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                    U("== " + s.name);
                    foreach (var b in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Where(t => t.name.StartsWith("SR_PokeButton")).ToList())
                    {
                        if (b.GetComponentInChildren<RayInteractable>(true)) { U($"  {b.name}: has a ray already"); continue; }
                        var poke = b.GetComponentInChildren<PokeInteractable>(true);
                        var pokeW = poke ? poke.GetComponent<InteractableUnityEventWrapper>() : null;
                        if (!pokeW) { U($"  {b.name}: no poke wrapper"); continue; }
                        var bc = b.GetComponent<BoxCollider>();
                        if (!bc) bc = b.gameObject.AddComponent<BoxCollider>();
                        bc.isTrigger = true;
                        bc.center = new Vector3(0f, 0f, -0.006f);
                        bc.size = new Vector3(0.14f, 0.10f, 0.03f);
                        await Call("InstallBlock", Const("BlockRay"), b.gameObject);
                        var ray = b.GetComponentInChildren<RayInteractable>(true);
                        if (!ray) { U($"  WARNING {b.name}: no RayInteractable"); continue; }
                        var w = (InteractableUnityEventWrapper)typeof(SRInteractions).GetMethod("Wrap", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { ray });
                        var from = new SerializedObject(pokeW);
                        var to = new SerializedObject(w);
                        int copied = 0;
                        foreach (var f in new[] { "_whenSelect", "_whenUnselect", "_whenHover", "_whenUnhover" })
                        {
                            var src = from.FindProperty(f);
                            if (src == null) continue;
                            to.CopyFromSerializedProperty(src);
                            copied++;
                        }
                        to.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(w);
                        // hide the block's red debug quad
                        foreach (var t in b.GetComponentsInChildren<Transform>(true))
                            if (t.name == "DebugVisuals" || t.name == "InteractableDebugVisual") t.gameObject.SetActive(false);
                        U($"  {b.name}: ray added, {copied} events copied from the poke ({w.WhenSelect.GetPersistentEventCount()} on select)");
                    }
                    EditorSceneManager.MarkSceneDirty(s);
                    EditorSceneManager.SaveScene(s);
                    U("  saved " + s.name);
                }
                U("ALL DONE");
            }
            catch (System.Exception e) { U("FAILED: " + e); }
        }
    }
}
