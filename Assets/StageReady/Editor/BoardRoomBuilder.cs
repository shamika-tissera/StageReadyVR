// Stage Ready - Board Room builder.
// Room: 6 m wide (x -3..3), 9 m long (z -4.5..4.5), 3 m ceiling, floor at y = 0 (a high-rise floor).
// The presenter stands in front of the wall screen at the near end (z = -4.5); a glass wall at the far
// end (z = +4.5) looks out over the city. The user starts in a short corridor behind the left wall door.
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Rendering;
using static StageReady.EditorTools.SRKit;

namespace StageReady.EditorTools
{
    public static partial class BoardRoomBuilder
    {
        public const string ScenePath = ScenesFolder + "/BoardRoom.unity";

        const float HalfW = 3f, HalfL = 4.5f, CeilY = 3f;
        const float TableTop = 0.75f, SeatTop = 0.5f;
        static readonly Vector3 TableCenter = new Vector3(0f, 0f, 0.3f);
        const float TableLen = 5.4f, TableW = 1.5f;
        const float DoorZ = -2.8f, DoorW = 1.0f, DoorH = 2.2f;
        static readonly Vector3 StartPos = new Vector3(-6.6f, 0f, DoorZ);
        static readonly Vector3 PresenterSpot = new Vector3(0f, 0f, -3.6f);
        static readonly Vector3 SunDir = new Vector3(0.35f, -0.42f, -0.84f).normalized;

        static Transform root, gBackground, gContextual, gFundamental, gInteract, gLighting, gMovers, gAudio, gEffects, gXR;
        static Dictionary<string, Material> m;
        static int outdoorLayer;
        static Component s_ClickerGrab;
        static readonly List<Renderer> screens = new List<Renderer>();

        [MenuItem("Stage Ready/Build Board Room", priority = 1)]
        static void MenuBuild()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Debug.Log(BuildAndCapture());
        }

        public static string BuildAndCapture() => Build() + SRScreenshots.CaptureBoardRoom();

        public static string Build()
        {
            Log.Clear();
            screens.Clear();
            ConfigureRenderPipeline();
            outdoorLayer = EnsureLayer("Outdoor");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            BeginMeshAsset("BoardRoom");
            Materials();

            root = new GameObject("Environment_BoardRoom").transform;
            gBackground = Group("01_Background", root);
            gContextual = Group("02_Contextual", root);
            gFundamental = Group("03_Fundamental", root);
            gInteract = Group("04_Interactables", root);
            gLighting = Group("05_Lighting", root);
            gMovers = Group("06_Movers", root);
            gAudio = Group("07_Audio", root);
            gEffects = Group("08_Effects", root);
            gXR = Group("XR_Start", root);

            Shell();
            Corridor();
            Furniture();
            People();
            Interactables();
            Background();
            Lighting();
            Movers();
            Audio();
            Effects();
            XRStart();
            AddNavigationDemo("Board Room", "ConferenceHall", "Conference Hall");
            BuildRealism();
            BuildAI();
            var settled = SRProps.SettleSmallProps(root, true);
            Log.AppendLine($"Small props settled onto their surfaces: {settled.Count}" + (settled.Count > 0 ? " (" + string.Join("; ", settled) + ")" : ""));
            Log.AppendLine($"Baked contact shadows for {SRProps.AddContactShadows(root)} movable props");

            EndMeshAsset();
            EnsureFolder(ScenesFolder);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddScenesToBuildSettings(ConferenceHallBuilder.ScenePath, ScenePath);
            AssetDatabase.SaveAssets();
            Log.AppendLine("Saved scene " + ScenePath);
            Log.AppendLine($"Board room summary: {root.GetComponentsInChildren<MeshRenderer>(true).Length} mesh renderers, " +
                           $"{root.GetComponentsInChildren<Light>(true).Length} lights, {root.GetComponentsInChildren<AudioSource>(true).Length} audio sources.");
            return Log.ToString();
        }

        static Material M(string key) => m[key];

