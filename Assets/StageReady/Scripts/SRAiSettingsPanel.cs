using System.Collections;
using StageReady.AI;
using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Main menu > AI SERVER: where the audience and the board get their questions (an Ollama server).
    /// Server address, model and an optional API key are typed with the Quest keyboard (point at EDIT and pinch /
    /// pull the trigger, or press it). Every change is saved on the headset at once and the connection is tested.
    /// NEXT MODEL steps through the models the server has. Buttons call SRMenu.Run("ai_..."), which forwards here.
    /// </summary>
    public class SRAiSettingsPanel : MonoBehaviour
    {
        [Tooltip("The main menu's own panel (hidden while the AI panel is open).")]
        public GameObject mainPanel;
        public GameObject aiPanel;
        public TMPro.TMP_Text serverValue, modelValue, keyValue, status, footer, toggleLabel;
        [Tooltip("Label of the AI SERVER button on the main panel (shows the current server).")]
        public TMPro.TMP_Text menuButtonLabel;

        TouchScreenKeyboard m_Kb;
        string m_Editing;            // "server", "model", "key" while the keyboard is open
        string[] m_Models = new string[0];
        Coroutine m_Test;
        // editor (no system keyboard): a small text box in the Game view
        string m_EditorField, m_EditorText;

        public static SRAiSettingsPanel Instance { get; private set; }
        /// <summary>Test: the last connection result shown on the panel.</summary>
        public LocalLLM.Status LastStatus { get; private set; }
        public bool Testing => m_Test != null;

        void Awake() => Instance = this;
        void OnDestroy() { if (Instance == this) Instance = null; }

        void OnEnable() { OllamaSettings.Changed += Refresh; }
        void OnDisable() { OllamaSettings.Changed -= Refresh; }

        void Start()
        {
            OllamaSettings.Load();
            if (aiPanel) aiPanel.SetActive(false);
            Refresh();
        }

        /// <summary>Menu commands (from SRMenu.Run).</summary>
        public void Run(string command)
        {
            switch (command)
            {
                case "ai": Open(true); break;
                case "ai_back": Open(false); break;
                case "ai_server": Edit("server"); break;
                case "ai_model": Edit("model"); break;
                case "ai_key": Edit("key"); break;
                case "ai_clearkey": Apply("key", ""); break;
                case "ai_pick": StartCoroutine(PickNextModel()); break;
                case "ai_test": Test(); break;
                case "ai_toggle":
                    OllamaSettings.Save(OllamaSettings.Url, OllamaSettings.Model, OllamaSettings.ApiKey, !OllamaSettings.Enabled);
                    Test();
                    break;
                case "ai_reset": OllamaSettings.ResetToBuiltIn(); Test(); break;
                default: Debug.LogWarning("[StageReady] Unknown AI menu command: " + command); break;
            }
        }

        public void Open(bool on)
        {
            if (aiPanel) aiPanel.SetActive(on);
            if (mainPanel) mainPanel.SetActive(!on);
            Refresh();
            if (on) Test();
            else { var menu = GetComponent<SRMenu>(); if (menu) menu.UpdateStatus(); }
        }

        // ------------------------------------------------------------------ editing
        static string Prompt(string field) =>
            field == "server" ? "Ollama server address, e.g. 192.168.1.50 or http://myserver:11434"
            : field == "model" ? "Model name as in 'ollama list', e.g. qwen2.5:3b"
            : "API key (only if your server needs one)";

        static string Current(string field) =>
            field == "server" ? OllamaSettings.Url : field == "model" ? OllamaSettings.Model : OllamaSettings.ApiKey;

        void Edit(string field)
        {
            m_Editing = field;
            if (TouchScreenKeyboard.isSupported && !Application.isEditor)
            {
                m_Kb = TouchScreenKeyboard.Open(Current(field),
                    field == "server" ? TouchScreenKeyboardType.URL : TouchScreenKeyboardType.Default,
                    false, false, field == "key", false, Prompt(field));
                SetStatus($"<color=#FFD27A>Type the {(field == "key" ? "API key" : field)} on the keyboard, then press Done.</color>");
            }
            else
            {
                m_EditorField = field;
                m_EditorText = Current(field);
            }
        }

        void Update()
        {
            if (m_Kb == null) return;
            if (m_Kb.status == TouchScreenKeyboard.Status.Done) { string t = m_Kb.text; m_Kb = null; Apply(m_Editing, t); }
            else if (m_Kb.status == TouchScreenKeyboard.Status.Canceled || m_Kb.status == TouchScreenKeyboard.Status.LostFocus)
            {
                m_Kb = null;
                Refresh();
                SetStatus(LastStatus != null ? Describe(LastStatus) : "");
            }
        }

        /// <summary>Applies a typed value (also used by the tests): saves on this device and tests the connection.</summary>
        public void Apply(string field, string value)
        {
            value = (value ?? "").Trim();
            string url = OllamaSettings.Url, model = OllamaSettings.Model, key = OllamaSettings.ApiKey;
            if (field == "server") { if (value.Length == 0) { Refresh(); return; } url = value; }
            else if (field == "model") { if (value.Length == 0) { Refresh(); return; } model = value; }
            else if (field == "key") key = value;
            else return;
            if (field == "server") m_Models = new string[0];
            OllamaSettings.Save(url, model, key, OllamaSettings.Enabled);
            Test();
        }

        IEnumerator PickNextModel()
        {
            if (m_Models.Length == 0)
            {
                SetStatus("<color=#FFD27A>Asking the server for its models...</color>");
                LocalLLM.Status st = null;
                yield return LocalLLM.Check(s => st = s);
                LastStatus = st;
                m_Models = st.models ?? new string[0];
                if (m_Models.Length == 0) { SetStatus(Describe(st)); yield break; }
            }
            int i = System.Array.FindIndex(m_Models, m => LocalLLM.HasModel(new[] { m }, OllamaSettings.Model));
            string next = m_Models[(i + 1) % m_Models.Length];
            OllamaSettings.Save(OllamaSettings.Url, next, OllamaSettings.ApiKey, OllamaSettings.Enabled);
            Test($"Model {next} ({System.Array.IndexOf(m_Models, next) + 1} of {m_Models.Length} on the server). ");
        }

        // ------------------------------------------------------------------ testing
        public void Test(string prefix = "")
        {
            if (m_Test != null) StopCoroutine(m_Test);
            m_Test = StartCoroutine(TestRoutine(prefix));
        }

        IEnumerator TestRoutine(string prefix)
        {
            Refresh();
            if (!OllamaSettings.Enabled)
            {
                LastStatus = new LocalLLM.Status { error = "AI is off: the audience and the board use the built-in questions." };
                SetStatus(prefix + "<color=#B8C4D6>" + LastStatus.error + "</color>");
                m_Test = null;
                yield break;
            }
            SetStatus(prefix + $"<color=#FFD27A>Connecting to {OllamaSettings.HostAndPort}...</color>");
            LocalLLM.Status st = null;
            yield return LocalLLM.Check(s => st = s);
            LastStatus = st;
            if (st.models != null && st.models.Length > 0) m_Models = st.models;
            SetStatus(prefix + Describe(st));
            m_Test = null;
        }

        static string Describe(LocalLLM.Status st) => st.Ok
            ? "<color=#6EE7A0>" + st.Summary() + "</color>"
            : "<color=#FF8A80>" + (st.error ?? "Not connected") + "</color>" +
              (st.reachable && st.models.Length > 0 ? $"\n<size=80%>On the server: {string.Join(", ", st.models)}</size>" : "");

        // ------------------------------------------------------------------ display
        void SetStatus(string s) { if (status) status.text = s; }

        public void Refresh()
        {
            OllamaSettings.Load();
            if (serverValue) serverValue.text = OllamaSettings.Url;
            if (modelValue) modelValue.text = OllamaSettings.Model;
            if (keyValue) keyValue.text = OllamaSettings.MaskedKey;
            if (toggleLabel) toggleLabel.text = OllamaSettings.Enabled ? "AI: ON" : "AI: OFF";
            if (footer)
                footer.text = OllamaSettings.Source == "saved on this device"
                    ? "Saved on this headset.  RESET goes back to the settings built into the app."
                    : "Built into the app (in Unity: Stage Ready > AI Server).  Changes you make here are saved on this headset.";
            if (menuButtonLabel)
                menuButtonLabel.text = "AI SERVER\n<size=60%>" + (OllamaSettings.Enabled ? OllamaSettings.Model : "off") + "</size>";
        }

        // editor only: there is no system keyboard in the Game view
        void OnGUI()
        {
            if (m_EditorField == null) return;
            const float w = 520, h = 110;
            var r = new Rect((Screen.width - w) / 2, (Screen.height - h) / 2, w, h);
            GUI.Box(r, Prompt(m_EditorField));
            GUI.SetNextControlName("srAiField");
            m_EditorText = GUI.TextField(new Rect(r.x + 10, r.y + 30, w - 20, 24), m_EditorText ?? "");
            GUI.FocusControl("srAiField");
            bool enter = Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return;
            if (GUI.Button(new Rect(r.x + w - 180, r.y + 70, 80, 28), "OK") || enter)
            {
                string f = m_EditorField, t = m_EditorText;
                m_EditorField = null;
                Apply(f, t);
            }
            if (GUI.Button(new Rect(r.x + w - 90, r.y + 70, 80, 28), "Cancel")) m_EditorField = null;
        }
    }
}
