using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace StageReady
{
    /// <summary>
    /// Demo helpers for the headset build:
    ///  - fade in when the scene starts (the controls are on the guide board on the wall where you start),
    ///  - F2 (keyboard, editor) switches between the Conference Hall and the Board Room; on the headset use the menu,
    ///  - Quest comfort/performance defaults (foveated rendering, sustained CPU / GPU levels).
    /// One per scene; the builders add it next to the XR rig.
    /// </summary>
    public class NavigationDemo : MonoBehaviour
    {
        public string sceneTitle = "Conference Hall";
        public string otherScene = "BoardRoom";
        public string otherTitle = "Board Room";
        [Tooltip("Seconds the controls card stays up when the scene starts.")]
        public float showControlsFor = 25f;

        /// <summary>Off during automated frame-rate tests.</summary>
        public static bool AutoHideAudience = true;

        InputAction m_Switch;
        Transform m_Cam;
        Image m_Fade;
        bool m_Loading;

        void OnEnable()
        {
            // Y is "previous slide" now (SRPresenter); scene switching is in the menu
            m_Switch = new InputAction("SwitchScene", InputActionType.Button);
            m_Switch.AddBinding("<Keyboard>/f2");
            m_Switch.Enable();
        }

        void OnDisable()
        {
            m_Switch?.Disable(); m_Switch?.Dispose();
        }

        IEnumerator Start()
        {
            QuestDefaults();
            // wait until the XR camera exists and has a tracked pose
            for (int i = 0; i < 60 && !Camera.main; i++) yield return null;
            yield return new WaitForSeconds(0.5f);
            m_Cam = Camera.main ? Camera.main.transform : null;
            if (!m_Cam) yield break;
            if (Application.platform == RuntimePlatform.Android)
            {
                // full-screen post effects are expensive on Quest 2: keep the frame rate for comfortable locomotion
                var data = m_Cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (data) data.renderPostProcessing = false;
                StartCoroutine(KeepFrameRate());
            }
            BuildFade();
            yield return FadeTo(0f, 0.6f);
        }

        static void QuestDefaults()
        {
            if (Application.platform != RuntimePlatform.Android) return;
            try
            {
                // steady clocks: no stutter from the CPU / GPU dropping speed mid-talk
                OVRManager.suggestedCpuPerfLevel = OVRManager.ProcessorPerformanceLevel.SustainedHigh;
                OVRManager.suggestedGpuPerfLevel = OVRManager.ProcessorPerformanceLevel.SustainedHigh;
            }
            catch (System.Exception e) { Debug.LogWarning("[StageReady] perf levels: " + e.Message); }
            var displays = new System.Collections.Generic.List<UnityEngine.XR.XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (var d in displays)
            {
                d.foveatedRenderingLevel = 1f;             // highest fixed foveation: big GPU saving on Quest 2
                d.foveatedRenderingFlags = UnityEngine.XR.XRDisplaySubsystem.FoveatedRenderingFlags.None;
            }
        }

        /// <summary>
        /// Comfort guard for the headset: if the frame rate stays below the display rate, hide the audience members
        /// furthest from you, 20 at a time (never fewer than 90 people).
        /// </summary>
        IEnumerator KeepFrameRate()
        {
            yield return new WaitForSeconds(15f);   // loading hitches (slides, voices) are not a frame-rate problem
            var people = new System.Collections.Generic.List<Transform>();
            foreach (var idle in FindObjectsByType<AudienceIdle>(FindObjectsInactive.Exclude))
                foreach (Transform p in idle.transform) people.Add(p);
            if (people.Count <= 90) yield break;
            float hz = 72f;
            var displays = new System.Collections.Generic.List<UnityEngine.XR.XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (var d in displays) if (d.running && d.TryGetDisplayRefreshRate(out float r) && r > 1f) hz = r;
            float target = Mathf.Max(60f, hz - 4f);
            int slowSeconds = 0;
            while (true)
            {
                int frames = 0; float t0 = Time.unscaledTime;
                while (Time.unscaledTime - t0 < 1f) { frames++; yield return null; }
                if (!AutoHideAudience) { slowSeconds = 0; continue; }
                float fps = frames / (Time.unscaledTime - t0);
                slowSeconds = fps < target ? slowSeconds + 1 : 0;
                if (slowSeconds < 4) continue;
                slowSeconds = 0;
                var visible = people.FindAll(p => p && p.gameObject.activeSelf);
                if (visible.Count <= 90) yield break;
                Vector3 me = m_Cam ? m_Cam.position : Vector3.zero;
                visible.Sort((a, b) => (b.position - me).sqrMagnitude.CompareTo((a.position - me).sqrMagnitude));
                for (int i = 0; i < 20 && i < visible.Count - 90; i++) visible[i].gameObject.SetActive(false);
                Debug.Log($"[StageReady] {fps:0} fps: hid 20 distant audience members");
            }
        }

        void Update()
        {
            if (m_Loading) return;
            if (m_Switch != null && m_Switch.WasPressedThisFrame()) StartCoroutine(SwitchScene());
        }

        IEnumerator SwitchScene()
        {
            m_Loading = true;
            yield return FadeTo(1f, 0.4f);
            SceneManager.LoadScene(otherScene);
        }

        static Font UiFont => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        void BuildFade()
        {
            var go = new GameObject("Fade", typeof(RectTransform));
            go.transform.SetParent(m_Cam, false);
            go.transform.localPosition = new Vector3(0, 0, 0.12f);
            go.transform.localRotation = Quaternion.identity;
            var c = go.AddComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace;
            c.sortingOrder = 100;
            ((RectTransform)go.transform).sizeDelta = new Vector2(2, 2);
            go.transform.localScale = Vector3.one * 0.5f;
            var img = new GameObject("Black", typeof(RectTransform));
            img.transform.SetParent(go.transform, false);
            var irt = (RectTransform)img.transform;
            irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one; irt.offsetMin = irt.offsetMax = Vector2.zero;
            m_Fade = img.AddComponent<Image>();
            m_Fade.color = Color.black;
            m_Fade.raycastTarget = false;
        }

        IEnumerator FadeTo(float alpha, float seconds)
        {
            if (!m_Fade) yield break;
            m_Fade.gameObject.SetActive(true);
            float a0 = m_Fade.color.a;
            for (float t = 0; t < seconds; t += Time.unscaledDeltaTime)
            {
                m_Fade.color = new Color(0, 0, 0, Mathf.Lerp(a0, alpha, t / seconds));
                yield return null;
            }
            m_Fade.color = new Color(0, 0, 0, alpha);
            if (alpha <= 0.001f) m_Fade.gameObject.SetActive(false);
        }
    }
}
