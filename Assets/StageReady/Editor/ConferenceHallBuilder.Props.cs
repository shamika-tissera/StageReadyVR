// Stage Ready - Conference Hall builder: backstage room, fundamental props, interactables.
using UnityEngine;
using UnityEngine.Events;
using static StageReady.EditorTools.SRKit;

namespace StageReady.EditorTools
{
    public static partial class ConferenceHallBuilder
    {
        const float PodiumTop = 1.12f;          // reading surface height above the stage
        const float PropsTableTop = 2.0f;       // world height of the backstage props table surface
        static readonly Vector3 PropsTablePos = new Vector3(5.6f, StageH, -7.55f);
        static readonly Vector3 CueLightPos = new Vector3(9.0f, 2.6f, -7.22f);

        // ================================================================== backstage (contextual parts)
        static void BuildBackstage()
        {
            var bs = Group("Backstage", gContextual);
            var floor = BoxMinMax("Backstage_Floor", bs, new Vector3(-1.4f, 0f, HallZMin), new Vector3(HallHalfW, StageH, StageZBack), mat.bsFloor, 2f);
            MakeTeleportFloor(floor);
            BoxMinMax("Backstage_Wall_West", bs, new Vector3(-1.4f, StageH, HallZMin), new Vector3(-1.2f, 4.6f, StageZBack - 0.15f), mat.bsWall, 2f);
            BoxMinMax("Backstage_Ceiling", bs, new Vector3(-1.4f, 4.6f, HallZMin), new Vector3(HallHalfW, 4.75f, StageZBack - 0.15f), mat.bsWall, 2f, true, Col.None);
            foreach (float fx in new[] { 3f, 9.5f })
                Box($"Backstage_StripLight_{(fx < 5 ? "A" : "B")}", bs, new Vector3(fx, 4.585f, -9.5f), new Vector3(1.2f, 0.03f, 0.14f), mat.bulb, 1f, true, Col.None);

            // Yellow start disc and a taped arrow leading to the stage door.
            Built("StartDisc_Yellow", bs, StartPos + Vector3.up * 0.001f, Quaternion.identity, new[] { mat.startDisc, mat.tapeWhite }, b =>
            {
                b.Sub(0).Cylinder(Vector3.zero, 0.45f, 0.006f, 24);
                b.Sub(1).Cylinder(Vector3.zero, 0.5f, 0.004f, 24);
                return b;
            }, true, Col.None, "StartDisc");
            Built("TapeArrow_ToStageDoor", bs, new Vector3(0, StageH + 0.0015f, 0), Quaternion.identity, new[] { mat.tapeYellow }, b =>
            {
                float y = 0f, zRun = StartPos.z, xTurn = DoorX;
                b.Box(new Vector3((StartPos.x + 0.6f + xTurn) / 2f, y, zRun), new Vector3(xTurn - StartPos.x - 0.6f + 0.05f, 0.003f, 0.05f));
                b.Box(new Vector3(xTurn, y, (zRun - 7.75f) / 2f), new Vector3(0.05f, 0.003f, -7.75f - zRun));
                var tip = new Vector3(xTurn, y, -7.6f);
                b.Box(tip + new Vector3(-0.106f, 0, -0.106f), new Vector3(0.05f, 0.003f, 0.3f), Quaternion.Euler(0, 45f, 0));
                b.Box(tip + new Vector3(0.106f, 0, -0.106f), new Vector3(0.05f, 0.003f, 0.3f), Quaternion.Euler(0, -45f, 0));
                return b;
            }, true, Col.None, "TapeArrow");

            // Cue light box beside the door (lamp in 05_Lighting, chime in 07_Audio).
            var cueBox = Box("CueLight_Box", bs, CueLightPos, new Vector3(0.22f, 0.34f, 0.1f), mat.plastic, 1f, true, Col.None);
            var bulb = Built("CueLight_Bulb", cueBox.transform, new Vector3(0, 0.08f, -0.07f), Quaternion.identity, new[] { mat.cueBulb }, b =>
            {
                b.Sphere(Vector3.zero, Vector3.one * 0.045f, 10, 7); return b;
            }, false, Col.None, "CueBulb");
            cueBox.AddComponent<CueLight>().bulb = bulb.GetComponent<Renderer>();

            // Signs over the stage door and on the wall.
            QuadObject("Sign_STAGE_OverDoor", bs, new Vector3(DoorX, 4.1f, StageZBack - 0.18f), Vector3.back, 0.9f, 0.225f, mat.stageSign);
            QuadObject("Sign_QuietPlease", bs, new Vector3(2.5f, 3.2f, StageZBack - 0.18f), Vector3.back, 0.8f, 0.2f, mat.quietSign);

            // Mirror with bulbs on the west wall.
            var mirror = Group("MakeupMirror", bs);
            Box("Mirror_Frame", mirror, new Vector3(-1.185f, 2.75f, -9.5f), new Vector3(0.03f, 0.97f, 1.42f), mat.black, 1f, true, Col.None);
            QuadObject("Mirror_Glass", mirror, new Vector3(-1.168f, 2.75f, -9.5f), Vector3.right, 1.3f, 0.85f, mat.mirror);
            Built("Mirror_Bulbs", mirror, new Vector3(-1.14f, 0, -9.5f), Quaternion.identity, new[] { mat.bulb }, b =>
            {
                for (int k = 0; k < 6; k++) b.Sphere(new Vector3(0, 3.27f, -0.6f + k * 0.24f), Vector3.one * 0.035f, 8, 5);
                for (int k = 0; k < 3; k++)
                {
                    b.Sphere(new Vector3(0, 2.4f + k * 0.3f, -0.73f), Vector3.one * 0.035f, 8, 5);
                    b.Sphere(new Vector3(0, 2.4f + k * 0.3f, 0.73f), Vector3.one * 0.035f, 8, 5);
                }
                return b;
            }, true, Col.None, "MirrorBulbs");

            // Backstage TV showing the programme feed (slides) above the props table.
            Box("Backstage_TV_Bezel", bs, new Vector3(PropsTablePos.x, 3.15f, StageZBack - 0.2f), new Vector3(1.25f, 0.74f, 0.05f), mat.plastic, 1f, true, Col.None);
            var tvScreen = QuadObject("Backstage_TV_Screen", bs, new Vector3(PropsTablePos.x, 3.15f, StageZBack - 0.228f), Vector3.back, 1.17f, 0.66f, mat.tv);
            slideScreens.Add(tvScreen.GetComponent<Renderer>());

            // Stage manager by the door, with headset and clipboard.
            var smLook = new SRPeople.Look { shirt = SRPeople.Shirt0 + 6, skin = SRPeople.Skin0 + 2, pants = SRPeople.Pants0 + 3, hair = SRPeople.Hair0 + 1, hairStyle = 3 };
            System.Collections.Generic.List<SRSamCrowd.Baked> sm = null;
            if (SRSamCrowd.Available)
            {
                try { sm = SRSamCrowd.Bake(-1f, new[] { "V14" }, 512); } catch (System.Exception e) { Log.AppendLine("Sam stage manager failed: " + e.Message); }
            }
            if (sm != null && sm.Count > 0)
                SRPeople.SamStanding("StageManager", bs, new Vector3(7.2f, StageH, -8.2f), Quaternion.Euler(0, -120f, 0), sm[0], mat.plastic, true);
            else
                SRPeople.StandingPerson("StageManager", bs, new Vector3(7.2f, StageH, -8.2f), Quaternion.Euler(0, -120f, 0), smLook, mat.people, true);
        }

