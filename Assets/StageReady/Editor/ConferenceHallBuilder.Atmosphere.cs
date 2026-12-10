// Stage Ready - Conference Hall builder: background scenery, lighting, movers, audio, effects, XR start.
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Rendering;
using static StageReady.EditorTools.SRKit;

namespace StageReady.EditorTools
{
    public static partial class ConferenceHallBuilder
    {
        static Light s_Sun;

        // ================================================================== 01 background
        static void BuildBackground()
        {
            Group("Skybox_ProceduralSunset (set in Lighting > Environment)", gBackground);

            // Tall windows high on the west wall: glass, mullions, frames and sills.
            var windows = Group("Windows_WestWall", gBackground);
            for (int i = 0; i < WindowZ.Length; i++)
            {
                float wz = WindowZ[i], cy = (WindowY0 + WindowY1) / 2f, h = WindowY1 - WindowY0;
                var w = Group($"Window_{i + 1:00}", windows);
                QuadObject("Glass", w, new Vector3(-HallHalfW - 0.15f, cy, wz), Vector3.right, WindowW, h, mat.glass, true);
                Built("Frame", w, new Vector3(-HallHalfW - 0.05f, cy, wz), Quaternion.identity, new[] { mat.windowFrame }, b =>
                {
                    b.Box(new Vector3(0, 0, -WindowW / 2 + 0.04f), new Vector3(0.1f, h, 0.08f));
                    b.Box(new Vector3(0, 0, WindowW / 2 - 0.04f), new Vector3(0.1f, h, 0.08f));
                    b.Box(new Vector3(0, h / 2 - 0.04f, 0), new Vector3(0.1f, 0.08f, WindowW));
                    b.Box(new Vector3(0, -h / 2 + 0.04f, 0), new Vector3(0.1f, 0.08f, WindowW));
                    b.Box(new Vector3(0, 0, 0), new Vector3(0.06f, h, 0.05f));
                    b.Box(new Vector3(0, h * 0.18f, 0), new Vector3(0.06f, 0.05f, WindowW));
                    b.Box(new Vector3(0.12f, -h / 2 - 0.03f, 0), new Vector3(0.28f, 0.05f, WindowW + 0.1f));
                    return b;
                }, true, Col.None, "WindowFrame");
            }

            // Outdoors: ground and a low-poly city skyline (layer "Outdoor", lit only by the sun).
            var city = Group("City_Skyline", gBackground);
            var ground = BoxMinMax("Outdoor_Ground", city, new Vector3(-700f, -0.4f, -500f), new Vector3(-13.3f, -0.05f, 600f), mat.ground, 8f, true, Col.None);
            var rnd = new System.Random(77);
            var warning = new SRMeshBuilder();
            (float x0, float x1, int count, float hMin, float hMax)[] bands =
            {
                (-60f, -120f, 22, 8f, 26f),
                (-120f, -230f, 36, 14f, 48f),
                (-230f, -420f, 46, 22f, 85f),
            };
            for (int bi = 0; bi < bands.Length; bi++)
            {
                var band = bands[bi];
                var b = new SRMeshBuilder { uvMeters = 16f };
                for (int k = 0; k < band.count; k++)
                {
                    float x = Mathf.Lerp(band.x0, band.x1, (float)rnd.NextDouble());
                    float z = Mathf.Lerp(-160f, 190f, (float)rnd.NextDouble());
                    float w = 10f + (float)rnd.NextDouble() * 18f, d = 10f + (float)rnd.NextDouble() * 18f;
                    float h = Mathf.Lerp(band.hMin, band.hMax, Mathf.Pow((float)rnd.NextDouble(), 2f));
                    int f = rnd.Next(3);
                    b.Sub(f).Box(new Vector3(x, h / 2f, z), new Vector3(w, h, d));
                    if (rnd.NextDouble() < 0.4)
                    {
                        float h2 = h * (0.15f + 0.25f * (float)rnd.NextDouble());
                        b.Sub(f).Box(new Vector3(x, h + h2 / 2f, z), new Vector3(w * 0.6f, h2, d * 0.6f));
                        h += h2;
                    }
                    b.Sub(3).Box(new Vector3(x, h + 0.6f, z), new Vector3(w * 0.4f, 1.2f, d * 0.4f));
                    if (h > 55f)
                    {
                        b.Sub(3).Box(new Vector3(x, h + 5f, z), new Vector3(0.4f, 8f, 0.4f));
                        warning.Sphere(new Vector3(x, h + 9.2f, z), Vector3.one * 0.9f, 6, 4);
                    }
                }
                var bandGO = Built($"Skyline_Band_{bi + 1:00}", city, Vector3.zero, Quaternion.identity,
                    new[] { mat.facades[0], mat.facades[1], mat.facades[2], mat.roof }, _ => b, true, Col.None, $"Skyline_Band_{bi + 1}");
                SetLayerRecursive(bandGO, outdoorLayer);
            }
            var warnGO = Built("Skyline_AircraftWarningLights", city, Vector3.zero, Quaternion.identity, new[] { mat.redLight }, _ => warning, true, Col.None, "Skyline_Warning");
            SetLayerRecursive(warnGO, outdoorLayer);
            SetLayerRecursive(ground, outdoorLayer);
        }

