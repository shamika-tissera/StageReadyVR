using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Moves an object through a list of waypoints at a constant speed.
    /// Used for the camera dolly on its track and the filming drone over the audience.
    /// </summary>
    public class WaypointMover : MonoBehaviour
    {
        public enum LoopMode { Loop, PingPong, Once }

        [Header("Path")]
        [Tooltip("Points to visit in order. Move the child waypoint objects to reshape the path.")]
        public Transform[] waypoints;
        public LoopMode loopMode = LoopMode.Loop;
        [Tooltip("Metres per second.")]
        [Min(0f)] public float speed = 1.5f;
        [Tooltip("Seconds to wait at each waypoint.")]
        [Min(0f)] public float pauseAtWaypoint = 0f;

        [Header("Rotation")]
        [Tooltip("Turn to face the direction of travel.")]
        public bool faceDirection = true;
        [Tooltip("Only turn around the vertical axis (keeps drones and carts level).")]
        public bool yawOnly = true;
        [Tooltip("Degrees per second when turning.")]
        [Min(0f)] public float turnSpeed = 120f;
        [Tooltip("Optional: always face this target instead of the travel direction.")]
        public Transform lookAtTarget;
        [Tooltip("Optional: rotate only this child towards the look target (e.g. a camera head on a dolly).")]
        public Transform lookAtPart;

        [Header("Hover bob (drones)")]
        [Min(0f)] public float bobAmplitude = 0f;
        [Min(0f)] public float bobFrequency = 0.4f;

        int m_Target = 1;
        int m_Direction = 1;
        float m_Wait;
        Vector3 m_PathPosition;
        bool m_Done;

        void Start()
        {
            if (waypoints == null || waypoints.Length == 0) { enabled = false; return; }
            m_PathPosition = waypoints[0].position;
            m_Target = waypoints.Length > 1 ? 1 : 0;
            transform.position = m_PathPosition;
        }

        void Update()
        {
            if (m_Done || waypoints.Length < 2) { ApplyBob(); return; }

            if (m_Wait > 0f) { m_Wait -= Time.deltaTime; ApplyBob(); return; }

            Vector3 goal = waypoints[m_Target].position;
            Vector3 before = m_PathPosition;
            m_PathPosition = Vector3.MoveTowards(m_PathPosition, goal, speed * Time.deltaTime);
            Vector3 travel = m_PathPosition - before;

            if ((m_PathPosition - goal).sqrMagnitude < 0.0001f) AdvanceTarget();

            // Rotation: look at a target, or face along the path.
            if (lookAtTarget && !lookAtPart)
                TurnTowards(transform, lookAtTarget.position - transform.position);
            else if (faceDirection && travel.sqrMagnitude > 1e-8f)
                TurnTowards(transform, travel);
            if (lookAtTarget && lookAtPart)
                TurnTowards(lookAtPart, lookAtTarget.position - lookAtPart.position, false);

            ApplyBob();
        }

        void ApplyBob()
        {
            float bob = bobAmplitude > 0f ? Mathf.Sin(Time.time * bobFrequency * Mathf.PI * 2f) * bobAmplitude : 0f;
            transform.position = m_PathPosition + Vector3.up * bob;
        }

        void TurnTowards(Transform t, Vector3 dir, bool respectYawOnly = true)
        {
            if (respectYawOnly && yawOnly) dir.y = 0f;
            if (dir.sqrMagnitude < 1e-8f) return;
            Quaternion want = Quaternion.LookRotation(dir.normalized, Vector3.up);
            t.rotation = Quaternion.RotateTowards(t.rotation, want, turnSpeed * Time.deltaTime);
        }

        void AdvanceTarget()
        {
            m_Wait = pauseAtWaypoint;
            switch (loopMode)
            {
                case LoopMode.Loop:
                    m_Target = (m_Target + 1) % waypoints.Length;
                    break;
                case LoopMode.PingPong:
                    if (m_Target + m_Direction >= waypoints.Length || m_Target + m_Direction < 0) m_Direction = -m_Direction;
                    m_Target += m_Direction;
                    break;
                case LoopMode.Once:
                    if (m_Target + 1 >= waypoints.Length) m_Done = true;
                    else m_Target++;
                    break;
            }
        }

        // Draw the path in the Scene view so it is easy to edit.
        void OnDrawGizmos()
        {
            if (waypoints == null || waypoints.Length < 2) return;
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.9f);
            for (int i = 0; i < waypoints.Length; i++)
            {
                if (!waypoints[i]) continue;
                Gizmos.DrawSphere(waypoints[i].position, 0.08f);
                int next = i + 1;
                if (next >= waypoints.Length) { if (loopMode != LoopMode.Loop) break; next = 0; }
                if (waypoints[next]) Gizmos.DrawLine(waypoints[i].position, waypoints[next].position);
            }
        }
    }
}
