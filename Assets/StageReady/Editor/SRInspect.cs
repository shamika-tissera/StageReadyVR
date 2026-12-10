// Stage Ready - visual checks: top-down floor maps (holes show magenta) and contact sheets of the people.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRInspect
    {
        static string OutDir => Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Claude outputs", "inspect");
        static string P(Transform t) => t.parent ? P(t.parent) + "/" + t.name : t.name;

        static Texture2D Render(Camera cam, int w, int h)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            return tex;
        }

        static Camera MakeCam()
        {
            var go = new GameObject("InspectCam") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.magenta;
            return cam;
        }

        /// <summary>Orthographic view from above of everything below maxY: gaps in the floor show magenta.</summary>
        static void TopDown(string file, Rect xz, float maxY, int pxPerM = 40)
        {
            var cam = MakeCam();
            cam.orthographic = true;
            cam.orthographicSize = xz.height / 2f;
            cam.aspect = xz.width / xz.height;
            cam.transform.position = new Vector3(xz.center.x, 40f, xz.center.y);
            cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            cam.nearClipPlane = 40f - maxY;
            cam.farClipPlane = 45f;
            var tex = Render(cam, Mathf.RoundToInt(xz.width * pxPerM), Mathf.RoundToInt(xz.height * pxPerM));
            Directory.CreateDirectory(OutDir);
            File.WriteAllBytes(Path.Combine(OutDir, file), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(cam.gameObject);
        }

        /// <summary>Grid of downward rays: spots with no floor collider within reach (you would fall / see the void).</summary>
        static string ColliderHoles(Rect xz, float step)
        {
            Physics.SyncTransforms();
            var holes = new List<Vector2>();
            for (float x = xz.xMin + step / 2; x < xz.xMax; x += step)
                for (float z = xz.yMin + step / 2; z < xz.yMax; z += step)
                {
                    bool floor = Physics.RaycastAll(new Vector3(x, 4.4f, z), Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore)
                        .Any(h => h.normal.y > 0.6f && !h.collider.attachedRigidbody);
                    if (!floor) holes.Add(new Vector2(x, z));
                }
            return $"{holes.Count} spots with no floor collider" + (holes.Count > 0 ? ": " + string.Join(" ", holes.Take(60).Select(h => $"({h.x:0.0},{h.y:0.0})")) : "");
        }

        public static string Floors()
        {
            var sb = new StringBuilder();
            var hall = EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            TopDown("hall_floor_below_4m.png", new Rect(-14f, -13f, 28f, 36f), 4.5f, 30);
            TopDown("hall_floor_below_1m.png", new Rect(-14f, -13f, 28f, 36f), 1.15f, 30);
            TopDown("hall_backstage_stage.png", new Rect(-2f, -12.5f, 15.5f, 13f), 2.0f, 60);
            sb.AppendLine("hall: " + ColliderHoles(new Rect(-12.8f, -11.8f, 25.6f, 33.6f), 0.25f));
            var board = EditorSceneManager.OpenScene("Assets/StageReady/Scenes/BoardRoom.unity", OpenSceneMode.Single);
            TopDown("board_floor.png", new Rect(-8f, -5f, 11.5f, 10f), 0.6f, 80);
            sb.AppendLine("board: " + ColliderHoles(new Rect(-7.4f, -4.4f, 10.3f, 8.8f), 0.1f));
            return sb.ToString();
        }

        // ------------------------------------------------------------------ people
        static Transform Bone(Transform root, string n) => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);

        /// <summary>Contact sheet: each person from the front (head to knees), 4 columns.</summary>
        static void Sheet(string file, List<Transform> people, int tile = 360)
        {
            if (people.Count == 0) return;
            int cols = 4, rows = Mathf.CeilToInt(people.Count / (float)cols);
            var sheet = new Texture2D(cols * tile, rows * tile, TextureFormat.RGB24, false);
            var cam = MakeCam();
            cam.backgroundColor = new Color(0.2f, 0.2f, 0.25f);
            cam.fieldOfView = 38f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 50f;
            // hide the seat rows and table edges in front so hands and laps are visible
            var hidden = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude)
                .Where(r => r.enabled && (r.name.StartsWith("SeatRow") || r.name.Contains("Laptop") || r.name.Contains("Screen_"))).ToList();
            foreach (var r in hidden) r.enabled = false;
            for (int i = 0; i < people.Count; i++)
            {
                var p = people[i];
                var head = Bone(p, "Bip01 Head") ?? Bone(p, "Head") ?? p;
                Vector3 target = head.position - Vector3.up * 0.42f;
                Vector3 fwd = p.forward; fwd.y = 0; fwd.Normalize();
                cam.transform.position = target + fwd * 1.35f + Vector3.up * 0.35f;
                cam.transform.rotation = Quaternion.LookRotation(target - cam.transform.position, Vector3.up);
                var t = Render(cam, tile, tile);
                int c = i % cols, r = rows - 1 - i / cols;
                sheet.SetPixels(c * tile, r * tile, tile, tile, t.GetPixels());
                Object.DestroyImmediate(t);
            }
            foreach (var r in hidden) if (r) r.enabled = true;
            sheet.Apply();
            Directory.CreateDirectory(OutDir);
            File.WriteAllBytes(Path.Combine(OutDir, file), sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);
            Object.DestroyImmediate(cam.gameObject);
        }

        static string PeopleShots(string prefix)
        {
            var sb = new StringBuilder();
            var askers = Object.FindObjectsByType<StageReady.AI.AudienceAsker>(FindObjectsInactive.Exclude).Select(a => a.transform).ToList();
            var board = Object.FindObjectsByType<StageReady.AI.BoardMemberPersona>(FindObjectsInactive.Exclude).Select(a => a.transform).OrderBy(t => t.name).ToList();
            Sheet(prefix + "_hall_askers.png", askers);
            Sheet(prefix + "_board_members.png", board);
            var crowd = GameObject.Find("Audience_Seated");
            if (crowd)
            {
                var baked = new List<Transform>();
                foreach (Transform p in crowd.transform) if (p.gameObject.activeSelf && !p.GetComponent<StageReady.AI.AudienceAsker>() && Bone(p, "Head")) baked.Add(p);
                var pick = baked.Where((p, i) => i % Mathf.Max(1, baked.Count / 24) == 0).Take(24).ToList();
                Sheet(prefix + "_hall_crowd.png", pick);
                sb.AppendLine($"crowd {baked.Count}, shown {pick.Count}");
            }
            sb.AppendLine($"askers {askers.Count}, board {board.Count}");
            return sb.ToString();
        }

        /// <summary>Edit mode: the people in their saved pose.</summary>
        public static string People()
        {
            var sb = new StringBuilder();
            EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            sb.Append(PeopleShots("edit"));
            EditorSceneManager.OpenScene("Assets/StageReady/Scenes/BoardRoom.unity", OpenSceneMode.Single);
            sb.Append(PeopleShots("edit"));
            return sb.ToString();
        }

        /// <summary>Play mode: the people as they move (body language running).</summary>
        public static string PlayTestPeople() => PeopleShots("play_" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);

        public static string PlayTestLoadHall() { UnityEngine.SceneManagement.SceneManager.LoadScene("ConferenceHall"); return "loading hall"; }
        public static string PlayTestLoadBoard() { UnityEngine.SceneManagement.SceneManager.LoadScene("BoardRoom"); return "loading board"; }

        static void Persp(string file, Vector3 pos, Vector3 look, float fov = 75f)
        {
            var cam = MakeCam();
            cam.fieldOfView = fov; cam.nearClipPlane = 0.03f; cam.farClipPlane = 200f;
            cam.transform.position = pos;
            cam.transform.rotation = Quaternion.LookRotation(look - pos, Vector3.up);
            var tex = Render(cam, 1280, 720);
            Directory.CreateDirectory(OutDir);
            File.WriteAllBytes(Path.Combine(OutDir, file), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(cam.gameObject);
        }

        /// <summary>Eye-level views from the places you stand (magenta = you can see through the world).</summary>
        public static string Views()
        {
            EditorSceneManager.OpenScene("Assets/StageReady/Scenes/ConferenceHall.unity", OpenSceneMode.Single);
            float e = 1.6f;
            Persp("v_hall_podium_audience.png", new Vector3(4.2f, 1.1f + e, -2.85f), new Vector3(0f, 1.5f, 8f));
            Persp("v_hall_stage_left_down.png", new Vector3(-8f, 1.1f + e, -1.0f), new Vector3(-9.5f, 0.3f, 2.5f));
            Persp("v_hall_stage_right_down.png", new Vector3(8f, 1.1f + e, -1.0f), new Vector3(9.5f, 0.3f, 2.5f));
            Persp("v_hall_front_to_stage.png", new Vector3(0f, e, 2.0f), new Vector3(0f, 1.5f, -5f));
            Persp("v_hall_aisle_back.png", new Vector3(0f, 3.0f + e, 16f), new Vector3(0f, 1.0f, -3f));
            Persp("v_hall_side_aisle.png", new Vector3(-12f, 1.5f + e, 10f), new Vector3(-12f, 0.5f, 0f));
            Persp("v_hall_backstage_start.png", new Vector3(2f, 1.1f + e, -10.3f), new Vector3(10f, 1.5f, -7.5f));
            Persp("v_hall_stage_door.png", new Vector3(10.3f, 1.1f + e, -8.5f), new Vector3(10.3f, 1.6f, -4f));
            Persp("v_hall_stage_back.png", new Vector3(3f, 1.1f + e, -1f), new Vector3(3f, 1.5f, -7f));
            Persp("v_hall_floor_stage.png", new Vector3(0f, 1.1f + e, -2f), new Vector3(0f, 1.1f, -5f), 90f);
            EditorSceneManager.OpenScene("Assets/StageReady/Scenes/BoardRoom.unity", OpenSceneMode.Single);
            Persp("v_board_corridor.png", new Vector3(-6.6f, e, -2.8f), new Vector3(-2f, 1f, -2.8f));
            Persp("v_board_door_floor.png", new Vector3(-4.2f, e, -2.8f), new Vector3(-2.6f, 0f, -2.8f));
            Persp("v_board_front.png", new Vector3(-1.5f, e, -3.6f), new Vector3(0.5f, 1f, 3f));
            Persp("v_board_back.png", new Vector3(0.5f, e, 3.8f), new Vector3(-1f, 0.8f, -3f));
            return "views saved";
        }

        /// <summary>Play mode, hall: start the show at the podium, then put the askers' hands up.</summary>
        public static string PlayTestHallShow()
        {
            var loco = StageReady.SRLocomotion.Instance;
            if (loco) loco.TeleportTo(new Vector3(4.2f, 1.1f, -2.85f));
            if (StageReady.SRSession.Current) StageReady.SRSession.Current.ForceStart();
            return "show started";
        }
        public static string PlayTestHandsUp() { var q = StageReady.AI.AudienceQA.Instance; if (q) q.StartQA(); return q ? "hands up" : "no qa"; }
        public static string PlayTestClap() { var m = StageReady.AudienceMood.Main; if (m) m.Applause(8f); return m ? "clapping" : "no mood"; }

        /// <summary>Play mode: each asker / board member as you see them from where you present (zoomed in).</summary>
        public static string PlayTestFromSpeaker(string tag)
        {
            var people = Object.FindObjectsByType<StageReady.AI.AudienceAsker>(FindObjectsInactive.Exclude).Select(a => a.transform)
                .Concat(Object.FindObjectsByType<StageReady.AI.BoardMemberPersona>(FindObjectsInactive.Exclude).Select(a => a.transform)).ToList();
            var loco = StageReady.SRLocomotion.Instance;
            Vector3 eye = loco ? loco.Feet + Vector3.up * 1.65f : new Vector3(4.2f, 2.75f, -2.85f);
            int tile = 320, cols = 4, rows = Mathf.CeilToInt(people.Count / 4f);
            var sheet = new Texture2D(cols * tile, rows * tile, TextureFormat.RGB24, false);
            var c = MakeCam();
            c.nearClipPlane = 0.05f; c.farClipPlane = 80f;
            for (int i = 0; i < people.Count; i++)
            {
                var head = Bone(people[i], "Bip01 Head") ?? people[i];
                Vector3 target = head.position - Vector3.up * 0.35f;
                float d = Vector3.Distance(eye, target);
                c.fieldOfView = Mathf.Clamp(2f * Mathf.Atan(0.75f / d) * Mathf.Rad2Deg, 4f, 60f);
                c.transform.position = eye;
                c.transform.rotation = Quaternion.LookRotation(target - eye, Vector3.up);
                var t = Render(c, tile, tile);
                sheet.SetPixels((i % cols) * tile, (rows - 1 - i / cols) * tile, tile, tile, t.GetPixels());
                Object.DestroyImmediate(t);
            }
            sheet.Apply();
            File.WriteAllBytes(Path.Combine(OutDir, $"speaker_{tag}.png"), sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet); Object.DestroyImmediate(c.gameObject);
            return $"{people.Count} people from {eye}";
        }
        public static string PlayTestSpeakerRest() => PlayTestFromSpeaker("rest_" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
        public static string PlayTestSpeakerHands() => PlayTestFromSpeaker("hands_" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
        public static string PlayTestSpeakerAfter() => PlayTestFromSpeaker("after_" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
        public static string PlayTestHandsDown()
        {
            foreach (var a in Object.FindObjectsByType<StageReady.AI.AudienceAsker>(FindObjectsInactive.Exclude)) if (a.body) a.body.RaiseHand(false);
            return "hands down";
        }

        // ---- one call that runs a whole sequence in Play mode (driven by the editor update loop)
        static List<(float at, System.Func<string> step)> s_Seq;
        static double s_SeqStart;
        static readonly StringBuilder s_SeqLog = new StringBuilder();

        static void RunSeq(List<(float, System.Func<string>)> steps)
        {
            s_Seq = steps; s_SeqStart = EditorApplication.timeSinceStartup; s_SeqLog.Clear();
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
        }

        static void Tick()
        {
            if (s_Seq == null || !EditorApplication.isPlaying) { EditorApplication.update -= Tick; return; }
            double t = EditorApplication.timeSinceStartup - s_SeqStart;
            while (s_Seq.Count > 0 && t >= s_Seq[0].at)
            {
                var st = s_Seq[0]; s_Seq.RemoveAt(0);
                string r; try { r = st.step(); } catch (System.Exception e) { r = "ERROR " + e.Message; }
                s_SeqLog.AppendLine($"{t:0.0}s {r}");
            }
            if (s_Seq.Count == 0) { s_SeqLog.AppendLine("SEQUENCE DONE"); EditorApplication.update -= Tick; s_Seq = null; }
            File.WriteAllText(Path.Combine(OutDir, "sequence.txt"), s_SeqLog.ToString());
        }

        public static string PlayTestPeopleSequence()
        {
            RunSeq(new List<(float, System.Func<string>)>
            {
                (0f, PlayTestLoadHall),
                (12f, PlayTestHallShow),
                (16f, PlayTestSpeakerRest),
                (17f, PlayTestHandsUp),
                (21f, PlayTestSpeakerHands),
                (22f, PlayTestHandsDown),
                (26f, PlayTestSpeakerAfter),
                (27f, PlayTestClap),
                (28.5f, () => PlayTestFromSpeaker("clap_hall")),
                (40f, () => PlayTestFromSpeaker("afterclap_hall")),
                (41f, PlayTestLoadBoard),
                (52f, () => { var l = StageReady.SRLocomotion.Instance; if (l) l.TeleportTo(new Vector3(-1.6f, 0f, -3.6f)); return "in board room"; }),
                (55f, () => PlayTestFromSpeaker("rest_board")),
                (56f, PlayTestClap),
                (57.5f, () => PlayTestFromSpeaker("clap_board")),
            });
            return "sequence started";
        }
    }
}
