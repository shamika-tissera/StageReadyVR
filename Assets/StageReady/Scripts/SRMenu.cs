using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace StageReady
{
    /// <summary>
    /// Stage Ready menu (Meta Interaction SDK buttons: point with the ray and pinch / pull the trigger,
    /// or press them with your finger).
    ///  - Main Menu scene: always shown; pick the Conference Hall or the Board Room, reload your slides, quit.
    ///  - In a practice scene: hidden until you press the Menu button on the left controller
    ///    (hand tracking: the left-hand menu gesture, palm up + pinch). Esc / M on the keyboard in the editor.
    /// Buttons call Run("command"): resume, restart, hall, board, other, main, reload, quit; "ai..." commands go to
    /// the AI server screen (SRAiSettingsPanel) on the main menu.
    /// </summary>
    public class SRMenu : MonoBehaviour
    {
        public enum Mode { MainMenu, InScene }

        public const string MainMenuScene = "MainMenu";
        public const string HallScene = "ConferenceHall";
        public const string BoardScene = "BoardRoom";

        public Mode mode = Mode.InScene;
        [Tooltip("Everything that is shown/hidden (panel + buttons).")]
        public GameObject panel;
        public TMPro.TMP_Text status;
        [Tooltip("Scene for the 'switch room' button.")]
        public string otherScene = BoardScene;
        [Tooltip("Distance in front of your eyes when the menu opens (close enough to press with a finger).")]
        public float distance = 0.55f;
        [Tooltip("Height relative to your eyes when the menu opens.")]
        public float heightOffset = -0.18f;
        public AudioSource openSound;

        InputAction m_Toggle;
        bool m_Loading;

        void OnEnable()
        {
            m_Toggle = new InputAction("ToggleMenu", InputActionType.Button);
            m_Toggle.AddBinding("<XRController>{LeftHand}/menu");
            m_Toggle.AddBinding("<Keyboard>/escape");
            m_Toggle.AddBinding("<Keyboard>/m");
            m_Toggle.Enable();
            SlideLibrary.StatusChanged += UpdateStatus;
        }

        void OnDisable()
        {
            m_Toggle?.Disable();
            m_Toggle?.Dispose();
            SlideLibrary.StatusChanged -= UpdateStatus;
        }

        IEnumerator Start()
        {
            SlideLibrary.EnsureLoaded();
            UpdateStatus();
            if (mode == Mode.InScene) { Show(false); yield break; }
            Show(true);
            // wait for head tracking, then put the menu in front of the user
            for (int i = 0; i < 90 && !Camera.main; i++) yield return null;
            yield return new WaitForSeconds(0.6f);
            PlaceInFront();
        }

        void Update()
        {
            bool pressed = OVRInput.GetDown(OVRInput.Button.Start) || (m_Toggle != null && m_Toggle.WasPressedThisFrame());
            if (!pressed || m_Loading) return;
            if (mode == Mode.InScene) Show(!panel.activeSelf);
            else PlaceInFront();   // main menu: recentre
        }

        public void Show(bool on)
        {
            if (!panel) return;
            // in a practice scene the menu pauses the session (sounds pause, no questions)
            if (mode == Mode.InScene && SRSession.Current) SRSession.Current.SetMenuOpen(on);
            if (on)
            {
                PlaceInFront();
                UpdateStatus();
                if (openSound) openSound.Play();
            }
            panel.SetActive(on);
        }

        void PlaceInFront()
        {
            var cam = Camera.main;
            if (!cam) return;
            // no head pose yet (headset not tracking): keep the menu where it was placed in the scene
            if (cam.transform.localPosition.sqrMagnitude < 1e-6f && mode == Mode.MainMenu) return;
            Vector3 fwd = cam.transform.forward; fwd.y = 0;
            if (fwd.sqrMagnitude < 1e-4f) fwd = cam.transform.up;
            fwd.y = 0; fwd.Normalize();
            transform.SetPositionAndRotation(cam.transform.position + fwd * distance + Vector3.up * heightOffset,
                Quaternion.LookRotation(fwd, Vector3.up));
        }

        public void UpdateStatus()
        {
            if (!status) return;
            status.text = SlideLibrary.Status + "\n<size=70%>" + SlideLibrary.Folder + "</size>";
        }

        /// <summary>Menu button handler.</summary>
        public void Run(string command)
        {
            if (m_Loading) return;
            switch (command)
            {
                case "resume": Show(false); break;
                case "restart": Load(SceneManager.GetActiveScene().name); break;
                case "hall": Load(HallScene); break;
                case "board": Load(BoardScene); break;
                case "other": Load(otherScene); break;
                case "main": Load(MainMenuScene); break;
                case "reload": SlideLibrary.Reload(); break;
                case "quit":
#if UNITY_EDITOR
                    UnityEditor.EditorApplication.isPlaying = false;
#else
                    Application.Quit();
#endif
                    break;
                default:
                    // main menu > AI SERVER (Ollama settings)
                    var ai = GetComponent<SRAiSettingsPanel>();
                    if (ai && command.StartsWith("ai")) { ai.Run(command); break; }
                    Debug.LogWarning("[StageReady] Unknown menu command: " + command);
                    break;
            }
        }

        void Load(string scene)
        {
            if (Application.CanStreamedLevelBeLoaded(scene)) StartCoroutine(LoadRoutine(scene));
            else Debug.LogWarning("[StageReady] Scene not in Build Settings: " + scene);
        }

        IEnumerator LoadRoutine(string scene)
        {
            m_Loading = true;
            if (status) status.text = "Loading...";
            yield return null;
            SceneManager.LoadSceneAsync(scene);
        }
    }
}