        static void Materials()
        {
            m = new Dictionary<string, Material>
            {
                ["carpet"] = Lit("M_BR_Carpet_Grey", Color.white, 0.05f, 0f, Tex("T_CarpetGrey.png")),
                ["wall"] = Lit("M_BR_Wall_Paint", Color.white, 0.15f, 0f, Tex("T_WallPaint.png")),
                ["woodWall"] = Lit("M_BR_Wood_FeatureWall", new Color(0.9f, 0.82f, 0.75f), 0.4f, 0f, Tex("T_WoodPanel.png")),
                ["ceiling"] = Lit("M_BR_Ceiling_Tile", Color.white, 0.1f, 0f, Tex("T_CeilingTile.png")),
                ["table"] = Lit("M_BR_Table_Walnut", Color.white, 0.32f, 0f, Tex("T_WoodTable.png")),
                ["metal"] = Lit("M_Metal_Brushed", new Color(0.72f, 0.72f, 0.74f), 0.65f, 0.85f),
                ["frame"] = Lit("M_Window_Frame", new Color(0.12f, 0.12f, 0.13f), 0.5f, 0.6f),
                ["chair"] = Lit("M_BR_Chair_Leather", new Color(0.08f, 0.08f, 0.09f), 0.55f),
                ["plastic"] = Lit("M_Plastic_Black", new Color(0.05f, 0.05f, 0.055f), 0.6f),
                ["laptop"] = Lit("M_BR_Laptop_Aluminium", new Color(0.7f, 0.71f, 0.74f), 0.6f, 0.8f),
                ["laptopScreen"] = Unlit("M_BR_Laptop_Screen", Color.white, Tex("T_LaptopScreen.png", true)),
                ["laptopKeys"] = Lit("M_BR_Laptop_Keyboard", Color.white, 0.35f, 0f, Tex("T_Laptop_Keyboard.png", true, 1024)),
                ["laptopBezel"] = Lit("M_BR_Laptop_Bezel", new Color(0.02f, 0.02f, 0.025f), 0.85f),
                ["laptopTrackpad"] = Lit("M_BR_Laptop_Trackpad", new Color(0.55f, 0.56f, 0.59f), 0.7f, 0.6f),
                ["laptopScreen0"] = Unlit("M_BR_Laptop_Screen_1", new Color(0.88f, 0.88f, 0.88f), Tex("T_LaptopScreen_1.jpg", true, 1024)),
                ["laptopScreen1"] = Unlit("M_BR_Laptop_Screen_2", new Color(0.88f, 0.88f, 0.88f), Tex("T_LaptopScreen_2.jpg", true, 1024)),
                ["laptopScreen2"] = Unlit("M_BR_Laptop_Screen_3", new Color(0.88f, 0.88f, 0.88f), Tex("T_LaptopScreen_3.jpg", true, 1024)),
                ["laptopScreen3"] = Unlit("M_BR_Laptop_Screen_4", new Color(0.88f, 0.88f, 0.88f), Tex("T_LaptopScreen_4.jpg", true, 1024)),
                ["notepad"] = Lit("M_BR_Notepad", Color.white, 0.1f, 0f, Tex("T_Notepad.png", true)),
                ["paper"] = Lit("M_CueCard_Paper", new Color(0.97f, 0.96f, 0.92f), 0.1f),
                ["glassCup"] = Custom("M_BR_DrinkingGlass", "StageReady/Glass", x =>
                {
                    x.SetColor("_Color", new Color(0.85f, 0.92f, 1f, 0.18f)); x.SetColor("_EdgeColor", new Color(1f, 1f, 1f, 0.5f));
                }),
                ["window"] = Custom("M_Glass_Window", "StageReady/Glass", x =>
                {
                    x.SetColor("_Color", new Color(0.7f, 0.8f, 0.9f, 0.08f)); x.SetColor("_EdgeColor", new Color(0.95f, 0.85f, 0.75f, 0.3f));
                }),
                ["cabinet"] = Lit("M_BR_Cabinet_White", new Color(0.88f, 0.87f, 0.85f), 0.5f),
                ["ceramic"] = Lit("M_BR_Ceramic_White", new Color(0.95f, 0.95f, 0.93f), 0.8f),
                ["coffee"] = Lit("M_BR_Coffee", new Color(0.18f, 0.1f, 0.05f), 0.9f),
                ["pot"] = Lit("M_Plant_Pot", new Color(0.13f, 0.13f, 0.14f), 0.55f),
                ["leaf"] = Lit("M_Plant_Leaf", new Color(0.18f, 0.42f, 0.15f), 0.35f),
                ["soil"] = Lit("M_Plant_Soil", new Color(0.16f, 0.11f, 0.07f), 0.05f),
                ["panelLight"] = Unlit("M_BR_CeilingPanel_Glow", new Color(1f, 0.97f, 0.9f)),
                ["logo"] = Lit("M_BR_Logo", Color.white, 0.3f, 0f, Tex("T_BoardLogo.png", true)),
                ["door"] = Lit("M_Door_Wood", new Color(0.55f, 0.45f, 0.4f), 0.4f, 0f, Tex("T_WoodPanel.png")),
                ["people"] = Lit("M_People_Palette", Color.white, 0.2f, 0f, PaletteTexture(SRPeople.Palette, "T_PeoplePalette")),
                ["roof"] = Lit("M_Building_Roof", new Color(0.22f, 0.22f, 0.24f), 0.2f),
                ["ground"] = Lit("M_Outdoor_Ground", new Color(0.24f, 0.25f, 0.24f), 0.15f),
                ["red"] = Unlit("M_Glow_RedWarning", new Color(1f, 0.1f, 0.05f)),
                ["green"] = Unlit("M_Glow_GreenLED", new Color(0.2f, 1f, 0.3f)),
                ["heli"] = Lit("M_BR_Helicopter", new Color(0.75f, 0.2f, 0.15f), 0.6f, 0.3f),
                ["rotor"] = Custom("M_Drone_RotorBlur", "StageReady/Glass", x =>
                {
                    x.SetColor("_Color", new Color(0.2f, 0.2f, 0.22f, 0.35f)); x.SetColor("_EdgeColor", new Color(0.4f, 0.4f, 0.4f, 0.1f));
                }),
                ["sunBeam"] = Custom("M_Beam_SunShaft_BoardRoom", "StageReady/AdditiveBeam", x =>
                {
                    x.SetColor("_Color", new Color(1f, 0.85f, 0.65f, 1f)); x.SetFloat("_Intensity", 0.03f);
                    x.SetFloat("_EdgeSoftness", 0.6f); x.SetFloat("_LengthFade", 1.8f); x.SetFloat("_StartFade", 0.02f);
                }),
                ["steam"] = Custom("M_Steam_Particle", "StageReady/HazeParticle", x =>
                {
                    x.SetColor("_Color", new Color(1f, 1f, 1f, 1f)); x.SetFloat("_Softness", 2f);
                    x.SetFloat("_SrcBlend", (float)BlendMode.One); x.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                }),
                ["dust"] = Custom("M_Dust_Particle", "StageReady/HazeParticle", x =>
                {
                    x.SetColor("_Color", new Color(1f, 0.88f, 0.65f, 1f)); x.SetFloat("_Softness", 1.5f);
                    x.SetFloat("_SrcBlend", (float)BlendMode.One); x.SetFloat("_DstBlend", (float)BlendMode.One);
                }),
                ["screenBezel"] = Lit("M_Plastic_Black", new Color(0.05f, 0.05f, 0.055f), 0.6f),
            };
            var slides = Slides("BoardRoom");
            m["led"] = Custom("M_LEDScreen_BoardRoom", "StageReady/LEDScreen", x =>
            {
                if (slides.Length > 0) { x.SetTexture("_BaseMap", slides[0]); x.SetTexture("_PrevMap", slides[0]); }
                x.SetFloat("_GridStrength", 0.06f); x.SetFloat("_ScanlineStrength", 0.05f); x.SetFloat("_BarStrength", 0.03f);
                x.SetFloat("_Brightness", 1.05f);
            });
            for (int i = 0; i < 3; i++)
            {
                string n = "ABC"[i].ToString();
                m["facade" + i] = Lit("M_Facade_" + n, Color.white, 0.55f, 0f, Tex($"T_Facade_{n}.png"), new Color(0.6f, 0.6f, 0.6f), Tex($"T_Facade_{n}_Emit.png"));
            }
        }

