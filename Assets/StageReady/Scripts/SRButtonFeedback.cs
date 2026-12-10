using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Visual and audio feedback for a physical poke button (Meta XR Interaction SDK).
    /// Hover() / Unhover() / Press() / Release() are wired to an InteractableUnityEventWrapper
    /// on the button's PokeInteractable by SRInteractions (editor).
    /// </summary>
    public class SRButtonFeedback : MonoBehaviour
    {
        [Tooltip("The moving cap of the button.")]
        public Transform cap;
        public Renderer capRenderer;
        public Color idleColor = new Color(0.10f, 0.45f, 0.95f);
        public Color hoverColor = new Color(0.30f, 0.65f, 1.00f);
        public Color pressedColor = new Color(0.15f, 0.85f, 0.45f);
        [Tooltip("How far the cap travels in when pressed (metres).")]
        public float pressDepth = 0.008f;
        public AudioSource clickSound;

        Vector3 m_Rest;
        bool m_Hover, m_Pressed;
        MaterialPropertyBlock m_Block;
        static readonly int s_BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int s_Emission = Shader.PropertyToID("_EmissionColor");

        void Awake()
        {
            m_Block = new MaterialPropertyBlock();
            if (cap) m_Rest = cap.localPosition;
            Apply();
        }

        public void Hover() { m_Hover = true; Apply(); }
        public void Unhover() { m_Hover = false; Apply(); }
        public void Press()
        {
            m_Pressed = true; Apply();
            if (clickSound) clickSound.Play();
        }
        public void Release() { m_Pressed = false; Apply(); }

        void Apply()
        {
            if (cap) cap.localPosition = m_Rest + (m_Pressed ? new Vector3(0, 0, pressDepth) : Vector3.zero);
            if (!capRenderer) return;
            Color c = m_Pressed ? pressedColor : m_Hover ? hoverColor : idleColor;
            capRenderer.GetPropertyBlock(m_Block);
            m_Block.SetColor(s_BaseColor, c);
            m_Block.SetColor(s_Emission, c * (m_Pressed ? 1.2f : m_Hover ? 0.6f : 0.25f));
            capRenderer.SetPropertyBlock(m_Block);
        }
    }
}
