using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Cycles slide textures on one or more screens (LED wall, confidence monitor, backstage TV)
    /// with a short crossfade. Call Next()/Previous() from a clicker to change slides by hand.
    /// Works with the StageReady/LEDScreen shader (crossfade) and any shader with a _BaseMap.
    /// </summary>
    public class SlideCarousel : MonoBehaviour
    {
        [Header("Content")]
        public Texture2D[] slides;
        [Tooltip("Renderers that show the slides.")]
        public Renderer[] screens;
        public int startIndex = 0;

        [Tooltip("Show the speaker's own slides (SlideLibrary folder) instead of the samples when there are any.")]
        public bool useMySlides = true;

        [Header("Timing")]
        [Tooltip("Advance automatically every N seconds (0 = manual only).")]
        [Min(0f)] public float secondsPerSlide = 8f;
        [Min(0.01f)] public float crossfadeSeconds = 0.6f;
        [Tooltip("After a manual Next/Previous, wait this long before auto-advancing again.")]
        [Min(0f)] public float manualHoldSeconds = 20f;

        [Header("Shader properties")]
        public string textureProperty = "_BaseMap";
        public string previousTextureProperty = "_PrevMap";
        public string blendProperty = "_Blend";

        public int CurrentIndex => m_Index;

        /// <summary>Raised when the deck on any of your-slides screens changes slide (index, count).</summary>
        public static event System.Action<int, int> SlideChanged;
        static readonly System.Collections.Generic.List<SlideCarousel> s_All = new System.Collections.Generic.List<SlideCarousel>();
        static bool s_Syncing;
        static float s_LastManual = -10f;
        /// <summary>Number of manual slide changes (tests).</summary>
        public static int ManualChanges { get; private set; }
        public int Count => slides != null ? slides.Length : 0;

        Texture2D[] m_BuiltIn;
        float m_BuiltInSeconds;

        void OnDestroy() { SlideLibrary.Changed -= UseLibrary; s_All.Remove(this); }

        /// <summary>Switches to the speaker's slides (or back to the samples) after SlideLibrary.Reload().</summary>
        void UseLibrary()
        {
            if (!useMySlides) return;
            bool mine = SlideLibrary.HasCustom;
            slides = mine ? SlideLibrary.Slides : m_BuiltIn;
            secondsPerSlide = mine ? 0f : m_BuiltInSeconds;
            m_Index = m_Previous = 0;
            m_Timer = 0f; m_Fade = 1f; m_Hold = 0f;
            enabled = slides != null && slides.Length > 0;
            if (enabled) Apply();
        }

        int m_Index, m_Previous;
        float m_Timer, m_Fade = 1f, m_Hold;
        MaterialPropertyBlock m_Block;
        int m_TexId, m_PrevId, m_BlendId;

        void Awake()
        {
            m_Block = new MaterialPropertyBlock();
            m_TexId = Shader.PropertyToID(textureProperty);
            m_PrevId = Shader.PropertyToID(previousTextureProperty);
            m_BlendId = Shader.PropertyToID(blendProperty);
            m_BuiltIn = slides;
            m_BuiltInSeconds = secondsPerSlide;
            if (!s_All.Contains(this)) s_All.Add(this);
            SlideLibrary.Changed += UseLibrary;
            if (useMySlides) SlideLibrary.EnsureLoaded();
            if (useMySlides && SlideLibrary.HasCustom)
            {
                slides = SlideLibrary.Slides;
                secondsPerSlide = 0f;   // your own deck: you advance it
                startIndex = 0;
            }
            if (slides == null || slides.Length == 0) { enabled = false; return; }
            m_Index = m_Previous = Mathf.Clamp(startIndex, 0, slides.Length - 1);
            Apply();
        }

        void Update()
        {
            if (m_Fade < 1f)
            {
                m_Fade = Mathf.Min(1f, m_Fade + Time.deltaTime / crossfadeSeconds);
                Apply();
            }
            if (m_Hold > 0f) { m_Hold -= Time.deltaTime; return; }
            if (secondsPerSlide <= 0f) return;
            m_Timer += Time.deltaTime;
            if (m_Timer >= secondsPerSlide) Show(m_Index + 1);
        }

        /// <summary>Advance one slide (hook this to the clicker's Activate event).</summary>
        /// <remarks>
        /// One press can reach several screens (clicker, ray, poke button and the B / Y buttons all end up here, and the
        /// LED wall, confidence monitor and backstage TV mirror each other), so presses within 0.3 s count once.
        /// Your own deck does not wrap around: Next on the last slide stays there.
        /// </remarks>
        public void Next() => Step(+1);
        public void Previous() => Step(-1);

        void Step(int dir)
        {
            if (Time.unscaledTime - s_LastManual < 0.3f) return;
            s_LastManual = Time.unscaledTime;
            if (slides == null || slides.Length == 0) return;
            int target = m_Index + dir;
            if (secondsPerSlide <= 0f) target = Mathf.Clamp(target, 0, slides.Length - 1);   // your deck: no wrap
            if (target == m_Index) { m_Hold = manualHoldSeconds; return; }
            ManualChanges++;
            Show(target);
            m_Hold = manualHoldSeconds;
            foreach (var c in s_All) if (c && c != this && c.useMySlides == useMySlides) c.m_Hold = c.manualHoldSeconds;
        }

        public void Show(int index)
        {
            if (slides == null || slides.Length == 0) return;
            m_Previous = m_Index;
            m_Index = (index % slides.Length + slides.Length) % slides.Length;
            m_Timer = 0f;
            m_Fade = 0f;
            Apply();
            if (s_Syncing) return;
            // keep the other screens showing the same deck on the same slide
            s_Syncing = true;
            try
            {
                foreach (var c in s_All)
                    if (c && c != this && c.isActiveAndEnabled && c.useMySlides == useMySlides && c.Count == Count && c.m_Index != m_Index) c.Show(m_Index);
            }
            finally { s_Syncing = false; }
            if (useMySlides) SlideChanged?.Invoke(m_Index, Count);
        }

        void Apply()
        {
            if (screens == null) return;
            Texture2D cur = slides[m_Index];
            Texture2D prev = slides[m_Previous];
            foreach (var r in screens)
            {
                if (!r) continue;
                r.GetPropertyBlock(m_Block);
                if (cur) m_Block.SetTexture(m_TexId, cur);
                if (prev) m_Block.SetTexture(m_PrevId, prev);
                m_Block.SetFloat(m_BlendId, m_Fade);
                r.SetPropertyBlock(m_Block);
            }
        }
    }
}
