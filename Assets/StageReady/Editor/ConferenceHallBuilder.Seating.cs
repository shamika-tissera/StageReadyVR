// Stage Ready - Conference Hall builder: raked seating, audience, rear tech platform.
using UnityEngine;
using static StageReady.EditorTools.SRKit;

namespace StageReady.EditorTools
{
    public static partial class ConferenceHallBuilder
    {
        const float SeatTop = 0.505f;

        static Texture2D PeoplePalette() => PaletteTexture(SRPeople.Palette, "T_PeoplePalette");

        static float RowZ(int i) => RowZ0 + i;
        static float RowH(int i) => i * RowRise;

        static void BuildSeating()
        {
            var seating = Group("Seating", gContextual);

            // Risers: each row is 0.13 m higher than the one in front. Split left/right for the light limit.
            for (int i = 1; i < Rows; i++)
            {
                foreach (int side in new[] { -1, 1 })
                {
                    float x0 = side < 0 ? -HallHalfW : 0f, x1 = side < 0 ? 0f : HallHalfW;
                    var r = BoxMinMax($"Riser_Row{i + 1:00}_{(side < 0 ? "L" : "R")}", seating,
                        new Vector3(x0, 0f, RowZ(i) - 0.5f), new Vector3(x1, RowH(i), RowZ(i) + 0.5f), mat.carpet, 1.5f);
                    MakeTeleportFloor(r);
                }
            }
            float topH = RowH(Rows - 1);
            foreach (int side in new[] { -1, 1 })
            {
                float x0 = side < 0 ? -HallHalfW : 0f, x1 = side < 0 ? 0f : HallHalfW;
                var ca = BoxMinMax($"Riser_CrossAisle_{(side < 0 ? "L" : "R")}", seating,
                    new Vector3(x0, 0f, RowZ(Rows - 1) + 0.5f), new Vector3(x1, topH, HallZMax), mat.carpet, 1.5f);
                MakeTeleportFloor(ca);
            }

            // Little glowing step lights on the aisle edges.
            Built("AisleStepLights", seating, Vector3.zero, Quaternion.identity, new[] { mat.aisleLight }, b =>
            {
                for (int i = 1; i < Rows; i++)
                    foreach (float x in new[] { -0.75f, 0.75f, -11.9f, 11.9f })
                        b.Box(new Vector3(x, RowH(i) - 0.03f, RowZ(i) - 0.5f - 0.006f), new Vector3(0.14f, 0.025f, 0.012f));
                return b;
            }, true, Col.None, "AisleStepLights");

            // Seats: 15 rows x 2 sides x 18 seats = 540 seats, combined into one mesh per row-side
            // (only two unique meshes, reused by every row) so they cost 30 draw calls, not 540.
            for (int i = 0; i < Rows; i++)
                foreach (int side in new[] { -1, 1 })
                {
                    string sn = side < 0 ? "L" : "R";
                    Built($"SeatRow_{i + 1:00}_{sn}", seating, new Vector3(0f, RowH(i), RowZ(i)), Quaternion.identity,
                        new[] { mat.seatFabric, mat.seatFrame, mat.woodRail }, b => SeatRowMesh(b, side), true, Col.Box, "SeatRow_" + sn);
                }

            BuildAudience(seating);
        }

