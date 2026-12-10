// Stage Ready - Conference Hall builder (main file: scene setup, shell, stage).
// Units are metres, Y up. Origin = middle of the stage front edge at audience floor level.
// +Z goes toward the audience, -Z toward the stage and backstage.
// Run from the menu "Stage Ready > Build Conference Hall" or via the bridge request file.
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using static StageReady.EditorTools.SRKit;

namespace StageReady.EditorTools
{
    public static partial class ConferenceHallBuilder
    {
        public const string ScenePath = ScenesFolder + "/ConferenceHall.unity";

        // Layout constants (see the assignment brief)
        const float HallHalfW = 13f, HallZMin = -12f, HallZMax = 22f, CeilingY = 9f;
        const float StageHalfW = 11f, StageZBack = -7f, StageH = 1.1f;
        const float DoorX = 10.3f, DoorW = 1.6f, DoorH = 2.6f;
        const int Rows = 15, SeatsPerSide = 18;
        const float RowZ0 = 3f, RowRise = 0.13f, AisleHalf = 0.85f, SeatPitch = 0.55f;
        static readonly Vector3 PodiumPos = new Vector3(4.2f, StageH, -2.2f);
        static readonly Vector3 StartPos = new Vector3(2f, StageH, -10.3f);
        static readonly float[] WindowZ = { 2.5f, 7f, 11.5f, 16f, 20f };
        const float WindowW = 2.6f, WindowY0 = 4.2f, WindowY1 = 8.2f;
        static readonly Vector3 SunDir = new Vector3(0.8f, -0.45f, 0.25f).normalized;

        // Hierarchy groups
        static Transform root, gBackground, gContextual, gFundamental, gInteract, gLighting, gMovers, gAudio, gEffects, gXR;
        static M mat;
        static int outdoorLayer;

        // Objects other sections need to reference
        static readonly List<Light> houseLights = new List<Light>();
        static readonly List<Light> stageLights = new List<Light>();
        static readonly List<AudioSource> murmurs = new List<AudioSource>();
        static readonly List<Renderer> slideScreens = new List<Renderer>();
        static AudioSource hushSource, applauseSource, chimeSource;
        static Light cueLamp;
        static Transform podiumSpeakerSpot;
        static Renderer ledRenderer;

        [MenuItem("Stage Ready/Build Conference Hall", priority = 0)]
        static void MenuBuild()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Debug.Log(BuildAndCapture());
        }

        /// <summary>Build, save and render check screenshots (used by the bridge).</summary>
        public static string BuildAndCapture()
        {
            string log = Build();
            log += SRScreenshots.CaptureHall();
            return log;
        }

        public static string Build()
        {
            Log.Clear();
            houseLights.Clear(); stageLights.Clear(); murmurs.Clear(); slideScreens.Clear();
            ConfigureRenderPipeline();
            outdoorLayer = EnsureLayer("Outdoor");

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            BeginMeshAsset("ConferenceHall");
            mat = new M();

            root = new GameObject("Environment_ConferenceHall").transform;
            gBackground = Group("01_Background", root);
            gContextual = Group("02_Contextual", root);
            gFundamental = Group("03_Fundamental", root);
            gInteract = Group("04_Interactables", root);
            gLighting = Group("05_Lighting", root);
            gMovers = Group("06_Movers", root);
            gAudio = Group("07_Audio", root);
            gEffects = Group("08_Effects", root);
            gXR = Group("XR_Start", root);

            BuildShell();
            BuildStage();
            BuildSeating();
            BuildBackPlatform();
            BuildBackstage();
            BuildFundamental();
            BuildInteractables();
            BuildBackground();
            BuildLighting();
            BuildMovers();
            BuildAudio();
            BuildEffects();
            BuildLightingCue();
            BuildXRStart();
            AddNavigationDemo("Conference Hall", "BoardRoom", "Board Room");
            BuildRealism();
            var settled = SRProps.SettleSmallProps(root, true);
            Log.AppendLine($"Small props settled onto their surfaces: {settled.Count}" + (settled.Count > 0 ? " (" + string.Join("; ", settled) + ")" : ""));
            Log.AppendLine($"Baked contact shadows for {SRProps.AddContactShadows(root)} movable props");

            EndMeshAsset();
            EnsureFolder(ScenesFolder);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddScenesToBuildSettings(ScenePath, BoardRoomBuilder.ScenePath);
            AssetDatabase.SaveAssets();
            Log.AppendLine("Saved scene " + ScenePath);
            Log.AppendLine(Summary());
            return Log.ToString();
        }

