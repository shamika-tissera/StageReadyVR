using UnityEngine;

namespace StageReady.AI
{
    /// <summary>
    /// Who a board member is: name, job and what they care about. BoardroomQA uses this to write the
    /// member's questions with the local AI model and to pick their voice.
    /// </summary>
    public class BoardMemberPersona : MonoBehaviour
    {
        public string displayName = "Board Member";
        public string role = "Director";
        public string shortRole = "Director";
        public bool female;
        public bool isCeo;
        [TextArea(2, 4)] public string focus = "the overall business case";
        [Tooltip("Personality hint for the AI, e.g. 'blunt and numbers-driven'.")]
        public string manner = "professional and direct";
        [Range(-3, 3)] public int speechRate;

        [HideInInspector] public string voiceName;
        [System.NonSerialized] public Transform head;
        [System.NonSerialized] public Quaternion headBase;
        [System.NonSerialized] public AudioSource voice;
        [System.NonSerialized] public int questionsAsked;
        [System.NonSerialized] public int neuralVoice = -1;

        public Transform FindHead()
        {
            if (head) return head;
            head = FindDeep(transform, "Head") ?? FindDeep(transform, "Bip01 Head");
            if (head) headBase = head.localRotation;
            return head;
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