        // ================================================================== 05 lighting
        static void BuildLighting()
        {
            // Sun: low warm evening sun from the west. It lights only the "Outdoor" layer (skyline),
            // and shows inside the hall as soft sun shafts through the windows (08_Effects).
            var sunRot = Quaternion.LookRotation(SunDir, Vector3.up);
            s_Sun = AddLight("Sun_Directional", gLighting, LightType.Directional, Vector3.zero, sunRot, new Color(1f, 0.8f, 0.58f), 1.6f);
            s_Sun.cullingMask = 1 << outdoorLayer;

            var house = Group("HouseLights_Point", gLighting);
            int n = 1;
            foreach (float z in new[] { 4.5f, 10f, 15.5f })
                foreach (float x in new[] { -5.5f, 5.5f })
                    houseLights.Add(AddLight($"HouseLight_{n++:00}", house, LightType.Point, new Vector3(x, 8.4f, z), Quaternion.identity, new Color(1f, 0.86f, 0.68f), 30f, 13f));
            houseLights.Add(AddLight($"HouseLight_{n++:00}", house, LightType.Point, new Vector3(-6f, 8.4f, 20.2f), Quaternion.identity, new Color(1f, 0.86f, 0.68f), 22f, 11f));
            houseLights.Add(AddLight($"HouseLight_{n++:00}", house, LightType.Point, new Vector3(6f, 8.4f, 20.2f), Quaternion.identity, new Color(1f, 0.86f, 0.68f), 22f, 11f));

            var stage = Group("StageLights", gLighting);
            var washL = new Vector3(-4f, 7.55f, 4.5f); var washR = new Vector3(5f, 7.55f, 4.5f);
            stageLights.Add(AddLight("FrontWash_Spot_Left", stage, LightType.Spot, washL, LookFrom(washL, new Vector3(0.5f, 1.8f, -2.5f)), new Color(1f, 0.93f, 0.82f), 140f, 22f, 40f));
            stageLights.Add(AddLight("FrontWash_Spot_Right_Podium", stage, LightType.Spot, washR, LookFrom(washR, PodiumPos + Vector3.up * 1.2f), new Color(1f, 0.93f, 0.82f), 160f, 22f, 30f));
            stageLights.Add(AddLight("StageTop_Point_Left", stage, LightType.Point, new Vector3(-4f, 7.2f, -4f), Quaternion.identity, new Color(0.85f, 0.9f, 1f), 22f, 10f));
            stageLights.Add(AddLight("StageTop_Point_Right", stage, LightType.Point, new Vector3(4f, 7.2f, -4f), Quaternion.identity, new Color(0.85f, 0.9f, 1f), 22f, 10f));
            AddLight("LEDWall_Spill_Point", stage, LightType.Point, new Vector3(0f, 5.5f, -5.6f), Quaternion.identity, new Color(0.45f, 0.5f, 0.95f), 6f, 8f);

            var bs = Group("BackstageLights", gLighting);
            AddLight("Backstage_Work_Point_A", bs, LightType.Point, new Vector3(3f, 4.35f, -9.5f), Quaternion.identity, new Color(1f, 0.95f, 0.85f), 14f, 10f);
            AddLight("Backstage_Work_Point_B", bs, LightType.Point, new Vector3(9.5f, 4.35f, -9.5f), Quaternion.identity, new Color(1f, 0.95f, 0.85f), 14f, 10f);
            AddLight("Mirror_Bulbs_Point", bs, LightType.Point, new Vector3(-0.6f, 3.0f, -9.5f), Quaternion.identity, new Color(1f, 0.88f, 0.7f), 2.5f, 3.5f);
            cueLamp = AddLight("CueLight_Lamp_Point", bs, LightType.Point, CueLightPos + new Vector3(0, 0.08f, -0.2f), Quaternion.identity, new Color(1f, 0.12f, 0.08f), 0.6f, 2.2f);
        }

