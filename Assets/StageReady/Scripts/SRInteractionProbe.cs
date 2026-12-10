using System;
using System.Collections;
using Oculus.Interaction;
using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Automated checks that drive the real Meta Interaction SDK code, not a shortcut: a temporary PokeInteractor whose
    /// fingertip moves through a button, and a temporary RayInteractor that points at a target and "pulls the trigger".
    /// The SDK then hovers, selects and fires the same events your controller or hand would. Used by SRAutoTest on the
    /// headset and in the editor.
    /// </summary>
    public static class SRInteractionProbe
    {
        /// <summary>A trigger we can press from code (the SDK's ISelector).</summary>
        public class TestSelector : MonoBehaviour, ISelector
        {
            public event Action WhenSelected = delegate { };
            public event Action WhenUnselected = delegate { };
            public void Press() => WhenSelected();
            public void Release() => WhenUnselected();
        }

        public struct Result { public bool hovered, selected, shadowOk, fallsAfter; public string detail; }

        /// <summary>
        /// Whether a held prop's blob shadow is where a real shadow would be: on the surface below (or faded out), not
        /// stuck to the prop's base. A prop without a blob shadow passes.
        /// </summary>
        static bool ShadowOk(Transform held, out string state)
        {
            state = "no blob shadow";
            if (!held) return true;
            foreach (var r in held.GetComponentsInChildren<Renderer>())
            {
                bool blob = false;
                foreach (var m in r.sharedMaterials) if (m && m.name.StartsWith("M_BlobShadow")) blob = true;
                if (!blob) continue;
                if (!r.enabled) { state = "shadow faded out"; return true; }
                float bottom = float.MaxValue;
                foreach (var c in held.GetComponentsInChildren<Collider>())
                    if (c.enabled && !c.isTrigger) bottom = Mathf.Min(bottom, c.bounds.min.y);
                if (bottom == float.MaxValue) bottom = held.position.y;
                float gap = bottom - r.bounds.center.y;
                state = $"shadow {gap * 100f:0.0} cm below the prop";
                return gap > 0.05f;
            }
            return true;
        }

        /// <summary>Pushes a virtual fingertip through the poke button (from 6 cm in front of it to 2 cm behind the cap).</summary>
        public static IEnumerator Poke(Transform button, Action<Result> done)
        {
            var r = new Result();
            var go = new GameObject("~ProbePoke");
            go.SetActive(false);
            var tip = new GameObject("~ProbeTip").transform;
            // in front of the button = against its +Z (buttons face the user with -Z). Pressed like a fingertip does:
            // a couple of cm off the centre of the visible cap, stopping 8 mm past its face (not at the exact centre
            // of the poke surface, which hid a poke area far smaller than the button)
            Vector3 into = button.forward;
            var cap = button.Find("Cap");
            Vector3 aimLocal = Vector3.zero;
            if (cap)
            {
                Vector3 c = cap.localPosition, s = cap.localScale;
                aimLocal = new Vector3(c.x + s.x * 0.5f * 0.4f, c.y + s.y * 0.5f * 0.35f, c.z - s.z * 0.5f);
            }
            Vector3 aim = button.TransformPoint(aimLocal);
            Vector3 start = aim - into * 0.06f, end = aim + into * 0.008f;
            tip.position = start;
            var poke = go.AddComponent<PokeInteractor>();
            poke.InjectAllPokeInteractor(tip, 0.005f);
            go.SetActive(true);
            yield return null; yield return null;
            const int steps = 24;
            for (int i = 0; i <= steps && !r.selected; i++)
            {
                tip.position = Vector3.Lerp(start, end, i / (float)steps);
                yield return null;
                if (poke.State == InteractorState.Hover) r.hovered = true;
                if (poke.State == InteractorState.Select) { r.selected = true; r.hovered = true; }
            }
            // and back out
            for (int i = 0; i <= 8; i++) { tip.position = Vector3.Lerp(end, start, i / 8f); yield return null; }
            r.detail = $"poke {button.name} ({(cap ? "2 cm off centre, 8 mm into the cap" : "centre")}): hover={r.hovered} select={r.selected}";
            UnityEngine.Object.Destroy(go); UnityEngine.Object.Destroy(tip.gameObject);
            yield return null;
            done(r);
        }

        /// <summary>Points a virtual controller ray from origin at target and pulls the trigger.</summary>
        public static IEnumerator Ray(Vector3 origin, Vector3 target, float maxLength, Action<Result> done, string label)
        {
            var r = new Result();
            var go = new GameObject("~ProbeRay");
            go.SetActive(false);
            var o = new GameObject("~ProbeRayOrigin").transform;
            o.SetPositionAndRotation(origin, Quaternion.LookRotation(target - origin, Vector3.up));
            var sel = go.AddComponent<TestSelector>();
            var ray = go.AddComponent<RayInteractor>();
            ray.InjectAllRayInteractor(sel, o);
            ray.MaxRayLength = maxLength;
            go.SetActive(true);
            for (int i = 0; i < 4; i++) yield return null;
            r.hovered = ray.State == InteractorState.Hover;
            string what = ray.Interactable != null ? ((Component)ray.Interactable).transform.parent.name : "nothing";
            sel.Press();
            yield return null; yield return null;
            r.selected = ray.State == InteractorState.Select && ray.SelectedInteractable != null;
            sel.Release();
            yield return null; yield return null;
            r.detail = $"ray at {label} ({Vector3.Distance(origin, target):0.0} m, max {maxLength:0} m): hover={r.hovered} on {what}, select={r.selected}";
            UnityEngine.Object.Destroy(go); UnityEngine.Object.Destroy(o.gameObject);
            yield return null;
            done(r);
        }

        /// <summary>World-space centre of a set of colliders (where you'd put your hand to pick the thing up).</summary>
        static Vector3 Centre(Collider[] colliders, Transform fallback)
        {
            if (colliders == null || colliders.Length == 0) return fallback.position;
            var b = colliders[0].bounds;
            for (int i = 1; i < colliders.Length; i++) if (colliders[i]) b.Encapsulate(colliders[i].bounds);
            return b.center;
        }

        /// <summary>
        /// Where a hand closes on the prop: the middle of its colliders, except for flat things (cards, under 2 cm thick),
        /// which a hand takes from just above, at the part of the prop that no other prop covers (the middle of its
        /// largest uncovered patch, found by looking straight down over it).
        /// </summary>
        static Vector3 GrabPoint(Collider[] cols, Transform fallback)
        {
            Vector3 centre = Centre(cols, fallback);
            if (cols == null || cols.Length == 0 || !cols[0]) return centre;
            var b = cols[0].bounds;
            foreach (var c in cols) if (c) b.Encapsulate(c.bounds);
            if (b.size.y > 0.02f) return centre;

            const int n = 11;
            var seen = new bool[n, n];
            var at = new Vector3[n, n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    var from = new Vector3(Mathf.Lerp(b.min.x, b.max.x, (i + 0.5f) / n), b.max.y + 0.3f, Mathf.Lerp(b.min.z, b.max.z, (j + 0.5f) / n));
                    if (Physics.Raycast(from, Vector3.down, out var hit, 0.6f, ~0, QueryTriggerInteraction.Ignore) && Array.IndexOf(cols, hit.collider) >= 0)
                    { seen[i, j] = true; at[i, j] = hit.point; }
                }
            int bi = -1, bj = -1, best = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    if (!seen[i, j]) continue;
                    int d = Mathf.Min(Mathf.Min(i + 1, j + 1), Mathf.Min(n - i, n - j));
                    for (int k = 0; k < n; k++)
                        for (int l = 0; l < n; l++)
                            if (!seen[k, l]) d = Mathf.Min(d, Mathf.Max(Mathf.Abs(i - k), Mathf.Abs(j - l)));
                    if (d > best) { best = d; bi = i; bj = j; }
                }
            return bi < 0 ? centre : at[bi, bj] + Vector3.up * 0.012f;
        }

        /// <summary>A small visible ball where the virtual hand is (pictures only: no collider, so it changes nothing).</summary>
        static GameObject HandMarker(Transform parent)
        {
            var m = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            UnityEngine.Object.DestroyImmediate(m.GetComponent<Collider>());
            m.name = "~ProbeHandMarker";
            m.transform.SetParent(parent, false);
            m.transform.localScale = Vector3.one * 0.06f;
            var r = m.GetComponent<Renderer>();
            r.material.color = new Color(0.1f, 0.85f, 1f);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return m;
        }

        /// <summary>Puts a prop back exactly where it was, at rest.</summary>
        public static void Restore(Transform prop, Vector3 pos, Quaternion rot)
        {
            if (!prop) return;
            var rb = prop.GetComponent<Rigidbody>();
            prop.SetPositionAndRotation(pos, rot);
            if (rb)
            {
                if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                rb.position = pos; rb.rotation = rot;
            }
        }

        /// <summary>
        /// Grab (the Grab building block's controller GrabInteractable): a virtual controller grip closes on the prop,
        /// lifts it 15 cm, puts it back and opens. Passes the held prop's lift (how far it really moved with the hand).
        /// snap(prop, "1_grip") runs with the grip closed on the prop, snap(prop, "2_lifted") once it is up (pictures;
        /// a small ball shows the hand).
        /// </summary>
        public static IEnumerator Grab(GrabInteractable target, Action<Result, float, string> done, Action<Transform, string> snap = null)
        {
            var r = new Result();
            Transform prop = target.GetComponentInParent<Grabbable>() ? target.GetComponentInParent<Grabbable>().transform : target.transform;
            Vector3 hand = GrabPoint(target.Colliders, prop);
            var go = new GameObject("~ProbeGrab");
            go.SetActive(false);
            go.transform.position = hand;
            var body = go.AddComponent<Rigidbody>();
            body.isKinematic = true; body.useGravity = false;
            var sphere = go.AddComponent<SphereCollider>();
            sphere.isTrigger = true; sphere.radius = 0.04f;
            var sel = go.AddComponent<TestSelector>();
            var grab = go.AddComponent<GrabInteractor>();
            grab.InjectAllGrabInteractor(sel, body);
            if (snap != null) HandMarker(go.transform);
            go.SetActive(true);
            for (int i = 0; i < 4; i++) yield return null;
            r.hovered = grab.State == InteractorState.Hover && grab.Interactable != null;
            string hovered = grab.Interactable != null ? Owner(grab.Interactable) : "nothing";

            sel.Press();
            yield return null; yield return null;
            r.selected = grab.State == InteractorState.Select && grab.SelectedInteractable != null;
            Transform held = grab.SelectedInteractable != null && grab.SelectedInteractable.GetComponentInParent<Grabbable>()
                ? grab.SelectedInteractable.GetComponentInParent<Grabbable>().transform : null;
            Vector3 heldPos0 = held ? held.position : Vector3.zero;
            Quaternion heldRot0 = held ? held.rotation : Quaternion.identity;
            if (held && snap != null) { yield return null; snap(held, "1_grip"); }

            // lift the hand 15 cm over ~0.3 s, then hold still a moment so the grab settles
            const int steps = 20;
            for (int i = 1; i <= steps; i++) { go.transform.position = hand + Vector3.up * (0.15f * i / steps); yield return null; }
            for (int i = 0; i < 10; i++) yield return null;
            float lift = held ? held.position.y - heldPos0.y : 0f;
            r.shadowOk = ShadowOk(held, out string shadow);
            if (held && snap != null) snap(held, "2_lifted");

            // back down, let go, and put it back exactly where it was
            for (int i = steps; i >= 0; i--) { go.transform.position = hand + Vector3.up * (0.15f * i / steps); yield return null; }
            sel.Release();
            yield return null; yield return null;
            bool released = grab.State != InteractorState.Select;
            UnityEngine.Object.Destroy(go);
            yield return null;
            // once let go, the prop is an ordinary physics body again (falls if you drop it)
            var hrb = held ? held.GetComponent<Rigidbody>() : null;
            r.fallsAfter = hrb && !hrb.isKinematic && hrb.useGravity;
            if (held) Restore(held, heldPos0, heldRot0);
            r.detail = $"grab {prop.name}: hover={r.hovered} on {hovered}, select={r.selected}, held {(held ? held.name : "nothing")} lifted {lift * 100f:0.0} cm ({shadow}), released={released}, falls when let go={r.fallsAfter}";
            done(r, lift, held ? held.name : "");
        }

        /// <summary>
        /// Distance Grab (the Distance Grab building block's controller DistanceGrabInteractable): a virtual hand
        /// `distance` metres away points its cone at the prop and closes the grip; the SDK pulls the prop to the hand.
        /// Passes how close the prop got to the hand and how long it took. snap(prop, "1_pointing") runs while the hand
        /// points at it, snap(prop, "2_in_hand") once it has arrived (pictures; a small ball shows the hand).
        /// </summary>
        public static IEnumerator DistanceGrab(DistanceGrabInteractable target, Vector3 handPos, Action<Result, float, string> done,
            Action<Transform, string> snap = null)
        {
            var r = new Result();
            Transform prop = target.GetComponentInParent<Grabbable>() ? target.GetComponentInParent<Grabbable>().transform : target.transform;
            Vector3 aim = Centre(target.Colliders, prop);
            float startDist = Vector3.Distance(handPos, aim);
            var hand = new GameObject("~ProbeDistanceHand").transform;
            hand.SetPositionAndRotation(handPos, Quaternion.LookRotation(aim - handPos, Vector3.up));
            // the detection cones (same idea as the rig's controller distance grab: a narrow cone to pick, a wider one to keep)
            ConicalFrustum Cone(string name, float aperture, float max)
            {
                var c = new GameObject(name).AddComponent<ConicalFrustum>();
                c.transform.SetParent(hand, false);
                c.MinLength = 0f; c.MaxLength = max; c.RadiusStart = 0.03f; c.ApertureDegrees = aperture;
                return c;
            }
            var pick = Cone("~SelectionCone", 10f, 8f);
            var keep = Cone("~DeselectionCone", 15f, 10f);
            if (snap != null) HandMarker(hand);
            var computer = new DistantCandidateComputer<DistanceGrabInteractor, DistanceGrabInteractable>();
            computer.DetectionFrustums = new DistantPointDetectorFrustums(pick, keep, null, 0f);

            var go = new GameObject("~ProbeDistanceGrab");
            go.SetActive(false);
            var sel = go.AddComponent<TestSelector>();
            var dg = go.AddComponent<DistanceGrabInteractor>();
            dg.InjectAllDistanceGrabInteractor(sel, computer);
            dg.InjectOptionalGrabTarget(hand);   // the prop comes to this hand
            go.SetActive(true);
            for (int i = 0; i < 6; i++) yield return null;
            r.hovered = dg.State == InteractorState.Hover && dg.Interactable != null;
            string hovered = dg.Interactable != null ? Owner(dg.Interactable) : "nothing";
            if (snap != null && dg.Interactable != null) snap(prop, "1_pointing");

            sel.Press();
            yield return null; yield return null;
            r.selected = dg.State == InteractorState.Select && dg.SelectedInteractable != null;
            Transform held = dg.SelectedInteractable != null && dg.SelectedInteractable.GetComponentInParent<Grabbable>()
                ? dg.SelectedInteractable.GetComponentInParent<Grabbable>().transform : null;
            Vector3 heldPos0 = held ? held.position : Vector3.zero;
            Quaternion heldRot0 = held ? held.rotation : Quaternion.identity;

            // wait (up to 4 s) for the SDK to fly it over: it moves the grab source (the prop's rigidbody) onto the hand
            float t0 = Time.realtimeSinceStartup, gap = startDist;
            while (held && Time.realtimeSinceStartup - t0 < 4f)
            {
                yield return null;
                var dgi = dg.SelectedInteractable;
                if (dgi == null) break;
                gap = Vector3.Distance(dgi.RelativeTo ? dgi.RelativeTo.position : held.position, handPos);
                if (gap < 0.02f) break;
            }
            float took = Time.realtimeSinceStartup - t0;
            for (int i = 0; i < 5; i++) yield return null;
            r.shadowOk = ShadowOk(held, out string shadow);
            if (held && snap != null) snap(held, "2_in_hand");

            sel.Release();
            yield return null; yield return null;
            bool released = dg.State != InteractorState.Select;
            UnityEngine.Object.Destroy(go); UnityEngine.Object.Destroy(hand.gameObject);
            yield return null;
            if (held) Restore(held, heldPos0, heldRot0);
            r.detail = $"distance grab {prop.name} from {startDist:0.0} m: hover={r.hovered} on {hovered}, select={r.selected}, " +
                       $"pulled {(held ? held.name : "nothing")} to {gap * 100f:0} cm from the hand in {took:0.0} s ({shadow}), released={released}";
            done(r, gap, held ? held.name : "");
        }

        static string Owner(Component interactable)
        {
            var g = interactable.GetComponentInParent<Grabbable>();
            return g ? g.name : interactable.transform.parent ? interactable.transform.parent.name : interactable.name;
        }

        /// <summary>The ray length of the rig's controller ray (what you actually have in your hand).</summary>
        public static float RigRayLength()
        {
            float best = -1f;
            foreach (var ri in UnityEngine.Object.FindObjectsByType<RayInteractor>(FindObjectsInactive.Include))
                if (ri.name.Contains("ControllerRay")) best = Mathf.Max(best, ri.MaxRayLength);
            return best;
        }
    }
}