        static string Summary()
        {
            int renderers = root.GetComponentsInChildren<MeshRenderer>(true).Length;
            int lights = root.GetComponentsInChildren<Light>(true).Length;
            int audio = root.GetComponentsInChildren<AudioSource>(true).Length;
            int people = gMovers.Find("Audience_Seated") ? gMovers.Find("Audience_Seated").childCount : 0;
            return $"Hall summary: {renderers} mesh renderers, {lights} lights, {audio} audio sources, {people} audience members.";
        }

        // ================================================================== materials
        class M
        {
            public Material carpet, woodStage, woodPanel, woodRail, plaster, ceiling, curtain, black, truss, speaker,
                seatFabric, seatFrame, edgeStrip, aisleLight, banner, exitSign, stageSign, quietSign, door, metal,
                tapeWhite, tapeYellow, startDisc, bsFloor, bsWall, podiumWood, podiumLogo, pot, leaf, soil, roadCase,
                couch, mirror, bulb, plastic, micGrille, bottle, bottleCap, laserBody, laserBeam, glass, roof, ground,
                beamSpot, beamSun, haze, dust, redLight, deskTop, mixerScreen, cueBulb, chairFabric, droneBody, rotor,
                lens, windowFrame, acousticPanel, people, led, tv, cardPaper, fixtureLens, greenLed;
            public Material[] facades = new Material[3];
            public Material[] cards = new Material[3];