        // ================================================================== 06 movers
        static void BuildMovers()
        {
            // Moving-head spotlights hanging from the trusses (MovingHeadLight).
            var heads = Group("MovingHeads", gMovers);
            int n = 1;
            foreach (float x in new[] { -6f, -2f, 2f, 6f })
                MovingHead($"MovingHead_{n++:00}_Upstage", heads, new Vector3(x, 7.63f, -5.4f), 0f, 55f, 30f, 16f);
            MovingHead($"MovingHead_{n++:00}_FOH_Left", heads, new Vector3(-7.5f, 7.63f, 4.5f), 0f, 38f, 40f, 14f);
            MovingHead($"MovingHead_{n++:00}_FOH_Right", heads, new Vector3(7.5f, 7.63f, 4.5f), 0f, 38f, 40f, 14f);

            // Camera dolly on a track along the front of the stage (WaypointMover, ping-pong).
            var dolly = Group("CameraDolly", gMovers);
            Built("DollyTrack_Rails", dolly, new Vector3(0, 0, 1.3f), Quaternion.identity, new[] { mat.metal, mat.black }, b =>
            {
                foreach (float rz in new[] { -0.25f, 0.25f }) b.Sub(0).Box(new Vector3(0, 0.03f, rz), new Vector3(17f, 0.04f, 0.04f));
                for (float x = -8.5f; x <= 8.51f; x += 0.85f) b.Sub(1).Box(new Vector3(x, 0.01f, 0), new Vector3(0.08f, 0.02f, 0.65f));
                return b;
            }, true, Col.None, "DollyTrack");
            var wpGroup = Group("DollyTrack_Waypoints", dolly);
            var wpA = Group("Waypoint_A", wpGroup); wpA.localPosition = new Vector3(-7.6f, 0.05f, 1.3f);
            var wpB = Group("Waypoint_B", wpGroup); wpB.localPosition = new Vector3(7.6f, 0.05f, 1.3f);
            var cart = Built("DollyCart", dolly, wpA.localPosition, Quaternion.identity, new[] { mat.black, mat.metal }, b =>
            {
                b.Sub(0).Box(new Vector3(0, 0.08f, 0), new Vector3(0.8f, 0.06f, 0.7f));
                foreach (float wx in new[] { -0.3f, 0.3f })
                    foreach (float wz in new[] { -0.25f, 0.25f })
                        b.Sub(1).Cylinder(new Vector3(wx - 0.02f, 0.04f, wz), 0.04f, 0.04f, 10, true, -1f, Quaternion.Euler(0, 0, 90f));
                b.Sub(1).Cylinder(new Vector3(0, 0.11f, 0), 0.05f, 1.05f, 10);
                return b;
            }, false, Col.None, "DollyCart");
            var camHead = Built("DollyCamera_Head", cart.transform, new Vector3(0, 1.22f, 0), Quaternion.identity, new[] { mat.plastic, mat.lens }, b =>
            {
                b.Sub(0).Box(new Vector3(0, 0.05f, -0.05f), new Vector3(0.18f, 0.2f, 0.4f));
                b.Sub(1).Cylinder(new Vector3(0, 0.05f, 0.15f), 0.06f, 0.2f, 12, true, -1f, Quaternion.Euler(90f, 0, 0));
                b.Sub(0).Box(new Vector3(0.12f, 0.12f, -0.15f), new Vector3(0.06f, 0.1f, 0.12f));
                return b;
            }, false, Col.None, "DollyCameraHead");
            var mover = cart.AddComponent<WaypointMover>();
            mover.waypoints = new[] { wpA, wpB };
            mover.loopMode = WaypointMover.LoopMode.PingPong;
            mover.speed = 0.6f; mover.pauseAtWaypoint = 2f; mover.faceDirection = false;
            mover.lookAtTarget = podiumSpeakerSpot; mover.lookAtPart = camHead.transform;

            // Small filming drone circling above the audience (WaypointMover, loop, faces travel direction).
            var droneGroup = Group("FilmingDrone", gMovers);
            var path = Group("DronePath_Waypoints", droneGroup);
            var wps = new Transform[12];
            for (int i = 0; i < wps.Length; i++)
            {
                float a = i * Mathf.PI * 2f / wps.Length;
                wps[i] = Group($"Waypoint_{i + 1:00}", path);
                wps[i].localPosition = new Vector3(Mathf.Cos(a) * 7.5f, 6.3f + Mathf.Sin(a * 2f) * 0.4f, 10.5f + Mathf.Sin(a) * 4.5f);
            }
            var drone = Built("Drone", droneGroup, wps[0].localPosition, Quaternion.identity, new[] { mat.droneBody, mat.lens, mat.redLight, mat.greenLed }, b =>
            {
                b.Sub(0).Box(Vector3.zero, new Vector3(0.2f, 0.07f, 0.26f));
                foreach (float sx in new[] { -1f, 1f })
                    foreach (float sz in new[] { -1f, 1f })
                    {
                        var arm = new Vector3(sx * 0.17f, 0.01f, sz * 0.17f);
                        b.Sub(0).Box(arm * 0.5f, new Vector3(0.03f, 0.02f, 0.26f), Quaternion.Euler(0, sx * sz * 45f, 0));
                        b.Sub(0).Cylinder(arm, 0.022f, 0.035f, 8);
                        b.Sub(sz > 0 ? 3 : 2).Box(arm + new Vector3(0, -0.015f, 0), new Vector3(0.012f, 0.008f, 0.012f));
                    }
                b.Sub(0).Box(new Vector3(0, -0.06f, 0.08f), new Vector3(0.06f, 0.05f, 0.06f));
                b.Sub(1).Sphere(new Vector3(0, -0.07f, 0.115f), Vector3.one * 0.02f, 8, 5);
                return b;
            }, false, Col.None, "DroneBody");
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                {
                    var rotor = Built($"Rotor_{(sz > 0 ? "F" : "B")}{(sx > 0 ? "R" : "L")}", drone.transform, new Vector3(sx * 0.17f, 0.05f, sz * 0.17f), Quaternion.identity,
                        new[] { mat.rotor }, b => { b.Cylinder(Vector3.zero, 0.1f, 0.004f, 16); return b; }, false, Col.None, "RotorDisc");
                    rotor.AddComponent<Spinner>().degreesPerSecond = 1800f * sx * sz;
                }
            var dm = drone.AddComponent<WaypointMover>();
            dm.waypoints = wps; dm.loopMode = WaypointMover.LoopMode.Loop; dm.speed = 2.0f;
            dm.faceDirection = true; dm.yawOnly = true; dm.turnSpeed = 90f; dm.bobAmplitude = 0.08f; dm.bobFrequency = 0.35f;
            var droneHum = AddAudio("Drone_Hum_3D", drone.transform, Vector3.zero, Clip("drone_hum_loop.wav"), 0.3f, true, true, 1f, 14f);
            droneHum.spread = 30f;
        }