        // ================================================================== 02 contextual: shell
        static void Shell()
        {
            var shell = Group("Shell", gContextual);
            var floor = BoxMinMax("Floor_Carpet", shell, new Vector3(-HalfW, -0.2f, -HalfL), new Vector3(HalfW, 0f, HalfL), M("carpet"), 1.5f);
            MakeTeleportFloor(floor);
            BoxMinMax("Ceiling_Tiles", shell, new Vector3(-HalfW - 0.2f, CeilY, -HalfL - 0.2f), new Vector3(HalfW + 0.2f, CeilY + 0.15f, HalfL + 0.2f), M("ceiling"), 1.2f, true, Col.None);

            // Near wall (z = -4.5): wood feature wall behind the screen.
            BoxMinMax("Wall_Near_WoodFeature", shell, new Vector3(-HalfW, 0f, -HalfL - 0.2f), new Vector3(HalfW, CeilY, -HalfL), M("woodWall"), 1.2f);
            // Left wall (x = -3) with the door opening at z = -2.8.
            float dz0 = DoorZ - DoorW / 2f, dz1 = DoorZ + DoorW / 2f;
            BoxMinMax("Wall_Left_A", shell, new Vector3(-HalfW - 0.2f, 0f, -HalfL), new Vector3(-HalfW, CeilY, dz0), M("wall"), 2f);
            BoxMinMax("Wall_Left_B", shell, new Vector3(-HalfW - 0.2f, 0f, dz1), new Vector3(-HalfW, CeilY, HalfL), M("wall"), 2f);
            BoxMinMax("Wall_Left_AboveDoor", shell, new Vector3(-HalfW - 0.2f, DoorH, dz0), new Vector3(-HalfW, CeilY, dz1), M("wall"), 2f);
            Built("Door_Frame", shell, new Vector3(-HalfW - 0.1f, 0f, DoorZ), Quaternion.identity, new[] { M("frame") }, b =>
            {
                b.Box(new Vector3(0, DoorH / 2, -DoorW / 2 - 0.03f), new Vector3(0.26f, DoorH, 0.06f));
                b.Box(new Vector3(0, DoorH / 2, DoorW / 2 + 0.03f), new Vector3(0.26f, DoorH, 0.06f));
                b.Box(new Vector3(0, DoorH + 0.03f, 0), new Vector3(0.26f, 0.06f, DoorW + 0.12f));
                return b;
            }, true, Col.None, "BR_DoorFrame");
            // Open door leaf swung into the corridor.
            Built("Door_Leaf_Open", shell, new Vector3(-HalfW - 0.2f, 0f, dz1), Quaternion.Euler(0, -100f, 0), new[] { M("door"), M("metal") }, b =>
            {
                b.uvMeters = 1.2f;
                b.Sub(0).Box(new Vector3(0.02f, DoorH / 2 - 0.01f, -DoorW / 2), new Vector3(0.04f, DoorH - 0.02f, DoorW - 0.02f));
                b.Sub(1).Box(new Vector3(0.06f, 1.0f, -DoorW + 0.1f), new Vector3(0.04f, 0.03f, 0.14f));
                return b;
            }, true, Col.Box, "BR_DoorLeaf");
            // Right wall (x = +3) with the company logo.
            BoxMinMax("Wall_Right", shell, new Vector3(HalfW, 0f, -HalfL), new Vector3(HalfW + 0.2f, CeilY, HalfL), M("wall"), 2f);
            QuadObject("Wall_Logo", shell, new Vector3(HalfW - 0.01f, 1.9f, 0.8f), Vector3.left, 1.6f, 0.8f, M("logo"));
            // Framed pictures on the left wall.
            for (int i = 0; i < 2; i++)
            {
                float z = 0.2f + i * 2.2f;
                Box($"Artwork_Frame_{i + 1}", shell, new Vector3(-HalfW + 0.02f, 1.7f, z), new Vector3(0.03f, 0.8f, 1.2f), M("frame"), 1f, true, Col.None);
                QuadObject($"Artwork_{i + 1}", shell, new Vector3(-HalfW + 0.04f, 1.7f, z), Vector3.right, 1.1f, 0.7f, Unlit($"M_BR_Artwork_{i + 1}", Color.white, Tex(i == 0 ? "T_Facade_C.png" : "T_Curtain.png")));
            }

            // Far end: floor-to-ceiling glass wall with mullions.
            var glassWall = Group("GlassWall_Far", gBackground);
            QuadObject("Glass", glassWall, new Vector3(0f, CeilY / 2f, HalfL), Vector3.back, 2 * HalfW, CeilY, M("window"));
            Built("Mullions", glassWall, new Vector3(0f, 0f, HalfL - 0.03f), Quaternion.identity, new[] { M("frame") }, b =>
            {
                foreach (float x in new[] { -HalfW + 0.04f, -1.5f, 0f, 1.5f, HalfW - 0.04f })
                    b.Box(new Vector3(x, CeilY / 2f, 0), new Vector3(0.07f, CeilY, 0.1f));
                b.Box(new Vector3(0, 0.05f, 0), new Vector3(2 * HalfW, 0.1f, 0.12f));
                b.Box(new Vector3(0, CeilY - 0.05f, 0), new Vector3(2 * HalfW, 0.1f, 0.12f));
                return b;
            }, true, Col.Box, "BR_Mullions");

            // Wall screen at the near end (animated surface lives in 08_Effects).
            Box("WallScreen_Bezel", shell, new Vector3(0f, 1.6f, -HalfL + 0.03f), new Vector3(2.5f, 1.45f, 0.06f), M("screenBezel"), 1f, true, Col.None);
            // Recessed ceiling light panels.
            for (int i = 0; i < 3; i++)
                foreach (float x in new[] { -1.2f, 1.2f })
                    Box($"CeilingPanelLight_{i + 1}_{(x < 0 ? "L" : "R")}", shell, new Vector3(x, CeilY - 0.01f, -2f + i * 2.4f), new Vector3(0.6f, 0.02f, 0.6f), M("panelLight"), 1f, true, Col.None);
            Box("Ceiling_Vent", shell, new Vector3(0f, CeilY - 0.01f, 0.4f), new Vector3(0.6f, 0.02f, 0.6f), M("frame"), 0.5f, true, Col.None);
        }

