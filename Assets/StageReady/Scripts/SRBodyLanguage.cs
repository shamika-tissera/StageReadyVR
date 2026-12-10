using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Body language for a rigged, seated Rocketbox person (procedural, no animation clips):
    /// raise a hand, clap, nod, lean in or slump back, and look at the speaker while talking to them.
    /// The seated pose baked into the rig is the rest pose; everything blends on top of it.
    /// Put it on the person root (faces +Z).
    /// </summary>
    [DefaultExecutionOrder(260)]   // after GazeDirector (100) and AudienceMood (150)
    public class SRBodyLanguage : MonoBehaviour
    {
        [Tooltip("Arms can move (off for people whose hands are on a table or keyboard).")]
        public bool armsEnabled = true;
        [Tooltip("How much of a lean reaches the spine (lower for people with hands on a table or keyboard).")]
        [Range(0f, 1f)] public float leanScale = 1f;

        Transform m_Spine, m_Head, m_LU, m_LF, m_LH, m_RU, m_RF, m_RH;
        Quaternion m_Head0, m_Spine0, m_LU0, m_LF0, m_LH0, m_RU0, m_RF0, m_RH0;
        float m_Raise, m_RaiseTarget, m_Clap, m_ClapUntil, m_Lean, m_LeanTarget, m_Look, m_NodStart = -10f, m_NodAmp = 6f, m_Seed;
        bool m_Ok, m_LookAtSpeaker;
        Transform m_Cam;
        SRHeadAim.Frame m_Face;

        public bool HandRaised => m_RaiseTarget > 0.5f;
        public Transform Head => m_Head;

        void Awake()
        {
            m_Seed = Random.value * 10f;
            m_Spine = Find("Bip01 Spine2") ?? Find("Bip01 Spine1");
            m_Head = Find("Bip01 Head");
            m_LU = Find("Bip01 L UpperArm"); m_LF = Find("Bip01 L Forearm"); m_LH = Find("Bip01 L Hand");
            m_RU = Find("Bip01 R UpperArm"); m_RF = Find("Bip01 R Forearm"); m_RH = Find("Bip01 R Hand");
            m_Ok = m_Head;
            if (m_Head) m_Head0 = m_Head.localRotation;
            if (m_Spine) m_Spine0 = m_Spine.localRotation;
            if (m_LU) { m_LU0 = m_LU.localRotation; m_LF0 = m_LF.localRotation; m_LH0 = m_LH.localRotation; }
            if (m_RU) { m_RU0 = m_RU.localRotation; m_RF0 = m_RF.localRotation; m_RH0 = m_RH.localRotation; }
            if (m_Head) m_Face = SRHeadAim.Measure(m_Head, transform);
        }

        Transform Find(string n) => FindDeep(transform, n);
        static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform c in root)
            {
                if (c.name == name) return c;
                var r = FindDeep(c, name);
                if (r) return r;
            }
            return null;
        }

        // ------------------------------------------------------------------ commands
        public void RaiseHand(bool up) => m_RaiseTarget = up ? 1f : 0f;
        public void Clap(float seconds) => m_ClapUntil = Time.time + seconds;
        public void Nod(float amplitudeDeg = 6f) { if (Time.time - m_NodStart > 1.6f) { m_NodStart = Time.time; m_NodAmp = amplitudeDeg; } }
        /// <summary>Degrees: positive leans in (interested), negative slumps back (bored).</summary>
        public void Lean(float degrees) => m_LeanTarget = degrees;
        public void LookAtSpeaker(bool on) => m_LookAtSpeaker = on;

        /// <summary>Degrees between where the face points and a point (tests: is this person looking at you?).</summary>
        public float FaceAngleTo(Vector3 p)
        {
            if (!m_Head) return 180f;
            Vector3 face = m_Head.rotation * m_Face.face, eyes = m_Head.position + m_Head.rotation * m_Face.eyes;
            return Vector3.Angle(face, p - eyes);
        }

        void LateUpdate()
        {
            if (!m_Ok) return;
            if (!m_Cam && Camera.main) m_Cam = Camera.main.transform;
            float dt = Time.deltaTime, t = Time.time;
            Vector3 up = transform.up, fwd = transform.forward, right = transform.right;

            m_Raise = Mathf.MoveTowards(m_Raise, m_RaiseTarget, dt * 1.8f);
            float clapTarget = t < m_ClapUntil ? 1f : 0f;
            m_Clap = Mathf.MoveTowards(m_Clap, clapTarget, dt * 3f);
            m_Lean = Mathf.Lerp(m_Lean, m_LeanTarget, 1f - Mathf.Exp(-dt * 1.5f));
            m_Look = Mathf.MoveTowards(m_Look, m_LookAtSpeaker || m_Raise > 0.3f ? 1f : 0f, dt * 2.5f);

            // ---- lean (spine)
            if (m_Spine)
                m_Spine.localRotation = m_Spine0 * Quaternion.AngleAxis(m_Lean * 0.8f * leanScale, m_Spine.InverseTransformDirection(right));

            // ---- arms
            if (armsEnabled && m_RU && m_LU)
            {
                m_LU.localRotation = m_LU0; m_LF.localRotation = m_LF0; m_LH.localRotation = m_LH0;
                m_RU.localRotation = m_RU0; m_RF.localRotation = m_RF0; m_RH.localRotation = m_RH0;

                float raise = Smooth(m_Raise), clap = Smooth(m_Clap) * (1f - raise);
                if (raise > 0.001f)
                {
                    // right hand up above the head, a little forward and out, with a small eager wave
                    Vector3 sh = m_RU.position;
                    Vector3 target = sh + up * 0.56f + fwd * 0.10f + right * (0.06f + 0.025f * Mathf.Sin(t * 2.6f + m_Seed));
                    Blend(m_RU, m_RF, m_RH, m_RU0, m_RF0, target, right * 0.7f - fwd * 0.2f, raise);
                }
                if (clap > 0.001f)
                {
                    // hands meet in front of the chest about 2.6 times a second
                    // clearly in front of the chest at about armpit height (low hands read as checking a watch)
                    Vector3 chest = (m_Spine ? m_Spine.position : (m_LU.position + m_RU.position) * 0.5f) + fwd * 0.34f + up * 0.13f;
                    float sep = 0.02f + 0.08f * (0.5f + 0.5f * Mathf.Sin(t * Mathf.PI * 2f * 2.8f + m_Seed));
                    Blend(m_LU, m_LF, m_LH, m_LU0, m_LF0, chest - right * sep, -right * 0.8f - up * 0.4f, clap);
                    Blend(m_RU, m_RF, m_RH, m_RU0, m_RF0, chest + right * sep, right * 0.8f - up * 0.4f, clap);
                }
            }

            // ---- head: look you in the face (on top of the gaze script): a little of the turn in the upper back,
            //      the rest in the head, aimed with the face direction measured from the eyes
            if (m_Cam && m_Look > 0.001f)
            {
                float w = Smooth(m_Look);
                if (m_Spine)
                {
                    Vector3 l = transform.InverseTransformPoint(m_Cam.position);
                    float yaw = Mathf.Clamp(Mathf.Atan2(l.x, l.z) * Mathf.Rad2Deg, -70f, 70f);
                    m_Spine.rotation = Quaternion.AngleAxis(yaw * 0.22f * w, up) * m_Spine.rotation;
                }
                m_Head.rotation = Quaternion.Slerp(m_Head.rotation, SRHeadAim.Want(m_Head, m_Face, transform, m_Cam.position), w);
            }
            float since = t - m_NodStart;
            if (since < 1.4f)
            {
                float nod = Mathf.Sin(since / 1.4f * Mathf.PI * 2f * 2f) * m_NodAmp * (1f - since / 1.4f);
                m_Head.rotation = Quaternion.AngleAxis(nod, right) * m_Head.rotation;
            }
        }

        static float Smooth(float x) => x * x * (3f - 2f * x);

        /// <summary>Solves two-bone IK towards target and blends the upper/fore arm between rest and the solution.</summary>
        static void Blend(Transform upper, Transform mid, Transform end, Quaternion upper0, Quaternion mid0, Vector3 target, Vector3 pole, float w)
        {
            TwoBone(upper, mid, end, target, pole);
            Quaternion u = upper.localRotation, m = mid.localRotation;
            upper.localRotation = Quaternion.Slerp(upper0, u, w);
            mid.localRotation = Quaternion.Slerp(mid0, m, w);
        }

        static void TwoBone(Transform upper, Transform mid, Transform end, Vector3 target, Vector3 pole)
        {
            float a = Vector3.Distance(upper.position, mid.position), b = Vector3.Distance(mid.position, end.position);
            Vector3 root = upper.position;
            Vector3 toT = target - root;
            float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(a - b) + 1e-3f, a + b - 1e-3f);
            Vector3 dir = toT.normalized;
            Vector3 poleDir = Vector3.ProjectOnPlane(pole, dir);
            if (poleDir.sqrMagnitude < 1e-6f) poleDir = Vector3.ProjectOnPlane(Vector3.up, dir);
            poleDir.Normalize();
            float x = (a * a - b * b + d * d) / (2f * d);
            float h = Mathf.Sqrt(Mathf.Max(0f, a * a - x * x));
            Vector3 elbow = root + dir * x + poleDir * h;
            Aim(upper, mid, elbow - upper.position);
            Aim(mid, end, root + dir * d - mid.position);
        }

        static void Aim(Transform t, Transform child, Vector3 dir)
        {
            Vector3 cur = child.position - t.position;
            if (cur.sqrMagnitude < 1e-8f || dir.sqrMagnitude < 1e-8f) return;
            t.rotation = Quaternion.FromToRotation(cur.normalized, dir.normalized) * t.rotation;
        }
    }

    /// <summary>
    /// Aims a head so the face points at a target. The face direction is measured in the head bone's own space from
    /// the eye bones (Rocketbox rigs), so it does not depend on how the seated rest pose holds the head.
    /// </summary>
    public static class SRHeadAim
    {
        public struct Frame { public Vector3 face, up, eyes; public bool fromEyes; }

        public static Frame Measure(Transform head, Transform body)
        {
            var f = new Frame { face = Quaternion.Inverse(head.rotation) * body.forward, up = Quaternion.Inverse(head.rotation) * body.up, eyes = Vector3.zero };
            Transform l = Deep(head, "Bip01 LEyeBlinkTop") ?? Deep(head, "Bip01 LEye"), r = Deep(head, "Bip01 REyeBlinkTop") ?? Deep(head, "Bip01 REye");
            if (l && r)
            {
                Vector3 across = r.position - l.position;                    // left eye -> right eye
                Vector3 face = Vector3.Cross(across, body.up).normalized;    // perpendicular, horizontal-ish
                if (Vector3.Dot(face, body.forward) < 0f) face = -face;
                Vector3 mid = (l.position + r.position) * 0.5f;
                // the eyes sit in front of the head bone: use that to get the face's tilt too
                Vector3 toEyes = mid - head.position;
                Vector3 upish = Vector3.Cross(face, across).normalized;
                if (Vector3.Dot(upish, body.up) < 0f) upish = -upish;
                f.face = Quaternion.Inverse(head.rotation) * face;
                f.up = Quaternion.Inverse(head.rotation) * upish;
                f.eyes = Quaternion.Inverse(head.rotation) * toEyes;
                f.fromEyes = true;
            }
            return f;
        }

        /// <summary>World rotation for the head so the face looks at target (limited to what a neck can do).</summary>
        public static Quaternion Want(Transform head, Frame f, Transform body, Vector3 target, float maxYaw = 75f, float maxPitch = 40f)
        {
            Vector3 eyes = head.position + head.rotation * f.eyes;
            Vector3 dir = body.InverseTransformDirection(target - eyes);
            if (dir.sqrMagnitude < 1e-6f) return head.rotation;
            float yaw = Mathf.Clamp(Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, -maxYaw, maxYaw);
            float pitch = Mathf.Clamp(Mathf.Atan2(dir.y, new Vector2(dir.x, dir.z).magnitude) * Mathf.Rad2Deg, -maxPitch, maxPitch);
            Vector3 want = body.TransformDirection(Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward);
            Quaternion faceNow = Quaternion.LookRotation(f.face, f.up);                // head-local face frame
            return Quaternion.LookRotation(want, body.up) * Quaternion.Inverse(faceNow);
        }

        static Transform Deep(Transform root, string name)
        {
            foreach (Transform c in root)
            {
                if (c.name == name) return c;
                var r = Deep(c, name);
                if (r) return r;
            }
            return null;
        }
    }
}