        static void MovingHead(string name, Transform parent, Vector3 pos, float yaw, float tilt, float panRange, float tiltRange)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            root.localPosition = pos;
            root.localRotation = Quaternion.Euler(0, yaw, 0);
            Built("Base", root, Vector3.zero, Quaternion.identity, new[] { mat.plastic }, b =>
            {
                b.Box(new Vector3(0, -0.04f, 0), new Vector3(0.32f, 0.08f, 0.32f)); return b;
            }, false, Col.None, "MH_Base");
            var pan = new GameObject("PanPivot").transform; pan.SetParent(root, false); pan.localPosition = new Vector3(0, -0.09f, 0);
            Built("Yoke", pan, Vector3.zero, Quaternion.identity, new[] { mat.plastic }, b =>
            {
                b.Box(new Vector3(0, -0.02f, 0), new Vector3(0.38f, 0.04f, 0.1f));
                b.Box(new Vector3(-0.17f, -0.17f, 0), new Vector3(0.04f, 0.3f, 0.1f));
                b.Box(new Vector3(0.17f, -0.17f, 0), new Vector3(0.04f, 0.3f, 0.1f));
                return b;
            }, false, Col.None, "MH_Yoke");
            var tiltT = new GameObject("TiltPivot").transform; tiltT.SetParent(pan, false);
            tiltT.localPosition = new Vector3(0, -0.24f, 0); tiltT.localRotation = Quaternion.Euler(tilt, 0, 0);
            Built("Head", tiltT, Vector3.zero, Quaternion.identity, new[] { mat.plastic, mat.fixtureLens }, b =>
            {
                b.Sub(0).Cylinder(new Vector3(0, 0, -0.16f), 0.12f, 0.3f, 14, true, 0.1f, Quaternion.Euler(90f, 0, 0));
                b.Sub(1).Cylinder(new Vector3(0, 0, 0.14f), 0.095f, 0.006f, 14, true, -1f, Quaternion.Euler(90f, 0, 0));
                return b;
            }, false, Col.None, "MH_Head");
            var light = AddLight("Spot", tiltT, LightType.Spot, new Vector3(0, 0, 0.16f), Quaternion.identity, new Color(1f, 0.85f, 0.65f), 70f, 18f, 22f);
            light.innerSpotAngle = 12f;
            const float beamLen = 9f;
            var beam = Built("Beam", tiltT, new Vector3(0, 0, 0.15f), Quaternion.identity, new[] { mat.beamSpot }, b =>
            {
                b.BeamCone(0.09f, Mathf.Tan(11f * Mathf.Deg2Rad) * beamLen, beamLen, 18); return b;
            }, false, Col.None, "MH_BeamCone");
            var mh = root.gameObject.AddComponent<MovingHeadLight>();
            mh.panPivot = pan; mh.tiltPivot = tiltT; mh.spotLight = light; mh.beamRenderer = beam.GetComponent<Renderer>();
            mh.panRange = panRange; mh.tiltRange = tiltRange; mh.speed = 0.1f;
        }

