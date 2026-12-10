using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Starts a looping AudioSource at a random point in its clip (with slight pitch variation),
    /// so several sources playing the same crowd loop do not sound phased or in sync.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class AudioRandomStart : MonoBehaviour
    {
        public bool playOnStart = true;
        [Range(0f, 0.2f)] public float pitchJitter = 0.04f;

        void Start()
        {
            var source = GetComponent<AudioSource>();
            if (!source.clip) return;
            source.pitch *= 1f + Random.Range(-pitchJitter, pitchJitter);
            source.time = Random.Range(0f, source.clip.length * 0.95f);
            if (playOnStart) source.Play();
        }
    }
}