        static void Corridor()
        {
            var c = Group("Corridor", gContextual);
            float z0 = DoorZ - 0.9f, z1 = DoorZ + 0.9f, x0 = -7.5f, x1 = -HalfW - 0.2f;
            var f = BoxMinMax("Corridor_Floor", c, new Vector3(x0, -0.2f, z0), new Vector3(x1, 0f, z1), M("carpet"), 1.5f);
            MakeTeleportFloor(f);
            BoxMinMax("Corridor_Ceiling", c, new Vector3(x0, 2.7f, z0), new Vector3(x1, 2.85f, z1), M("ceiling"), 1.2f, true, Col.None);
            BoxMinMax("Corridor_Wall_South", c, new Vector3(x0, 0f, z0 - 0.2f), new Vector3(x1, 2.7f, z0), M("wall"), 2f);
            BoxMinMax("Corridor_Wall_North", c, new Vector3(x0, 0f, z1), new Vector3(x1, 2.7f, z1 + 0.2f), M("wall"), 2f);
            BoxMinMax("Corridor_Wall_End", c, new Vector3(x0 - 0.2f, 0f, z0), new Vector3(x0, 2.7f, z1), M("woodWall"), 1.2f);
            Box("Corridor_LightPanel", c, new Vector3(-5.3f, 2.69f, DoorZ), new Vector3(1.2f, 0.02f, 0.3f), M("panelLight"), 1f, true, Col.None);
            QuadObject("Corridor_Artwork", c, new Vector3(-5.4f, 1.6f, z1 - 0.01f), Vector3.back, 1.2f, 0.7f, Unlit("M_BR_Artwork_3", Color.white, Tex("T_Facade_A.png")));
        }

        // ================================================================== 03 fundamental
        static void Furniture()
        {
            Built("BoardTable", gFundamental, TableCenter, Quaternion.identity, new[] { M("table"), M("metal") }, b =>
            {
                b.uvMeters = 1.5f;
                b.Sub(0).Box(new Vector3(0, TableTop - 0.025f, 0), new Vector3(TableW, 0.05f, TableLen));
                b.Sub(1).Box(new Vector3(0, (TableTop - 0.05f) / 2f, -TableLen * 0.3f), new Vector3(0.5f, TableTop - 0.05f, 0.12f));
                b.Sub(1).Box(new Vector3(0, (TableTop - 0.05f) / 2f, TableLen * 0.3f), new Vector3(0.5f, TableTop - 0.05f, 0.12f));
                b.Sub(1).Box(new Vector3(0, 0.01f, -TableLen * 0.3f), new Vector3(0.9f, 0.02f, 0.5f));
                b.Sub(1).Box(new Vector3(0, 0.01f, TableLen * 0.3f), new Vector3(0.9f, 0.02f, 0.5f));
                return b;
            }, true, Col.Box, "BR_Table");

            var chairs = Group("Chairs", gFundamental);
            int n = 1;
            foreach (var (pos, yaw) in SeatPositions())
                OfficeChair($"Chair_{n++:00}", chairs, pos, yaw);
            OfficeChair($"Chair_{n:00}_Spare", chairs, new Vector3(-1.25f, 0f, 2.55f), 95f);

            // Side cabinet with coffee machine, by the presenter end.
            Built("SideCabinet", gFundamental, new Vector3(2.72f, 0f, -2.45f), Quaternion.Euler(0, -90f, 0), new[] { M("cabinet"), M("metal") }, b =>
            {
                b.Sub(0).Box(new Vector3(0, 0.43f, 0), new Vector3(1.6f, 0.86f, 0.5f));
                for (int k = -1; k <= 1; k += 2) b.Sub(1).Box(new Vector3(k * 0.2f, 0.6f, 0.255f), new Vector3(0.12f, 0.02f, 0.02f));
                return b;
            }, true, Col.Box, "BR_Cabinet");
            Built("CoffeeMachine", gFundamental, new Vector3(2.75f, 0.86f, -3.1f), Quaternion.Euler(0, -90f, 0), new[] { M("plastic"), M("metal"), M("green") }, b =>
            {
                b.Sub(0).Box(new Vector3(0, 0.18f, -0.05f), new Vector3(0.24f, 0.36f, 0.3f));
                b.Sub(1).Box(new Vector3(0, 0.32f, 0.08f), new Vector3(0.18f, 0.06f, 0.1f));
                b.Sub(1).Box(new Vector3(0, 0.01f, 0.08f), new Vector3(0.18f, 0.02f, 0.12f));
                b.Sub(2).Box(new Vector3(0.07f, 0.3f, 0.106f), new Vector3(0.015f, 0.015f, 0.005f));
                return b;
            }, true, Col.Box, "BR_CoffeeMachine");

            // Large plant in the corner.
            var r = new System.Random(9);
            if (SRProps.Has("potted_plant_02"))
            {
                // fit the plant into the corner by its real leaf spread, clear of the walls and the side cabinet
                var plant = SRProps.Place("potted_plant_02", "Plant_Corner", gFundamental, new Vector3(2.4f, 0f, -4.0f), 40f, 1.05f);
                if (plant)
                {
                    var pb = SRProps.Bounds(plant);
                    var target = new Vector3(HalfW - pb.extents.x * 0.85f - 0.02f, 0f, -HalfL + pb.extents.z * 0.85f + 0.02f);
                    plant.transform.position += new Vector3(target.x - pb.center.x, 0f, target.z - pb.center.z);
                    Log.AppendLine($"Corner plant spread {pb.size.x:0.00} x {pb.size.z:0.00} m, cabinet starts at z = {-2.45f - 0.8f:0.00}, plant reaches z = {target.z + pb.extents.z:0.00}");
                }
                return;
            }
            Built("Plant_Corner", gFundamental, new Vector3(2.5f, 0f, -4.05f), Quaternion.identity, new[] { M("pot"), M("soil"), M("leaf") }, b =>
            {
                b.Sub(0).Cylinder(Vector3.zero, 0.22f, 0.55f, 14, true, 0.28f);
                b.Sub(1).Cylinder(new Vector3(0, 0.52f, 0), 0.26f, 0.02f, 14);
                for (int k = 0; k < 12; k++)
                {
                    float a = (float)r.NextDouble() * Mathf.PI * 2f, d = 0.05f + (float)r.NextDouble() * 0.22f;
                    var c = new Vector3(Mathf.Cos(a) * d, 0.8f + (float)r.NextDouble() * 0.9f, Mathf.Sin(a) * d);
                    b.Sub(2).Sphere(c, new Vector3(0.16f, 0.32f, 0.16f) * (0.8f + (float)r.NextDouble() * 0.5f), 7, 5);
                }
                return b;
            }, true, Col.Capsule, "BR_Plant");
        }

