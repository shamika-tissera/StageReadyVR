using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Backstage cue light by the stage door. Shows a steady red "standby" lamp, then switches
    /// to a blinking green "go" lamp and plays a chime when the speaker walks up to it.
    /// </summary>
    public class CueLight : MonoBehaviour
    {
        public Light lamp;
        [Tooltip("Renderer of the visible bulb (its _BaseColor is tinted).")]
        public Renderer bulb;
        public Color standbyColor = new Color(1f, 0.12f, 0.08f);
        public Color goColor = new Color(0.15f, 1f, 0.3f);
        [Tooltip("Blinks per second while on 'go'.")]
        [Min(0f)] public float blinkRate = 1.2f;

        [Header("Trigger")]
        [Tooltip("Who to watch. Leave empty to use the main (VR) camera.")]
        public Transform watched;
        [Min(0.1f)] public float triggerRadius = 2.5f;
        public AudioSource chime;
        [Tooltip("Seconds before the chime can play again.")]
        [Min(0f)] public float chimeCooldown = 10f;

        bool m_Go;
        float m_LastChime = -999f;
        MaterialPropertyBlock m_Block;
        static readonly int k_BaseColor = Shader.PropertyToID("_BaseColor");

        void Awake() => m_Block = new MaterialPropertyBlock();

        void Update()
        {
            Transform who = watched ? watched : (Camera.main ? Camera.main.transform : null);
            bool near = who && Vector3.Distance(who.position, transform.position) <= triggerRadius;
            if (near && !m_Go && Time.time - m_LastChime > chimeCooldown)
            {
                if (chime) chime.Play();
                m_LastChime = Time.time;
            }
            m_Go = near;

            Color c = standbyColor;
            if (m_Go)
            {
                bool on = Mathf.Repeat(Time.time * blinkRate, 1f) < 0.6f;
                c = on ? goColor : goColor * 0.15f;
            }
            if (lamp) lamp.color = c;
            if (bulb)
            {
                bulb.GetPropertyBlock(m_Block);
                m_Block.SetColor(k_BaseColor, c);
                bulb.SetPropertyBlock(m_Block);
            }
        }
    }
}
