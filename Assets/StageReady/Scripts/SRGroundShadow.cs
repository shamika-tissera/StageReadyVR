// Stage Ready - keeps a prop's blob shadow on the ground under it.
//
// The props' soft shadows are flat quads (M_BlobShadow) parented to the prop, so when you picked a prop up the
// shadow rode along with it, stuck to its base. This component goes on the shadow quad: every frame, after the
// grab and physics have moved the prop, it puts the shadow back on whatever surface is under the prop (table,
// podium, floor), lying flat on that surface, and fades and spreads it the higher the prop is lifted, the way a
// real contact shadow does. At rest it sits exactly where it was authored.
using UnityEngine;

namespace StageReady
{
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(1000)]   // after the grab and physics have moved the prop this frame
    [RequireComponent(typeof(Renderer))]
    public class SRGroundShadow : MonoBehaviour
    {
        [Tooltip("Height above the surface (m) at which the shadow has faded out completely.")]
        public float fadeHeight = 0.45f;
        [Tooltip("How much wider the shadow gets per metre of height (softer, as a real shadow spreads).")]
        public float spreadPerMetre = 1.2f;
        [Tooltip("How far down to look for a surface (m).")]
        public float maxDrop = 3f;

        Renderer m_Renderer;
        Transform m_Prop;
        Rigidbody m_PropBody;
        Collider[] m_PropColliders;
        MaterialPropertyBlock m_Block;
        Color m_BaseColor;
        Vector3 m_Scale0;            // authored local scale
        Quaternion m_FlatRotation;   // authored world rotation (lying flat on a level surface)
        Vector3 m_HorizontalOffset;  // authored offset of the shadow from the prop's centre, in world x/z
        float m_Lift0;               // authored height of the quad above the surface (avoids z-fighting)
        float m_Bottom0;             // authored gap between the prop's lowest point and the surface
        bool m_Ready;
        static readonly int k_BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly RaycastHit[] s_Hits = new RaycastHit[16];

        void Start()
        {
            m_Renderer = GetComponent<Renderer>();
            m_PropBody = GetComponentInParent<Rigidbody>();
            m_Prop = m_PropBody ? m_PropBody.transform : transform.parent;
            if (!m_Prop) { enabled = false; return; }
            m_PropColliders = m_Prop.GetComponentsInChildren<Collider>(true);
            var mat = m_Renderer.sharedMaterial;
            m_BaseColor = mat && mat.HasProperty(k_BaseColor) ? mat.GetColor(k_BaseColor) : new Color(0f, 0f, 0f, 0.6f);
            m_Block = new MaterialPropertyBlock();
            m_Scale0 = transform.localScale;
            m_FlatRotation = transform.rotation;

            Vector3 centre = PropCentre();
            m_HorizontalOffset = Vector3.ProjectOnPlane(transform.position - centre, Vector3.up);
            if (Ground(out RaycastHit hit))
            {
                m_Lift0 = Mathf.Clamp(transform.position.y - hit.point.y, 0.0005f, 0.01f);
                m_Bottom0 = Mathf.Max(0f, PropBottom() - hit.point.y);
            }
            else
            {
                m_Lift0 = 0.002f;
                m_Bottom0 = 0f;
            }
            m_Ready = true;
        }

        void LateUpdate()
        {
            if (!m_Ready) return;
            if (!Ground(out RaycastHit hit))
            {
                m_Renderer.enabled = false;   // nothing under it (held out over a gap): no shadow
                return;
            }
            float height = Mathf.Max(0f, PropBottom() - hit.point.y - m_Bottom0);
            float fade = 1f - Mathf.Clamp01(height / Mathf.Max(0.01f, fadeHeight));
            m_Renderer.enabled = fade > 0.01f;
            if (!m_Renderer.enabled) return;

            // flat on the surface under the prop, at the authored offset, not following the prop's tilt or height
            transform.position = hit.point + hit.normal * m_Lift0;
            transform.rotation = Quaternion.FromToRotation(Vector3.up, hit.normal) * m_FlatRotation;
            transform.localScale = m_Scale0 * (1f + height * spreadPerMetre);

            m_Renderer.GetPropertyBlock(m_Block);
            var c = m_BaseColor;
            c.a *= fade;
            m_Block.SetColor(k_BaseColor, c);
            m_Renderer.SetPropertyBlock(m_Block);
        }

        Vector3 PropCentre()
        {
            bool any = false;
            Bounds b = default;
            foreach (var col in m_PropColliders)
            {
                if (!col || !col.enabled || col.isTrigger) continue;
                if (!any) { b = col.bounds; any = true; }
                else b.Encapsulate(col.bounds);
            }
            return any ? b.center : m_Prop.position;
        }

        float PropBottom()
        {
            float y = float.MaxValue;
            foreach (var col in m_PropColliders)
                if (col && col.enabled && !col.isTrigger) y = Mathf.Min(y, col.bounds.min.y);
            return y == float.MaxValue ? m_Prop.position.y : y;
        }

        /// <summary>The nearest solid surface straight down from the prop (ignoring the prop itself and triggers).</summary>
        bool Ground(out RaycastHit best)
        {
            best = default;
            Vector3 from = PropCentre() + m_HorizontalOffset;
            int n = Physics.RaycastNonAlloc(from, Vector3.down, s_Hits, maxDrop, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                var h = s_Hits[i];
                if (!h.collider || IsProp(h.collider)) continue;
                if (h.distance < nearest) { nearest = h.distance; best = h; found = true; }
            }
            return found;
        }

        bool IsProp(Collider c)
        {
            if (m_PropBody && c.attachedRigidbody == m_PropBody) return true;
            foreach (var pc in m_PropColliders) if (pc == c) return true;
            return false;
        }
    }
}
