// Stage Ready - living audience and board:
//   * people who talk become rigged Rocketbox characters (face bones: lip sync, blinks, brows, smiles; arms: raise hand, clap)
//   * AudienceMood (reacts to your eye contact, voice, pauses, filler words, facing the slides) + a meter for the speaker
//   * Conference Hall: AudienceQA with 8 audience members who raise their hands; you pick one with the
//     Meta Interaction SDK Ray (Ray Interaction building block on each of them)
// Menu: Stage Ready > Interaction SDK > Living Audience (both scenes). Bridge: call StageReady.EditorTools.SRInteractions.SetupPeople
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Oculus.Interaction;
using StageReady.AI;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StageReady.EditorTools
{
    public static partial class SRInteractions
    {
        const int PeopleTex = 1024;

        struct AskerPersona { public string name, background, label, focus, manner; public bool female; public int rate; }

        static readonly AskerPersona[] s_Askers =
        {
            new AskerPersona { female = true,  name = "Maya Patel",    background = "a graduate student in data science", label = "Student",
                               focus = "how to learn this and apply it in her own work", manner = "curious and a little nervous", rate = 1 },
            new AskerPersona { female = false, name = "Tom Becker",    background = "a software engineer", label = "Engineer",
                               focus = "how it works technically, how it scales and where it fails", manner = "analytical and detail-oriented", rate = 0 },
            new AskerPersona { female = true,  name = "Grace Liu",     background = "an early-stage startup investor", label = "Investor",
                               focus = "the market, the business model and what makes it defensible", manner = "sharp and direct", rate = 1 },
            new AskerPersona { female = false, name = "Ahmed Hassan",  background = "a technology journalist", label = "Journalist",
                               focus = "the evidence behind the claims, the risks and who could be affected", manner = "sceptical but fair", rate = 0 },
            new AskerPersona { female = true,  name = "Laura Kim",     background = "a high-school teacher", label = "Teacher",
                               focus = "practical use, accessibility and people without a technical background", manner = "warm and practical", rate = 0 },
            new AskerPersona { female = false, name = "Ben Carter",    background = "a researcher who is wary of hype", label = "Researcher",
                               focus = "whether the main claim really holds up and what the limitations are", manner = "polite but challenging", rate = -1 },
            new AskerPersona { female = true,  name = "Sofia Alvarez", background = "a product manager at a software company", label = "Product Manager",
                               focus = "users, adoption and what the experience is like", manner = "friendly and pragmatic", rate = 1 },
            new AskerPersona { female = false, name = "Daniel Brooks", background = "a retired company executive", label = "Executive",
                               focus = "the big picture, strategy and lessons for leaders", manner = "thoughtful and experienced", rate = -1 },
        };

        [MenuItem("Stage Ready/Interaction SDK/Living Audience (both scenes)", priority = 125)]
        static void MenuPeople() => SetupPeople();

        public static string SetupPeople()
        {
            if (s_Running) return "Already running - see StageReady.isdk-setup.txt";
            s_Running = true;
            s_Log.Clear();
            Log("Living audience setup started");
            RunPeople();
            return "Started - see StageReady.isdk-setup.txt";
        }

        static async void RunPeople()
        {
            try
            {
                await PeopleBoardRoom();
                await PeopleHall();
                Log("ALL DONE");
            }
            catch (Exception e) { Log("FAILED: " + e); }
            finally { s_Running = false; Flush(); }
        }

        // ================================================================== Board Room
        static Task PeopleBoardRoom()
        {
            var scene = EditorSceneManager.OpenScene(BoardRoomBuilder.ScenePath, OpenSceneMode.Single);
            Log("== Board Room");
            var board = FindByName(scene, "BoardMembers_Seated");
            if (!board) { Log("WARNING: no BoardMembers_Seated"); return Task.CompletedTask; }

            if (!FindByName(scene, "SR_RiggedPeople"))
            {
                SRKit.Log.Clear();
                SRKit.BeginMeshAsset("BoardRoomPeople");
                foreach (Transform member in board)
                {
                    var torso = member.Find("Torso");
                    var mf = torso ? torso.GetComponent<MeshFilter>() : null;
                    var entry = mf ? SRRocketbox.EntryForMesh(mf.sharedMesh ? mf.sharedMesh.name : null) : null;
                    if (entry == null) continue;   // already rigged (typists) or not a Rocketbox person
                    var rig = SRRocketbox.BuildRigged(entry.id, 0.5f, member, "Rigged", Vector3.zero, Quaternion.identity, PeopleTex, SRRocketbox.Style.AtTable, 0);
                    if (!rig) { Log($"WARNING: could not rig {member.name} ({entry.name})"); continue; }
                    UnityEngine.Object.DestroyImmediate(torso.gameObject);
                    Log($"{member.name}: now a rigged {entry.name} (face + body animation)");
                }
                SRKit.EndMeshAsset();
                var marker = new GameObject("SR_RiggedPeople");
                SceneManager.MoveGameObjectToScene(marker, scene);
            }
            else Log("Board members already rigged");

            foreach (Transform member in board)
            {
                var rigRoot = member.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.EndsWith("_Rig"));
                if (!rigRoot) continue;
                var person = rigRoot.parent;
                if (!person.GetComponent<SRFace>()) person.gameObject.AddComponent<SRFace>();
                var body = person.GetComponent<SRBodyLanguage>() ?? person.gameObject.AddComponent<SRBodyLanguage>();
                body.armsEnabled = false;      // hands stay on the table / keyboard
                body.leanScale = 0.35f;
            }

            var mood = SetupMood(scene, board, null, "Assets/StageReady/Audio/boardroom_murmur_loop.wav");
            Meter(scene, mood);
            HideTemplateVisuals(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Log("Saved Board Room");
            return Task.CompletedTask;
        }

        // ================================================================== Conference Hall
        static async Task PeopleHall()
        {
            var scene = EditorSceneManager.OpenScene(ConferenceHallBuilder.ScenePath, OpenSceneMode.Single);
            Log("== Conference Hall");
            var audience = FindByName(scene, "Audience_Seated");
            if (!audience) { Log("WARNING: no Audience_Seated"); return; }
            var askers = audience.GetComponentsInChildren<AudienceAsker>(true).ToList();

            if (askers.Count == 0)
            {
                // pick 8 seats in rows 2-7 near the middle, spread out, 4 women and 4 men
                var cands = new List<(Transform t, SRRocketbox.Entry e, int row)>();
                foreach (Transform p in audience)
                {
                    if (!p.gameObject.activeSelf || !p.name.StartsWith("Person_R")) continue;
                    int row = int.Parse(p.name.Substring(8, 2));
                    float ax = Mathf.Abs(p.localPosition.x);
                    if (row < 2 || row > 7 || ax < 0.9f || ax > 6.2f) continue;
                    var mf = p.Find("Torso")?.GetComponent<MeshFilter>();
                    var e = SRRocketbox.EntryForMesh(mf && mf.sharedMesh ? mf.sharedMesh.name : null);
                    if (e != null) cands.Add((p, e, row));
                }
                var rnd = new System.Random(2027);
                cands = cands.OrderBy(c => c.row * 1.3f + Mathf.Abs(c.t.localPosition.x) * 0.35f + (float)rnd.NextDouble()).ToList();
                var chosen = new List<(Transform t, SRRocketbox.Entry e, int row)>();
                int women = 0, men = 0;
                foreach (var c in cands)
                {
                    if (chosen.Count >= 8) break;
                    if (c.e.female ? women >= 4 : men >= 4) continue;
                    if (chosen.Any(o => (o.t.position - c.t.position).sqrMagnitude < 2.2f * 2.2f)) continue;
                    if (chosen.Count(o => o.e.id == c.e.id) > 0) continue;   // different faces
                    chosen.Add(c);
                    if (c.e.female) women++; else men++;
                }

                var hidden = new GameObject("Audience_Replaced (hidden)");
                hidden.transform.SetParent(audience.parent, false);
                hidden.SetActive(false);
                SRKit.Log.Clear();
                SRKit.BeginMeshAsset("ConferenceHallPeople");
                var fem = s_Askers.Where(a => a.female).ToList();
                var mal = s_Askers.Where(a => !a.female).ToList();
                int fi = 0, mi = 0, k = 0;
                foreach (var c in chosen)
                {
                    var old = c.t;
                    var rig = SRRocketbox.BuildRigged(c.e.id, 0.505f, audience, old.name, old.localPosition, old.localRotation, PeopleTex, SRRocketbox.Style.Audience, 1);
                    if (!rig) { Log($"WARNING: could not rig {old.name}"); continue; }
                    rig.transform.localScale = old.localScale;
                    rig.transform.SetSiblingIndex(old.GetSiblingIndex());
                    old.SetParent(hidden.transform, true);

                    var face = rig.AddComponent<SRFace>();
                    var body = rig.AddComponent<SRBodyLanguage>();
                    var pers = c.e.female ? fem[fi++ % fem.Count] : mal[mi++ % mal.Count];
                    var asker = rig.AddComponent<AudienceAsker>();
                    asker.displayName = pers.name; asker.background = pers.background; asker.shortLabel = pers.label;
                    asker.focus = pers.focus; asker.manner = pers.manner; asker.female = pers.female; asker.speechRate = pers.rate;
                    asker.body = body; asker.face = face;
                    var cap = rig.AddComponent<CapsuleCollider>();
                    cap.isTrigger = true; cap.direction = 1; cap.center = new Vector3(0f, 0.98f, 0.05f); cap.radius = 0.32f; cap.height = 1.15f;
                    Log($"{old.name}: now {pers.name} ({pers.label}), a rigged {c.e.name}");
                    askers.Add(asker);
                    k++;
                }
                SRKit.EndMeshAsset();
            }
            else Log($"Askers already in place ({askers.Count})");

            // Ray Interaction (building block) on each asker: point + pinch to take their question
            foreach (var a in askers)
            {
                if (a.GetComponentInChildren<RayInteractable>(true)) continue;
                await InstallBlock(BlockRay, a.gameObject);
                var ray = a.GetComponentInChildren<RayInteractable>(true);
                if (!ray) { Log($"WARNING: no RayInteractable on {a.displayName}"); continue; }
                var w = Wrap(ray);
                UnityEventTools.AddPersistentListener(w.WhenSelect, a.Choose);
                UnityEventTools.AddPersistentListener(w.WhenHover, a.HoverOn);
                UnityEventTools.AddPersistentListener(w.WhenUnhover, a.HoverOff);
                EditorUtility.SetDirty(w);
                Log($"Installed building block: Ray Interaction on {a.displayName} (select = take their question)");
            }

            var cue = Find<LightingCue>(scene);
            var mood = SetupMood(scene, audience, cue, "Assets/StageReady/Audio/crowd_murmur_loop.wav");
            Meter(scene, mood);

            var qa = Find<AudienceQA>(scene);
            if (!qa)
            {
                var go = new GameObject("AudienceQA_LocalAI");
                var inter = FindByName(scene, "04_Interactables");
                if (inter) go.transform.SetParent(inter, false); else SceneManager.MoveGameObjectToScene(go, scene);
                qa = go.AddComponent<AudienceQA>();
                var app = new GameObject("Applause");
                app.transform.SetParent(go.transform, false);
                app.transform.position = audience.GetComponentsInChildren<Transform>().Where(t => t.parent == audience).Select(t => t.position).Aggregate(Vector3.zero, (s, v) => s + v) / Mathf.Max(1, audience.childCount) + Vector3.up;
                var src = app.AddComponent<AudioSource>();
                src.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/StageReady/Audio/applause.wav");
                src.playOnAwake = false; src.spatialBlend = 0.35f; src.volume = 0.9f; src.minDistance = 6f; src.maxDistance = 60f;
                qa.applause = src;
            }
            qa.askers = askers.ToArray();
            qa.mood = mood;
            EditorUtility.SetDirty(qa);
            Log($"Audience Q&A: {askers.Count} people can raise their hands (AI questions, lip sync, applause)");

            HideTemplateVisuals(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Log("Saved Conference Hall");
        }

        // ================================================================== shared pieces
        static AudienceMood SetupMood(Scene scene, Transform group, LightingCue cue, string murmurClip)
        {
            var mood = group.GetComponent<AudienceMood>() ?? group.gameObject.AddComponent<AudienceMood>();
            mood.gaze = group.GetComponent<GazeDirector>();
            mood.showCue = cue;
            if (!mood.restlessMurmur)
            {
                var go = new GameObject("RestlessMurmur");
                go.transform.SetParent(group, false);
                var ppl = group.Cast<Transform>().Where(t => t.gameObject.activeSelf).ToList();
                go.transform.position = (ppl.Count > 0 ? ppl.Aggregate(Vector3.zero, (s, t) => s + t.position) / ppl.Count : group.position) + Vector3.up * 1.1f;
                var src = go.AddComponent<AudioSource>();
                src.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(murmurClip);
                src.loop = true; src.playOnAwake = false; src.volume = 0f; src.spatialBlend = 0.6f; src.minDistance = 4f; src.maxDistance = 40f;
                mood.restlessMurmur = src;
            }
            EditorUtility.SetDirty(mood);
            Log($"AudienceMood on {group.name} (eye contact, voice, pauses, fillers, facing the slides)");
            return mood;
        }

        /// <summary>Small "how is the room feeling" meter next to the poke button, facing the speaker.</summary>
        static void Meter(Scene scene, AudienceMood mood)
        {
            if (FindByName(scene, "SR_AudienceMeter")) return;
            var button = FindByName(scene, "SR_PokeButton");
            if (!button) { Log("WARNING: meter: no SR_PokeButton to sit next to"); return; }
            var root = new GameObject("SR_AudienceMeter").transform;
            root.SetParent(button.parent, false);
            root.SetPositionAndRotation(button.position - button.right * 0.23f + button.up * 0.005f, button.rotation);
            Prim("Background", root, PrimitiveType.Cube, new Vector3(0, 0, 0.006f), new Vector3(0.28f, 0.11f, 0.012f), Mat("M_SR_MenuPanel", new Color(0.06f, 0.065f, 0.08f), 0.4f));
            var label = Text(root, "Label", new Vector3(0, 0.018f, -0.0015f), new Vector2(0.26f, 0.06f), "<b>AUDIENCE</b>", 0.15f, Color.white);
            var bar = new GameObject("Bar").transform;
            bar.SetParent(root, false);
            bar.localPosition = new Vector3(0, -0.033f, -0.002f);
            bar.localScale = new Vector3(0.24f, 0.014f, 0.004f);
            Prim("Track", bar, PrimitiveType.Cube, new Vector3(0, 0, 0.3f), Vector3.one, Mat("M_SR_MeterTrack", new Color(0.18f, 0.19f, 0.22f), 0.3f));
            var fill = Prim("Fill", bar, PrimitiveType.Cube, Vector3.zero, Vector3.one, Mat("M_SR_MeterFill", new Color(0.25f, 0.85f, 0.4f), 0.5f, true));
            mood.meterLabel = label;
            mood.meterFill = fill.transform;
            mood.meterFillRenderer = fill.GetComponent<Renderer>();
            EditorUtility.SetDirty(mood);
            Log("Audience meter placed next to " + button.name);
        }
    }
}
