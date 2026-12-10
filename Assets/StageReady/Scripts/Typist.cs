using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Makes a rigged board member type on their laptop now and then: bursts of finger taps with a small wrist
    /// movement, then a pause with the hands resting. The keyboard sound plays only during the bursts, so what you
    /// hear always matches what you see. GazeDirector makes them look at the screen while they type.
    /// </summary>
    public class Typist : MonoBehaviour
    {
        public Transform[] hands;     // left, right hand bones
        public Transform[] fingers;   // first finger segments (index..little) of both hands
        public AudioSource keys;      // typing sound at the laptop
        public Vector2 burstSeconds = new Vector2(2.5f, 6f);
        public Vector2 pauseSeconds = new Vector2(3f, 9f);
        [Range(0f, 30f)] public float tapDegrees = 7f;   // ~1 cm fingertip travel: just touches the keys

        public bool IsTyping { get; private set; }

        Quaternion[] m_HandBase, m_FingerBase;
        float[] m_Tap;
        float m_Until, m_NextTap, m_Volume;

        void Start()
        {
            m_HandBase = new Quaternion[hands.Length];
            for (int i = 0; i < hands.Length; i++) if (hands[i]) m_HandBase[i] = hands[i].localRotation;
            m_FingerBase = new Quaternion[fingers.Length];
            for (int i = 0; i < fingers.Length; i++) if (fingers[i]) m_FingerBase[i] = fingers[i].localRotation;
            m_Tap = new float[fingers.Length];
            m_Until = Time.time + Random.Range(1f, 5f);
            if (keys) { m_Volume = keys.volume; keys.loop = true; keys.playOnAwake = false; keys.Stop(); }
        }

        void LateUpdate()
        {
            float now = Time.time;
            if (now > m_Until)
            {
                IsTyping = !IsTyping;
                m_Until = now + (IsTyping ? Random.Range(burstSeconds.x, burstSeconds.y) : Random.Range(pauseSeconds.x, pauseSeconds.y));
                if (keys && keys.clip)
                {
                    if (IsTyping) { keys.time = Random.Range(0f, keys.clip.length * 0.8f); keys.volume = m_Volume; keys.Play(); }
                    else keys.Stop();
                }
            }

            Vector3 right = transform.right;
            // wrists: a small, slightly uneven bob while typing
            for (int i = 0; i < hands.Length; i++)
            {
                if (!hands[i]) continue;
                hands[i].localRotation = m_HandBase[i];
                if (IsTyping)
                {
                    float a = Mathf.Sin(now * 7.3f + i * 1.9f) * 1.6f + Mathf.Sin(now * 12.1f + i) * 0.8f;
                    hands[i].rotation = Quaternion.AngleAxis(a, right) * hands[i].rotation;
                }
            }
            // fingers: quick individual taps
            if (IsTyping && now > m_NextTap)
            {
                m_Tap[Random.Range(0, m_Tap.Length)] = now + 0.07f;
                m_NextTap = now + Random.Range(0.06f, 0.14f);
            }
            for (int i = 0; i < fingers.Length; i++)
            {
                if (!fingers[i]) continue;
                fingers[i].localRotation = m_FingerBase[i];
                if (now < m_Tap[i]) fingers[i].rotation = Quaternion.AngleAxis(tapDegrees, right) * fingers[i].rotation;
            }
        }
    }
}
