// Stage Ready - Meta XR Interaction SDK interactions (Grab, Distance Grab, Poke, Ray) for both scenes.
//
// Everything is added with Meta's own Building Blocks (the same code path as dragging them in from
// Meta > Tools > Building Blocks):
//   Interactions Rig  (pulls in Camera Rig)  - replaces the XR Interaction Toolkit rig (which is kept, disabled)
//   Grab Interaction  - hand/controller grab on small props you would really pick up
//   Distance Grab     - pull a prop to your hand from across the room
//   Poke Interaction  - a physical push button (board room: "Ask the board", hall: "Start / cue lights")
//   Ray Interaction   - point at the big slide screen and pinch / pull the trigger for the next slide
//
// Menu: Stage Ready > Interaction SDK > ...   Bridge: call StageReady.EditorTools.SRInteractions.SetupBoardRoom (etc.)
// Progress is written to "<project>/StageReady.isdk-setup.txt".
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Oculus.Interaction;
using Oculus.Interaction.HandGrab;
using Oculus.Interaction.Surfaces;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace StageReady.EditorTools
{
    public static partial class SRInteractions
    {
        // ------------------------------------------------------------------ building block assets
        const string BB = "Packages/com.meta.xr.sdk.interaction.ovr/Editor/Blocks/";
        const string BlockInteractionsRig = BB + "Interactions/Interactions.asset";
        const string BlockGrab = BB + "Interactables/HandGrab.asset";
        const string BlockDistanceGrab = BB + "Interactables/DistanceHandGrab.asset";
        const string BlockPoke = BB + "InteractableItems/Pokeable Item.asset";
        const string BlockRay = BB + "InteractableItems/Pointable Item.asset";

        static string Root => Directory.GetParent(Application.dataPath).FullName;
        static string InstallLog => Path.Combine(Root, "StageReady.isdk-install.txt");
        static string SetupLog => Path.Combine(Root, "StageReady.isdk-setup.txt");
        static readonly StringBuilder s_Log = new StringBuilder();
        static bool s_Running;

        // ------------------------------------------------------------------ package install
        static AddRequest s_Add;

        public static string InstallISDK()
        {
            var core = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages()
                .FirstOrDefault(p => p.name == "com.meta.xr.sdk.core");
            string id = "com.meta.xr.sdk.interaction.ovr" + (core != null ? "@" + core.version : "");
            s_Add = Client.Add(id);
            EditorApplication.update -= PollAdd;
            EditorApplication.update += PollAdd;
            File.WriteAllText(InstallLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\nInstalling {id} ...\n");
            return "Installing " + id;
        }

        static void PollAdd()
        {
            if (s_Add == null || !s_Add.IsCompleted) return;
            EditorApplication.update -= PollAdd;
            string msg = s_Add.Status == StatusCode.Success
                ? $"SUCCESS: {s_Add.Result.name} {s_Add.Result.version}\nDependencies: {string.Join(", ", s_Add.Result.dependencies.Select(d => d.name + "@" + d.version))}"
                : "FAILED: " + s_Add.Error?.message;
            File.WriteAllText(InstallLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{msg}\n");
            s_Add = null;
        }

        // ------------------------------------------------------------------ per-scene recipes
        class Recipe
        {
            public string scenePath;
            public string[] grab;            // Grab Interaction targets
            public string[] distanceGrab;    // Distance Grab targets
            public string pokeNextTo;        // poke button is placed relative to this prop
            public Vector3 pokeOffset;       // world offset from that prop
            public Func<Vector3> userSpot;   // where the speaker stands when using the button
            public string pokeLabel;
            public Func<Scene, UnityAction> pokeAction;
            public string pokeActionName;
            public string sceneTitle, otherScene, otherTitle;
        }

        static Recipe BoardRoom => new Recipe
        {
            scenePath = BoardRoomBuilder.ScenePath,
            grab = new[] { "Clicker", "CoffeeCup_Presenter", "WaterGlass_01" },
            distanceGrab = new[] { "CoffeeCup_Cabinet" },
            pokeNextTo = "Clicker",
            pokeOffset = new Vector3(-0.32f, 0f, -0.02f),
            userSpot = () => new Vector3(0f, 0f, -3.6f),      // BoardRoomBuilder.PresenterSpot
            pokeLabel = "ASK THE\nBOARD",
            pokeAction = s => { var qa = Find<StageReady.AI.BoardroomQA>(s); return qa ? qa.RequestQuestion : (UnityAction)null; },
            pokeActionName = "BoardroomQA.RequestQuestion",
            sceneTitle = "Board Room", otherScene = "ConferenceHall", otherTitle = "Conference Hall",
        };

        static Recipe ConferenceHall => new Recipe
        {
            scenePath = ConferenceHallBuilder.ScenePath,
            grab = new[] { "HandheldMic", "Clicker", "LaserPointer", "CueCard_1" },
            distanceGrab = new[] { "WaterBottle_Podium" },
            pokeNextTo = "Clicker",
            pokeOffset = new Vector3(-0.10f, 0f, 0.20f),
            userSpot = () => FindByName(SceneManager.GetActiveScene(), "PodiumSpeakerSpot")?.position ?? Vector3.zero,
            pokeLabel = "START\nSHOW",
            pokeAction = s => { var cue = Find<LightingCue>(s); return cue ? cue.Cue : (UnityAction)null; },
            pokeActionName = "LightingCue.Cue",
            sceneTitle = "Conference Hall", otherScene = "BoardRoom", otherTitle = "Board Room",
        };

        [MenuItem("Stage Ready/Interaction SDK/Set Up Board Room", priority = 120)]
        static void MenuBoard() => SetupBoardRoom();
        [MenuItem("Stage Ready/Interaction SDK/Set Up Conference Hall", priority = 121)]
        static void MenuHall() => SetupConferenceHall();
        [MenuItem("Stage Ready/Interaction SDK/Set Up Both Scenes", priority = 122)]
        static void MenuBoth() => SetupBoth();

        public static string SetupBoardRoom() => Start(BoardRoom);
        public static string SetupConferenceHall() => Start(ConferenceHall);
        public static string SetupBoth() => Start(BoardRoom, ConferenceHall);

        static string Start(params Recipe[] recipes)
        {
            if (s_Running) return "Already running - see StageReady.isdk-setup.txt";
            s_Running = true;
            s_Log.Clear();
            Log("Interaction SDK setup started");
            RunAll(recipes);
            return "Started - see StageReady.isdk-setup.txt";
        }

        static async void RunAll(Recipe[] recipes)
        {
            try
            {
                foreach (var r in recipes) await Run(r);
                Log("ALL DONE");
            }
            catch (Exception e)
            {
                Log("FAILED: " + e);
            }
            finally
            {
                s_Running = false;
                Flush();
            }
        }

        static async Task Run(Recipe r)
        {
            Log("== " + r.scenePath);
            var scene = EditorSceneManager.OpenScene(r.scenePath, OpenSceneMode.Single);

            // 1) Swap the XRI rig for Meta's Camera Rig + Interactions Rig (building blocks)
            Pose spawn = new Pose(Vector3.zero, Quaternion.identity);
            Camera oldCam = null;
            var origin = FindComponentByTypeName(scene, "XROrigin");
            if (origin)
            {
                spawn = new Pose(origin.transform.position, Quaternion.Euler(0, origin.transform.eulerAngles.y, 0));
                oldCam = origin.GetComponentInChildren<Camera>(true);
            }

            if (!FindComponentByTypeName(scene, "OVRCameraRig"))
            {
                await InstallBlock(BlockInteractionsRig, null);
                Log("Installed building block: Interactions Rig (+ Camera Rig)");
            }
            else Log("Meta rig already present");

            if (origin && origin.gameObject.activeSelf)
            {
                Undo.RecordObject(origin.gameObject, "Disable XRI rig");
                origin.gameObject.SetActive(false);
                Log($"Disabled XR Interaction Toolkit rig '{origin.name}' (kept in the scene so it can be switched back on)");
            }
            ConfigureCameraRig(scene, spawn, oldCam);

            // 2) Grab
            foreach (var n in r.grab)
                await AddToProp(scene, n, BlockGrab, typeof(HandGrabInteractable), "Grab Interaction");

            // 3) Distance Grab
            foreach (var n in r.distanceGrab)
                await AddToProp(scene, n, BlockDistanceGrab, typeof(DistanceHandGrabInteractable), "Distance Grab");

            // 4) Poke: a physical push button
            await AddPokeButton(scene, r);

            // 5) Ray: point at the slide screen
            await AddRayToScreen(scene);

            // 6) Clicker / laser buttons while held, in-scene menu, teleport floors
            await AddExtras(scene, r);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Log("Saved " + r.scenePath);
            Log(Report(scene));
        }

        // ------------------------------------------------------------------ steps
        static void ConfigureCameraRig(Scene scene, Pose spawn, Camera oldCam)
        {
            var rigComp = FindComponentByTypeName(scene, "OVRCameraRig");
            if (!rigComp) { Log("WARNING: no OVRCameraRig found after install"); return; }
            var rig = rigComp.transform;
            // The block parent ("[BuildingBlock] Camera Rig") is the root we move.
            Transform root = rig;
            while (root.parent) root = root.parent;
            Undo.RecordObject(root, "Place camera rig");
            root.SetPositionAndRotation(spawn.position, spawn.rotation);

            var mgr = rig.GetComponentInParent<OVRManager>(true) ?? UnityEngine.Object.FindAnyObjectByType<OVRManager>(FindObjectsInactive.Include);
            if (mgr)
            {
                Undo.RecordObject(mgr, "Tracking origin");
                mgr.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;
            }

            var center = rig.Find("TrackingSpace/CenterEyeAnchor");
            var cam = center ? center.GetComponent<Camera>() : rig.GetComponentInChildren<Camera>(true);
            if (cam)
            {
                Undo.RecordObject(cam.gameObject, "Camera tag");
                cam.gameObject.tag = "MainCamera";
                if (oldCam)
                {
                    Undo.RecordObject(cam, "Camera settings");
                    cam.nearClipPlane = oldCam.nearClipPlane;
                    cam.farClipPlane = Mathf.Max(oldCam.farClipPlane, cam.farClipPlane);
                    cam.clearFlags = oldCam.clearFlags;
                    cam.backgroundColor = oldCam.backgroundColor;
                    var oldData = oldCam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    var data = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    if (!data) data = cam.gameObject.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    if (oldData && data)
                    {
                        data.renderPostProcessing = oldData.renderPostProcessing;
                        data.antialiasing = oldData.antialiasing;
                    }
                }
                if (!cam.GetComponent<AudioListener>()) cam.gameObject.AddComponent<AudioListener>();
            }
            Log($"Camera rig placed at {spawn.position} yaw {spawn.rotation.eulerAngles.y:0}, floor-level tracking, CenterEyeAnchor tagged MainCamera");
        }

        static async Task AddToProp(Scene scene, string propName, string block, Type interactableType, string label)
        {
            var t = FindByName(scene, propName);
            if (!t) { Log($"WARNING: {label}: prop '{propName}' not found"); return; }
            if (t.GetComponentInChildren(interactableType, true)) { Log($"{label}: already on '{propName}'"); return; }
            await InstallBlock(block, t.gameObject);
            Log($"Installed building block: {label} on '{propName}'");
        }

        static async Task AddPokeButton(Scene scene, Recipe r)
        {
            if (FindByName(scene, "SR_PokeButton")) { Log("Poke: button already present"); return; }
            var anchor = FindByName(scene, r.pokeNextTo);
            if (!anchor) { Log($"WARNING: Poke: '{r.pokeNextTo}' not found"); return; }
            var action = r.pokeAction(scene);
            if (action == null) { Log($"WARNING: Poke: {r.pokeActionName} target not found"); }

            const float W = 0.12f, H = 0.08f, Tilt = 35f;   // 12 x 8 cm console, face tilted 35 deg up toward the speaker
            Vector3 surfacePt = anchor.position + r.pokeOffset;
            float top = anchor.GetComponentInChildren<Renderer>() ? anchor.GetComponentInChildren<Renderer>().bounds.min.y : anchor.position.y;
            Vector3 toUser = r.userSpot() - surfacePt; toUser.y = 0;
            toUser = toUser.sqrMagnitude > 1e-4f ? toUser.normalized : Vector3.back;
            Vector3 faceNormal = (toUser * Mathf.Sin(Tilt * Mathf.Deg2Rad) + Vector3.up * Mathf.Cos(Tilt * Mathf.Deg2Rad)).normalized;
            // ISDK convention (same as a world-space canvas): +Z points away from the user.
            var rot = Quaternion.LookRotation(-faceNormal, Vector3.up);
            Vector3 pos = new Vector3(surfacePt.x, top + 0.03f, surfacePt.z);

            var parent = anchor.parent;
            var button = new GameObject("SR_PokeButton", typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(button, "Poke button");
            button.transform.SetParent(parent, true);
            button.transform.SetPositionAndRotation(pos, rot);
            var rt = (RectTransform)button.transform;
            rt.sizeDelta = new Vector2(W, H);
            rt.pivot = new Vector2(0.5f, 0.5f);

            // visuals: dark housing + blue cap + label (all in front of the poke surface, toward the user = -Z)
            var housing = Prim("Housing", button.transform, PrimitiveType.Cube, new Vector3(0, 0, 0.012f), new Vector3(W + 0.02f, H + 0.02f, 0.03f),
                Mat("M_SR_ButtonHousing", new Color(0.08f, 0.08f, 0.09f), 0.6f));
            var cap = Prim("Cap", button.transform, PrimitiveType.Cube, new Vector3(0, 0, -0.006f), new Vector3(W, H, 0.012f),
                Mat("M_SR_ButtonCap", new Color(0.10f, 0.45f, 0.95f), 0.7f, true));
            var label = new GameObject("Label");
            label.transform.SetParent(cap.transform.parent, false);
            label.transform.localPosition = new Vector3(0, 0, -0.0125f);
            var tmp = label.AddComponent<TMPro.TextMeshPro>();
            tmp.text = r.pokeLabel;
            tmp.fontSize = 0.16f;
            tmp.fontStyle = TMPro.FontStyles.Bold;
            tmp.alignment = TMPro.TextAlignmentOptions.Center;
            tmp.color = Color.white;
            tmp.rectTransform.sizeDelta = new Vector2(W, H);
            label.transform.SetParent(cap.transform, true);   // label rides with the cap
            housing.transform.SetSiblingIndex(0);

            var fb = button.AddComponent<SRButtonFeedback>();
            fb.cap = cap.transform;
            fb.capRenderer = cap.GetComponent<Renderer>();
            var src = button.AddComponent<AudioSource>();
            src.playOnAwake = false; src.spatialBlend = 1f; src.minDistance = 0.3f; src.maxDistance = 4f; src.volume = 0.6f;
            src.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/StageReady/Audio/button_click.wav");
            fb.clickSound = src.clip ? src : null;

            await InstallBlock(BlockPoke, button);

            var poke = button.GetComponentInChildren<PokeInteractable>(true);
            if (!poke) { Log("WARNING: Poke: no PokeInteractable created"); return; }
            // make the clipped plane exactly the cap size
            foreach (var mb in button.GetComponentsInChildren<MonoBehaviour>(true))
            {
                var so = new SerializedObject(mb);
                var size = so.FindProperty("_size");
                if (size != null && size.propertyType == SerializedPropertyType.Vector3 && so.FindProperty("_position") != null)
                {
                    size.vector3Value = new Vector3(W, H, 0.01f);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            FitPokeSurface(button, cap.transform);
            var w = Wrap(poke);
            if (action != null) UnityEventTools.AddPersistentListener(w.WhenSelect, action);
            UnityEventTools.AddPersistentListener(w.WhenHover, fb.Hover);
            UnityEventTools.AddPersistentListener(w.WhenUnhover, fb.Unhover);
            UnityEventTools.AddPersistentListener(w.WhenSelect, fb.Press);
            UnityEventTools.AddPersistentListener(w.WhenUnselect, fb.Release);
            EditorUtility.SetDirty(w);
            Log($"Installed building block: Poke Interaction on 'SR_PokeButton' ({r.pokeLabel.Replace('\n', ' ')}) -> {r.pokeActionName}");
        }

        static async Task AddRayToScreen(Scene scene)
        {
            var carousel = Find<SlideCarousel>(scene);
            if (!carousel) { Log("WARNING: Ray: no SlideCarousel screen found"); return; }
            var screen = carousel.gameObject;
            if (screen.GetComponentInChildren<RayInteractable>(true)) { Log("Ray: already on the screen"); return; }

            if (!screen.GetComponent<Collider>())
            {
                var mf = screen.GetComponent<MeshFilter>();
                var b = mf && mf.sharedMesh ? mf.sharedMesh.bounds : new Bounds(Vector3.zero, Vector3.one);
                var bc = Undo.AddComponent<BoxCollider>(screen);
                bc.center = b.center;
                bc.size = new Vector3(b.size.x, b.size.y, Mathf.Max(b.size.z, 0.02f));
                bc.isTrigger = true;   // only for the ray; nothing physical bumps into it
            }
            await InstallBlock(BlockRay, screen);

            var ray = screen.GetComponentInChildren<RayInteractable>(true);
            if (!ray) { Log("WARNING: Ray: no RayInteractable created"); return; }
            var w = Wrap(ray);
            UnityEventTools.AddPersistentListener(w.WhenSelect, carousel.Next);
            EditorUtility.SetDirty(w);
            Log($"Installed building block: Ray Interaction on '{screen.name}' (select = next slide)");
        }

        static InteractableUnityEventWrapper Wrap(MonoBehaviour interactable)
        {
            var w = interactable.GetComponent<InteractableUnityEventWrapper>();
            if (!w) w = Undo.AddComponent<InteractableUnityEventWrapper>(interactable.gameObject);
            var so = new SerializedObject(w);
            var view = so.FindProperty("_interactableView");
            if (view != null) { view.objectReferenceValue = interactable; so.ApplyModifiedPropertiesWithoutUndo(); }
            else Log("WARNING: InteractableUnityEventWrapper has no _interactableView field");
            return w;
        }

        // ------------------------------------------------------------------ building block install (Meta's own code path)
        static async Task InstallBlock(string assetPath, GameObject target)
        {
            var data = AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath);
            if (!data) throw new FileNotFoundException("Building block not found: " + assetPath);
            var m = data.GetType().GetMethod("AddToProject", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (m == null) throw new MissingMethodException(data.GetType().FullName, "AddToProject");
            Log($"  installing block '{data.name}'" + (target ? $" on '{target.name}'" : "") + " ...");
            Flush();
            var task = (Task)m.Invoke(data, new object[] { target, null });
            await task;
        }

        // ------------------------------------------------------------------ helpers
        static GameObject Prim(string name, Transform parent, PrimitiveType type, Vector3 localPos, Vector3 localScale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        static Material Mat(string name, Color c, float smooth, bool emissive = false)
        {
            string folder = "Assets/StageReady/Materials";
            string path = $"{folder}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m) return m;
            m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Smoothness", smooth);
            if (emissive)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", c * 0.25f);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        static T Find<T>(Scene s) where T : Component =>
            s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<T>(true)).FirstOrDefault();

        static Component FindComponentByTypeName(Scene s, string typeName) =>
            s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Component>(true))
                .FirstOrDefault(c => c && c.GetType().Name == typeName);

        static Transform FindByName(Scene s, string name) =>
            s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == name);

        static string P(Transform t) => t.parent ? P(t.parent) + " > " + t.name : t.name;

        /// <summary>Lists every ISDK interactable/rig piece in the open scene.</summary>
        public static string Report() => Report(SceneManager.GetActiveScene());

        static string Report(Scene scene)
        {
            var sb = new StringBuilder("Report " + scene.path + "\n");
            foreach (var c in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Component>(true)))
            {
                if (!c) continue;
                string n = c.GetType().Name;
                if (n == "OVRCameraRig" || n == "BuildingBlock" || n == "HandGrabInteractable" || n == "DistanceHandGrabInteractable" ||
                    n == "PokeInteractable" || n == "RayInteractable" || n == "InteractableUnityEventWrapper" || n == "XROrigin")
                    sb.AppendLine($"  {n,-30} {P(c.transform)}  active={c.gameObject.activeInHierarchy}");
            }
            return sb.ToString();
        }

        static void Log(string line)
        {
            s_Log.AppendLine($"{DateTime.Now:HH:mm:ss} {line}");
            Flush();
        }

        static void Flush()
        {
            try { File.WriteAllText(SetupLog, s_Log.ToString()); } catch { }
        }
    }
}