        /// <summary>Four seats per side plus the CEO at the far end. People face local +Z.</summary>
        static IEnumerable<(Vector3 pos, float yaw)> SeatPositions()
        {
            foreach (float z in new[] { -1.75f, -0.65f, 0.45f, 1.55f })
            {
                // chairs pulled in to the table (seat front ~5 cm from the edge), as people sit in a meeting
                yield return (new Vector3(-(TableW / 2f + 0.3f), 0f, z), 90f);
                yield return (new Vector3(TableW / 2f + 0.3f, 0f, z), -90f);
            }
            yield return (new Vector3(0f, 0f, TableCenter.z + TableLen / 2f + 0.32f), 180f);
        }

        static void OfficeChair(string name, Transform parent, Vector3 pos, float yaw)
        {
            Built(name, parent, pos, Quaternion.Euler(0, yaw, 0), new[] { M("chair"), M("metal") }, b =>
            {
                b.Sub(0).Box(new Vector3(0, SeatTop - 0.04f, 0.02f), new Vector3(0.5f, 0.08f, 0.48f));
                b.Sub(0).Box(new Vector3(0, 0.82f, -0.24f), new Vector3(0.48f, 0.6f, 0.07f), Quaternion.Euler(-10f, 0, 0));
                foreach (float sx in new[] { -0.27f, 0.27f })
                {
                    b.Sub(0).Box(new Vector3(sx, 0.66f, 0.0f), new Vector3(0.05f, 0.04f, 0.32f));
                    b.Sub(1).Box(new Vector3(sx, 0.55f, -0.08f), new Vector3(0.03f, 0.2f, 0.03f));
                }
                b.Sub(1).Cylinder(new Vector3(0, 0.08f, 0), 0.03f, SeatTop - 0.16f, 8);
                for (int k = 0; k < 5; k++)
                {
                    float a = k * 72f;
                    b.Sub(1).Box(Quaternion.Euler(0, a, 0) * new Vector3(0, 0.05f, 0.15f), new Vector3(0.04f, 0.03f, 0.3f), Quaternion.Euler(0, a, 0));
                }
                return b;
            }, true, Col.Box, "BR_OfficeChair");
        }

        // ================================================================== people (06_Movers, animated by AudienceIdle)
        /// <summary>Board members who type on their laptop now and then (rigged, animated): seats 3, 6 and 8.</summary>
        static readonly int[] Typists = { 3, 6, 8 };

        static void People()
        {
            var board = Group("BoardMembers_Seated", gMovers);
            var idle = board.gameObject.AddComponent<AudienceIdle>();
            idle.attention = 0.7f; idle.torsoSwayDegrees = 1.6f;
            var rnd = new System.Random(42);
            var legs = new SRMeshBuilder();
            List<SRSamCrowd.Baked> sams = null;
            if (SRSamCrowd.Available)
            {
                try { sams = SRSamCrowd.Bake(SeatTop, new[] { "V01", "V02", "V03", "V04", "V05", "V06", "V07", "V08", "V09" }, 1024, true); }
                catch (System.Exception e) { Log.AppendLine("Sam variants failed, using low-poly people: " + e); sams = null; }
            }
            if (sams != null && sams.Count > 0) { idle.torsoSwayDegrees = 0.2f; idle.headDegrees = 3f; }
            // selective eye contact: they look at you, their laptop/notepad and each other in turn
            idle.attention = 0f;
            var gaze = board.gameObject.AddComponent<GazeDirector>();
            gaze.speaker = 0.45f; gaze.work = 0.32f; gaze.neighbour = 0.15f; gaze.ahead = 0.08f;
            gaze.workPoint = new Vector3(0f, TableTop + 0.02f, 0.5f);
            // CEO gets the grey-haired variant at the far end
            // seats alternate sides (odd = left, even = right): women and men mixed on both sides
            int[] order = { 0, 2, 4, 3, 5, 6, 8, 7, 1 };
            int n = 1;
            foreach (var (pos, yaw) in SeatPositions())
            {
                bool ceo = n == 9;
                var rot = Quaternion.Euler(0, yaw, 0);
                string pname = ceo ? "BoardMember_09_CEO" : $"BoardMember_{n:00}";
                GameObject typist = null;
                if (sams != null && sams.Count > 0 && (System.Array.IndexOf(Typists, n) >= 0))
                    typist = SRRocketbox.BuildTypist(sams[order[(n - 1) % order.Length] % sams.Count].v.id, SeatTop, board, pname, pos + rot * new Vector3(0, 0, 0.05f), rot, 1024);
                if (typist) { }
                else if (sams != null && sams.Count > 0)
                    SRPeople.SamPerson(pname, board, pos + rot * new Vector3(0, 0, 0.05f), rot, sams[order[(n - 1) % order.Length] % sams.Count], 1f);
                else
                {
                    var look = SRPeople.RandomLook(rnd, true);
                    SRPeople.SeatedPerson(pname, board, pos + rot * new Vector3(0, 0, 0.05f), rot, look, M("people"), SeatTop);
                    SRPeople.AddSeatedLegs(legs, Matrix4x4.TRS(pos + rot * new Vector3(0, 0, 0.05f), rot, Vector3.one), look, SeatTop);
                }
                n++;
            }
            if (sams == null || sams.Count == 0)
                Built("BoardMembers_Legs_Combined", gContextual, Vector3.zero, Quaternion.identity, new[] { M("people") }, _ => legs, true, Col.None, "BR_Legs");

            // Table dressing (contextual): laptops, notepads, pens at each seat.
            var dressing = Group("TableDressing", gContextual);
            n = 1;
            foreach (var (pos, yaw) in SeatPositions())
            {
                var rot = Quaternion.Euler(0, yaw, 0);
                bool types = (System.Array.IndexOf(Typists, n) >= 0);
                var place = pos + rot * new Vector3(0, 0, types ? 0.5f : 0.6f);   // typists have their laptop closer
                place.y = TableTop;
                if (n == 1 || n == 3 || n == 6 || n == 8 || n == 9)   // laptops: men and women on both sides; notepads for the rest
                {
                    var lap = Laptop($"Laptop_{n:00}", dressing, place, rot, n % 4);
                    var who = board.Find(n == 9 ? "BoardMember_09_CEO" : $"BoardMember_{n:00}");
                    var t = who ? who.GetComponent<Typist>() : null;
                    if (t && lap)
                    {
                        // keyboard sound from this laptop, played by the Typist only while the fingers are tapping
                        var src = lap.AddComponent<AudioSource>();
                        src.clip = Clip("typing_loop.wav"); src.loop = true; src.playOnAwake = false;
                        src.spatialBlend = 1f; src.rolloffMode = AudioRolloffMode.Logarithmic; src.minDistance = 0.5f; src.maxDistance = 7f;
                        src.volume = 0.4f;
                        t.keys = src;
                    }
                }
                else
                {
                    Built($"Notepad_{n:00}", dressing, place + rot * new Vector3(0.05f, 0, -0.05f), rot * Quaternion.Euler(0, 8f, 0), new[] { M("paper"), M("notepad") }, b =>
                    {
                        b.Sub(0).Box(new Vector3(0, 0.004f, 0), new Vector3(0.21f, 0.008f, 0.3f), null, SRMeshBuilder.Faces.All & ~SRMeshBuilder.Faces.PosY);
                        b.Sub(1).Quad(new Vector3(0, 0.0081f, 0), Vector3.up, Vector3.forward, 0.21f, 0.3f);
                        return b;
                    }, true, Col.None, "BR_Notepad");
                }
                n++;
            }
        }