            public M()
            {
                carpet = Lit("M_Carpet_Red", Color.white, 0.05f, 0f, Tex("T_Carpet.png"));
                woodStage = Lit("M_Wood_StageFloor", Color.white, 0.45f, 0f, Tex("T_WoodStage.png"));
                woodPanel = Lit("M_Wood_WallPanel", Color.white, 0.35f, 0f, Tex("T_WoodPanel.png"));
                woodRail = Lit("M_Wood_Rail", new Color(0.55f, 0.4f, 0.3f), 0.5f, 0f, Tex("T_WoodPanel.png"));
                plaster = Lit("M_Plaster_Wall", Color.white, 0.1f, 0f, Tex("T_Plaster.png"));
                ceiling = Lit("M_Ceiling_Acoustic", Color.white, 0.05f, 0f, Tex("T_AcousticCeiling.png"));
                curtain = Lit("M_Curtain_RedVelvet", Color.white, 0.25f, 0f, Tex("T_Curtain.png"));
                black = Lit("M_Black_Matte", new Color(0.035f, 0.035f, 0.04f), 0.15f);
                truss = Lit("M_Truss_Aluminium", new Color(0.62f, 0.63f, 0.65f), 0.6f, 0.85f);
                speaker = Lit("M_Speaker_Grille", new Color(0.7f, 0.7f, 0.72f), 0.2f, 0f, Tex("T_Grille.png"));
                seatFabric = Lit("M_Seat_Fabric", new Color(0.42f, 0.06f, 0.09f), 0.12f);
                seatFrame = Lit("M_Seat_Frame", new Color(0.09f, 0.09f, 0.1f), 0.4f, 0.2f);
                edgeStrip = Unlit("M_Glow_StageEdge", new Color(1f, 0.82f, 0.5f));
                aisleLight = Unlit("M_Glow_AisleStep", new Color(1f, 0.72f, 0.35f));
                banner = Lit("M_Banner", Color.white, 0.2f, 0f, Tex("T_Banner.png", true), new Color(0.45f, 0.45f, 0.45f), Tex("T_Banner.png", true));
                exitSign = Unlit("M_Sign_Exit", Color.white, Tex("T_ExitSign.png", true));
                stageSign = Unlit("M_Sign_Stage", Color.white, Tex("T_StageSign.png", true));
                quietSign = Unlit("M_Sign_Quiet", Color.white, Tex("T_QuietSign.png", true));
                door = Lit("M_Door_Wood", new Color(0.55f, 0.45f, 0.4f), 0.4f, 0f, Tex("T_WoodPanel.png"));
                metal = Lit("M_Metal_Brushed", new Color(0.72f, 0.72f, 0.74f), 0.65f, 0.85f);
                tapeWhite = Lit("M_Tape_White", new Color(0.95f, 0.95f, 0.92f), 0.35f);
                tapeYellow = Lit("M_Tape_Yellow", new Color(1f, 0.78f, 0.08f), 0.35f, 0f, null, new Color(0.25f, 0.18f, 0f));
                startDisc = Lit("M_StartDisc_Yellow", new Color(1f, 0.82f, 0.1f), 0.3f, 0f, null, new Color(0.7f, 0.5f, 0.0f));
                bsFloor = Lit("M_Backstage_Floor", Color.white, 0.25f, 0f, Tex("T_BackstageFloor.png"));
                bsWall = Lit("M_Backstage_Wall", new Color(0.62f, 0.62f, 0.66f), 0.1f, 0f, Tex("T_Plaster.png"));
                podiumWood = Lit("M_Podium_Wood", new Color(0.85f, 0.78f, 0.72f), 0.5f, 0f, Tex("T_WoodPanel.png"));
                podiumLogo = Lit("M_Podium_Logo", Color.white, 0.4f, 0f, Tex("T_PodiumLogo.png", true), new Color(0.25f, 0.25f, 0.25f), Tex("T_PodiumLogo.png", true));
                pot = Lit("M_Plant_Pot", new Color(0.13f, 0.13f, 0.14f), 0.55f);
                leaf = Lit("M_Plant_Leaf", new Color(0.18f, 0.42f, 0.15f), 0.35f);
                soil = Lit("M_Plant_Soil", new Color(0.16f, 0.11f, 0.07f), 0.05f);
                roadCase = Lit("M_RoadCase_Black", new Color(0.06f, 0.06f, 0.07f), 0.25f);
                couch = Lit("M_Couch_Fabric", new Color(0.24f, 0.27f, 0.36f), 0.1f);
                mirror = Lit("M_Mirror", new Color(0.85f, 0.88f, 0.9f), 0.97f, 1f);
                bulb = Unlit("M_Glow_Bulb", new Color(1f, 0.93f, 0.78f));
                plastic = Lit("M_Plastic_Black", new Color(0.05f, 0.05f, 0.055f), 0.6f);
                micGrille = Lit("M_Mic_Grille", new Color(0.5f, 0.5f, 0.52f), 0.45f, 0.85f);
                bottle = Lit("M_Bottle_Plastic", new Color(0.55f, 0.78f, 0.95f), 0.9f);
                bottleCap = Lit("M_Bottle_Cap", new Color(0.1f, 0.35f, 0.85f), 0.5f);
                laserBody = Lit("M_Laser_Body", new Color(0.65f, 0.65f, 0.68f), 0.7f, 0.9f);
                laserBeam = Unlit("M_Laser_Beam", new Color(1f, 0.08f, 0.05f));
                glass = Custom("M_Glass_Window", "StageReady/Glass", m =>
                {
                    m.SetColor("_Color", new Color(0.7f, 0.8f, 0.9f, 0.08f));
                    m.SetColor("_EdgeColor", new Color(0.95f, 0.85f, 0.75f, 0.3f));
                });
                for (int i = 0; i < 3; i++)
                {
                    string n = "ABC"[i].ToString();
                    facades[i] = Lit("M_Facade_" + n, Color.white, 0.55f, 0f, Tex($"T_Facade_{n}.png"), new Color(1f, 1f, 1f), Tex($"T_Facade_{n}_Emit.png"));
                }
                roof = Lit("M_Building_Roof", new Color(0.22f, 0.22f, 0.24f), 0.2f);
                ground = Lit("M_Outdoor_Ground", new Color(0.24f, 0.25f, 0.24f), 0.15f);
                beamSpot = Custom("M_Beam_Spot", "StageReady/AdditiveBeam", m =>
                {
                    m.SetColor("_Color", new Color(1f, 0.9f, 0.75f, 1f)); m.SetFloat("_Intensity", 0.35f);
                    m.SetFloat("_EdgeSoftness", 2.2f); m.SetFloat("_LengthFade", 1.3f);
                });
                beamSun = Custom("M_Beam_SunShaft", "StageReady/AdditiveBeam", m =>
                {
                    m.SetColor("_Color", new Color(1f, 0.78f, 0.52f, 1f)); m.SetFloat("_Intensity", 0.035f);
                    m.SetFloat("_EdgeSoftness", 0.6f); m.SetFloat("_LengthFade", 1.8f); m.SetFloat("_StartFade", 0.02f);
                });
                haze = Custom("M_Haze_Particle", "StageReady/HazeParticle", m =>
                {
                    m.SetColor("_Color", new Color(0.8f, 0.8f, 0.86f, 1f)); m.SetFloat("_Softness", 2.2f);
                    m.SetFloat("_SrcBlend", (float)BlendMode.One); m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                });
                dust = Custom("M_Dust_Particle", "StageReady/HazeParticle", m =>
                {
                    m.SetColor("_Color", new Color(1f, 0.88f, 0.65f, 1f)); m.SetFloat("_Softness", 1.5f);
                    m.SetFloat("_SrcBlend", (float)BlendMode.One); m.SetFloat("_DstBlend", (float)BlendMode.One);
                });
                redLight = Unlit("M_Glow_RedWarning", new Color(1f, 0.1f, 0.05f));
                greenLed = Unlit("M_Glow_GreenLED", new Color(0.2f, 1f, 0.3f));
                deskTop = Lit("M_Desk_Laminate", new Color(0.14f, 0.14f, 0.16f), 0.45f);
                mixerScreen = Unlit("M_Screen_Mixer", Color.white, Tex("T_MixerScreen.png", true));
                cueBulb = Unlit("M_CueLight_Bulb", new Color(1f, 0.12f, 0.08f));
                chairFabric = Lit("M_Chair_Fabric", new Color(0.1f, 0.1f, 0.12f), 0.2f);
                droneBody = Lit("M_Drone_Body", new Color(0.13f, 0.13f, 0.14f), 0.5f, 0.2f);
                rotor = Custom("M_Drone_RotorBlur", "StageReady/Glass", m =>
                {
                    m.SetColor("_Color", new Color(0.2f, 0.2f, 0.22f, 0.35f)); m.SetColor("_EdgeColor", new Color(0.4f, 0.4f, 0.4f, 0.1f));
                });
                lens = Lit("M_Camera_Lens", new Color(0.05f, 0.08f, 0.12f), 0.95f, 0.5f);
                fixtureLens = Unlit("M_Glow_FixtureLens", new Color(1f, 0.95f, 0.85f));
                windowFrame = Lit("M_Window_Frame", new Color(0.12f, 0.12f, 0.13f), 0.5f, 0.6f);
                acousticPanel = Lit("M_Acoustic_Panel", new Color(0.32f, 0.12f, 0.14f), 0.05f, 0f, Tex("T_Plaster.png"));
                cardPaper = Lit("M_CueCard_Paper", new Color(0.97f, 0.96f, 0.92f), 0.1f);
                for (int i = 0; i < 3; i++) cards[i] = Lit($"M_CueCard_{i + 1}", Color.white, 0.1f, 0f, Tex($"T_CueCard_{i + 1}.png", true));
                people = Lit("M_People_Palette", Color.white, 0.2f, 0f, PeoplePalette());
                var slides = Slides("Hall");
                led = Custom("M_LEDScreen_Hall", "StageReady/LEDScreen", m =>
                {
                    if (slides.Length > 0) { m.SetTexture("_BaseMap", slides[0]); m.SetTexture("_PrevMap", slides[0]); }
                    m.SetFloat("_GridCells", 384f); m.SetFloat("_GridAspect", 6.3f / 11.2f);
                });
                tv = Custom("M_LEDScreen_TV", "StageReady/LEDScreen", m =>
                {
                    if (slides.Length > 0) { m.SetTexture("_BaseMap", slides[0]); m.SetTexture("_PrevMap", slides[0]); }
                    m.SetFloat("_GridStrength", 0.05f); m.SetFloat("_ScanlineStrength", 0.06f); m.SetFloat("_BarStrength", 0.03f);
                });
            }
        }