        // ================================================================== fundamental geometry
        static void BuildFundamental()
        {
            // Podium facing the audience (+Z). Top is a flat reading surface for the props.
            var podium = Built("Podium", gFundamental, PodiumPos, Quaternion.identity, new[] { mat.podiumWood, mat.black, mat.podiumLogo }, b =>
            {
                b.uvMeters = 1.2f;
                b.Sub(0).Box(new Vector3(0, 0.56f, 0), new Vector3(0.62f, 1.0f, 0.46f));
                b.Sub(0).Box(new Vector3(0, PodiumTop - 0.025f, -0.02f), new Vector3(0.72f, 0.05f, 0.56f));
                b.Sub(1).Box(new Vector3(0, 0.03f, 0), new Vector3(0.7f, 0.06f, 0.52f));
                b.uvMeters = 0f;
                b.Sub(2).Quad(new Vector3(0, 0.66f, 0.232f), Vector3.forward, Vector3.up, 0.42f, 0.42f);
                return b;
            }, true, Col.Box, "Podium");
            Built("Podium_GooseneckMic", podium.transform, Vector3.zero, Quaternion.identity, new[] { mat.plastic, mat.micGrille }, b =>
            {
                var basePt = new Vector3(0.22f, PodiumTop, 0.14f);
                b.Sub(0).Cylinder(basePt, 0.03f, 0.02f, 10);
                var mid = basePt + new Vector3(0, 0.22f, -0.08f);
                var end = mid + new Vector3(0, 0.12f, -0.14f);
                b.Sub(0).Cylinder(basePt, 0.006f, (mid - basePt).magnitude, 6, false, -1f, Quaternion.FromToRotation(Vector3.up, mid - basePt));
                b.Sub(0).Cylinder(mid, 0.006f, (end - mid).magnitude, 6, false, -1f, Quaternion.FromToRotation(Vector3.up, end - mid));
                b.Sub(1).Sphere(end, new Vector3(0.012f, 0.012f, 0.03f), 8, 5);
                return b;
            }, true, Col.None, "GooseneckMic");
            var spot = new GameObject("PodiumSpeakerSpot");
            spot.transform.SetParent(podium.transform, false);
            spot.transform.localPosition = new Vector3(0f, 0f, -0.65f);
            podiumSpeakerSpot = spot.transform;

            // Wedge floor monitors at x = +-3.2, angled up at the speaker.
            foreach (int side in new[] { -1, 1 })
            {
                Built(side < 0 ? "FloorMonitor_Left" : "FloorMonitor_Right", gFundamental, new Vector3(side * 3.2f, StageH, -0.55f), Quaternion.identity, new[] { mat.speaker }, b =>
                {
                    b.uvMeters = 0.5f;
                    b.ProfileExtrude(new[] { new Vector2(0f, 0.24f), new Vector2(0.36f, 0.22f), new Vector2(0.15f, -0.24f), new Vector2(0f, -0.24f) }, -0.32f, 0.32f);
                    return b;
                }, true, Col.Box, "FloorWedge");
            }

            // Confidence monitor at the front edge, tilted up towards the speaker at the podium.
            var eye = PodiumPos + new Vector3(0, 1.65f, -0.65f);
            var monPos = new Vector3(2.1f, StageH, -0.45f);
            var monRot = Quaternion.Euler(0, Quaternion.LookRotation(eye - monPos).eulerAngles.y, 0);
            var monitor = Built("ConfidenceMonitor", gFundamental, monPos, monRot, new[] { mat.plastic }, b =>
            {
                b.Box(new Vector3(0, 0.08f, 0.05f), new Vector3(0.5f, 0.16f, 0.4f));
                b.Box(new Vector3(0, 0.34f, 0f), new Vector3(0.88f, 0.54f, 0.06f), Quaternion.Euler(-35f, 0, 0));
                return b;
            }, true, Col.Box, "ConfidenceMonitor");
            var monScreen = QuadObject("ConfidenceMonitor_Screen", monitor.transform, Vector3.zero, Vector3.forward, 0.8f, 0.46f, mat.led);
            monScreen.transform.localPosition = new Vector3(0, 0.34f, 0f) + Quaternion.Euler(-35f, 0, 0) * new Vector3(0, 0, 0.032f);
            monScreen.transform.localRotation = Quaternion.Euler(-35f, 0, 0) * Quaternion.LookRotation(Vector3.back, Vector3.up);
            slideScreens.Add(monScreen.GetComponent<Renderer>());

            // Plants at the stage front corners.
            foreach (int side in new[] { -1, 1 })
                Plant(side < 0 ? "Plant_Left" : "Plant_Right", gFundamental, new Vector3(side * 9.35f, StageH, -0.9f), side + 5);

            // Stair handrails.
            foreach (int side in new[] { -1, 1 })
            {
                float x = side * 10.93f;
                Built(side < 0 ? "Handrail_Stairs_Left" : "Handrail_Stairs_Right", gFundamental, new Vector3(x, 0, 0), Quaternion.identity, new[] { mat.metal }, b =>
                {
                    var a = new Vector3(0, StageH + 0.9f, 0.05f); var c = new Vector3(0, 0.9f, 1.75f);
                    b.Cylinder(a, 0.022f, (c - a).magnitude, 8, true, -1f, Quaternion.FromToRotation(Vector3.up, c - a));
                    b.Cylinder(new Vector3(0, StageH, 0.05f), 0.02f, 0.9f, 8);
                    b.Cylinder(new Vector3(0, 0f, 1.75f), 0.02f, 0.9f, 8);
                    return b;
                }, true, Col.Box, "StairHandrail");
            }

            // ---- backstage furniture (also fundamental: blocks movement / sight lines)
            var bsF = Group("Backstage_Furniture", gFundamental);
            Built("PropsTable", bsF, PropsTablePos, Quaternion.identity, new[] { mat.deskTop, mat.metal }, b =>
            {
                float top = PropsTableTop - StageH;
                b.Sub(0).Box(new Vector3(0, top - 0.02f, 0), new Vector3(1.4f, 0.04f, 0.6f));
                foreach (float lx in new[] { -0.65f, 0.65f })
                    foreach (float lz in new[] { -0.25f, 0.25f })
                        b.Sub(1).Box(new Vector3(lx, (top - 0.04f) / 2f, lz), new Vector3(0.04f, top - 0.04f, 0.04f));
                return b;
            }, true, Col.Box, "PropsTable");

            if (!SRProps.Has("modern_arm_chair_01")) // replaced by scanned armchairs in BuildRealism()
            Built("Couch", bsF, new Vector3(5.2f, StageH, -11.5f), Quaternion.identity, new[] { mat.couch, mat.plastic }, b =>
            {
                b.Sub(0).Box(new Vector3(0, 0.25f, 0.04f), new Vector3(1.7f, 0.22f, 0.8f));
                b.Sub(0).Box(new Vector3(-0.43f, 0.42f, 0.06f), new Vector3(0.84f, 0.12f, 0.72f));
                b.Sub(0).Box(new Vector3(0.43f, 0.42f, 0.06f), new Vector3(0.84f, 0.12f, 0.72f));
                b.Sub(0).Box(new Vector3(0, 0.62f, -0.35f), new Vector3(1.7f, 0.6f, 0.2f), Quaternion.Euler(-8f, 0, 0));
                b.Sub(0).Box(new Vector3(-0.95f, 0.33f, 0f), new Vector3(0.2f, 0.62f, 0.9f));
                b.Sub(0).Box(new Vector3(0.95f, 0.33f, 0f), new Vector3(0.2f, 0.62f, 0.9f));
                foreach (float lx in new[] { -0.95f, 0.95f })
                    foreach (float lz in new[] { -0.4f, 0.4f })
                        b.Sub(1).Box(new Vector3(lx, 0.035f, lz), new Vector3(0.06f, 0.07f, 0.06f));
                return b;
            }, true, Col.Box, "Couch");

            RoadCase("RoadCase_A", bsF, new Vector3(12.1f, StageH, -11.45f), new Vector3(1.4f, 0.85f, 0.75f), true);
            RoadCase("RoadCase_B_Stacked", bsF, new Vector3(12.1f, StageH + 0.95f, -11.5f), new Vector3(1.0f, 0.55f, 0.6f), false);
            RoadCase("RoadCase_C", bsF, new Vector3(12.25f, StageH, -10.2f), new Vector3(0.9f, 0.7f, 0.8f), true);
            RoadCase("RoadCase_D", bsF, new Vector3(1.2f, StageH, -11.55f), new Vector3(1.0f, 0.75f, 0.65f), true);

            FoldingChair("Backstage_Chair_01", bsF, new Vector3(7.6f, StageH, -11.45f), 10f);
            FoldingChair("Backstage_Chair_02", bsF, new Vector3(8.4f, StageH, -11.5f), -15f);
            FoldingChair("Makeup_Chair", bsF, new Vector3(-0.3f, StageH, -9.5f), -90f);
            BoxMinMax("Makeup_Counter", bsF, new Vector3(-1.2f, StageH, -10.4f), new Vector3(-0.7f, StageH + 0.85f, -8.6f), mat.deskTop, 1f);
        }