        // ================================================================== 04 interactables
        static void Interactables()
        {
            var g = Group("OnTable_And_Cabinet", gInteract);
            // Coffee cups (8 cm tall, ~0.25 kg with coffee): one on the cabinet, one at the presenter's end of the table.
            CoffeeCup("CoffeeCup_Cabinet", g, new Vector3(2.72f, 0.86f, -2.75f));
            CoffeeCup("CoffeeCup_Presenter", g, new Vector3(0.45f, TableTop, TableCenter.z - TableLen / 2f + 0.2f));
            // Presentation clicker at the presenter's end; trigger advances the wall screen slides.
            var clicker = Built("Clicker", g, new Vector3(-0.2f, TableTop + 0.01f, TableCenter.z - TableLen / 2f + 0.18f), Quaternion.Euler(0, 160f, 0),
                new[] { M("plastic"), M("red") }, b =>
                {
                    b.Sub(0).Box(Vector3.zero, new Vector3(0.035f, 0.02f, 0.11f));
                    b.Sub(1).Box(new Vector3(0, 0.011f, 0.025f), new Vector3(0.014f, 0.004f, 0.014f));
                    return b;
                }, false, Col.Box, "Clicker");
            s_ClickerGrab = MakeGrabbable(clicker, 0.05f);
            // Water glasses at four seats.
            int k = 1;
            foreach (var (pos, yaw) in SeatPositions())
            {
                if (k > 4) break;
                var rot = Quaternion.Euler(0, yaw, 0);
                var p = pos + rot * new Vector3(0.28f, 0, 0.55f); p.y = TableTop;
                var glass = Built($"WaterGlass_{k:00}", g, p, Quaternion.identity, new[] { M("glassCup") }, b =>
                {
                    b.Cylinder(Vector3.zero, 0.032f, 0.11f, 14, true, 0.037f); return b;
                }, false, Col.Box, "BR_WaterGlass");
                MakeGrabbable(glass, 0.25f);
                k++;
            }
        }

        static void CoffeeCup(string name, Transform parent, Vector3 basePos)
        {
            var cup = Built(name, parent, basePos, Quaternion.Euler(0, 30f, 0), new[] { M("ceramic"), M("coffee") }, b =>
            {
                b.Sub(0).Cylinder(Vector3.zero, 0.038f, 0.085f, 16, true, 0.042f);
                b.Sub(0).Box(new Vector3(0.05f, 0.045f, 0), new Vector3(0.018f, 0.045f, 0.012f));
                b.Sub(0).Cylinder(new Vector3(0, -0.0005f, 0), 0.07f, 0.006f, 16);
                b.Sub(1).Cylinder(new Vector3(0, 0.07f, 0), 0.039f, 0.0165f, 16);
                return b;
            }, false, Col.Box, "BR_CoffeeCup");
            MakeGrabbable(cup, 0.25f);
        }

        // ================================================================== 01 background
        static void Background()
        {
            Group("Skybox_ProceduralAfternoon (set in Lighting > Environment)", gBackground);
            var city = Group("City_Skyline", gBackground);
            const float groundY = -110f; // the board room is on a high floor
            var ground = BoxMinMax("Outdoor_Ground", city, new Vector3(-900f, groundY - 0.5f, 10f), new Vector3(900f, groundY, 1200f), M("ground"), 8f, true, Col.None);
            SetLayerRecursive(ground, outdoorLayer);
            var rnd = new System.Random(5);
            var warning = new SRMeshBuilder();
            (float z0, float z1, int count, float hMin, float hMax, float spread)[] bands =
            {
                (40f, 160f, 26, 50f, 120f, 200f),
                (160f, 380f, 46, 60f, 170f, 380f),
                (380f, 750f, 60, 70f, 230f, 700f),
            };
            for (int bi = 0; bi < bands.Length; bi++)
            {
                var band = bands[bi];
                var b = new SRMeshBuilder { uvMeters = 16f };
                for (int k = 0; k < band.count; k++)
                {
                    float z = Mathf.Lerp(band.z0, band.z1, (float)rnd.NextDouble());
                    float x = ((float)rnd.NextDouble() * 2f - 1f) * band.spread;
                    float w = 14f + (float)rnd.NextDouble() * 22f, d = 14f + (float)rnd.NextDouble() * 22f;
                    float h = Mathf.Lerp(band.hMin, band.hMax, Mathf.Pow((float)rnd.NextDouble(), 1.7f));
                    int f = rnd.Next(3);
                    b.Sub(f).Box(new Vector3(x, groundY + h / 2f, z), new Vector3(w, h, d));
                    if (rnd.NextDouble() < 0.35)
                    {
                        float h2 = h * (0.12f + 0.2f * (float)rnd.NextDouble());
                        b.Sub(f).Box(new Vector3(x, groundY + h + h2 / 2f, z), new Vector3(w * 0.6f, h2, d * 0.6f));
                        h += h2;
                    }
                    b.Sub(3).Box(new Vector3(x, groundY + h + 0.6f, z), new Vector3(w * 0.4f, 1.2f, d * 0.4f));
                    if (h > 150f)
                    {
                        b.Sub(3).Box(new Vector3(x, groundY + h + 6f, z), new Vector3(0.6f, 10f, 0.6f));
                        warning.Sphere(new Vector3(x, groundY + h + 11.5f, z), Vector3.one * 1.2f, 6, 4);
                    }
                }
                var go = Built($"Skyline_Band_{bi + 1:00}", city, Vector3.zero, Quaternion.identity,
                    new[] { M("facade0"), M("facade1"), M("facade2"), M("roof") }, _ => b, true, Col.None, $"BR_Skyline_{bi}");
                SetLayerRecursive(go, outdoorLayer);
            }
            var warn = Built("Skyline_AircraftWarningLights", city, Vector3.zero, Quaternion.identity, new[] { M("red") }, _ => warning, true, Col.None, "BR_SkylineWarn");
            SetLayerRecursive(warn, outdoorLayer);
        }