        /// <summary>18 upholstered theatre seats facing the stage (-Z): rounded cushions, a moulded back shell,
        /// shaped end standards and wooden armrest caps.</summary>
        static SRMeshBuilder SeatRowMesh(SRMeshBuilder b, int side)
        {
            Vector2[] Rounded(float y0, float y1, float z0, float z1, float c, float tiltDeg = 0f, float py = 0f, float pz = 0f)
            {
                var pts = new[]
                {
                    new Vector2(y0 + c, z0), new Vector2(y1 - c, z0), new Vector2(y1, z0 + c), new Vector2(y1, z1 - c),
                    new Vector2(y1 - c, z1), new Vector2(y0 + c, z1), new Vector2(y0, z1 - c), new Vector2(y0, z0 + c),
                };
                if (tiltDeg != 0f)
                {
                    float a = tiltDeg * Mathf.Deg2Rad, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    for (int i = 0; i < pts.Length; i++)
                    {
                        float dy = pts[i].x - py, dz = pts[i].y - pz;
                        pts[i] = new Vector2(py + dy * ca - dz * sa, pz + dz * ca + dy * sa);
                    }
                }
                return pts;
            }
            var seat = Rounded(0.42f, 0.52f, -0.26f, 0.2f, 0.035f);
            var back = Rounded(0.5f, 1.08f, 0.15f, 0.26f, 0.045f, 11f, 0.5f, 0.2f);
            var shell = Rounded(0.47f, 1.12f, 0.255f, 0.295f, 0.02f, 11f, 0.5f, 0.2f);
            var standard = new[] { new Vector2(0f, -0.2f), new Vector2(0f, 0.27f), new Vector2(0.58f, 0.3f), new Vector2(0.62f, 0.27f), new Vector2(0.62f, -0.22f), new Vector2(0.57f, -0.26f) };
            var arm = Rounded(0.62f, 0.675f, -0.27f, 0.29f, 0.02f);
            for (int j = 0; j < SeatsPerSide; j++)
            {
                float x = side * (AisleHalf + SeatPitch * (j + 0.5f));
                b.Sub(0).ProfileExtrude(seat, x - 0.235f, x + 0.235f);
                b.Sub(0).ProfileExtrude(back, x - 0.24f, x + 0.24f);
                b.Sub(1).ProfileExtrude(shell, x - 0.252f, x + 0.252f);
            }
            for (int k = 0; k <= SeatsPerSide; k++)
            {
                float x = side * (AisleHalf + SeatPitch * k);
                b.Sub(1).ProfileExtrude(standard, x - 0.02f, x + 0.02f);
                b.Sub(2).ProfileExtrude(arm, x - 0.035f, x + 0.035f);
            }
            return b;
        }

        /// <summary>About 200 seated people, fuller towards the front and centre.</summary>
        static void BuildAudience(Transform seating)
        {
            var audience = Group("Audience_Seated", gMovers);
            var idle = audience.gameObject.AddComponent<AudienceIdle>();
            idle.attention = 0.55f;

            var rnd = new System.Random(2026);
            var legs = new SRMeshBuilder();
            int count = 0;

            // Realistic people from the MakeHuman "Sam" variants when available, otherwise low-poly figures.
            System.Collections.Generic.List<SRSamCrowd.Baked> sams = null;
            if (SRSamCrowd.Available)
            {
                try { sams = SRSamCrowd.Bake(SeatTop, null, 512); }
                catch (System.Exception e) { Log.AppendLine("Sam variants failed, using low-poly people: " + e); sams = null; }
            }
            if (sams != null && sams.Count > 0) { idle.torsoSwayDegrees = 0.25f; idle.headDegrees = 3.5f; }
            // selective eye contact: mostly the speaker, sometimes the stage/screen, a neighbour or their lap (phone/notes);
            // when you walk or teleport, people near you glance over for a moment
            idle.attention = 0f;
            var gaze = audience.gameObject.AddComponent<GazeDirector>();
            gaze.speaker = 0.5f; gaze.work = 0.12f; gaze.neighbour = 0.16f; gaze.ahead = 0.22f;
            gaze.workPoint = new Vector3(0f, 0.62f, 0.35f);
            gaze.speakerDwell = new Vector2(3f, 7f);
            var lastInRow = new System.Collections.Generic.Dictionary<int, int>();

            for (int i = 0; i < Rows; i++)
                foreach (int side in new[] { -1, 1 })
                    for (int j = 0; j < SeatsPerSide; j++)
                    {
                        double p = Mathf.Clamp(0.66f - 0.017f * i - 0.012f * j, 0.12f, 0.9f);
                        if (rnd.NextDouble() > p || count >= 205) continue;
                        float x = side * (AisleHalf + SeatPitch * (j + 0.5f));
                        var pos = new Vector3(x, RowH(i), RowZ(i));
                        var rot = Quaternion.Euler(0f, 180f, 0f); // people face the stage (-Z)
                        string pname = $"Person_R{i + 1:00}{(side < 0 ? "L" : "R")}{j + 1:00}";
                        if (sams != null && sams.Count > 0)
                        {
                            // pick a variant that differs from the neighbour in this row
                            int key = i * 2 + (side < 0 ? 0 : 1), k;
                            do { k = rnd.Next(sams.Count); } while (sams.Count > 1 && lastInRow.TryGetValue(key, out int prev) && prev == k);
                            lastInRow[key] = k;
                            float scale = 0.95f + (float)rnd.NextDouble() * 0.09f;
                            SRPeople.SamPerson(pname, audience, pos, rot, sams[k], scale);
                        }
                        else
                        {
                            var look = SRPeople.RandomLook(rnd);
                            SRPeople.SeatedPerson(pname, audience, pos, rot, look, mat.people, SeatTop);
                            SRPeople.AddSeatedLegs(legs, Matrix4x4.TRS(pos, rot, Vector3.one), look, SeatTop);
                        }
                        count++;
                    }
            if (sams == null || sams.Count == 0)
                Built("Audience_Legs_Combined", seating, Vector3.zero, Quaternion.identity, new[] { mat.people }, b => legs, true, Col.None, "Audience_Legs");
            Log.AppendLine($"Audience: {count} seated people (of {Rows * SeatsPerSide * 2} seats){(sams != null && sams.Count > 0 ? $" from {sams.Count} Sam variants" : " (low-poly)")}.");
        }