        static void Plant(string name, Transform parent, Vector3 pos, int seed)
        {
            var r = new System.Random(seed);
            if (SRProps.Has("potted_plant_02"))
            {
                SRProps.Place("potted_plant_02", name, parent, pos, (float)r.NextDouble() * 360f, 1.25f);
                return;
            }
            Built(name, parent, pos, Quaternion.Euler(0, (float)r.NextDouble() * 360f, 0), new[] { mat.pot, mat.soil, mat.leaf }, b =>
            {
                b.Sub(0).Cylinder(Vector3.zero, 0.2f, 0.5f, 14, true, 0.26f);
                b.Sub(1).Cylinder(new Vector3(0, 0.46f, 0), 0.24f, 0.02f, 14);
                for (int k = 0; k < 11; k++)
                {
                    float a = (float)r.NextDouble() * Mathf.PI * 2f, d = 0.05f + (float)r.NextDouble() * 0.2f;
                    float h = 0.7f + (float)r.NextDouble() * 0.9f;
                    var c = new Vector3(Mathf.Cos(a) * d, h, Mathf.Sin(a) * d);
                    b.Sub(2).Sphere(c, new Vector3(0.16f, 0.32f, 0.16f) * (0.8f + (float)r.NextDouble() * 0.5f), 7, 5);
                }
                return b;
            }, true, Col.Capsule);
        }

