using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Presentation laser pointer. Toggle() is hooked to the grab interactable's Activate
    /// (trigger) event; while on, it draws a thin red beam and a dot where it hits.
    /// </summary>
    public class LaserPointer : MonoBehaviour
    {
        [Tooltip("Where the beam starts; the beam goes along this transform's +Z.")]
        public Transform tip;
        public LineRenderer beam;
        public Transform dot;
        [Min(0.1f)] public float maxDistance = 40f;
        public LayerMask hitLayers = ~0;
        public bool isOn;

        void Start() => SetOn(isOn);

        public void Toggle() => SetOn(!isOn);
        public void On() => SetOn(true);
        public void Off() => SetOn(false);

        public void SetOn(bool on)
        {
            isOn = on;
            if (beam) beam.enabled = on;
            if (dot) dot.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            if (!isOn || !tip) return;
            Vector3 start = tip.position;
            Vector3 end = start + tip.forward * maxDistance;
            bool hit = Physics.Raycast(start, tip.forward, out RaycastHit info, maxDistance, hitLayers, QueryTriggerInteraction.Ignore);
            if (hit) end = info.point;
            if (beam) { beam.SetPosition(0, start); beam.SetPosition(1, end); }
            if (dot)
            {
                dot.gameObject.SetActive(hit);
                if (hit) dot.position = info.point + info.normal * 0.003f;
            }
        }
    }
}