        // ================================================================== 07 audio
        static void BuildAudio()
        {
            var murmurClip = Clip("crowd_murmur_loop.wav");
            var crowd = Group("Crowd", gAudio);
            int n = 1;
            foreach (int row in new[] { 2, 7, 12 })
                foreach (float x in new[] { -5f, 5f })
                    murmurs.Add(AddAudio($"Crowd_Murmur_{n++:00}", crowd, new Vector3(x, RowH(row) + 1.2f, RowZ(row)), murmurClip, 0.55f, true, true, 3f, 30f));

            var muffled = AddAudio("Crowd_Murmur_Muffled_Backstage", gAudio, new Vector3(6f, 2.6f, StageZBack - 0.5f), murmurClip, 0.45f, true, true, 2f, 12f);
            muffled.gameObject.AddComponent<AudioLowPassFilter>().cutoffFrequency = 650f;

            hushSource = AddAudio("Crowd_Hush_OnCue", crowd, new Vector3(0f, 2.5f, 9f), Clip("crowd_hush.wav"), 0.8f, false, false, 4f, 35f);
            applauseSource = AddAudio("Applause_House", crowd, new Vector3(0f, 3f, 10f), Clip("applause.wav"), 0.9f, false, false, 5f, 40f);

            AddAudio("AC_Hum_CeilingVent", gAudio, new Vector3(0f, CeilingY - 0.1f, 12f), Clip("ac_hum_loop.wav"), 0.18f, true, true, 1.5f, 18f);
            AddAudio("AC_Hum_Backstage", gAudio, new Vector3(6f, 4.5f, -10f), Clip("ac_hum_loop.wav"), 0.12f, true, true, 1f, 8f);
            chimeSource = AddAudio("CueChime_AtCueLight", gAudio, CueLightPos, Clip("cue_chime.wav"), 0.6f, false, false, 1f, 10f);
        }