        static void RoadCase(string name, Transform parent, Vector3 floorCenter, Vector3 size, bool wheels)
        {
            float lift = wheels ? 0.1f : 0f;
            Built(name, parent, floorCenter, Quaternion.identity, new[] { mat.roadCase, mat.metal }, b =>
            {
                var c = new Vector3(0, lift + size.y / 2f, 0);
                b.Sub(0).Box(c, size);
                var h = size / 2f; const float t = 0.03f;
                foreach (float sx in new[] { -1f, 1f })
                    foreach (float sy in new[] { -1f, 1f })
                    {
                        b.Sub(1).Box(c + new Vector3(0, sy * h.y, sx * h.z), new Vector3(size.x + 0.01f, t, t));
                        b.Sub(1).Box(c + new Vector3(sx * h.x, sy * h.y, 0), new Vector3(t, t, size.z + 0.01f));
                        b.Sub(1).Box(c + new Vector3(sx * h.x, 0, sy * h.z), new Vector3(t, size.y + 0.01f, t));
                    }
                b.Sub(1).Box(c + new Vector3(0, 0.1f, h.z + 0.01f), new Vector3(0.2f, 0.06f, 0.02f));
                if (wheels)
                    foreach (float sx in new[] { -1f, 1f })
                        foreach (float sz in new[] { -1f, 1f })
                            b.Sub(1).Cylinder(new Vector3(sx * (h.x - 0.08f), 0.05f, sz * (h.z - 0.08f) - 0.02f), 0.05f, 0.04f, 10, true, -1f, Quaternion.Euler(0, 0, 90f));
                return b;
            }, true, Col.Box, $"RoadCase_{size.x:0.00}_{size.y:0.00}_{size.z:0.00}_{wheels}");
        }

