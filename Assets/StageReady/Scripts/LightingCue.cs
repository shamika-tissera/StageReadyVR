using UnityEngine;
using UnityEngine.Events;

namespace StageReady
{
    /// <summary>
    /// Lighting cue: when the speaker reaches the podium, the house lights dim, the stage
    /// lights come up, and the crowd murmur settles (with an optional "hush").
    /// Everything fades over a few seconds. Can also be fired from code with Cue().
    /// </summary>
    public class LightingCue : MonoBehaviour
    {
        [Header("Trigger")]
        [Tooltip("Centre of the trigger area (the podium).")]
        public Transform triggerPoint;
        [Tooltip("Horizontal distance in metres that counts as 'at the podium'.")]
        [Min(0.1f)] public float triggerRadius = 1.4f;
        [Tooltip("Who to watch. Leave empty to use the main (VR) camera.")]
        public Transform watched;
        [Tooltip("Undo the cue when the speaker walks away again.")]
        public bool revertWhenLeaving = false;
        [Tooltip("Fire the cue as soon as the speaker reaches the podium. The practice session turns this off: the talk " +
                 "starts when you press START SHOW (or A), after a 3-2-1 countdown.")]
        public bool autoTrigger = true;

        [Header("Lights")]
        public Light[] houseLights;
        [Range(0f, 1f)] public float houseDimFactor = 0.2f;
        public Light[] stageLights;
        [Min(0f)] public float stageBoostFactor = 1.7f;
        [Min(0.01f)] public float fadeSeconds = 3f;

        [Header("Audio")]
        public AudioSource[] crowdMurmur;
        [Range(0f, 1f)] public float murmurVolumeFactor = 0.25f;
        public AudioSource hushSource;
        public AudioSource applauseSource;
        public bool playApplauseOnCue = false;

        [Header("Events")]
        public UnityEvent onCue;

        public bool IsCued => m_Cued;
        /// <summary>The speaker is standing at the podium (inside the trigger area).</summary>
        public bool SpeakerAtPodium { get; private set; }
        /// <summary>Cue() was called again after the show had started (e.g. the START SHOW button): restart the slides.</summary>
        public static event System.Action Repeated;

        float[] m_HouseBase, m_StageBase, m_MurmurBase;
        float m_Amount; // 0 = pre-show look, 1 = cue complete
        bool m_Cued;

        void Start()
        {
            m_HouseBase = Capture(houseLights);
            m_StageBase = Capture(stageLights);
            m_MurmurBase = new float[crowdMurmur != null ? crowdMurmur.Length : 0];
            for (int i = 0; i < m_MurmurBase.Length; i++) m_MurmurBase[i] = crowdMurmur[i] ? crowdMurmur[i].volume : 0f;
        }

        void Update()
        {
            Transform who = watched ? watched : (Camera.main ? Camera.main.transform : null);
            if (who && triggerPoint)
            {
                Vector3 d = who.position - triggerPoint.position; d.y = 0f;
                bool inside = d.magnitude <= triggerRadius;
                SpeakerAtPodium = inside;
                if (inside && !m_Cued && autoTrigger) Cue();
                else if (!inside && m_Cued && revertWhenLeaving) ResetCue();
            }

            float goal = m_Cued ? 1f : 0f;
            if (!Mathf.Approximately(m_Amount, goal))
            {
                m_Amount = Mathf.MoveTowards(m_Amount, goal, Time.deltaTime / fadeSeconds);
                float k = Mathf.SmoothStep(0f, 1f, m_Amount);
                Apply(houseLights, m_HouseBase, Mathf.Lerp(1f, houseDimFactor, k));
                Apply(stageLights, m_StageBase, Mathf.Lerp(1f, stageBoostFactor, k));
                for (int i = 0; i < m_MurmurBase.Length; i++)
                    if (crowdMurmur[i]) crowdMurmur[i].volume = m_MurmurBase[i] * Mathf.Lerp(1f, murmurVolumeFactor, k);
            }
        }

        /// <summary>
        /// START SHOW: run the cue (house to half, stage up, crowd settles). In a practice session the first press starts
        /// a 3-2-1 countdown and the session calls CueNow() at the end of it; pressed again later, it restarts the show.
        /// </summary>
        public void Cue()
        {
            if (m_Cued) { Repeated?.Invoke(); return; }
            if (SRSession.Current && SRSession.Current.RequestStart()) return;
            CueNow();
        }

        /// <summary>Runs the cue straight away (no countdown).</summary>
        public void CueNow()
        {
            if (m_Cued) return;
            m_Cued = true;
            if (hushSource) hushSource.Play();
            if (playApplauseOnCue && applauseSource) applauseSource.Play();
            onCue?.Invoke();
        }

        /// <summary>Return to the pre-show look.</summary>
        public void ResetCue() => m_Cued = false;

        static float[] Capture(Light[] lights)
        {
            var a = new float[lights != null ? lights.Length : 0];
            for (int i = 0; i < a.Length; i++) a[i] = lights[i] ? lights[i].intensity : 0f;
            return a;
        }

        static void Apply(Light[] lights, float[] baseValues, float factor)
        {
            for (int i = 0; i < baseValues.Length; i++)
                if (lights[i]) lights[i].intensity = baseValues[i] * factor;
        }

        void OnDrawGizmosSelected()
        {
            if (!triggerPoint) return;
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.6f);
            Gizmos.DrawWireSphere(triggerPoint.position, triggerRadius);
        }
    }
}