        // ================================================================== 08 effects
        static void BuildEffects()
        {
            // Animated LED wall (custom shader) with the slide carousel.
            var led = QuadObject("LEDWall_Screen_Animated", gEffects, new Vector3(0f, 5.75f, -6.84f), Vector3.forward, 11.2f, 6.3f, mat.led);
            ledRenderer = led.GetComponent<Renderer>();
            slideScreens.Insert(0, ledRenderer);
            var carousel = led.AddComponent<SlideCarousel>();
            carousel.slides = Slides("Hall");
            carousel.screens = slideScreens.ToArray();
            carousel.secondsPerSlide = 9f;
            OnActivate(s_ClickerGrab, new UnityAction(carousel.Next));
            OnActivate(s_LaserGrab, new UnityAction(s_Laser.Toggle));

            // Light stage haze drifting through the beams (low particle count for Quest 2).
            var haze = new GameObject("StageHaze_Particles");
            haze.transform.SetParent(gEffects, false);
            haze.transform.localPosition = new Vector3(0f, 4.6f, -1.5f);
            var ps = haze.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true; main.prewarm = true; main.duration = 20f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(18f, 26f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(3f, 6f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.85f, 0.85f, 0.9f, 0.04f);
            main.maxParticles = 50;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 2.5f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(22f, 6f, 13f);
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.08f; noise.frequency = 0.15f; noise.quality = ParticleSystemNoiseQuality.Low;
            var pr = haze.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat.haze; pr.renderMode = ParticleSystemRenderMode.Billboard; pr.sortMode = ParticleSystemSortMode.Distance;
            pr.shadowCastingMode = ShadowCastingMode.Off; pr.receiveShadows = false;

            // Dust motes glinting in the window sun shafts.
            var dust = new GameObject("WindowDust_Particles");
            dust.transform.SetParent(gEffects, false);
            dust.transform.localPosition = new Vector3(-7.5f, 5.0f, 11f);
            var dps = dust.AddComponent<ParticleSystem>();
            var dm = dps.main;
            dm.loop = true; dm.prewarm = true; dm.duration = 15f;
            dm.startLifetime = new ParticleSystem.MinMaxCurve(12f, 20f);
            dm.startSpeed = new ParticleSystem.MinMaxCurve(0.01f, 0.04f);
            dm.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.035f);
            dm.startColor = new Color(1f, 0.88f, 0.65f, 0.7f);
            dm.maxParticles = 80;
            dm.simulationSpace = ParticleSystemSimulationSpace.World;
            var dem = dps.emission; dem.rateOverTime = 5f;
            var dsh = dps.shape; dsh.shapeType = ParticleSystemShapeType.Box; dsh.scale = new Vector3(10f, 6f, 20f);
            var dcol = dps.colorOverLifetime; dcol.enabled = true; dcol.color = g;
            var dn = dps.noise; dn.enabled = true; dn.strength = 0.05f; dn.frequency = 0.3f; dn.quality = ParticleSystemNoiseQuality.Low;
            var dpr = dust.GetComponent<ParticleSystemRenderer>();
            dpr.sharedMaterial = mat.dust; dpr.shadowCastingMode = ShadowCastingMode.Off; dpr.receiveShadows = false;

            // Soft sun shafts through each west window (additive, no real-time shadows needed).
            var shafts = Group("WindowSunShafts", gEffects);
            float len = (WindowY1 - 0.8f) / -SunDir.y;
            for (int i = 0; i < WindowZ.Length; i++)
            {
                float z0 = WindowZ[i] - WindowW / 2 + 0.1f, z1 = WindowZ[i] + WindowW / 2 - 0.1f;
                Built($"SunShaft_Window_{i + 1:00}", shafts, Vector3.zero, Quaternion.identity, new[] { mat.beamSun }, b =>
                {
                    float x = -HallHalfW;
                    var A = new Vector3(x, WindowY1, z0); var B = new Vector3(x, WindowY1, z1);
                    var C = new Vector3(x, WindowY0, z1); var D = new Vector3(x, WindowY0, z0);
                    var o = SunDir * len;
                    Vector2 u0 = new Vector2(0, 0), u1 = new Vector2(0, 1), u2 = new Vector2(1, 1), u3 = new Vector2(1, 0);
                    b.RawQuad(A, A + o, B + o, B, u0, u1, u2, u3);   // top
                    b.RawQuad(D, D + o, C + o, C, u0, u1, u2, u3);   // bottom
                    b.RawQuad(A, A + o, D + o, D, u0, u1, u2, u3);   // side
                    b.RawQuad(B, B + o, C + o, C, u0, u1, u2, u3);   // side
                    return b;
                }, true, Col.None, $"SunShaft_{i}");
            }

            RenderSettings.skybox = Custom("M_Skybox_ProceduralSunset", "Skybox/Procedural", m =>
            {
                m.SetFloat("_SunDisk", 2f); m.SetFloat("_SunSize", 0.045f); m.SetFloat("_SunSizeConvergence", 4f);
                m.SetFloat("_AtmosphereThickness", 1.4f); m.SetColor("_SkyTint", new Color(0.55f, 0.5f, 0.6f));
                m.SetColor("_GroundColor", new Color(0.3f, 0.27f, 0.26f)); m.SetFloat("_Exposure", 1.2f);
            });
            RenderSettings.sun = s_Sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.26f, 0.25f, 0.29f);
            RenderSettings.ambientEquatorColor = new Color(0.2f, 0.17f, 0.15f);
            RenderSettings.ambientGroundColor = new Color(0.09f, 0.08f, 0.08f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 70f;
            RenderSettings.fogEndDistance = 450f;
            RenderSettings.fogColor = new Color(0.72f, 0.6f, 0.55f);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 0.35f;
        }

