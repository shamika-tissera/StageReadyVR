// Stage Ready - extras on top of the Interaction SDK setup:
//   * clicker / laser pointer buttons while held (HeldDeviceInput) with grip-only grab
//   * in-scene VR menu (Menu button) and the Main Menu scene (pick a room, reload your slides, quit)
//   * Meta teleport on the floors that the XR Interaction Toolkit rig used
// All menu buttons are Meta Interaction SDK Poke + Ray Interaction building blocks.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Oculus.Interaction;
using Oculus.Interaction.Grab;
using Oculus.Interaction.HandGrab;
using Oculus.Interaction.Locomotion;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace StageReady.EditorTools
{
    public static partial class SRInteractions
    {
        public const string MainMenuPath = "Assets/StageReady/Scenes/MainMenu.unity";

        static readonly Color Accent = new Color(1f, 0.82f, 0.48f);      // the card's warm gold (#FFD27A)
        static readonly Color ButtonBlue = new Color(0.10f, 0.45f, 0.95f);

        // ================================================================== per-scene extras
        static async Task AddExtras(Scene scene, Recipe r)
        {
            var carousel = Find<SlideCarousel>(scene);
            // clicker: trigger = next slide, stick click = previous
            AddHeldInput(scene, "Clicker", w =>
            {
                if (!carousel) return;
                UnityEventTools.AddPersistentListener(w.onPrimaryDown, carousel.Next);
                UnityEventTools.AddPersistentListener(w.onSecondary, carousel.Previous);
            });
            // laser pointer: beam while the trigger is held
            var laser = Find<LaserPointer>(scene);
            if (laser)
                AddHeldInput(scene, laser.name, w =>
                {
                    UnityEventTools.AddPersistentListener(w.onPrimaryDown, laser.On);
                    UnityEventTools.AddPersistentListener(w.onPrimaryUp, laser.Off);
                });

            await AddInSceneMenu(scene, r);
            AddTeleportFloors(scene);
            HideTemplateVisuals(scene);
        }

        static void AddHeldInput(Scene scene, string propName, Action<HeldDeviceInput> wire)
        {
            var t = FindByName(scene, propName);
            if (!t) { Log($"WARNING: held input: '{propName}' not found"); return; }
            if (t.GetComponent<HeldDeviceInput>()) { Log($"Held input: already on '{propName}'"); return; }
            var grabbable = t.GetComponent<Grabbable>();
            if (!grabbable) { Log($"WARNING: held input: '{propName}' has no ISDK Grabbable"); return; }
            // grab with the grip / whole hand so the trigger (and index pinch) stay free for the button
            foreach (var hgi in t.GetComponentsInChildren<HandGrabInteractable>(true))
            {
                hgi.InjectSupportedGrabTypes(GrabTypeFlags.Palm);
                EditorUtility.SetDirty(hgi);
            }
            var input = Undo.AddComponent<HeldDeviceInput>(t.gameObject);
            input.grabbable = grabbable;
            wire(input);
            EditorUtility.SetDirty(input);
            Log($"Held buttons on '{propName}' (grip to hold, trigger / pinch = button)");
        }

        // ================================================================== menus
        static async Task AddInSceneMenu(Scene scene, Recipe r)
        {
            if (Find<SRMenu>(scene)) { Log("Menu: already in the scene"); return; }
            var root = new GameObject("SR_Menu (Menu button)");
            Undo.RegisterCreatedObjectUndo(root, "Menu");
            SceneManager.MoveGameObjectToScene(root, scene);
            var rig = FindComponentByTypeName(scene, "OVRCameraRig");
            if (rig) root.transform.SetPositionAndRotation(rig.transform.position + rig.transform.forward * 0.6f + Vector3.up * 1.4f, rig.transform.rotation);

            var menu = root.AddComponent<SRMenu>();
            menu.mode = SRMenu.Mode.InScene;
            menu.otherScene = r.otherScene;
            menu.distance = 0.5f;
            menu.heightOffset = -0.2f;

            const float PW = 0.50f, PH = 0.44f;
            var panel = Panel(root.transform, PW, PH);
            menu.panel = panel;
            Text(panel.transform, "Title", new Vector3(0, 0.185f), new Vector2(PW - 0.04f, 0.05f),
                $"<b>STAGE READY</b>  <color=#FFD27A>{r.sceneTitle}</color>", 0.26f, Color.white);
            Text(panel.transform, "Hint", new Vector3(0, 0.145f), new Vector2(PW - 0.04f, 0.03f),
                "Point and pinch / pull the trigger, or press a button with your finger", 0.11f, new Color(0.75f, 0.78f, 0.85f));
            menu.status = Text(panel.transform, "Status", new Vector3(0, -0.175f), new Vector2(PW - 0.04f, 0.05f), "", 0.11f, new Color(0.75f, 0.78f, 0.85f));

            var buttons = new (string label, string cmd, Color color)[]
            {
                ("RESUME", "resume", ButtonBlue),
                ("RESTART", "restart", ButtonBlue),
                ($"GO TO\n{r.otherTitle.ToUpperInvariant()}", "other", ButtonBlue),
                ("MAIN MENU", "main", ButtonBlue),
                ("RELOAD MY SLIDES", "reload", new Color(0.85f, 0.55f, 0.12f)),
                ("QUIT", "quit", new Color(0.70f, 0.18f, 0.18f)),
            };
            for (int i = 0; i < buttons.Length; i++)
            {
                float x = (i % 2 == 0) ? -0.118f : 0.118f;
                float y = 0.085f - (i / 2) * 0.083f;
                await MenuButton(panel.transform, menu, new Vector3(x, y, 0), new Vector2(0.22f, 0.068f),
                    buttons[i].label, 0.2f, buttons[i].color, buttons[i].cmd, null, null);
            }
            panel.SetActive(false);   // opens with the Menu button
            Log($"In-scene menu added ({buttons.Length} Poke + Ray buttons; Menu button / Esc opens it)");
        }

        [MenuItem("Stage Ready/Interaction SDK/Build Main Menu Scene", priority = 130)]
        static void MenuMainMenu() => BuildMainMenu();

        public static string BuildMainMenu()
        {
            if (s_Running) return "Already running - see StageReady.isdk-setup.txt";
            s_Running = true;
            s_Log.Clear();
            Log("Main menu build started");
            BuildMainMenuAsync();
            return "Started - see StageReady.isdk-setup.txt";
        }

        static async void BuildMainMenuAsync()
        {
            try
            {
                await BuildMainMenuScene();
                Log("ALL DONE");
            }
            catch (Exception e) { Log("FAILED: " + e); }
            finally { s_Running = false; Flush(); }
        }

        static async Task BuildMainMenuScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.SaveScene(scene, MainMenuPath);   // blocks save into this scene file

            // --- look: dark studio with a warm key light and a ring of light bars
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.20f, 0.23f, 0.32f);
            RenderSettings.ambientEquatorColor = new Color(0.10f, 0.11f, 0.15f);
            RenderSettings.ambientGroundColor = new Color(0.04f, 0.04f, 0.05f);
            var env = new GameObject("Environment").transform;
            var floor = Prim("Floor", env, PrimitiveType.Cylinder, new Vector3(0, -0.01f, 0), new Vector3(16f, 0.01f, 16f),
                Mat("M_SR_MenuFloor", new Color(0.07f, 0.075f, 0.09f), 0.85f));
            floor.AddComponent<BoxCollider>().size = new Vector3(1f, 2f, 1f);
            Prim("StageDisc", env, PrimitiveType.Cylinder, new Vector3(0, 0.0f, 0), new Vector3(2.4f, 0.012f, 2.4f),
                Mat("M_SR_MenuDisc", new Color(0.12f, 0.11f, 0.10f), 0.6f));
            var barMat = Mat("M_SR_MenuBar", new Color(0.25f, 0.45f, 1f), 0.5f, true);
            barMat.SetColor("_EmissionColor", new Color(0.25f, 0.45f, 1f) * 2.2f);
            for (int i = 0; i < 15; i++)
            {
                float a = Mathf.Lerp(-80f, 80f, i / 14f) * Mathf.Deg2Rad;
                var p = new Vector3(Mathf.Sin(a) * 7f, 1.6f, Mathf.Cos(a) * 7f);
                var bar = Prim("LightBar_" + i, env, PrimitiveType.Cube, p, new Vector3(0.05f, 3.2f, 0.05f), barMat);
                bar.transform.rotation = Quaternion.LookRotation(-p.normalized);
            }
            var bigTitle = Text(env, "WorldTitle", new Vector3(0, 3.6f, 6.6f), new Vector2(12f, 2f), "<b>STAGE READY</b>", 9f, new Color(1f, 1f, 1f, 0.9f));
            bigTitle.transform.rotation = Quaternion.identity;
            var key = new GameObject("KeyLight").AddComponent<Light>();
            key.type = LightType.Spot; key.color = new Color(1f, 0.92f, 0.8f); key.intensity = 18f; key.range = 12f; key.spotAngle = 70f;
            key.transform.SetPositionAndRotation(new Vector3(0, 4.2f, -0.6f), Quaternion.Euler(80f, 0, 0));
            key.shadows = LightShadows.Soft;
            key.transform.SetParent(env, true);
            var fill = new GameObject("FillLight").AddComponent<Light>();
            fill.type = LightType.Directional; fill.color = new Color(0.55f, 0.65f, 1f); fill.intensity = 0.35f;
            fill.transform.rotation = Quaternion.Euler(35f, 160f, 0);
            fill.transform.SetParent(env, true);
            var music = new GameObject("Ambience").AddComponent<AudioSource>();
            music.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/StageReady/Audio/crowd_murmur_loop.wav");
            music.loop = true; music.playOnAwake = true; music.volume = 0.08f; music.spatialBlend = 0f;
            music.transform.SetParent(env, true);

            // --- Meta rig (building block)
            await InstallBlock(BlockInteractionsRig, null);
            Log("Installed building block: Interactions Rig (+ Camera Rig)");
            ConfigureCameraRig(scene, new Pose(Vector3.zero, Quaternion.identity), null);
            var cam = UnityEngine.Object.FindAnyObjectByType<OVRCameraRig>()?.transform.Find("TrackingSpace/CenterEyeAnchor")?.GetComponent<Camera>();
            if (cam) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.02f, 0.025f, 0.04f); }

            // --- menu
            var root = new GameObject("SR_MainMenu");
            root.transform.SetPositionAndRotation(new Vector3(0, 1.25f, 0.65f), Quaternion.identity);
            var menu = root.AddComponent<SRMenu>();
            menu.mode = SRMenu.Mode.MainMenu;
            menu.distance = 0.62f;
            menu.heightOffset = -0.2f;
            const float PW = 0.86f, PH = 0.60f;
            var panel = Panel(root.transform, PW, PH);
            menu.panel = panel;
            Text(panel.transform, "Title", new Vector3(0, 0.255f), new Vector2(PW - 0.06f, 0.07f), "<b>STAGE READY</b>", 0.5f, Color.white);
            Text(panel.transform, "Subtitle", new Vector3(0, 0.205f), new Vector2(PW - 0.06f, 0.04f),
                "<color=#FFD27A>Choose where you want to practise</color>", 0.18f, Color.white);
            menu.status = Text(panel.transform, "Status", new Vector3(0, -0.255f), new Vector2(PW - 0.06f, 0.05f), "", 0.12f, new Color(0.75f, 0.78f, 0.85f));

            var hallThumb = MenuThumb("Hall_02_AudienceView_Stage.png");
            var boardThumb = MenuThumb("Board_01_PresenterView.png");
            await MenuButton(panel.transform, menu, new Vector3(-0.205f, 0.03f, 0), new Vector2(0.38f, 0.28f),
                "<b>CONFERENCE HALL</b>\n<size=65%>Keynote stage, full audience</size>", 0.19f, ButtonBlue, "hall", hallThumb, null);
            await MenuButton(panel.transform, menu, new Vector3(0.205f, 0.03f, 0), new Vector2(0.38f, 0.28f),
                "<b>BOARD ROOM</b>\n<size=65%>Pitch to the board, live Q&A</size>", 0.19f, ButtonBlue, "board", boardThumb, null);
            await MenuButton(panel.transform, menu, new Vector3(-0.13f, -0.175f, 0), new Vector2(0.24f, 0.07f),
                "RELOAD MY SLIDES", 0.2f, new Color(0.85f, 0.55f, 0.12f), "reload", null, null);
            await MenuButton(panel.transform, menu, new Vector3(0.13f, -0.175f, 0), new Vector2(0.24f, 0.07f),
                "QUIT", 0.2f, new Color(0.70f, 0.18f, 0.18f), "quit", null, null);
            Log("Main menu panel: 2 room cards + Reload slides + Quit (Poke + Ray buttons)");
            HideTemplateVisuals(scene);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, MainMenuPath);
            SetBuildScenes();
            Log("Saved " + MainMenuPath);
            Log(Report(scene));
        }

        static void SetBuildScenes()
        {
            var list = EditorBuildSettings.scenes.Where(s => s.path != MainMenuPath).ToList();
            list.Insert(0, new EditorBuildSettingsScene(MainMenuPath, true));
            EditorBuildSettings.scenes = list.ToArray();
            Log("Build Settings scenes: " + string.Join(", ", list.Select(s => Path.GetFileNameWithoutExtension(s.path) + (s.enabled ? "" : " (off)"))));
        }

        static Texture2D MenuThumb(string screenshot)
        {
            string src = Path.Combine(Root, "StageReadyScreenshots", screenshot);
            string folder = "Assets/StageReady/Textures/Menu";
            string dst = $"{folder}/Menu_{screenshot}";
            if (!File.Exists(Path.Combine(Root, dst)))
            {
                if (!File.Exists(src)) return null;
                Directory.CreateDirectory(Path.Combine(Root, folder));
                File.Copy(src, Path.Combine(Root, dst));
                AssetDatabase.ImportAsset(dst);
                var imp = (TextureImporter)AssetImporter.GetAtPath(dst);
                if (imp) { imp.maxTextureSize = 512; imp.SaveAndReimport(); }
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(dst);
        }

        // ------------------------------------------------------------------ menu building pieces
        // Layout convention (same as ISDK / world-space canvases): +Z points away from the user, +X is the user's right.
        static GameObject Panel(Transform root, float w, float h)
        {
            var panel = new GameObject("Panel");
            panel.transform.SetParent(root, false);
            Prim("Background", panel.transform, PrimitiveType.Cube, new Vector3(0, 0, 0.012f), new Vector3(w, h, 0.012f),
                Mat("M_SR_MenuPanel", new Color(0.06f, 0.065f, 0.08f), 0.4f));
            var edge = Mat("M_SR_MenuAccent", Accent, 0.5f, true);
            Prim("AccentTop", panel.transform, PrimitiveType.Cube, new Vector3(0, h / 2f - 0.003f, 0.004f), new Vector3(w, 0.006f, 0.006f), edge);
            Prim("AccentBottom", panel.transform, PrimitiveType.Cube, new Vector3(0, -h / 2f + 0.003f, 0.004f), new Vector3(w, 0.006f, 0.006f), edge);
            return panel;
        }

        static TMPro.TextMeshPro Text(Transform parent, string name, Vector3 localPos, Vector2 size, string text, float fontSize, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(localPos.x, localPos.y, -0.001f + localPos.z);
            var tmp = go.AddComponent<TMPro.TextMeshPro>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = TMPro.TextAlignmentOptions.Center;
            tmp.textWrappingMode = TMPro.TextWrappingModes.Normal;
            tmp.rectTransform.sizeDelta = size;
            return tmp;
        }

        /// <summary>A pressable/pointable menu button: Poke Interaction + Ray Interaction building blocks.</summary>
        static async Task<GameObject> MenuButton(Transform parent, SRMenu menu, Vector3 localPos, Vector2 size, string label, float fontSize,
            Color color, string command, Texture2D thumbnail, UnityAction extra)
        {
            var button = new GameObject("Button_" + command, typeof(RectTransform));
            button.transform.SetParent(parent, false);
            button.transform.localPosition = localPos;
            var rt = (RectTransform)button.transform;
            rt.sizeDelta = size;
            var col = button.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0, 0, -0.008f);
            col.size = new Vector3(size.x, size.y, 0.016f);

            var cap = Prim("Cap", button.transform, PrimitiveType.Cube, new Vector3(0, 0, -0.005f), new Vector3(size.x, size.y, 0.01f),
                ButtonMat(color));
            bool card = thumbnail;
            var lbl = Text(button.transform, "Label", new Vector3(0, card ? -size.y * 0.33f : 0f, -0.0105f),
                new Vector2(size.x - 0.02f, card ? size.y * 0.3f : size.y), label, fontSize, Color.white);
            lbl.transform.SetParent(cap.transform, true);
            if (card)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = "Thumbnail";
                UnityEngine.Object.DestroyImmediate(q.GetComponent<Collider>());
                q.transform.SetParent(button.transform, false);
                float tw = size.x - 0.03f, th = tw * 9f / 16f;
                q.transform.localPosition = new Vector3(0, size.y / 2f - 0.015f - th / 2f, -0.0106f);
                q.transform.localScale = new Vector3(tw, th, 1f);
                var m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "M_SR_Thumb_" + command };
                m.SetTexture("_BaseMap", thumbnail);
                string mp = $"Assets/StageReady/Materials/M_SR_Thumb_{command}.mat";
                if (AssetDatabase.LoadAssetAtPath<Material>(mp)) AssetDatabase.DeleteAsset(mp);
                AssetDatabase.CreateAsset(m, mp);
                q.GetComponent<Renderer>().sharedMaterial = m;
                q.transform.SetParent(cap.transform, true);
            }

            var fb = button.AddComponent<SRButtonFeedback>();
            fb.cap = cap.transform;
            fb.capRenderer = cap.GetComponent<Renderer>();
            fb.idleColor = color;
            fb.hoverColor = Color.Lerp(color, Color.white, 0.3f);
            fb.pressedColor = new Color(0.15f, 0.85f, 0.45f);
            fb.pressDepth = 0.005f;
            var src = button.AddComponent<AudioSource>();
            src.playOnAwake = false; src.spatialBlend = 0.6f; src.volume = 0.35f;
            src.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/StageReady/Audio/button_click.wav");
            fb.clickSound = src.clip ? src : null;

            await InstallBlock(BlockPoke, button);
            await InstallBlock(BlockRay, button);

            foreach (var mb in button.GetComponentsInChildren<MonoBehaviour>(true))
            {
                var so = new SerializedObject(mb);
                var sz = so.FindProperty("_size");
                if (sz != null && sz.propertyType == SerializedPropertyType.Vector3 && so.FindProperty("_position") != null)
                {
                    sz.vector3Value = new Vector3(size.x, size.y, 0.01f);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            FitPokeSurface(button, cap.transform);
            foreach (MonoBehaviour inter in new MonoBehaviour[] { button.GetComponentInChildren<PokeInteractable>(true), button.GetComponentInChildren<RayInteractable>(true) })
            {
                if (!inter) { Log($"WARNING: button '{command}' is missing an interactable"); continue; }
                var w = Wrap(inter);
                UnityEventTools.AddStringPersistentListener(w.WhenSelect, menu.Run, command);
                UnityEventTools.AddPersistentListener(w.WhenHover, fb.Hover);
                UnityEventTools.AddPersistentListener(w.WhenUnhover, fb.Unhover);
                UnityEventTools.AddPersistentListener(w.WhenSelect, fb.Press);
                UnityEventTools.AddPersistentListener(w.WhenUnselect, fb.Release);
                if (extra != null) UnityEventTools.AddPersistentListener(w.WhenSelect, extra);
                EditorUtility.SetDirty(w);
            }
            return button;
        }

        static Material ButtonMat(Color c)
        {
            string name = $"M_SR_Button_{ColorUtility.ToHtmlStringRGB(c)}";
            return Mat(name, c, 0.7f, true);
        }

        /// <summary>Hides the placeholder visuals Meta's Poke / Ray templates add (our buttons and the slides have their own).</summary>
        static void HideTemplateVisuals(Scene scene)
        {
            int hidden = 0;
            foreach (var t in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList())
            {
                if (!t.parent) continue;
                bool rayDebug = t.name == "DebugVisuals" && t.parent.name.Contains("ISDK_RayInteraction");
                bool pokeVis = t.name == "Visuals" && t.parent.name.Contains("ISDK_PokeInteraction") && t.parent.parent &&
                               (t.parent.parent.name.StartsWith("Button_") || t.parent.parent.name == "SR_PokeButton");
                if ((rayDebug || pokeVis) && t.gameObject.activeSelf) { t.gameObject.SetActive(false); hidden++; }
            }
            if (hidden > 0) Log($"Hid {hidden} placeholder visuals from the Poke / Ray templates");
        }

        // ================================================================== teleport
        static Collider s_TeleportCollider;

        // the ISDK wizards are editor windows (ScriptableObjects), so Unity's type cache finds them
        static Type FindEditorType(string fullName) =>
            TypeCache.GetTypesDerivedFrom<ScriptableObject>().FirstOrDefault(t => t.FullName == fullName);

        static void AddTeleportFloors(Scene scene)
        {
            var areas = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Component>(true))
                .Where(c => c && (c.GetType().Name == "TeleportationArea")).ToList();
            if (areas.Count == 0) { Log("Teleport: no XRI teleport floors found"); return; }
            var wizardType = FindEditorType("Oculus.Interaction.Editor.QuickActions.TeleportWizard");
            var baseType = FindEditorType("Oculus.Interaction.Editor.QuickActions.QuickActionsWizard");
            if (wizardType == null || baseType == null) { Log("WARNING: Teleport: ISDK TeleportWizard not found"); return; }
            var create = baseType.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(m => m.Name == "CreateWithDefaults" && m.IsGenericMethodDefinition && m.GetParameters().Length == 3);
            if (create == null) { Log("WARNING: Teleport: CreateWithDefaults not found"); return; }
            create = create.MakeGenericMethod(wizardType);
            var helper = typeof(SRInteractions).GetMethod(nameof(ConfigureTeleport), BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(wizardType);
            var del = Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(wizardType), helper);

            int made = 0;
            foreach (var area in areas)
            {
                foreach (var col in area.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger))
                {
                    if (col.GetComponentsInChildren<TeleportInteractable>(true).Any(t => t.transform.parent == col.transform)) continue;
                    s_TeleportCollider = col;
                    try
                    {
                        create.Invoke(null, new object[] { col.gameObject, true, del });
                        made++;
                    }
                    catch (Exception e)
                    {
                        Log($"WARNING: Teleport on '{col.name}': {(e.InnerException ?? e).Message}");
                    }
                }
            }
            s_TeleportCollider = null;
            Log($"Teleport: Meta teleport surfaces added on {made} floor collider(s) from {areas.Count} XRI teleport area(s)");
        }

        static void ConfigureTeleport<T>(T wizard)
        {
            var t = wizard.GetType();
            var dev = t.GetMethod("InjectOptionalDeviceTypes");
            if (dev != null) dev.Invoke(wizard, new[] { Enum.Parse(dev.GetParameters()[0].ParameterType, "All") });
            var hot = t.GetMethod("InjectOptionalHotspotType");
            if (hot != null)
                hot.Invoke(wizard, new object[] { s_TeleportCollider, Enum.Parse(hot.GetParameters()[1].ParameterType, "None"), null });
        }
    }
}