        // ================================================================== shell
        static void BuildShell()
        {
            var shell = Group("Shell", gContextual);

            // Floor in front of the first row (aisle in front of the stage), and the base under stage/backstage.
            var floorFront = BoxMinMax("Floor_Audience_Front", shell, new Vector3(-HallHalfW, -0.2f, 0f), new Vector3(HallHalfW, 0f, RowZ0 - 0.5f), mat.carpet, 1.5f);
            MakeTeleportFloor(floorFront);
            BoxMinMax("Floor_Base_UnderStage", shell, new Vector3(-HallHalfW, -0.2f, HallZMin), new Vector3(HallHalfW, 0f, 0f), mat.bsFloor, 2f);
            var rowZero = BoxMinMax("Floor_Audience_Row01", shell, new Vector3(-HallHalfW, -0.2f, RowZ0 - 0.5f), new Vector3(HallHalfW, 0f, RowZ0 + 0.5f), mat.carpet, 1.5f);
            MakeTeleportFloor(rowZero);

            // West wall (x = -13) with five tall windows high up.
            var west = Group("Wall_West_Windows", shell);
            const float wx0 = -HallHalfW - 0.3f, wx1 = -HallHalfW;
            SplitZ("Wall_West_WoodPanel", west, wx0, wx1, 0f, 2.4f, HallZMin, HallZMax, mat.woodPanel, 1.2f, 4);
            SplitZ("Wall_West_Plaster", west, wx0, wx1, 2.4f, WindowY0, HallZMin, HallZMax, mat.plaster, 2f, 4);
            SplitZ("Wall_West_Header", west, wx0, wx1, WindowY1, CeilingY, HallZMin, HallZMax, mat.plaster, 2f, 2);
            float z = HallZMin; int pier = 1;
            foreach (float wz in WindowZ)
            {
                BoxMinMax($"Wall_West_Pier_{pier++:00}", west, new Vector3(wx0, WindowY0, z), new Vector3(wx1, WindowY1, wz - WindowW / 2), mat.plaster, 2f);
                z = wz + WindowW / 2;
            }
            BoxMinMax($"Wall_West_Pier_{pier:00}", west, new Vector3(wx0, WindowY0, z), new Vector3(wx1, WindowY1, HallZMax), mat.plaster, 2f);

            // East wall (x = +13), wood lower panel and plaster, plus fabric acoustic panels.
            var east = Group("Wall_East", shell);
            SplitZ("Wall_East_WoodPanel", east, HallHalfW, HallHalfW + 0.3f, 0f, 2.4f, HallZMin, HallZMax, mat.woodPanel, 1.2f, 4);
            SplitZ("Wall_East_Plaster", east, HallHalfW, HallHalfW + 0.3f, 2.4f, CeilingY, HallZMin, HallZMax, mat.plaster, 2f, 4);
            for (int i = 0; i < 5; i++)
            {
                float pz = 3f + i * 4f;
                BoxMinMax($"AcousticPanel_East_{i + 1:00}", east, new Vector3(HallHalfW - 0.08f, 3.2f, pz), new Vector3(HallHalfW, 7.4f, pz + 2.4f), mat.acousticPanel, 2f, true, Col.None);
                BoxMinMax($"AcousticPanel_West_{i + 1:00}", west, new Vector3(-HallHalfW, 0.9f, pz + 0.2f), new Vector3(-HallHalfW + 0.06f, 2.2f, pz + 2.2f), mat.acousticPanel, 2f, true, Col.None);
            }

            // Rear wall (z = 22) and the wall behind backstage (z = -12).
            BoxMinMax("Wall_Rear_WoodPanel", shell, new Vector3(-HallHalfW, 0f, HallZMax), new Vector3(HallHalfW, 4.2f, HallZMax + 0.3f), mat.woodPanel, 1.2f);
            BoxMinMax("Wall_Rear_Plaster", shell, new Vector3(-HallHalfW, 4.2f, HallZMax), new Vector3(HallHalfW, CeilingY, HallZMax + 0.3f), mat.plaster, 2f);
            BoxMinMax("Wall_Backstage_Rear", shell, new Vector3(-HallHalfW, 0f, HallZMin - 0.3f), new Vector3(HallHalfW, CeilingY, HallZMin), mat.bsWall, 2f);

            // Wainscot cap rail on the side walls.
            BoxMinMax("Rail_Wainscot_West", shell, new Vector3(-HallHalfW, 2.38f, 0f), new Vector3(-HallHalfW + 0.06f, 2.46f, HallZMax), mat.woodRail, 1f, true, Col.None);
            BoxMinMax("Rail_Wainscot_East", shell, new Vector3(HallHalfW - 0.06f, 2.38f, 0f), new Vector3(HallHalfW, 2.46f, HallZMax), mat.woodRail, 1f, true, Col.None);

            // Dark acoustic ceiling, with lighter acoustic clouds and a ventilation grille.
            SplitZ("Ceiling_Acoustic", shell, -HallHalfW - 0.3f, HallHalfW + 0.3f, CeilingY, CeilingY + 0.25f, HallZMin - 0.3f, HallZMax + 0.3f, mat.ceiling, 1.2f, 4, Col.None);
            for (int i = 0; i < 3; i++)
            {
                float cz = 6f + i * 5.5f;
                BoxMinMax($"Ceiling_Cloud_{i + 1:00}", shell, new Vector3(-7f, 8.7f, cz - 1.6f), new Vector3(7f, 8.8f, cz + 1.6f), mat.plaster, 2f, true, Col.None);
                for (int k = -2; k <= 2; k++)
                {
                    var can = Built($"Downlight_{i + 1}_{k + 3}", shell, new Vector3(k * 2.8f, 8.7f, cz), Quaternion.identity, new[] { mat.bulb },
                        b => { b.Cylinder(new Vector3(0, -0.02f, 0), 0.09f, 0.02f, 10); return b; }, true, Col.None, "Downlight_Can");
                }
            }
            Box("Ceiling_Vent_Grille", shell, new Vector3(0f, CeilingY - 0.02f, 12f), new Vector3(1.4f, 0.04f, 0.7f), mat.speaker, 0.5f, true, Col.None);

            // Exit doors with glowing signs: two at the rear (top of the seating), one each side near the front.
            ExitDoor("Exit_Rear_Left", shell, new Vector3(-9f, 1.82f, HallZMax), Vector3.back);
            ExitDoor("Exit_Rear_Right", shell, new Vector3(9f, 1.82f, HallZMax), Vector3.back);
            ExitDoor("Exit_Side_West", shell, new Vector3(-HallHalfW, 0f, 1.25f), Vector3.right);
            ExitDoor("Exit_Side_East", shell, new Vector3(HallHalfW, 0f, 1.25f), Vector3.left);
        }

