// Stage Ready - scene fixes, round 2: stage wings, slide buttons, interactable report.
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRFixes2
    {
        const string Hall = "Assets/StageReady/Scenes/ConferenceHall.unity";
        const string Board = "Assets/StageReady/Scenes/BoardRoom.unity";
        static string P(Transform t) => t.parent ? P(t.parent) + "/" + t.name : t.name;

        static Transform Find(UnityEngine.SceneManagement.Scene s, string name) =>
            s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == name);

        /// <summary>Which Meta Interaction SDK interactables each prop / screen / button has.</summary>
        public static string Interactables()
        {
            var sb = new StringBuilder();
            foreach (var path in new[] { Hall, Board })
            {
                var s = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                sb.AppendLine("== " + s.name);
                foreach (var mb in s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MonoBehaviour>(true)))
                {
                    if (!mb || mb.GetComponentInParent<OVRCameraRig>()) continue;
                    string n = mb.GetType().Name;
                    if (!(n.EndsWith("Interactable") || n == "Grabbable" || n == "HandGrabPose" || n == "InteractableUnityEventWrapper" || n == "PhysicsGrabbable")) continue;
                    var rb = mb.GetComponentInParent<Rigidbody>();
                    sb.AppendLine($"   {P(mb.transform)}  {n} enabled={mb.enabled} active={mb.gameObject.activeInHierarchy} rb={(rb ? (rb.isKinematic ? "kin" : "dyn") + (rb.useGravity ? "+g" : "") : "-")}");
                }
            }
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "StageReady.interactables.txt"), sb.ToString());
            return "written StageReady.interactables.txt";
        }

        /// <summary>
        /// The stage deck stopped at x = +-11 while the walls are at +-13: right next to the stage door there was a
        /// 1.1 m drop. Fill both wings at stage height.
        /// </summary>
        public static string FixStageWings()
        {
            var s = EditorSceneManager.OpenScene(Hall, OpenSceneMode.Single);
            var deck = Find(s, "Stage_Deck_04");
            if (!deck) return "no Stage_Deck_04";
            var sb = new StringBuilder();
            foreach (var side in new[] { 1, -1 })
            {
                string name = side > 0 ? "Stage_Deck_Wing_Right" : "Stage_Deck_Wing_Left";
                var old = Find(s, name);
                if (old) Object.DestroyImmediate(old.gameObject);
                Physics.SyncTransforms();
                bool pit = !Physics.Raycast(new Vector3(12f * side, 3f, -3.5f), Vector3.down, out var hit, 5f) || hit.point.y < 0.6f;
                if (!pit) { sb.AppendLine(name + ": already at stage height"); continue; }
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = name;
                go.transform.SetParent(deck.parent, true);
                go.transform.position = new Vector3(12f * side, 0.55f, -3.525f);
                go.transform.rotation = Quaternion.identity;
                go.transform.localScale = new Vector3(2.0f, 1.10f, 7.05f);   // x 11..13, y 0..1.10, z -7.05..0
                go.GetComponent<MeshRenderer>().sharedMaterial = deck.GetComponent<MeshRenderer>().sharedMaterial;
                GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(deck.gameObject));
                go.layer = deck.gameObject.layer;
                sb.AppendLine(name + ": filled the 1.1 m drop beside the stage");
            }
            EditorSceneManager.MarkSceneDirty(s);
            EditorSceneManager.SaveScene(s);
            return sb.ToString();
        }

        /// <summary>Poke buttons for the slides next to the existing one (copies of it, rewired to Previous / Next).</summary>
        public static string AddSlideButtons()
        {
            var sb = new StringBuilder();
            foreach (var path in new[] { Hall, Board })
            {
                var s = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                var src = Find(s, "SR_PokeButton");
                var carousel = s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<SlideCarousel>(true)).FirstOrDefault();
                if (!src || !carousel) { sb.AppendLine(s.name + ": button or screen missing"); continue; }
                bool hall = s.name == "ConferenceHall";
                // a row along the front edge: hall podium x 3.92 / 4.08 / 4.24 ; board table end next to the clicker
                Vector3 right = src.right; right.y = 0; right.Normalize();
                var spots = hall
                    ? new[] { ("SR_PokeButton_Prev", "< BACK", src.position + right * 0.16f, false), ("SR_PokeButton_Next", "NEXT >", src.position + right * 0.32f, true) }
                    : new[] { ("SR_PokeButton_Prev", "< BACK", new Vector3(0.06f, src.position.y, src.position.z), false), ("SR_PokeButton_Next", "NEXT >", new Vector3(0.22f, src.position.y, src.position.z), true) };
                foreach (var (name, label, pos, next) in spots)
                {
                    var old = Find(s, name);
                    if (old) Object.DestroyImmediate(old.gameObject);
                    var copy = Object.Instantiate(src.gameObject, src.parent);
                    copy.name = name;
                    copy.transform.SetPositionAndRotation(pos, src.rotation);
                    // a RectTransform under a plain Transform saves x / y from anchoredPosition: set it too
                    if (copy.transform is RectTransform crt)
                    {
                        Vector3 lp = crt.parent ? crt.parent.InverseTransformPoint(pos) : pos;
                        crt.anchoredPosition3D = lp;
                        crt.localPosition = lp;
                        EditorUtility.SetDirty(crt);
                    }
                    var tmp = copy.GetComponentInChildren<TMPro.TextMeshPro>(true);
                    if (tmp) tmp.text = label;
                    var w = copy.GetComponentInChildren<Oculus.Interaction.InteractableUnityEventWrapper>(true);
                    var fb = copy.GetComponent<SRButtonFeedback>();
                    // select: only the feedback press + the slide change (drop the copied "start show" / "ask" call)
                    for (int i = w.WhenSelect.GetPersistentEventCount() - 1; i >= 0; i--)
                        if (!(w.WhenSelect.GetPersistentTarget(i) is SRButtonFeedback)) UnityEventTools.RemovePersistentListener(w.WhenSelect, i);
                    UnityEventTools.AddPersistentListener(w.WhenSelect, next ? (UnityEngine.Events.UnityAction)carousel.Next : carousel.Previous);
                    // the copy's cap is a different colour so the slide buttons read as a pair
                    var cap = copy.transform.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Cap");
                    if (cap)
                    {
                        var mr = cap.GetComponent<MeshRenderer>();
                        var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/StageReady/Materials/M_SR_ButtonCapSlides.mat");
                        if (!mat)
                        {
                            mat = new Material(mr.sharedMaterial);
                            mat.SetColor("_BaseColor", new Color(0.16f, 0.62f, 0.38f));
                            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", new Color(0.05f, 0.25f, 0.12f));
                            Directory.CreateDirectory(Path.Combine(Application.dataPath, "StageReady", "Materials"));
                            AssetDatabase.CreateAsset(mat, "Assets/StageReady/Materials/M_SR_ButtonCapSlides.mat");
                        }
                        mr.sharedMaterial = mat;
                        if (fb) fb.capRenderer = mr;
                    }
                    EditorUtility.SetDirty(w);
                    sb.AppendLine($"{s.name}: {name} '{label}' at {pos} -> {(next ? "Next" : "Previous")}");
                }
                EditorSceneManager.MarkSceneDirty(s);
                EditorSceneManager.SaveScene(s);
            }
            return sb.ToString();
        }
    }
}
