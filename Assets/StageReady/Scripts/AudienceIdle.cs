using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Makes a seated crowd look alive: each person's torso sways a little and the head
    /// drifts, with a different timing per person. Heads also turn partly towards the
    /// speaker (the VR camera by default), which is useful pressure for rehearsal.
    /// Put this on the parent of the people. Each person needs children named "Torso" and
    /// "Head" (Head may be a child of Torso).
    /// </summary>
    public class AudienceIdle : MonoBehaviour
    {
        [Header("Idle motion")]
        [Tooltip("Torso sway in degrees.")]
        [Range(0f, 10f)] public float torsoSwayDegrees = 2.2f;
        [Tooltip("Idle head movement in degrees.")]
        [Range(0f, 20f)] public float headDegrees = 6f;
        [Tooltip("Overall speed of the idle motion.")]
        [Min(0f)] public float speed = 0.35f;

        [Header("Attention")]
        [Tooltip("What heads look at. Leave empty to use the main (VR) camera.")]
        public Transform attentionTarget;
        [Tooltip("0 = ignore the speaker, 1 = everyone stares at the speaker.")]
        [Range(0f, 1f)] public float attention = 0.55f;
        [Range(0f, 80f)] public float maxHeadYaw = 35f;
        [Range(0f, 45f)] public float maxHeadPitch = 18f;

        struct Person
        {
            public Transform torso, head;
            public Quaternion torsoBase, headBase;
            public float phase, rate, interest;
        }

        Person[] m_People;

        void Awake()
        {
            var list = new System.Collections.Generic.List<Person>();
            foreach (Transform person in transform)
            {
                Transform torso = FindDeep(person, "Torso");
                Transform head = FindDeep(person, "Head");
                if (!torso && !head) continue;
                list.Add(new Person
                {
                    torso = torso,
                    head = head,
                    torsoBase = torso ? torso.localRotation : Quaternion.identity,
                    headBase = head ? head.localRotation : Quaternion.identity,
                    phase = Random.Range(0f, 100f),
                    rate = Random.Range(0.7f, 1.3f),
                    interest = Random.Range(0.4f, 1.2f)
                });
            }
            m_People = list.ToArray();
        }

        void LateUpdate()
        {
            Transform target = attentionTarget;
            if (!target && Camera.main) target = Camera.main.transform;
            float time = Time.time * speed;

            for (int i = 0; i < m_People.Length; i++)
            {
                ref Person p = ref m_People[i];
                float t = time * p.rate + p.phase;

                if (p.torso)
                {
                    float pitch = Noise(t, 0.1f) * torsoSwayDegrees;
                    float yaw = Noise(t * 0.7f, 3.3f) * torsoSwayDegrees * 0.6f;
                    float roll = Noise(t * 0.8f, 7.7f) * torsoSwayDegrees * 0.8f;
                    p.torso.localRotation = p.torsoBase * Quaternion.Euler(pitch, yaw, roll);
                }

                if (p.head)
                {
                    Quaternion idle = Quaternion.Euler(Noise(t * 1.3f, 11f) * headDegrees * 0.6f,
                                                       Noise(t * 0.9f, 17f) * headDegrees, 0f);
                    Quaternion look = Quaternion.identity;
                    if (target && p.head.parent)
                    {
                        // Direction to the target in the head's parent space (people face their local +Z).
                        Vector3 local = p.head.parent.InverseTransformPoint(target.position) - p.head.localPosition;
                        float yaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -maxHeadYaw, maxHeadYaw);
                        float flat = new Vector2(local.x, local.z).magnitude;
                        float pitch = Mathf.Clamp(-Mathf.Atan2(local.y, flat) * Mathf.Rad2Deg, -maxHeadPitch, maxHeadPitch);
                        look = Quaternion.Euler(pitch, yaw, 0f);
                    }
                    float w = Mathf.Clamp01(attention * p.interest);
                    p.head.localRotation = p.headBase * Quaternion.Slerp(Quaternion.identity, look, w) * idle;
                }
            }
        }

        static float Noise(float t, float seed) => (Mathf.PerlinNoise(t, seed) - 0.5f) * 2f;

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
    }
}
