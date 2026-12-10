using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Face animation for a rigged Rocketbox person (facial bones, no blend shapes):
    ///  - lip sync: the jaw, lips and mouth corners follow the loudness of the voice AudioSource
    ///    (or move procedurally while <see cref="talking"/> is set and there is no audio, e.g. captions on the headset),
    ///  - natural blinks, brow lifts on stressed syllables, a smile and a yawn.
    /// Runs after head/gaze scripts and only touches face bones.
    /// </summary>
    [DefaultExecutionOrder(300)]
    public class SRFace : MonoBehaviour
    {
        [Tooltip("The voice to lip-sync to (set by the Q&A scripts). Empty = only procedural mouth while 'talking'.")]
        public AudioSource voice;
        [Tooltip("Move the mouth procedurally (whispering, captions-only speech).")]
        public bool talking;
        [Range(0f, 1f)] public float smile;
        [Tooltip("Jaw opening at full loudness (degrees).")]
        public float maxJaw = 8f;
        [Tooltip("Testing: hold the mouth this open (0..1). -1 = off.")]
        public float debugOpen = -1f;

        Transform m_Jaw, m_UpperLip, m_BottomLip, m_CornerL, m_CornerR, m_LidTL, m_LidBL, m_LidTR, m_LidBR, m_BrowL, m_BrowR, m_BrowM;
        Quaternion m_Jaw0, m_LidTL0, m_LidBL0, m_LidTR0, m_LidBR0;
        Vector3 m_CornerL0, m_CornerR0, m_BrowL0, m_BrowR0, m_BrowM0, m_UpperLip0;
        Vector3 m_JawAxis, m_LidAxisTL, m_LidAxisBL, m_LidAxisTR, m_LidAxisBR;
        float m_JawSign = 1f, m_LidSignT = 1f, m_LidSignB = -1f;
        readonly float[] m_Buf = new float[512];
        float m_Open, m_Wide, m_Brow, m_NextBlink, m_BlinkT = -1f, m_Yawn = -1f, m_Seed;
        bool m_Ok;

        public bool IsSpeaking => (voice && voice.isPlaying) || talking;

        void Awake()
        {
            m_Seed = Random.value * 100f;
            m_Jaw = Find("Bip01 MJaw"); m_UpperLip = Find("Bip01 MUpperLip"); m_BottomLip = Find("Bip01 MBottomLip");
            m_CornerL = Find("Bip01 LMouthCorner"); m_CornerR = Find("Bip01 RMouthCorner");
            m_LidTL = Find("Bip01 LEyeBlinkTop"); m_LidBL = Find("Bip01 LEyeBlinkBottom");
            m_LidTR = Find("Bip01 REyeBlinkTop"); m_LidBR = Find("Bip01 REyeBlinkBottom");
            m_BrowL = Find("Bip01 LInnerEyebrow"); m_BrowR = Find("Bip01 RInnerEyebrow"); m_BrowM = Find("Bip01 MMiddleEyebrow");
            m_Ok = m_Jaw;
            if (!m_Ok) { enabled = false; return; }

            Vector3 right = transform.right, fwd = transform.forward, up = transform.up;
            m_Jaw0 = m_Jaw.localRotation;
            m_JawAxis = m_Jaw.InverseTransformDirection(right);
            // which way is "open": a point on the chin must move down
            m_JawSign = SignFor(m_Jaw, right, m_Jaw.position + fwd * 0.07f - up * 0.03f, -1f);
            if (m_LidTL) { m_LidTL0 = m_LidTL.localRotation; m_LidAxisTL = m_LidTL.InverseTransformDirection(right); m_LidSignT = SignFor(m_LidTL, right, m_LidTL.position + fwd * 0.03f, -1f); }
            if (m_LidTR) { m_LidTR0 = m_LidTR.localRotation; m_LidAxisTR = m_LidTR.InverseTransformDirection(right); }
            if (m_LidBL) { m_LidBL0 = m_LidBL.localRotation; m_LidAxisBL = m_LidBL.InverseTransformDirection(right); m_LidSignB = SignFor(m_LidBL, right, m_LidBL.position + fwd * 0.03f, 1f); }
            if (m_LidBR) { m_LidBR0 = m_LidBR.localRotation; m_LidAxisBR = m_LidBR.InverseTransformDirection(right); }
            if (m_CornerL) m_CornerL0 = m_CornerL.localPosition;
            if (m_CornerR) m_CornerR0 = m_CornerR.localPosition;
            if (m_BrowL) m_BrowL0 = m_BrowL.localPosition;
            if (m_BrowR) m_BrowR0 = m_BrowR.localPosition;
            if (m_BrowM) m_BrowM0 = m_BrowM.localPosition;
            if (m_UpperLip) m_UpperLip0 = m_UpperLip.localPosition;
            m_NextBlink = Time.time + Random.Range(0.5f, 4f);
        }

        /// <summary>+1 or -1: the rotation sign about 'axis' that moves 'probe' in direction 'want' (vertical).</summary>
        static float SignFor(Transform bone, Vector3 axis, Vector3 probe, float want)
        {
            var q = Quaternion.AngleAxis(10f, axis);
            Vector3 moved = bone.position + q * (probe - bone.position);
            return Mathf.Sign((moved.y - probe.y) * want) >= 0 ? 1f : -1f;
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

        public void Yawn() { if (m_Yawn < 0f && !IsSpeaking) m_Yawn = 0f; }

        void LateUpdate()
        {
            if (!m_Ok) return;
            float dt = Time.deltaTime, t = Time.time;

            // ---- how open the mouth should be
            float target = 0f, wideTarget = 0f;
            if (voice && voice.isPlaying)
            {
                voice.GetOutputData(m_Buf, 0);
                float sum = 0f;
                for (int i = 0; i < m_Buf.Length; i++) sum += m_Buf[i] * m_Buf[i];
                float rms = Mathf.Sqrt(sum / m_Buf.Length) * voice.volume;
                target = Mathf.Clamp01((rms - 0.008f) * 9f);
                wideTarget = Mathf.PerlinNoise(t * 3.1f, m_Seed) ;            // vary between "ah"/"ee" and "oo" shapes
            }
            else if (talking)
            {
                float syll = Mathf.Max(0f, Mathf.Sin(t * 10.5f + Mathf.PerlinNoise(t * 1.7f, m_Seed) * 6f));
                target = syll * (0.35f + 0.5f * Mathf.PerlinNoise(t * 2.3f, m_Seed + 3f));
                wideTarget = Mathf.PerlinNoise(t * 2.7f, m_Seed + 7f);
            }
            if (debugOpen >= 0f) target = debugOpen;
            float k = target > m_Open ? 1f - Mathf.Exp(-dt * 28f) : 1f - Mathf.Exp(-dt * 14f);   // fast open, softer close
            m_Open = Mathf.Lerp(m_Open, target, k);
            m_Wide = Mathf.Lerp(m_Wide, wideTarget, 1f - Mathf.Exp(-dt * 8f));
            if (m_Open > 0.75f) m_Brow = 1f;                                                      // stressed syllable
            m_Brow = Mathf.MoveTowards(m_Brow, 0f, dt * 2.2f);

            // ---- yawn (bored listeners)
            float yawn = 0f;
            if (m_Yawn >= 0f)
            {
                m_Yawn += dt / 2.6f;
                yawn = Mathf.Sin(Mathf.Clamp01(m_Yawn) * Mathf.PI);
                if (m_Yawn >= 1f) m_Yawn = -1f;
            }

            float jawDeg = m_Open * maxJaw + yawn * maxJaw * 1.9f;
            m_Jaw.localRotation = m_Jaw0 * Quaternion.AngleAxis(m_JawSign * jawDeg, m_JawAxis);

            // ---- mouth corners: wider for "ee", narrower for "oo", up for a smile (metres in the face's space)
            Vector3 up = transform.up, right = transform.right;
            float s = smile;
            if (m_CornerL)
            {
                Vector3 off = right * (-(0.002f * (m_Wide - 0.5f) * m_Open * 2f) - 0.0025f * s) + up * (0.0025f * s);
                m_CornerL.localPosition = m_CornerL0 + m_CornerL.parent.InverseTransformVector(off);
            }
            if (m_CornerR)
            {
                Vector3 off = right * ((0.002f * (m_Wide - 0.5f) * m_Open * 2f) + 0.0025f * s) + up * (0.0025f * s);
                m_CornerR.localPosition = m_CornerR0 + m_CornerR.parent.InverseTransformVector(off);
            }
            if (m_UpperLip) m_UpperLip.localPosition = m_UpperLip0 + m_UpperLip.parent.InverseTransformVector(up * (0.0012f * m_Open));

            // ---- brows
            float brow = 0.003f * m_Brow + 0.0015f * s + 0.002f * yawn;
            if (m_BrowL) m_BrowL.localPosition = m_BrowL0 + m_BrowL.parent.InverseTransformVector(up * brow);
            if (m_BrowR) m_BrowR.localPosition = m_BrowR0 + m_BrowR.parent.InverseTransformVector(up * brow);
            if (m_BrowM) m_BrowM.localPosition = m_BrowM0 + m_BrowM.parent.InverseTransformVector(up * brow * 0.6f);

            // ---- blinks (every 2-6 s, 0.15 s long; eyes squint a little in a yawn)
            if (m_BlinkT < 0f && t >= m_NextBlink) m_BlinkT = 0f;
            float blink = 0f;
            if (m_BlinkT >= 0f)
            {
                m_BlinkT += dt / 0.16f;
                blink = Mathf.Sin(Mathf.Clamp01(m_BlinkT) * Mathf.PI);
                if (m_BlinkT >= 1f) { m_BlinkT = -1f; m_NextBlink = t + Random.Range(2f, 6f) * (Random.value < 0.15f ? 0.25f : 1f); }
            }
            blink = Mathf.Max(blink, yawn * 0.7f);
            if (m_LidTL) m_LidTL.localRotation = m_LidTL0 * Quaternion.AngleAxis(m_LidSignT * 28f * blink, m_LidAxisTL);
            if (m_LidTR) m_LidTR.localRotation = m_LidTR0 * Quaternion.AngleAxis(m_LidSignT * 28f * blink, m_LidAxisTR);
            if (m_LidBL) m_LidBL.localRotation = m_LidBL0 * Quaternion.AngleAxis(m_LidSignB * 8f * blink, m_LidAxisBL);
            if (m_LidBR) m_LidBR.localRotation = m_LidBR0 * Quaternion.AngleAxis(m_LidSignB * 8f * blink, m_LidAxisBR);
        }

        // ------------------------------------------------------------------ editor / test helpers
        /// <summary>Forces a mouth shape (0..1) for previews.</summary>
        public void Preview(float open, float smileAmount)
        {
            if (!m_Ok) Awake();
            if (!m_Ok) return;
            m_Jaw.localRotation = m_Jaw0 * Quaternion.AngleAxis(m_JawSign * open * maxJaw, m_JawAxis);
            smile = smileAmount;
        }
    }
}