        // ================================================================== rear platform
        static void BuildBackPlatform()
        {
            var back = Group("BackPlatform", gContextual);
            float baseY = RowH(Rows - 1), topY = baseY + 0.45f;
            var plat = BoxMinMax("TechPlatform", back, new Vector3(-4f, baseY, 19f), new Vector3(4f, topY, 21.9f), mat.carpet, 1.5f);
            MakeTeleportFloor(plat);
            foreach (int side in new[] { -1, 1 })
            {
                var step = BoxMinMax(side < 0 ? "TechPlatform_Step_L" : "TechPlatform_Step_R", back,
                    new Vector3(side < 0 ? -4.6f : 4f, baseY, 19.8f), new Vector3(side < 0 ? -4f : 4.6f, baseY + 0.225f, 20.8f), mat.carpet, 1.5f);
                MakeTeleportFloor(step);
            }

            // Low railing around the platform (fundamental: blocks movement and sight).
            var rails = Group("Railing_TechPlatform", gFundamental);
            Railing("Railing_Front", rails, new Vector3(-4f, topY, 19.03f), new Vector3(4f, topY, 19.03f));
            Railing("Railing_Left", rails, new Vector3(-3.97f, topY, 19.03f), new Vector3(-3.97f, topY, 19.75f));
            Railing("Railing_Right", rails, new Vector3(3.97f, topY, 19.03f), new Vector3(3.97f, topY, 19.75f));

            // Tech desk with a mixing console and monitors.
            Built("TechDesk", gFundamental, new Vector3(0f, topY, 20.4f), Quaternion.identity, new[] { mat.deskTop, mat.plastic, mat.mixerScreen }, b =>
            {
                b.Sub(0).Box(new Vector3(0, 0.37f, 0), new Vector3(2.6f, 0.74f, 0.8f));
                b.Sub(1).Box(new Vector3(0, 0.82f, 0.05f), new Vector3(1.6f, 0.1f, 0.6f), Quaternion.Euler(12f, 0, 0));
                // the operator sits on the +Z side facing the stage, so screens face +Z
                for (int k = -1; k <= 1; k += 2)
                {
                    b.Sub(1).Box(new Vector3(k * 0.9f, 1.02f, -0.25f), new Vector3(0.55f, 0.34f, 0.04f));
                    b.Sub(1).Box(new Vector3(k * 0.9f, 0.8f, -0.27f), new Vector3(0.06f, 0.14f, 0.06f));
                }
                float s12 = Mathf.Sin(12f * Mathf.Deg2Rad), c12 = Mathf.Cos(12f * Mathf.Deg2Rad);
                b.Sub(2).Quad(new Vector3(0, 0.885f, 0.06f), new Vector3(0, c12, s12), new Vector3(0, s12, -c12), 1.5f, 0.5f);
                b.Sub(2).Quad(new Vector3(-0.9f, 1.02f, -0.228f), Vector3.forward, Vector3.up, 0.5f, 0.3f);
                b.Sub(2).Quad(new Vector3(0.9f, 1.02f, -0.228f), Vector3.forward, Vector3.up, 0.5f, 0.3f);
                return b;
            }, true, Col.Box, "TechDesk");
            FoldingChair("TechChair_01", gFundamental, new Vector3(-0.7f, topY, 21.15f), 180f);
            FoldingChair("TechChair_02", gFundamental, new Vector3(0.7f, topY, 21.15f), 180f);

            // Camera on a tripod, pointing at the stage.
            Built("Camera_Tripod", gFundamental, new Vector3(2.9f, topY, 19.5f), Quaternion.identity, new[] { mat.plastic, mat.lens, mat.metal }, b =>
            {
                var top = new Vector3(0, 1.33f, 0);
                for (int k = 0; k < 3; k++)
                {
                    float a = k * 120f * Mathf.Deg2Rad;
                    var foot = new Vector3(Mathf.Cos(a) * 0.36f, 0f, Mathf.Sin(a) * 0.36f);
                    var dir = top - foot;
                    b.Sub(2).Cylinder(foot, 0.012f, dir.magnitude, 6, true, -1f, Quaternion.FromToRotation(Vector3.up, dir));
                }
                b.Sub(1).Box(new Vector3(0, 1.37f, 0), new Vector3(0.1f, 0.06f, 0.1f));
                b.Sub(0).Box(new Vector3(0, 1.49f, 0.02f), new Vector3(0.14f, 0.17f, 0.32f));
                b.Sub(1).Cylinder(new Vector3(0, 1.49f, -0.14f), 0.045f, 0.16f, 12, true, -1f, Quaternion.Euler(-90f, 0, 0));
                b.Sub(0).Box(new Vector3(-0.09f, 1.55f, 0.12f), new Vector3(0.05f, 0.06f, 0.1f));
                b.Sub(2).Cylinder(new Vector3(0.05f, 1.42f, 0.17f), 0.008f, 0.35f, 6, true, -1f, Quaternion.Euler(70f, 0, 0));
                return b;
            }, true, Col.Box, "Camera_Tripod");
        }