        // ================================================================== lighting cue + cue light wiring
        static void BuildLightingCue()
        {
            var go = new GameObject("LightingCue_PodiumArrival");
            go.transform.SetParent(gLighting, false);
            var cue = go.AddComponent<LightingCue>();
            cue.triggerPoint = podiumSpeakerSpot;
            cue.houseLights = houseLights.ToArray();
            cue.stageLights = stageLights.ToArray();
            cue.crowdMurmur = murmurs.ToArray();
            cue.hushSource = hushSource;
            cue.applauseSource = applauseSource;

            var cueBox = gContextual.Find("Backstage/CueLight_Box");
            if (cueBox)
            {
                var cl = cueBox.GetComponent<CueLight>();
                cl.lamp = cueLamp;
                cl.chime = chimeSource;
            }
        }

        // ================================================================== XR start
        static void BuildXRStart()
        {
            gXR.localPosition = StartPos;
            var door = new Vector3(DoorX, StageH, StageZBack);
            gXR.localRotation = Quaternion.Euler(0, Quaternion.LookRotation(door - StartPos).eulerAngles.y, 0);
            var rig = CopyXRSetup(gXR);
            if (rig == null)
            {
                var cam = new GameObject("DesktopFlyCamera");
                cam.transform.SetParent(gXR, false);
                cam.transform.localPosition = new Vector3(0, 1.65f, 0);
                cam.AddComponent<Camera>();
                cam.tag = "MainCamera";
                Log.AppendLine("No XR rig found: added a plain camera at the start point.");
            }
        }
    }
}