        /// <summary>A long wall slab split into N pieces along Z (keeps per-object light limits happy on Quest).</summary>
        static void SplitZ(string name, Transform parent, float x0, float x1, float y0, float y1, float z0, float z1, Material m, float uv, int pieces, Col col = Col.Box)
        {
            float step = (z1 - z0) / pieces;
            for (int i = 0; i < pieces; i++)
                BoxMinMax(pieces > 1 ? $"{name}_{i + 1:00}" : name, parent, new Vector3(x0, y0, z0 + i * step), new Vector3(x1, y1, z0 + (i + 1) * step), m, uv, true, col);
        }

        static void ExitDoor(string name, Transform parent, Vector3 wallBase, Vector3 inward)
        {
            var g = Group(name, parent);
            g.localPosition = wallBase;
            g.localRotation = Quaternion.LookRotation(inward, Vector3.up); // local +Z points into the hall
            // two door leaves slightly proud of the wall, a frame, push bars and the EXIT sign.
            Built("DoorLeaves", g, Vector3.zero, Quaternion.identity, new[] { mat.door, mat.windowFrame, mat.metal }, b =>
            {
                b.uvMeters = 1.2f;
                b.Sub(0).Box(new Vector3(-0.45f, 1.15f, 0.03f), new Vector3(0.88f, 2.3f, 0.05f));
                b.Sub(0).Box(new Vector3(0.45f, 1.15f, 0.03f), new Vector3(0.88f, 2.3f, 0.05f));
                b.Sub(1).Box(new Vector3(-0.95f, 1.2f, 0.04f), new Vector3(0.08f, 2.4f, 0.08f));
                b.Sub(1).Box(new Vector3(0.95f, 1.2f, 0.04f), new Vector3(0.08f, 2.4f, 0.08f));
                b.Sub(1).Box(new Vector3(0f, 2.36f, 0.04f), new Vector3(1.98f, 0.08f, 0.08f));
                b.Sub(2).Box(new Vector3(-0.45f, 1.05f, 0.09f), new Vector3(0.7f, 0.05f, 0.05f));
                b.Sub(2).Box(new Vector3(0.45f, 1.05f, 0.09f), new Vector3(0.7f, 0.05f, 0.05f));
                return b;
            }, true, Col.Box, "ExitDoor_Leaves");
            var sign = QuadObject("Sign_EXIT", g, new Vector3(0f, 2.65f, 0.06f), Vector3.forward, 0.6f, 0.225f, mat.exitSign);
            sign.transform.localRotation = Quaternion.LookRotation(-Vector3.forward, Vector3.up);
            Box("Sign_EXIT_Housing", g, new Vector3(0f, 2.65f, 0.025f), new Vector3(0.66f, 0.27f, 0.05f), mat.plastic, 1f, true, Col.None);
        }

