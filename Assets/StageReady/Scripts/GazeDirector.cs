using System.Collections.Generic;
using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Natural, selective eye contact for a group of seated people (board members or an audience).
    /// Each person keeps choosing what to look at for a few seconds at a time:
    ///   - the speaker (you, the VR camera),
    ///   - their own work (laptop / notepad on the table, or their lap),
    ///   - a neighbour,
    ///   - somewhere neutral ahead.
    /// Heads turn smoothly with a little shoulder rotation for big turns. When you look straight at someone for a
    /// moment, they tend to look back at you (and look away again after a few seconds).
    /// Works on top of AudienceIdle (which adds breathing sway): put both on the parent of the people and set
    /// AudienceIdle.attention to 0 so only this script steers the heads.
    /// </summary>
    [DefaultExecutionOrder(100)] // after AudienceIdle
    public class GazeDirector : MonoBehaviour
    {
        [Header("What they look at (relative chances)")]
        [Range(0f, 1f)] public float speaker = 0.45f;
        [Range(0f, 1f)] public float work = 0.3f;
        [Range(0f, 1f)] public float neighbour = 0.15f;
        [Range(0f, 1f)] public float ahead = 0.1f;

        [Header("How long (seconds, min/max)")]
        public Vector2 speakerDwell = new Vector2(2.5f, 6f);
        public Vector2 workDwell = new Vector2(2f, 6f);
        public Vector2 neighbourDwell = new Vector2(1.2f, 3f);
        public Vector2 aheadDwell = new Vector2(1.5f, 3.5f);

        [Header("Where their work is, in each person's own space (they face +Z, feet at 0)")]
        public Vector3 workPoint = new Vector3(0f, 0.78f, 0.5f);

        [Header("Movement")]
        public float maxHeadYaw = 60f;
        [Tooltip("Keep 0 for baked people: their body (with hands and legs) is one piece, so turning it would slide the hands.")]
        public float maxShoulderTwist = 0f;
        public float maxPitch = 28f;
        [Tooltip("Seconds for a head turn to settle.")]
        public float turnTime = 0.32f;
        [Tooltip("People look back when you look straight at them.")]
        public bool returnEyeContact = true;

        [Header("Noticing you move")]
        [Tooltip("Chance per second that someone near you glances over while you walk (0 = never).")]
        [Range(0f, 2f)] public float noticeMovement = 0.5f;
        [Tooltip("Share of nearby people who glance over after you teleport.")]
        [Range(0f, 1f)] public float noticeTeleport = 0.45f;
        [Tooltip("Beyond this distance (m) people rarely notice you moving.")]
        public float noticeRange = 9f;
        public Vector2 glanceDwell = new Vector2(1.0f, 2.6f);

        enum Target { Speaker, Work, Neighbour, Ahead }

        class Person
        {
            public Transform root, torso, head;
            public Quaternion headBase;
            public bool bone;          // rigged person: the head is a skeleton bone (turned in world space)
            public Typist typist;
            public Target target;
            public Person other;
            public float until, yaw, pitch, twist, vYaw, vPitch, vTwist, lookedAt, glanceAt = -1f;
            public readonly List<Person> near = new List<Person>();
        }

        readonly List<Person> m_People = new List<Person>();
        Transform m_Cam;
        Vector3 m_LastCam;
        bool m_HaveLast;

        void Glance(Person p)
        {
            Pick(p, Target.Speaker);
            p.until = Time.time + Random.Range(glanceDwell.x, glanceDwell.y);   // a short look, then back to what they were doing
        }

        void Awake()
        {
            foreach (Transform p in transform)
            {
                var torso = FindDeep(p, "Torso");
                var head = FindDeep(p, "Head");
                bool bone = false;
                if (!head) { head = FindDeep(p, "Bip01 Head"); bone = head; }
                if (!head) continue;
                m_People.Add(new Person { root = p, torso = torso, head = head, headBase = head.localRotation, bone = bone, typist = p.GetComponent<Typist>() });
            }
            // neighbours: the 3 closest people
            foreach (var a in m_People)
            {
                var sorted = new List<Person>(m_People);
                sorted.Remove(a);
                sorted.Sort((x, y) => (x.root.position - a.root.position).sqrMagnitude.CompareTo((y.root.position - a.root.position).sqrMagnitude));
                for (int i = 0; i < Mathf.Min(3, sorted.Count); i++) a.near.Add(sorted[i]);
            }
            // everyone starts at a different moment
            foreach (var p in m_People) { Pick(p); p.until = Time.time + Random.Range(0f, 3f); }
        }

        void Pick(Person p, Target? forced = null)
        {
            Target t;
            if (forced.HasValue) t = forced.Value;
            else
            {
                float total = speaker + work + neighbour + ahead, r = Random.value * total;
                t = r < speaker ? Target.Speaker : r < speaker + work ? Target.Work : r < speaker + work + neighbour ? Target.Neighbour : Target.Ahead;
                if (t == Target.Neighbour && p.near.Count == 0) t = Target.Ahead;
            }
            p.target = t;
            if (t == Target.Neighbour) p.other = p.near[Random.Range(0, p.near.Count)];
            Vector2 d = t == Target.Speaker ? speakerDwell : t == Target.Work ? workDwell : t == Target.Neighbour ? neighbourDwell : aheadDwell;
            p.until = Time.time + Random.Range(d.x, d.y);
        }

        Vector3 Point(Person p)
        {
            switch (p.target)
            {
                case Target.Speaker: return m_Cam ? m_Cam.position : p.root.TransformPoint(new Vector3(0, 1.3f, 3f));
                case Target.Work: return p.root.TransformPoint(workPoint);
                case Target.Neighbour: return p.other != null && p.other.head ? p.other.head.position + Vector3.up * 0.12f : p.root.TransformPoint(new Vector3(0, 1.3f, 3f));
                default: return p.root.TransformPoint(new Vector3(0f, 1.2f, 4f));
            }
        }

        void LateUpdate()
        {
            if (!m_Cam && Camera.main) m_Cam = Camera.main.transform;
            float now = Time.time, dt = Time.deltaTime;

            // how much you are moving: walking speed, or a jump when you teleport
            float moving = 0f; bool teleported = false;
            if (m_Cam)
            {
                Vector3 pos = m_Cam.position; pos.y = 0f;
                if (m_HaveLast && dt > 0f)
                {
                    float d = Vector3.Distance(pos, m_LastCam);
                    if (d > 0.6f) teleported = true;
                    else moving = Mathf.Clamp01((d / dt) / 1.2f);
                }
                m_LastCam = pos; m_HaveLast = true;
            }

            foreach (var p in m_People)
            {
                if (!p.root || !p.root.gameObject.activeInHierarchy || !p.head) continue;

                // eye contact: if you look straight at this person, they tend to look back
                if (returnEyeContact && m_Cam)
                {
                    Vector3 toHead = p.head.position + Vector3.up * 0.1f - m_Cam.position;
                    bool looked = toHead.magnitude < 8f && Vector3.Angle(m_Cam.forward, toHead) < 9f;
                    p.lookedAt = looked ? p.lookedAt + dt : 0f;
                    if (p.lookedAt > 0.5f && p.target != Target.Speaker && Random.value < 0.75f) { Pick(p, Target.Speaker); p.lookedAt = -2f; }
                }
                // noticing you move: nearby people glance over now and then (staggered, never everyone at once)
                if (m_Cam && p.target != Target.Speaker)
                {
                    float dist = Vector3.Distance(m_Cam.position, p.head.position);
                    float near = Mathf.Clamp01(1f - (dist - 2f) / Mathf.Max(1f, noticeRange));
                    if (teleported && Random.value < noticeTeleport * near) p.glanceAt = now + Random.Range(0.25f, 1.6f);
                    if (moving > 0.05f && Random.value < noticeMovement * moving * near * dt) Glance(p);
                    if (p.glanceAt > 0f && now >= p.glanceAt) { p.glanceAt = -1f; Glance(p); }
                }
                // while typing they look at their screen (with the odd glance up)
                if (p.typist && p.typist.IsTyping && p.target != Target.Work && Random.value < dt * 1.5f) Pick(p, Target.Work);
                if (now > p.until) Pick(p);

                // target direction in the person's own space, measured from the neck
                Vector3 local = p.root.InverseTransformPoint(Point(p)) - p.root.InverseTransformPoint(p.head.position);
                float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                // nobody twists round to look straight behind them: if you are behind, they look ahead instead
                if (p.target == Target.Speaker && Mathf.Abs(yaw) > 105f) { Pick(p, Target.Ahead); continue; }
                float pitch = Mathf.Clamp(-Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg, -maxPitch, maxPitch);
                float twist = Mathf.Clamp(yaw * 0.42f, -maxShoulderTwist, maxShoulderTwist);
                float headYaw = Mathf.Clamp(yaw - twist, -maxHeadYaw, maxHeadYaw);

                p.twist = Mathf.SmoothDampAngle(p.twist, twist, ref p.vTwist, turnTime * 1.6f);
                p.yaw = Mathf.SmoothDampAngle(p.yaw, headYaw, ref p.vYaw, turnTime);
                p.pitch = Mathf.SmoothDampAngle(p.pitch, pitch, ref p.vPitch, turnTime);

                if (p.torso) p.torso.localRotation = p.torso.localRotation * Quaternion.Euler(0f, p.twist, 0f);
                // insert the gaze turn under whatever idle motion AudienceIdle applied this frame
                if (p.bone)
                {
                    // skeleton head: turn around the person's own up and right axes (bone axes differ per rig)
                    var baseW = p.head.parent.rotation * p.headBase;
                    p.head.rotation = Quaternion.AngleAxis(p.yaw, p.root.up) * Quaternion.AngleAxis(p.pitch, p.root.right) * baseW;
                }
                else
                    p.head.localRotation = p.headBase * Quaternion.Euler(p.pitch, p.yaw, 0f) * (Quaternion.Inverse(p.headBase) * p.head.localRotation);
            }
        }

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
