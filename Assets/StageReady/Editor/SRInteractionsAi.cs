// Stage Ready - the main menu's AI SERVER screen (Ollama settings), built from the same Meta Interaction SDK
// Poke + Ray building block buttons as the rest of the menu. Run: Stage Ready > Interaction SDK > Add AI Server Screen.
using System;
using System.Threading.Tasks;
using Oculus.Interaction;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StageReady.EditorTools
{
    public static partial class SRInteractions
    {
        static readonly Color AiPurple = new Color(0.45f, 0.30f, 0.85f);
        static readonly Color AiGrey = new Color(0.30f, 0.33f, 0.40f);

        /// <summary>
        /// Makes a button's poke surface match its visible cap. Meta's Poke block puts the surface on a child scaled
        /// 0.05, so the clip box is in that child's units (a 12 cm cap became a 6 mm target); and the surface goes on the
        /// cap's front face, where a fingertip stops.
        /// </summary>
        static void FitPokeSurface(GameObject button, Transform cap)
        {
            var poke = button ? button.GetComponentInChildren<PokeInteractable>(true) : null;
            if (!poke || !cap) return;
            var surf = new SerializedObject(poke).FindProperty("_surfacePatch")?.objectReferenceValue as Component;
            var clipper = surf ? surf.GetComponent("BoundsClipper") : null;
            if (!clipper) { Log($"WARNING: '{button.name}': poke surface has no clipper"); return; }
            var st = surf.transform;
            Vector3 c = cap.localPosition, s = cap.localScale;
            st.position = button.transform.TransformPoint(new Vector3(c.x, c.y, c.z - s.z * 0.5f));
            st.rotation = button.transform.rotation;
            var so = new SerializedObject(clipper);
            var size = so.FindProperty("_size");
            Vector3 lossy = st.lossyScale, capWorld = cap.lossyScale;
            size.vector3Value = new Vector3(capWorld.x / Mathf.Max(1e-6f, lossy.x), capWorld.y / Mathf.Max(1e-6f, lossy.y), size.vector3Value.z);
            so.FindProperty("_position").vector3Value = Vector3.zero;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(st);
        }

        [MenuItem("Stage Ready/Interaction SDK/Add AI Server Screen To Main Menu", priority = 131)]
        static void MenuAddAiScreen() => AddAiServerScreen();

        /// <summary>Adds (or rebuilds) the AI SERVER button and screen on the main menu. Progress: StageReady.isdk-setup.txt.</summary>
        public static string AddAiServerScreen()
        {
            if (s_Running) return "Already running - see StageReady.isdk-setup.txt";
            if (EditorApplication.isPlaying) return "leave Play mode first";
            s_Running = true;
            s_Log.Clear();
            Log("AI server screen build started");
            AddAiServerScreenAsync();
            return "Started - see StageReady.isdk-setup.txt";
        }

        static async void AddAiServerScreenAsync()
        {
            try
            {
                await BuildAiServerScreen();
                Log("ALL DONE");
            }
            catch (Exception e) { Log("FAILED: " + e); }
            finally { s_Running = false; Flush(); }
        }

        static async Task BuildAiServerScreen()
        {
            var scene = EditorSceneManager.OpenScene(MainMenuPath, OpenSceneMode.Single);
            var menu = UnityEngine.Object.FindAnyObjectByType<SRMenu>();
            if (!menu || !menu.panel) throw new InvalidOperationException("SR_MainMenu / SRMenu panel not found in " + MainMenuPath);
            var root = menu.transform;
            var panel = menu.panel.transform;

            // rebuild cleanly
            var oldAi = root.Find("PanelAI");
            if (oldAi) UnityEngine.Object.DestroyImmediate(oldAi.gameObject);
            var oldBtn = panel.Find("Button_ai");
            if (oldBtn) UnityEngine.Object.DestroyImmediate(oldBtn.gameObject);
            var oldComp = root.GetComponent<SRAiSettingsPanel>();
            if (oldComp) UnityEngine.Object.DestroyImmediate(oldComp);

            // main panel: RELOAD | AI SERVER | QUIT along the bottom
            var reload = panel.Find("Button_reload");
            var quit = panel.Find("Button_quit");
            if (reload) reload.localPosition = new Vector3(-0.27f, -0.175f, reload.localPosition.z);
            if (quit) quit.localPosition = new Vector3(0.27f, -0.175f, quit.localPosition.z);
            var aiButton = await MenuButton(panel, menu, new Vector3(0f, -0.175f, 0), new Vector2(0.24f, 0.07f),
                "AI SERVER", 0.2f, AiPurple, "ai", null, null);
            Log("Main panel: RELOAD | AI SERVER | QUIT");

            // the AI screen (same size and look as the main panel)
            const float PW = 0.86f, PH = 0.60f;
            var ai = Panel(root, PW, PH);
            ai.name = "PanelAI";
            Text(ai.transform, "Title", new Vector3(0, 0.255f), new Vector2(PW - 0.06f, 0.06f), "<b>AI SERVER</b>  <size=60%>(Ollama)</size>", 0.36f, Color.white);
            Text(ai.transform, "Subtitle", new Vector3(0, 0.212f), new Vector2(PW - 0.06f, 0.035f),
                "<color=#FFD27A>Where the audience and the board get their questions</color>", 0.14f, Color.white);

            const float LabelX = -0.355f, ValueX = -0.115f, ColA = 0.165f, ColB = 0.335f;
            var bsz = new Vector2(0.15f, 0.058f);
            TMPro.TextMeshPro Row(string name, float y, string label)
            {
                var l = Text(ai.transform, name + "Label", new Vector3(LabelX, y), new Vector2(0.12f, 0.05f), label, 0.15f, new Color(0.75f, 0.78f, 0.85f));
                l.alignment = TMPro.TextAlignmentOptions.Left;
                var v = Text(ai.transform, name + "Value", new Vector3(ValueX, y), new Vector2(0.34f, 0.05f), "", 0.15f, Color.white);
                v.alignment = TMPro.TextAlignmentOptions.Left;
                v.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
                v.overflowMode = TMPro.TextOverflowModes.Ellipsis;
                return v;
            }
            var server = Row("Server", 0.145f, "Server");
            var model = Row("Model", 0.07f, "Model");
            var key = Row("Key", -0.005f, "API key");
            await MenuButton(ai.transform, menu, new Vector3(ColB, 0.145f, 0), bsz, "EDIT", 0.17f, ButtonBlue, "ai_server", null, null);
            await MenuButton(ai.transform, menu, new Vector3(ColA, 0.07f, 0), bsz, "NEXT MODEL", 0.15f, AiGrey, "ai_pick", null, null);
            await MenuButton(ai.transform, menu, new Vector3(ColB, 0.07f, 0), bsz, "EDIT", 0.17f, ButtonBlue, "ai_model", null, null);
            await MenuButton(ai.transform, menu, new Vector3(ColA, -0.005f, 0), bsz, "CLEAR", 0.17f, AiGrey, "ai_clearkey", null, null);
            await MenuButton(ai.transform, menu, new Vector3(ColB, -0.005f, 0), bsz, "EDIT", 0.17f, ButtonBlue, "ai_key", null, null);

            var status = Text(ai.transform, "Status", new Vector3(0, -0.085f), new Vector2(PW - 0.08f, 0.075f), "", 0.13f, Color.white);
            var toggle = await MenuButton(ai.transform, menu, new Vector3(-0.0f, -0.175f, 0), new Vector2(0.24f, 0.07f), "AI: ON", 0.2f, AiPurple, "ai_toggle", null, null);
            await MenuButton(ai.transform, menu, new Vector3(-0.29f, -0.175f, 0), new Vector2(0.24f, 0.07f), "TEST CONNECTION", 0.17f, new Color(0.12f, 0.62f, 0.40f), "ai_test", null, null);
            await MenuButton(ai.transform, menu, new Vector3(0.29f, -0.175f, 0), new Vector2(0.24f, 0.07f), "BACK", 0.2f, ButtonBlue, "ai_back", null, null);
            var footer = Text(ai.transform, "Footer", new Vector3(-0.075f, -0.255f), new Vector2(0.64f, 0.045f), "", 0.1f, new Color(0.65f, 0.68f, 0.75f));
            footer.alignment = TMPro.TextAlignmentOptions.Left;
            await MenuButton(ai.transform, menu, new Vector3(0.33f, -0.255f, 0), new Vector2(0.15f, 0.045f), "RESET", 0.14f, AiGrey, "ai_reset", null, null);

            var comp = root.gameObject.AddComponent<SRAiSettingsPanel>();
            comp.mainPanel = menu.panel;
            comp.aiPanel = ai;
            comp.serverValue = server;
            comp.modelValue = model;
            comp.keyValue = key;
            comp.status = status;
            comp.footer = footer;
            comp.toggleLabel = toggle.GetComponentInChildren<TMPro.TMP_Text>(true);
            comp.menuButtonLabel = aiButton.GetComponentInChildren<TMPro.TMP_Text>(true);
            EditorUtility.SetDirty(comp);
            ai.SetActive(false);
            Log("AI screen: server / model / API key rows with EDIT (Quest keyboard), NEXT MODEL, CLEAR, TEST CONNECTION, AI ON/OFF, BACK, RESET");

            HideTemplateVisuals(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, MainMenuPath);
            Log("Saved " + MainMenuPath);
        }
    }
}