        // ================================================================== stage
        static void BuildStage()
        {
            var stage = Group("Stage", gContextual);

            // Deck split into four tiles (helps the per-object light limit on Quest). Teleportable.
            for (int i = 0; i < 4; i++)
            {
                float x0 = -StageHalfW + i * 5.5f;
                var tile = BoxMinMax($"Stage_Deck_{i + 1:00}", stage, new Vector3(x0, 0f, StageZBack), new Vector3(x0 + 5.5f, StageH, 0f), mat.woodStage, 2.4f);
                MakeTeleportFloor(tile);
            }
            BoxMinMax("Stage_Fascia", stage, new Vector3(-StageHalfW, 0f, 0f), new Vector3(StageHalfW, 1.0f, 0.03f), mat.black, 1f, true, Col.None);
            BoxMinMax("Stage_EdgeGlowStrip", stage, new Vector3(-StageHalfW, 1.0f, 0f), new Vector3(StageHalfW, 1.05f, 0.05f), mat.edgeStrip, 1f, true, Col.None);
            // Tape X (spike mark) where a speaker could stand without the podium.
            Built("Stage_TapeX", stage, new Vector3(0f, StageH + 0.001f, -2f), Quaternion.identity, new[] { mat.tapeWhite }, b =>
            {
                b.Box(Vector3.zero, new Vector3(0.55f, 0.002f, 0.05f), Quaternion.Euler(0, 45, 0));
                b.Box(Vector3.zero, new Vector3(0.55f, 0.002f, 0.05f), Quaternion.Euler(0, -45, 0));
                return b;
            }, true, Col.None, "TapeX");

            // Stairs at both front corners (x = +-10.2), six risers down to the audience floor.
            foreach (int side in new[] { -1, 1 })
            {
                var stairs = Group(side < 0 ? "Stage_Stairs_Left" : "Stage_Stairs_Right", stage);
                float cx = side * 10.2f;
                const int steps = 6; float rise = StageH / steps, tread = 0.32f;
                for (int k = 1; k < steps; k++)
                {
                    var s = BoxMinMax($"Step_{k:00}", stairs, new Vector3(cx - 0.7f, 0f, (k - 1) * tread), new Vector3(cx + 0.7f, StageH - k * rise, k * tread), mat.woodStage, 2.4f);
                    MakeTeleportFloor(s);
                    BoxMinMax($"Step_{k:00}_Nosing", stairs, new Vector3(cx - 0.7f, StageH - k * rise - 0.02f, k * tread - 0.01f), new Vector3(cx + 0.7f, StageH - k * rise, k * tread + 0.005f), mat.aisleLight, 1f, true, Col.None);
                }
            }

            // Stage back wall (z = -7) with the 1.6 x 2.6 m doorway at x = 10.3.
            var wall = Group("Stage_BackWall", stage);
            float dx0 = DoorX - DoorW / 2, dx1 = DoorX + DoorW / 2, dy1 = StageH + DoorH;
            BoxMinMax("BackWall_Main", wall, new Vector3(-HallHalfW, 0f, StageZBack - 0.15f), new Vector3(dx0, CeilingY, StageZBack + 0.05f), mat.black, 2f);
            BoxMinMax("BackWall_RightOfDoor", wall, new Vector3(dx1, 0f, StageZBack - 0.15f), new Vector3(HallHalfW, CeilingY, StageZBack + 0.05f), mat.black, 2f);
            BoxMinMax("BackWall_AboveDoor", wall, new Vector3(dx0, dy1, StageZBack - 0.15f), new Vector3(dx1, CeilingY, StageZBack + 0.05f), mat.black, 2f);
            Built("Door_Frame", wall, new Vector3(DoorX, StageH, StageZBack - 0.05f), Quaternion.identity, new[] { mat.windowFrame }, b =>
            {
                b.Box(new Vector3(-DoorW / 2 - 0.03f, DoorH / 2, 0f), new Vector3(0.06f, DoorH, 0.24f));
                b.Box(new Vector3(DoorW / 2 + 0.03f, DoorH / 2, 0f), new Vector3(0.06f, DoorH, 0.24f));
                b.Box(new Vector3(0f, DoorH + 0.03f, 0f), new Vector3(DoorW + 0.12f, 0.06f, 0.24f));
                return b;
            }, true, Col.None, "StageDoor_Frame");
            // Backstage side of the wall is painted grey.
            BoxMinMax("BackWall_BackstageSkin_A", wall, new Vector3(-1f, StageH, StageZBack - 0.17f), new Vector3(dx0, 4.6f, StageZBack - 0.15f), mat.bsWall, 2f, true, Col.None);
            BoxMinMax("BackWall_BackstageSkin_B", wall, new Vector3(dx1, StageH, StageZBack - 0.17f), new Vector3(HallHalfW, 4.6f, StageZBack - 0.15f), mat.bsWall, 2f, true, Col.None);
            BoxMinMax("BackWall_BackstageSkin_C", wall, new Vector3(dx0, dy1, StageZBack - 0.17f), new Vector3(dx1, 4.6f, StageZBack - 0.15f), mat.bsWall, 2f, true, Col.None);

            // LED wall frame (the animated surface itself is in 08_Effects) and two tall banners.
            BoxMinMax("LEDWall_Frame", stage, new Vector3(-5.72f, 2.5f, -6.95f), new Vector3(5.72f, 8.98f, -6.85f), mat.black, 1f, true, Col.None);
            foreach (int side in new[] { -1, 1 })
            {
                QuadObject(side < 0 ? "Banner_Left" : "Banner_Right", stage, new Vector3(side * 8.6f, 5.4f, -6.93f), Vector3.forward, 1.5f, 5.6f, mat.banner);
                Box(side < 0 ? "Banner_Left_Pole" : "Banner_Right_Pole", stage, new Vector3(side * 8.6f, 8.25f, -6.92f), new Vector3(1.7f, 0.05f, 0.05f), mat.metal, 1f, true, Col.None);
            }

            // Red curtains: two legs each side (the stage door hides behind the right-hand upstage leg) and a valance.
            var curtains = Group("Curtains", stage);
            Curtain("Curtain_Leg_Right_Upstage", curtains, new Vector3(8.8f, StageH, -5.6f), 2.9f, CeilingY - StageH);
            Curtain("Curtain_Leg_Right_Downstage", curtains, new Vector3(9.4f, StageH, -3.0f), 2.3f, CeilingY - StageH);
            Curtain("Curtain_Leg_Left_Upstage", curtains, new Vector3(-11.7f, StageH, -5.6f), 2.9f, CeilingY - StageH);
            Curtain("Curtain_Leg_Left_Downstage", curtains, new Vector3(-11.7f, StageH, -3.0f), 2.3f, CeilingY - StageH);
            Curtain("Curtain_Valance", curtains, new Vector3(-11.7f, 7.9f, -0.35f), 23.4f, CeilingY - 7.9f, false);

            // Lighting trusses with chain hoists to the ceiling.
            var trusses = Group("Trusses", stage);
            Truss("Truss_Stage_Downstage", trusses, -2.4f, -10.5f, 10.5f);
            Truss("Truss_Stage_Upstage", trusses, -5.4f, -10.5f, 10.5f);
            Truss("Truss_FrontOfHouse", trusses, 4.5f, -9f, 9f);

            // PA: hanging line arrays and ground-stacked subs beside the stage.
            var pa = Group("Speakers_PA", stage);
            foreach (int side in new[] { -1, 1 })
            {
                string sn = side < 0 ? "Left" : "Right";
                Built($"LineArray_{sn}", pa, new Vector3(side * 11.9f, 7.9f, -0.6f), Quaternion.Euler(0, side * -12f, 0), new[] { mat.speaker, mat.black }, b =>
                {
                    b.uvMeters = 0.5f;
                    for (int k = 0; k < 6; k++)
                        b.Sub(0).Box(new Vector3(0f, -0.25f - k * 0.31f, -0.015f * k * k), new Vector3(0.9f, 0.28f, 0.55f), Quaternion.Euler(-3f * k, 0, 0));
                    b.Sub(1).Box(new Vector3(0, 0.02f, 0), new Vector3(1.0f, 0.06f, 0.6f));
                    b.Sub(1).Box(new Vector3(0, 0.6f, 0), new Vector3(0.03f, 1.1f, 0.03f));
                    return b;
                }, true, Col.None, "LineArray");
                Built($"SubStack_{sn}", pa, new Vector3(side * 12.1f, 0f, 0.8f), Quaternion.Euler(0, 180f, 0), new[] { mat.speaker }, b =>
                {
                    b.uvMeters = 0.5f;
                    b.Box(new Vector3(0, 0.3f, 0), new Vector3(1.2f, 0.6f, 0.8f));
                    b.Box(new Vector3(0, 0.9f, 0), new Vector3(1.2f, 0.6f, 0.8f));
                    return b;
                }, true, Col.Box, "SubStack");
            }
        }