        // ================================================================== 05 lighting
        static void Lighting()
        {
            var sun = AddLight("Sun_Directional", gLighting, LightType.Directional, Vector3.zero, Quaternion.LookRotation(SunDir, Vector3.up), new Color(1f, 0.9f, 0.78f), 1.1f);
            var ceiling = Group("CeilingLights_Point", gLighting);
            int n = 1;
            foreach (float z in new[] { -2f, 0.4f, 2.8f })
                foreach (float x in new[] { -1.2f, 1.2f })
                    AddLight($"CeilingLight_{n++:00}", ceiling, LightType.Point, new Vector3(x, CeilY - 0.15f, z), Quaternion.identity, new Color(1f, 0.95f, 0.88f), 4.5f, 6f);
            var pres = new Vector3(0f, CeilY - 0.05f, -2.7f);
            AddLight("PresenterSpot", gLighting, LightType.Spot, pres, LookFrom(pres, PresenterSpot + Vector3.up * 1.5f), new Color(1f, 0.95f, 0.85f), 6f, 6f, 55f);
            AddLight("Corridor_Light_Point", gLighting, LightType.Point, new Vector3(-5.3f, 2.5f, DoorZ), Quaternion.identity, new Color(1f, 0.93f, 0.82f), 2.2f, 5f);

            RenderSettings.skybox = Custom("M_Skybox_ProceduralAfternoon", "Skybox/Procedural", x =>
            {
                x.SetFloat("_SunDisk", 2f); x.SetFloat("_SunSize", 0.04f); x.SetFloat("_SunSizeConvergence", 5f);
                x.SetFloat("_AtmosphereThickness", 1.05f); x.SetColor("_SkyTint", new Color(0.5f, 0.55f, 0.65f));
                x.SetColor("_GroundColor", new Color(0.35f, 0.33f, 0.32f)); x.SetFloat("_Exposure", 1.25f);
            });
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.36f, 0.38f, 0.43f);
            RenderSettings.ambientEquatorColor = new Color(0.27f, 0.26f, 0.25f);
            RenderSettings.ambientGroundColor = new Color(0.12f, 0.11f, 0.1f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 120f;
            RenderSettings.fogEndDistance = 900f;
            RenderSettings.fogColor = new Color(0.7f, 0.72f, 0.76f);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 0.45f;
        }

        // ================================================================== 06 movers
        static void Movers()
        {
            // News helicopter circling over the city outside the window (WaypointMover + Spinner rotors).
            var heliGroup = Group("Helicopter_OverCity", gMovers);
            var path = Group("HelicopterPath_Waypoints", heliGroup);
            var wps = new Transform[10];
            for (int i = 0; i < wps.Length; i++)
            {
                float a = i * Mathf.PI * 2f / wps.Length;
                wps[i] = Group($"Waypoint_{i + 1:00}", path);
                wps[i].localPosition = new Vector3(Mathf.Cos(a) * 150f, 15f + Mathf.Sin(a * 3f) * 4f, 260f + Mathf.Sin(a) * 90f);
            }
            var heli = Built("Helicopter", heliGroup, wps[0].localPosition, Quaternion.identity, new[] { M("heli"), M("plastic"), M("red") }, b =>
            {
                b.Sub(0).Sphere(Vector3.zero, new Vector3(1.4f, 1.3f, 2.4f), 10, 7);
                b.Sub(0).Box(new Vector3(0, 0.3f, -3.5f), new Vector3(0.35f, 0.4f, 4.2f));
                b.Sub(0).Box(new Vector3(0, 1.0f, -5.4f), new Vector3(0.15f, 1.4f, 0.6f));
                b.Sub(1).Box(new Vector3(-0.9f, -1.45f, 0), new Vector3(0.12f, 0.1f, 3.2f));
                b.Sub(1).Box(new Vector3(0.9f, -1.45f, 0), new Vector3(0.12f, 0.1f, 3.2f));
                b.Sub(2).Sphere(new Vector3(0, -1.3f, 0.5f), Vector3.one * 0.25f, 6, 4);
                return b;
            }, false, Col.None, "BR_Helicopter");
            var rotor = Built("MainRotor", heli.transform, new Vector3(0, 1.45f, 0), Quaternion.identity, new[] { M("rotor") }, b =>
            {
                b.Cylinder(Vector3.zero, 5.2f, 0.05f, 20); return b;
            }, false, Col.None, "BR_HeliRotor");
            rotor.AddComponent<Spinner>().degreesPerSecond = 1500f;
            var hm = heli.AddComponent<WaypointMover>();
            hm.waypoints = wps; hm.loopMode = WaypointMover.LoopMode.Loop; hm.speed = 14f; hm.faceDirection = true; hm.turnSpeed = 25f;
            hm.bobAmplitude = 1.5f; hm.bobFrequency = 0.15f;
            SetLayerRecursive(heliGroup.gameObject, outdoorLayer);
        }

        // ================================================================== 07 audio
        static void Audio()
        {
            AddAudio("AC_Hum_CeilingVent", gAudio, new Vector3(0f, CeilY - 0.05f, 0.4f), Clip("ac_hum_loop.wav"), 0.2f, true, true, 1f, 10f);
            // (no typing sound: the board members are listening, nobody is typing)
            AddAudio("Murmur_Table", gAudio, new Vector3(0f, 1.2f, 0.6f), Clip("boardroom_murmur_loop.wav"), 0.35f, true, true, 1.5f, 12f);
            AddAudio("Murmur_Corridor_Muffled", gAudio, new Vector3(-6.8f, 1.5f, DoorZ), Clip("crowd_murmur_loop.wav"), 0.08f, true, true, 1f, 6f)
                .gameObject.AddComponent<AudioLowPassFilter>().cutoffFrequency = 800f;
        }

