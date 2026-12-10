using UnityEngine;

namespace StageReady
{
    /// <summary>Spins an object around a local axis (drone rotors, ceiling fans).</summary>
    public class Spinner : MonoBehaviour
    {
        public Vector3 localAxis = Vector3.up;
        [Tooltip("Degrees per second.")]
        public float degreesPerSecond = 1440f;

        void Update() => transform.Rotate(localAxis, degreesPerSecond * Time.deltaTime, Space.Self);
    }
}
