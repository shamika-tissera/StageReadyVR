using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Moving-head stage light. Pans the yoke and tilts the head smoothly using
    /// Perlin noise (organic wandering) or sine waves (regular sweeps), and can
    /// slowly cycle the beam colour.
    /// Hierarchy: this object (mount) > panPivot (rotates around its local Y)
    ///            > tiltPivot (rotates around its local X, light shines along +Z).
    /// </summary>
    [DisallowMultipleComponent]
    public class MovingHeadLight : MonoBehaviour
    {
        public enum MotionMode { PerlinNoise, Sine }

        [Header("Parts")]
        [Tooltip("Yoke transform that pans left/right (local Y axis).")]
        public Transform panPivot;
        [Tooltip("Head transform that tilts up/down (local X axis). The spot light points along its +Z.")]
        public Transform tiltPivot;
        public Light spotLight;
        [Tooltip("Optional visible beam cone (uses the StageReady/AdditiveBeam shader).")]
        public Renderer beamRenderer;

        [Header("Motion")]
        public MotionMode mode = MotionMode.PerlinNoise;
        [Tooltip("Maximum pan either side of the centre, in degrees.")]
        [Range(0f, 180f)] public float panRange = 35f;
        [Tooltip("Maximum tilt either side of the centre, in degrees.")]
        [Range(0f, 90f)] public float tiltRange = 18f;
        [Tooltip("Offset added to the pan, in degrees.")]
        public float panCenter = 0f;
        [Tooltip("Offset added to the tilt, in degrees.")]
        public float tiltCenter = 0f;
        [Tooltip("How fast the head moves (cycles per second for Sine, noise speed for Perlin).")]
        [Min(0f)] public float speed = 0.12f;
        [Tooltip("Time offset so several fixtures do not move in sync.")]
        public float phaseOffset = 0f;
        public bool randomizePhaseOnStart = true;

        [Header("Colour")]
        public bool cycleColour = true;
        public Gradient colourCycle = DefaultGradient();
        [Min(1f)] public float colourCycleSeconds = 24f;
        [Tooltip("Brightness of the visible beam relative to the light colour.")]
        [Range(0f, 2f)] public float beamBrightness = 0.35f;

        Quaternion m_PanBase, m_TiltBase;
        MaterialPropertyBlock m_Block;
        static readonly int k_Color = Shader.PropertyToID("_Color");

        void Awake()
        {
            if (panPivot) m_PanBase = panPivot.localRotation;
            if (tiltPivot) m_TiltBase = tiltPivot.localRotation;
            if (randomizePhaseOnStart) phaseOffset += Random.Range(0f, 100f);
            m_Block = new MaterialPropertyBlock();
        }

        void Update()
        {
            float t = Time.time * speed + phaseOffset;
            float pan, tilt;
            if (mode == MotionMode.PerlinNoise)
            {
                // PerlinNoise returns ~0.2-0.8, so re-centre and stretch to roughly -1..1.
                pan = Mathf.Clamp((Mathf.PerlinNoise(t, 0.37f) - 0.5f) * 2.6f, -1f, 1f);
                tilt = Mathf.Clamp((Mathf.PerlinNoise(0.71f, t * 1.3f) - 0.5f) * 2.6f, -1f, 1f);
            }
            else
            {
                pan = Mathf.Sin(t * Mathf.PI * 2f);
                tilt = Mathf.Sin(t * Mathf.PI * 2f * 1.7f + 1f);
            }

            if (panPivot) panPivot.localRotation = m_PanBase * Quaternion.Euler(0f, panCenter + pan * panRange, 0f);
            if (tiltPivot) tiltPivot.localRotation = m_TiltBase * Quaternion.Euler(tiltCenter + tilt * tiltRange, 0f, 0f);

            if (cycleColour && colourCycle != null)
            {
                Color c = colourCycle.Evaluate(Mathf.Repeat(Time.time / colourCycleSeconds + phaseOffset * 0.013f, 1f));
                if (spotLight) spotLight.color = c;
                if (beamRenderer)
                {
                    beamRenderer.GetPropertyBlock(m_Block);
                    m_Block.SetColor(k_Color, c * beamBrightness);
                    beamRenderer.SetPropertyBlock(m_Block);
                }
            }
        }

        static Gradient DefaultGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.85f, 0.65f), 0f),
                    new GradientColorKey(new Color(0.45f, 0.6f, 1f), 0.33f),
                    new GradientColorKey(new Color(1f, 0.45f, 0.8f), 0.66f),
                    new GradientColorKey(new Color(1f, 0.85f, 0.65f), 1f)
                },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return g;
        }
    }
}