        // ================================================================== interactables
        static Component s_ClickerGrab, s_LaserGrab;
        static LaserPointer s_Laser;

        static void BuildInteractables()
        {
            float top = PodiumPos.y + PodiumTop;
            var onPodium = Group("OnPodium", gInteract);
            var backstage = Group("OnPropsTable_Backstage", gInteract);

            // Presentation clicker (11 x 3.5 x 2 cm, ~50 g). Trigger = next slide (hooked up in BuildLightingCue).
            var clicker = Built("Clicker", onPodium, new Vector3(4.02f, top + 0.01f, -2.36f), Quaternion.Euler(0, 12f, 0), new[] { mat.plastic, mat.redLight, mat.laserBody }, b =>
            {
                b.Sub(0).Box(Vector3.zero, new Vector3(0.035f, 0.02f, 0.11f));
                b.Sub(1).Box(new Vector3(0, 0.011f, 0.025f), new Vector3(0.014f, 0.004f, 0.014f));
                b.Sub(2).Box(new Vector3(0, 0.011f, 0.0f), new Vector3(0.018f, 0.004f, 0.012f));
                b.Sub(2).Box(new Vector3(0, 0.011f, -0.02f), new Vector3(0.018f, 0.004f, 0.012f));
                return b;
            }, false, Col.Box, "Clicker");
            s_ClickerGrab = MakeGrabbable(clicker, 0.05f);

            // Laser pointer (14 cm long, 1.4 cm diameter, ~40 g). Trigger toggles the red beam.
            var laser = Built("LaserPointer", onPodium, new Vector3(4.4f, top + 0.0075f, -2.34f), Quaternion.Euler(0, -8f, 0), new[] { mat.laserBody, mat.redLight }, b =>
            {
                b.Sub(0).Cylinder(new Vector3(0, 0, -0.07f), 0.007f, 0.14f, 10, true, -1f, Quaternion.Euler(90f, 0, 0));
                b.Sub(1).Box(new Vector3(0, 0.0072f, 0.02f), new Vector3(0.005f, 0.002f, 0.01f));
                return b;
            }, false, Col.Capsule, "LaserPointer");
            var tip = new GameObject("Tip").transform;
            tip.SetParent(laser.transform, false);
            tip.localPosition = new Vector3(0, 0, 0.072f);
            var beamGO = new GameObject("Beam");
            beamGO.transform.SetParent(laser.transform, false);
            var lr = beamGO.AddComponent<LineRenderer>();
            lr.useWorldSpace = true; lr.positionCount = 2; lr.widthMultiplier = 0.002f;
            lr.sharedMaterial = mat.laserBeam; lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; lr.enabled = false;
            var dot = Built("Dot", laser.transform, Vector3.zero, Quaternion.identity, new[] { mat.laserBeam }, b =>
            {
                b.Sphere(Vector3.zero, Vector3.one * 0.006f, 8, 5); return b;
            }, false, Col.None, "LaserDot");
            dot.SetActive(false);
            s_Laser = laser.AddComponent<LaserPointer>();
            s_Laser.tip = tip; s_Laser.beam = lr; s_Laser.dot = dot.transform;
            s_LaserGrab = MakeGrabbable(laser, 0.04f);

            // Three cue cards (5 x 3 in index cards) stacked on the podium.
            for (int k = 0; k < 3; k++)
            {
                int idx = 2 - k; // card 1 ends up on top
                var card = Built($"CueCard_{idx + 1}", onPodium, new Vector3(4.18f + k * 0.006f, top + 0.0008f + k * 0.0016f, -2.2f - k * 0.004f),
                    Quaternion.Euler(0, -4f + k * 3f, 0), new[] { mat.cardPaper, mat.cards[idx] }, b =>
                    {
                        b.Sub(0).Box(Vector3.zero, new Vector3(0.127f, 0.0015f, 0.076f), null, SRMeshBuilder.Faces.All & ~SRMeshBuilder.Faces.PosY);
                        b.Sub(1).Quad(new Vector3(0, 0.00075f, 0), Vector3.up, Vector3.forward, 0.127f, 0.076f);
                        return b;
                    }, false, Col.None, $"CueCard_{idx + 1}");
                var bc = card.AddComponent<BoxCollider>();
                bc.size = new Vector3(0.127f, 0.0015f, 0.076f);
                MakeGrabbable(card, 0.004f);
            }

            // Water bottles (6.6 cm diameter, 22 cm tall, ~0.55 kg full): one on the podium, one backstage.
            WaterBottle("WaterBottle_Podium", onPodium, new Vector3(4.47f, top, -2.07f));
            WaterBottle("WaterBottle_Backstage", backstage, new Vector3(PropsTablePos.x + 0.35f, PropsTableTop, PropsTablePos.z + 0.05f));

            // Handheld wireless microphone (23 cm, ~0.3 kg) lying on the backstage props table.
            var mic = Built("HandheldMic", backstage, new Vector3(PropsTablePos.x - 0.3f, PropsTableTop + 0.03f, PropsTablePos.z), Quaternion.Euler(0, 20f, 0),
                new[] { mat.plastic, mat.micGrille, mat.greenLed }, b =>
                {
                    var along = Quaternion.Euler(0, 0, -90f); // cylinder Y axis -> +X
                    b.Sub(0).Cylinder(new Vector3(-0.115f, 0, 0), 0.016f, 0.175f, 12, true, 0.022f, along);
                    b.Sub(1).Sphere(new Vector3(0.085f, 0, 0), Vector3.one * 0.03f, 10, 7);
                    b.Sub(2).Box(new Vector3(-0.07f, 0.0175f, 0), new Vector3(0.01f, 0.003f, 0.006f));
                    return b;
                }, false, Col.Capsule, "HandheldMic");
            MakeGrabbable(mic, 0.3f);
        }

        static void WaterBottle(string name, Transform parent, Vector3 basePos)
        {
            var go = Built(name, parent, basePos, Quaternion.identity, new[] { mat.bottle, mat.bottleCap, mat.tapeWhite }, b =>
            {
                b.Sub(0).Cylinder(Vector3.zero, 0.033f, 0.16f, 14);
                b.Sub(0).Cylinder(new Vector3(0, 0.16f, 0), 0.033f, 0.035f, 14, false, 0.014f);
                b.Sub(1).Cylinder(new Vector3(0, 0.195f, 0), 0.016f, 0.022f, 12);
                b.Sub(2).Cylinder(new Vector3(0, 0.05f, 0), 0.0335f, 0.06f, 14, false);
                return b;
            }, false, Col.Box, "WaterBottle");
            MakeGrabbable(go, 0.55f);
        }
    }
}
