using UnityEngine;

namespace StageReady.AI
{
    /// <summary>
    /// An audience member who can ask a question in the Conference Hall Q&amp;A (rigged Rocketbox person with
    /// SRFace + SRBodyLanguage). Point at them with the ray (Meta Interaction SDK Ray Interaction) and pinch /
    /// pull the trigger while their hand is up to take their question.
    /// </summary>
    public class AudienceAsker : MonoBehaviour
    {
        public string displayName = "Audience member";
        [Tooltip("Who they are, e.g. 'a graduate student in data science'.")]
        public string background = "a member of the public";
        [Tooltip("Shown under the name on the caption, e.g. 'Student'.")]
        public string shortLabel = "Audience";
        [TextArea(2, 3)] public string focus = "how this applies to them";
        public string manner = "curious and polite";
        public bool female;
        [Range(-3, 3)] public int speechRate;

        public SRBodyLanguage body;
        public SRFace face;

        [System.NonSerialized] public string voiceName;
        [System.NonSerialized] public AudioSource voice;
        [System.NonSerialized] public int asked;
        [System.NonSerialized] public int neuralVoice = -1;

        public Transform Head => body ? body.Head : transform;
        public bool HandUp => body && body.HandRaised;

        /// <summary>Ray Interaction select: take this person's question (only while their hand is up).</summary>
        public void Choose() { if (AudienceQA.Instance) AudienceQA.Instance.Choose(this); }
        public void HoverOn() { if (AudienceQA.Instance) AudienceQA.Instance.Hover(this, true); }
        public void HoverOff() { if (AudienceQA.Instance) AudienceQA.Instance.Hover(this, false); }
    }
}