        static void Curtain(string name, Transform parent, Vector3 bottomLeft, float width, float height, bool collider = true)
        {
            var go = Built(name, parent, bottomLeft, Quaternion.identity, new[] { mat.curtain }, b =>
            {
                b.Curtain(Vector3.zero, width, height, 0.08f, 0.32f, 6);
                return b;
            }, true, collider ? Col.Box : Col.None, $"Curtain_{width:0.0}x{height:0.0}");
        }

        static void Truss(string name, Transform parent, float z, float x0, float x1)
        {
            const float y = 7.8f, s = 0.15f; // 0.3 m box truss centred at y
            Built(name, parent, new Vector3(0, y, z), Quaternion.identity, new[] { mat.truss }, b =>
            {
                var toX = Quaternion.Euler(0, 0, -90);
                foreach (float cy in new[] { -s, s })
                    foreach (float cz in new[] { -s, s })
                        b.Cylinder(new Vector3(x0, cy, cz), 0.024f, x1 - x0, 6, false, -1f, toX);
                for (float x = x0; x <= x1 + 0.01f; x += 0.5f)
                {
                    b.Box(new Vector3(x, 0, -s), new Vector3(0.016f, 2 * s, 0.016f));
                    b.Box(new Vector3(x, 0, s), new Vector3(0.016f, 2 * s, 0.016f));
                    b.Box(new Vector3(x, -s, 0), new Vector3(0.016f, 0.016f, 2 * s));
                    b.Box(new Vector3(x, s, 0), new Vector3(0.016f, 0.016f, 2 * s));
                    if (x + 0.5f <= x1 + 0.01f)
                    {
                        b.Box(new Vector3(x + 0.25f, 0, -s), new Vector3(0.014f, 0.58f, 0.014f), Quaternion.Euler(0, 0, 40f));
                        b.Box(new Vector3(x + 0.25f, 0, s), new Vector3(0.014f, 0.58f, 0.014f), Quaternion.Euler(0, 0, -40f));
                    }
                }
                // chain hoists up to the ceiling
                foreach (float hx in new[] { x0 + 1.5f, 0f, x1 - 1.5f })
                {
                    b.Box(new Vector3(hx, s + 0.15f, 0), new Vector3(0.22f, 0.3f, 0.22f));
                    b.Box(new Vector3(hx, (CeilingY - y + s + 0.3f) * 0.5f, 0), new Vector3(0.025f, CeilingY - y - s - 0.3f, 0.025f));
                }
                return b;
            }, true, Col.None);
        }

        static void AddNavigationDemo(string title, string other, string otherTitle)
        {
            var go = new GameObject("NavigationDemo (controls card, Y = switch scene)");
            go.transform.SetParent(gInteract, false);
            var nd = go.AddComponent<StageReady.NavigationDemo>();
            nd.sceneTitle = title; nd.otherScene = other; nd.otherTitle = otherTitle;
        }
    }
}
