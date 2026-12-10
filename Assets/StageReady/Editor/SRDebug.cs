using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRDebug
    {
        static string P(Transform t) => t.parent ? P(t.parent) + "/" + t.name : t.name;

        static readonly string[] Scenes = { "Assets/StageReady/Scenes/MainMenu.unity", "Assets/StageReady/Scenes/BoardRoom.unity", "Assets/StageReady/Scenes/ConferenceHall.unity" };

        /// <summary>Hides the placeholder visuals Meta's Poke / Ray templates add (we draw our own buttons and the slides).</summary>
        public static string Cleanup()
        {
            var sb = new StringBuilder();
            foreach (var path in Scenes)
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                int hidden = 0, labels = 0;
                foreach (var t in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList())
                {
                    if (!t.parent) continue;
                    string parent = t.parent.name;
                    bool rayDebug = t.name == "DebugVisuals" && parent.Contains("ISDK_RayInteraction");
                    bool pokeVis = t.name == "Visuals" && parent.Contains("ISDK_PokeInteraction") && t.parent.parent && (t.parent.parent.name.StartsWith("Button_") || t.parent.parent.name == "SR_PokeButton");
                    if ((rayDebug || pokeVis) && t.gameObject.activeSelf) { t.gameObject.SetActive(false); hidden++; }
                    if (t.name == "Label" && t.parent.name == "Cap" && t.parent.parent && t.parent.parent.name.StartsWith("Button_"))
                    {
                        var tmp = t.GetComponent<TMPro.TextMeshPro>();
                        if (tmp && tmp.fontSize < 0.18f) { tmp.fontSize = 0.2f; EditorUtility.SetDirty(tmp); labels++; }
                    }
                }
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                sb.AppendLine($"{path}: hid {hidden} template visuals, enlarged {labels} labels");
            }
            return sb.ToString();
        }

        static string OutDir => System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName, "Claude outputs", "snapshots");

        static void Snap(string file, Vector3 pos, Vector3 lookAt, float fov = 60f)
        {
            System.IO.Directory.CreateDirectory(OutDir);
            var go = new GameObject("SnapCam") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = fov; cam.nearClipPlane = 0.02f; cam.farClipPlane = 500f;
            var main = Object.FindAnyObjectByType<OVRCameraRig>()?.transform.Find("TrackingSpace/CenterEyeAnchor")?.GetComponent<Camera>();
            if (main) { cam.clearFlags = main.clearFlags; cam.backgroundColor = main.backgroundColor; }
            go.transform.position = pos;
            go.transform.rotation = Quaternion.LookRotation(lookAt - pos, Vector3.up);
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            RenderTexture.active = null;
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(OutDir, file), tex.EncodeToPNG());
            cam.targetTexture = null;
            Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); Object.DestroyImmediate(go);
        }

        static Transform Find(UnityEngine.SceneManagement.Scene s, string name) =>
            s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == name);

        /// <summary>Renders the main menu, both pause menus, poke buttons and slide screens to Claude outputs/snapshots.</summary>
        public static string Snapshots()
        {
            var sb = new StringBuilder();
            var mm = EditorSceneManager.OpenScene(Scenes[0], OpenSceneMode.Single);
            var menu = Find(mm, "SR_MainMenu");
            Snap("mainmenu.png", menu.position - menu.forward * 0.75f + Vector3.up * 0.12f, menu.position, 70f);
            Snap("mainmenu_wide.png", menu.position - menu.forward * 2.2f + Vector3.up * 0.4f, menu.position + Vector3.up * 0.6f, 75f);
            foreach (var (path, key) in new[] { (Scenes[1], "board"), (Scenes[2], "hall") })
            {
                var sc = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                var m = Object.FindAnyObjectByType<StageReady.SRMenu>(FindObjectsInactive.Include);
                if (m && m.panel)
                {
                    var rig = Object.FindAnyObjectByType<OVRCameraRig>();
                    Vector3 eye = rig.transform.position + Vector3.up * 1.6f;
                    Vector3 fwd = rig.transform.forward; fwd.y = 0; fwd.Normalize();
                    m.transform.SetPositionAndRotation(eye + fwd * m.distance + Vector3.up * m.heightOffset, Quaternion.LookRotation(fwd));
                    m.panel.SetActive(true);
                    Snap($"{key}_pausemenu.png", eye, m.transform.position, 70f);
                    m.panel.SetActive(false);
                }
                var poke = Find(sc, "SR_PokeButton");
                if (poke) Snap($"{key}_pokebutton.png", poke.position - poke.forward * 0.45f + Vector3.up * 0.15f, poke.position, 50f);
                var screen = Object.FindAnyObjectByType<StageReady.SlideCarousel>();
                if (screen) Snap($"{key}_screen.png", screen.transform.position - screen.transform.forward * (key == "hall" ? 14f : 4f) - Vector3.up * (key == "hall" ? 3f : 0.3f), screen.transform.position, 60f);
                sb.AppendLine("snapped " + key);
            }
            return "Saved to " + OutDir + "\n" + sb;
        }

        /// <summary>Main menu: dark studio background instead of the default sky colour.</summary>
        public static string FixMenuCamera()
        {
            var scene = EditorSceneManager.OpenScene(Scenes[0], OpenSceneMode.Single);
            var cam = Object.FindAnyObjectByType<OVRCameraRig>()?.transform.Find("TrackingSpace/CenterEyeAnchor")?.GetComponent<Camera>();
            if (!cam) return "no camera";
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.02f, 0.025f, 0.04f);
            EditorUtility.SetDirty(cam);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return "Main menu camera: " + cam.name + " solid dark background";
        }

        /// <summary>Play mode: snaps the slide screen and reports what it shows (bridge runs this while playing).</summary>
        public static string PlayTestSnapScreen()
        {
            var c = Object.FindAnyObjectByType<StageReady.SlideCarousel>();
            if (!c) return "no SlideCarousel";
            var t = c.transform;
            bool hall = c.name.Contains("LED");
            Snap("play_screen.png", t.position - t.forward * (hall ? 12f : 3.5f) - Vector3.up * (hall ? 2.5f : 0.2f), t.position, 55f);
            c.Next();
            return $"{c.name}: {c.Count} slides, custom={StageReady.SlideLibrary.HasCustom}, status='{StageReady.SlideLibrary.Status}'";
        }

        static string Desc(Transform t, int depth, int maxDepth)
        {
            var sb = new StringBuilder();
            sb.Append(new string(' ', depth * 2)).Append(t.name);
            var mf = t.GetComponent<MeshFilter>();
            if (mf && mf.sharedMesh) sb.Append($" [mesh {mf.sharedMesh.vertexCount}v bounds c={mf.sharedMesh.bounds.center} s={mf.sharedMesh.bounds.size}]");
            var smr = t.GetComponent<SkinnedMeshRenderer>();
            if (smr) sb.Append($" [skinned {smr.sharedMesh?.vertexCount}v blendshapes={smr.sharedMesh?.blendShapeCount} bones={smr.bones.Length}]");
            sb.Append($" lpos={t.localPosition} lrot={t.localEulerAngles} comps={string.Join(",", t.GetComponents<Component>().Select(c => c ? c.GetType().Name : "null").Where(n => n != "Transform"))}\n");
            if (depth < maxDepth) foreach (Transform c in t) sb.Append(Desc(c, depth + 1, maxDepth));
            return sb.ToString();
        }

        public static string ProbePeople()
        {
            var sb = new StringBuilder();
            var fbx = AssetDatabase.FindAssets("t:GameObject Business_Male_01").Select(AssetDatabase.GUIDToAssetPath).FirstOrDefault(p => p.EndsWith(".fbx"));
            var go = fbx != null ? AssetDatabase.LoadAssetAtPath<GameObject>(fbx) : null;
            if (go)
            {
                var names = go.GetComponentsInChildren<Transform>(true).Select(t => t.name).ToList();
                sb.AppendLine($"FBX {fbx}: {names.Count} transforms");
                sb.AppendLine("  face bones: " + string.Join(", ", names.Where(n => n.Contains("Jaw") || n.Contains("Lip") || n.Contains("Mouth") || n.Contains("Eye") || n.Contains("Tongue") || n.Contains("Brow") || n.Contains("Cheek") || n.StartsWith("Bip01 M"))));
                foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    sb.AppendLine($"  smr {smr.name}: {smr.sharedMesh?.vertexCount}v blendshapes={smr.sharedMesh?.blendShapeCount}" +
                        (smr.sharedMesh && smr.sharedMesh.blendShapeCount > 0 ? " e.g. " + string.Join(",", Enumerable.Range(0, Mathf.Min(12, smr.sharedMesh.blendShapeCount)).Select(i => smr.sharedMesh.GetBlendShapeName(i))) : ""));
            }
            var hall = EditorSceneManager.OpenScene(Scenes[2], OpenSceneMode.Single);
            var aud = Find(hall, "Audience_Seated");
            if (aud)
            {
                sb.AppendLine($"Hall audience: {aud.childCount} people; comps on group: {string.Join(",", aud.GetComponents<Component>().Select(c => c.GetType().Name))}; parent={aud.parent?.name} world={aud.position}");
                for (int i = 0; i < Mathf.Min(3, aud.childCount); i++) sb.Append(Desc(aud.GetChild(i), 1, 3));
                sb.AppendLine("  rows/names: " + string.Join(" ", Enumerable.Range(0, aud.childCount).Where(i => i % 12 == 0).Select(i => aud.GetChild(i).name + "@" + aud.GetChild(i).position.ToString("F1"))));
            }
            var spot = Find(hall, "PodiumSpeakerSpot");
            if (spot) sb.AppendLine("PodiumSpeakerSpot " + spot.position);
            var led = Object.FindAnyObjectByType<StageReady.SlideCarousel>();
            if (led) sb.AppendLine("LED " + led.transform.position);
            var board = EditorSceneManager.OpenScene(Scenes[1], OpenSceneMode.Single);
            var bm = Find(board, "BoardMembers_Seated");
            if (bm)
            {
                sb.AppendLine($"Board: {bm.childCount} members; comps: {string.Join(",", bm.GetComponents<Component>().Select(c => c.GetType().Name))}");
                for (int i = 0; i < bm.childCount; i++) sb.Append(Desc(bm.GetChild(i), 1, i < 2 ? 3 : 1));
            }
            return sb.ToString();
        }

        static Transform Bone(Transform root, string n) => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);

        /// <summary>Edit mode: the rigged board and the hall audience from the speaker's position, plus face close-ups.</summary>
        public static string SnapPeople()
        {
            var board = EditorSceneManager.OpenScene(Scenes[1], OpenSceneMode.Single);
            Snap("board_people.png", new Vector3(0f, 1.65f, -3.4f), new Vector3(0f, 1.05f, 0.6f), 62f);
            var m1 = Find(board, "BoardMember_01");
            var h1 = m1 ? Bone(m1, "Bip01 Head") : null;
            if (h1) Snap("board_face.png", h1.position + m1.forward * 0.55f + Vector3.up * 0.02f, h1.position, 40f);
            var hall = EditorSceneManager.OpenScene(Scenes[2], OpenSceneMode.Single);
            var spot = Find(hall, "PodiumSpeakerSpot");
            Vector3 eye = (spot ? spot.position : new Vector3(4.2f, 1.1f, -2.85f)) + Vector3.up * 1.6f;
            Snap("hall_audience.png", eye, new Vector3(0f, 1.2f, 6f), 70f);
            var asker = Object.FindAnyObjectByType<StageReady.AI.AudienceAsker>();
            var h = asker ? Bone(asker.transform, "Bip01 Head") : null;
            if (h) Snap("hall_asker_face.png", h.position + asker.transform.forward * 0.6f + Vector3.up * 0.03f, h.position, 40f);
            return "ok";
        }

        /// <summary>Play mode: wide shot of raised hands from the podium + close-up of the first asker.</summary>
        public static string PlayTestSnapAskers()
        {
            var qa = StageReady.AI.AudienceQA.Instance;
            var spot = GameObject.Find("PodiumSpeakerSpot");
            Vector3 eye = (spot ? spot.transform.position : new Vector3(4.2f, 1.1f, -2.85f)) + Vector3.up * 1.6f;
            Snap("play_hands.png", eye, new Vector3(0f, 1.4f, 5f), 62f);
            var asker = Object.FindObjectsByType<StageReady.AI.AudienceAsker>(FindObjectsInactive.Exclude).OrderByDescending(a => a.HandUp).ThenByDescending(a => a.face && a.face.IsSpeaking).FirstOrDefault();
            string info = "";
            if (asker)
            {
                var h = Bone(asker.transform, "Bip01 Head");
                Snap("play_asker.png", h.position + asker.transform.forward * 1.3f + Vector3.up * 0.25f, h.position - Vector3.up * 0.15f, 50f);
                Snap("play_asker_face.png", h.position + asker.transform.forward * 0.5f + Vector3.up * 0.02f, h.position, 40f);
                info = $"{asker.displayName} handUp={asker.HandUp} speaking={(asker.face ? asker.face.IsSpeaking : false)}";
            }
            return $"qa={(qa ? "yes" : "no")} mood={(StageReady.AudienceMood.Main ? StageReady.AudienceMood.Main.Engagement.ToString("0.00") : "-")} {info}";
        }

        /// <summary>Play mode: one asker's face with the mouth closed, then fully open (checks the jaw rig).</summary>
        public static string PlayTestMouth()
        {
            var asker = Object.FindObjectsByType<StageReady.AI.AudienceAsker>(FindObjectsInactive.Exclude).OrderBy(a => a.displayName).FirstOrDefault();
            if (!asker || !asker.face) return "no asker";
            var h = Bone(asker.transform, "Bip01 Head");
            Vector3 cam = h.position + asker.transform.forward * 0.42f + Vector3.up * 0.03f, at = h.position + Vector3.up * 0.02f;
            asker.face.Preview(0f, 0f); Snap("mouth_closed.png", cam, at, 32f);
            asker.face.Preview(0.6f, 0f); Snap("mouth_mid.png", cam, at, 32f);
            asker.face.Preview(1f, 0f); Snap("mouth_open.png", cam, at, 32f);
            return "mouth snaps of " + asker.displayName;
        }

        /// <summary>Play mode: hold every asker's mouth at 'open' (call PlayTestMouthOpen, then PlayTestMouthSnap a moment later).</summary>
        static void HoldMouths(float open)
        {
            foreach (var f in Object.FindObjectsByType<StageReady.SRFace>(FindObjectsInactive.Exclude)) f.debugOpen = open;
        }
        public static string PlayTestMouthOpen() { HoldMouths(1f); return "mouths open"; }
        public static string PlayTestMouthClose() { HoldMouths(0f); return "mouths closed"; }
        public static string PlayTestMouthRelease() { HoldMouths(-1f); return "mouths released"; }
        public static string PlayTestMouthSnap()
        {
            var asker = Object.FindObjectsByType<StageReady.AI.AudienceAsker>(FindObjectsInactive.Exclude).OrderBy(a => a.displayName).FirstOrDefault();
            if (!asker) return "no asker";
            var h = Bone(asker.transform, "Bip01 Head");
            string file = asker.face && asker.face.debugOpen > 0.5f ? "mouth_open.png" : "mouth_closed.png";
            Snap(file, h.position + asker.transform.forward * 0.42f + Vector3.up * 0.03f, h.position + Vector3.up * 0.02f, 32f);
            return file + " of " + asker.displayName;
        }

        /// <summary>Edit mode: gentler jaw on every face in both rooms (less of the mouth interior shows).</summary>
        public static string TuneFaces()
        {
            var sb = new StringBuilder();
            foreach (var path in new[] { Scenes[1], Scenes[2] })
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                int n = 0;
                foreach (var f in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<StageReady.SRFace>(true)))
                { f.maxJaw = 8f; f.debugOpen = -1f; EditorUtility.SetDirty(f); n++; }
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                sb.AppendLine($"{path}: {n} faces");
            }
            return sb.ToString();
        }

        public static string PlayTestExit() { EditorApplication.isPlaying = false; return "leaving play mode"; }

        /// <summary>Lists every renderer under the menu buttons with its world size.</summary>
        public static string MenuRenderers()
        {
            var sb = new StringBuilder();
            var scene = EditorSceneManager.GetActiveScene();
            foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true)))
            {
                if (!P(r.transform).Contains("Button_")) continue;
                sb.AppendLine($"{P(r.transform)} [{r.GetType().Name}] size={r.bounds.size} mat={(r.sharedMaterial ? r.sharedMaterial.name : "-")} active={r.gameObject.activeInHierarchy}");
            }
            foreach (var rt in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<RectTransform>(true)))
            {
                if (!P(rt).Contains("Button_hall")) continue;
                sb.AppendLine($"RT {P(rt)} rect={rt.rect} scale={rt.lossyScale} comps={string.Join(",", rt.GetComponents<Component>().Select(c => c.GetType().Name))}");
            }
            return sb.ToString();
        }
    }
}