        // ================================================================== 08 effects
        static void Effects()
        {
            var screen = QuadObject("WallScreen_Animated", gEffects, new Vector3(0f, 1.6f, -HalfL + 0.065f), Vector3.forward, 2.4f, 1.35f, M("led"));
            var carousel = screen.AddComponent<SlideCarousel>();
            carousel.slides = Slides("BoardRoom");
            carousel.screens = new[] { screen.GetComponent<Renderer>() };
            carousel.secondsPerSlide = 10f;
            OnActivate(s_ClickerGrab, new UnityAction(carousel.Next));

            // Steam rising from the presenter's coffee cup and the coffee machine.
            Steam("Steam_CoffeeCup", gEffects, new Vector3(0.45f, TableTop + 0.09f, TableCenter.z - TableLen / 2f + 0.2f));
            Steam("Steam_CoffeeMachine", gEffects, new Vector3(2.68f, 1.15f, -3.55f));

            // Dust in the afternoon light near the glass.
            var dust = new GameObject("WindowDust_Particles");
            dust.transform.SetParent(gEffects, false);
            dust.transform.localPosition = new Vector3(0f, 1.5f, 3.2f);
            var ps = dust.AddComponent<ParticleSystem>();
            var main = ps.main; main.prewarm = true; main.startLifetime = new ParticleSystem.MinMaxCurve(10f, 16f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.005f, 0.03f); main.startSize = new ParticleSystem.MinMaxCurve(0.01f, 0.025f);
            main.startColor = new Color(1f, 0.9f, 0.7f, 0.6f); main.maxParticles = 40; main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 3f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(5.5f, 2.6f, 2.5f);
            var nz = ps.noise; nz.enabled = true; nz.strength = 0.03f; nz.frequency = 0.3f; nz.quality = ParticleSystemNoiseQuality.Low;
            var pr = dust.GetComponent<ParticleSystemRenderer>(); pr.sharedMaterial = M("dust"); pr.shadowCastingMode = ShadowCastingMode.Off;

            // Soft sun shaft through the glass wall.
            Built("SunShaft_GlassWall", gEffects, Vector3.zero, Quaternion.identity, new[] { M("sunBeam") }, b =>
            {
                float len = 2.6f / -SunDir.y;
                var A = new Vector3(-2.6f, CeilY - 0.1f, HalfL); var B = new Vector3(2.6f, CeilY - 0.1f, HalfL);
                var C = new Vector3(2.6f, 0.8f, HalfL); var D = new Vector3(-2.6f, 0.8f, HalfL);
                var o = SunDir * len;
                Vector2 u0 = new Vector2(0, 0), u1 = new Vector2(0, 1), u2 = new Vector2(1, 1), u3 = new Vector2(1, 0);
                b.RawQuad(A, A + o, B + o, B, u0, u1, u2, u3);
                b.RawQuad(D, D + o, C + o, C, u0, u1, u2, u3);
                b.RawQuad(A, A + o, D + o, D, u0, u1, u2, u3);
                b.RawQuad(B, B + o, C + o, C, u0, u1, u2, u3);
                return b;
            }, true, Col.None, "BR_SunShaft");
        }

        static void Steam(string name, Transform parent, Vector3 pos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main; main.prewarm = true; main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 2.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.12f); main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.08f);
            main.startColor = new Color(0.85f, 0.85f, 0.85f, 0.035f); main.maxParticles = 14; main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 6f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 8f; sh.radius = 0.02f;
            sh.rotation = new Vector3(-90f, 0, 0);
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.6f, 1, 2.2f));
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var pr = go.GetComponent<ParticleSystemRenderer>(); pr.sharedMaterial = M("steam"); pr.shadowCastingMode = ShadowCastingMode.Off;
        }

        // ================================================================== XR start (corridor)
        static void XRStart()
        {
            gXR.localPosition = StartPos;
            gXR.localRotation = Quaternion.Euler(0, 90f, 0); // facing the door (+X)
            if (CopyXRSetup(gXR) == null)
            {
                var cam = new GameObject("DesktopFlyCamera");
                cam.transform.SetParent(gXR, false);
                cam.transform.localPosition = new Vector3(0, 1.65f, 0);
                cam.AddComponent<Camera>();
                cam.tag = "MainCamera";
            }
        }

        static void AddNavigationDemo(string title, string other, string otherTitle)
        {
            var go = new GameObject("NavigationDemo (controls card, Y = switch scene)");
            go.transform.SetParent(gInteract, false);
            var nd = go.AddComponent<StageReady.NavigationDemo>();
            nd.sceneTitle = title; nd.otherScene = other; nd.otherTitle = otherTitle;
        }

        /// <summary>
        /// 13-inch laptop: aluminium body, black keyboard in a recessed well, trackpad, hinge, lid open ~108 degrees with a
        /// black bezel and a real screen (slides, spreadsheet, dashboard or notes). Local +Z points away from the user.
        /// </summary>
        static GameObject Laptop(string name, Transform parent, Vector3 pos, Quaternion rot, int screen)
        {
            return Built(name, parent, pos, rot, new[] { M("laptop"), M("laptopKeys"), M("laptopBezel"), M("laptopScreen" + screen), M("laptopTrackpad") }, b =>
            {
                const float W = 0.304f, D = 0.212f, T = 0.0135f;
                b.Sub(0).Box(new Vector3(0, T / 2f, 0), new Vector3(W, T, D));
                b.Sub(1).Quad(new Vector3(0, T + 0.0004f, 0.03f), Vector3.up, Vector3.forward, 0.27f, 0.111f);
                b.Sub(4).Quad(new Vector3(0, T + 0.0004f, -0.064f), Vector3.up, Vector3.forward, 0.118f, 0.068f);
                b.Sub(2).Box(new Vector3(0, T + 0.002f, D / 2f - 0.005f), new Vector3(W * 0.75f, 0.005f, 0.008f));    // hinge
                var hinge = new Vector3(0, T, D / 2f);
                var tilt = Quaternion.Euler(108f, 0, 0);
                b.Sub(0).Box(hinge + tilt * new Vector3(0, 0.003f, -D / 2f), new Vector3(W, 0.0055f, D), tilt);       // lid (outside)
                b.Sub(2).Quad(hinge + tilt * new Vector3(0, -0.0003f, -D / 2f), tilt * Vector3.down, tilt * Vector3.back, W - 0.003f, D - 0.003f);
                b.Sub(3).Quad(hinge + tilt * new Vector3(0, -0.0007f, -(D / 2f + 0.007f)), tilt * Vector3.down, tilt * Vector3.back, 0.284f, 0.1775f);
                return b;
            }, true, Col.Box, "BR_Laptop2_" + screen);
        }
    }
}