        static void Railing(string name, Transform parent, Vector3 from, Vector3 to)
        {
            var dir = to - from; float len = dir.magnitude;
            var rot = Quaternion.LookRotation(dir.normalized, Vector3.up);
            Built(name, parent, from, rot, new[] { mat.metal }, b =>
            {
                int posts = Mathf.Max(2, Mathf.RoundToInt(len / 1f) + 1);
                for (int k = 0; k < posts; k++)
                    b.Box(new Vector3(0, 0.5f, len * k / (posts - 1)), new Vector3(0.04f, 1f, 0.04f));
                b.Box(new Vector3(0, 1.0f, len / 2), new Vector3(0.05f, 0.05f, len + 0.04f));
                b.Box(new Vector3(0, 0.5f, len / 2), new Vector3(0.025f, 0.025f, len));
                return b;
            }, true, Col.Box);
        }

        /// <summary>Simple folding chair facing local +Z; yaw in degrees.</summary>
        static GameObject FoldingChair(string name, Transform parent, Vector3 pos, float yaw)
        {
            return Built(name, parent, pos, Quaternion.Euler(0, yaw, 0), new[] { mat.chairFabric, mat.metal }, b =>
            {
                b.Sub(0).Box(new Vector3(0, 0.46f, 0.02f), new Vector3(0.44f, 0.04f, 0.42f));
                b.Sub(0).Box(new Vector3(0, 0.78f, -0.2f), new Vector3(0.44f, 0.26f, 0.03f), Quaternion.Euler(-8f, 0, 0));
                foreach (float sx in new[] { -0.2f, 0.2f })
                {
                    b.Sub(1).Box(new Vector3(sx, 0.23f, 0.19f), new Vector3(0.025f, 0.46f, 0.025f));
                    b.Sub(1).Box(new Vector3(sx, 0.45f, -0.2f), new Vector3(0.025f, 0.9f, 0.025f), Quaternion.Euler(-8f, 0, 0));
                }
                return b;
            }, true, Col.Box, "FoldingChair");
        }
    }
}
