// Stage Ready - Conference Hall: photographic pass (scanned props, HDRI sky, baked GI, probes, post-processing).
using UnityEngine;
using static StageReady.EditorTools.SRKit;

namespace StageReady.EditorTools
{
    public static partial class ConferenceHallBuilder
    {
        /// <summary>Build, bake the lighting, save and render the check shots (bridge entry point).</summary>
        public static string BuildBakeCapture()
        {
            string log = Build();
            log += SRLook.BakeOpenScene() + "\n";
            log += SRScreenshots.CaptureHall();
            return log;
        }

        static void BuildRealism()
        {
            // ---- extra scanned props (Poly Haven, CC0)
            var bsF = gFundamental.Find("Backstage_Furniture") ?? Group("Backstage_Furniture", gFundamental);
            if (SRProps.Has("modern_arm_chair_01"))
            {
                SRProps.Place("modern_arm_chair_01", "GreenRoom_Armchair_L", bsF, new Vector3(4.1f, StageH, -11.45f), 15f);
                SRProps.Place("modern_arm_chair_01", "GreenRoom_Armchair_R", bsF, new Vector3(6.5f, StageH, -11.45f), -15f);
            }
            GameObject coffee = null;
            if (SRProps.Has("modern_coffee_table_01"))
                coffee = SRProps.Place("modern_coffee_table_01", "GreenRoom_CoffeeTable", bsF, new Vector3(5.3f, StageH, -11.6f), 0f);
            if (SRProps.Has("potted_plant_04"))
            {
                // decorations stand on the real top surface of their furniture
                var gs = SRProps.Place("potted_plant_04", "GreenRoom_Succulent", bsF, new Vector3(5.0f, StageH + 0.39f, -11.6f), 30f, 0f, true, false);
                if (coffee) SRProps.SitOn(gs, coffee);
                var ms = SRProps.Place("potted_plant_04", "Makeup_Succulent", bsF, new Vector3(-0.95f, StageH + 0.85f, -10.2f), 0f, 0f, true, false);
                var counter = SRProps.FindDeep(root, "Makeup_Counter");
                if (counter) SRProps.SitOn(ms, counter.gameObject);
            }
            if (SRProps.Has("steel_frame_shelves_01"))
                SRProps.Place("steel_frame_shelves_01", "Backstage_Shelving", bsF, new Vector3(2.75f, StageH, -11.7f), 0f);
            if (SRProps.Has("clipboard"))
            {
                var cb = SRProps.Place("clipboard", "StageManager_Clipboard", bsF, new Vector3(PropsTablePos.x + 0.02f, PropsTableTop, PropsTablePos.z - 0.04f), 12f, 0f, true, false);
                var pt = SRProps.FindDeep(root, "PropsTable");
                if (pt) SRProps.SitOn(cb, pt.gameObject);
            }
            if (SRProps.Has("wall_clock_off")) // clock model textures do not map cleanly; left out
            {
                var clock = SRProps.Place("wall_clock", "Backstage_WallClock", bsF, new Vector3(7.6f, StageH + 2.25f, StageZBack - 0.19f), 180f, 0f, true, false);
                if (clock) clock.transform.position = new Vector3(7.6f, 3.35f, StageZBack - 0.2f);
            }

            // ---- architectural rhythm: walnut pilasters between the east wall's acoustic panels
            var east = gContextual.Find("Shell/Wall_East");
            if (east)
                foreach (float pz in new[] { 6.2f, 10.2f, 14.2f, 18.2f })
                    BoxMinMax($"Pilaster_East_{pz:0}", east, new Vector3(HallHalfW - 0.12f, 2.46f, pz - 0.2f), new Vector3(HallHalfW, CeilingY, pz + 0.2f), mat.woodPanel, 1.2f, true, Col.None);

            // ---- sky, light modes, probes, reflections, post-processing, lightmap settings
            SRLook.HdriSky("the_sky_is_on_fire_2k", 1.1f, 250f, Color.white);
            RenderSettings.sun = s_Sun;
            Log.AppendLine(SRLook.ClassifyLights(root, 0.75f));
            Log.AppendLine(SRLook.PrepareGI(root, outdoorLayer));

            var probes = Group("LightProbes", gLighting);
            int n = 0;
            n += SRLook.LightProbeGrid(probes, "Probes_Audience", new Bounds(new Vector3(0f, 4.5f, 10.5f), new Vector3(25f, 9f, 22f)), new Vector3(2.5f, 0f, 2.2f), new[] { 0.6f, 1.4f, 2.6f, 5f, 7.5f }, 0f, FloorAt);
            n += SRLook.LightProbeGrid(probes, "Probes_Stage", new Bounds(new Vector3(0f, 4.5f, -3.5f), new Vector3(22f, 9f, 6.6f)), new Vector3(2.2f, 0f, 1.6f), new[] { 0.5f, 1.5f, 3f, 5.5f }, 0f, FloorAt);
            n += SRLook.LightProbeGrid(probes, "Probes_Backstage", new Bounds(new Vector3(5.8f, 3f, -9.6f), new Vector3(14f, 3.6f, 4.4f)), new Vector3(1.6f, 0f, 1.4f), new[] { 0.5f, 1.5f, 2.8f }, 0f, FloorAt);
            n += SRLook.LightProbeGrid(probes, "Probes_BackPlatform", new Bounds(new Vector3(0f, 2.5f, 21f), new Vector3(25f, 4f, 1.6f)), new Vector3(2.5f, 0f, 1.5f), new[] { 0.6f, 1.6f, 3f }, 0f, FloorAt);
            Log.AppendLine($"Light probes: {n}");

            var refl = Group("ReflectionProbes", gLighting);
            SRLook.ReflectionProbe(refl, "Reflection_Auditorium", new Vector3(0f, 4.5f, 8f), new Vector3(26.4f, 9.2f, 28.4f), 1);
            SRLook.ReflectionProbe(refl, "Reflection_Stage", new Vector3(0f, 4.5f, -3.5f), new Vector3(26.4f, 9.2f, 7.4f), 2);
            SRLook.ReflectionProbe(refl, "Reflection_Backstage", new Vector3(5.8f, StageH + 1.75f, -9.6f), new Vector3(14.8f, 3.6f, 5f), 3);

            var profile = SRLook.PostProfile("ConferenceHall", 0.15f, 14f, 6f, 4f, 0.4f, 0.18f);
            SRLook.GlobalVolume(gEffects, profile);
            Log.AppendLine($"Post-processing on {SRLook.EnableCameraPost(gXR)} camera(s).");
            SRLook.LightingSettingsFor("ConferenceHall", 7f, 2048, 192);
        }

        /// <summary>Lowest walkable surface under a point (floor, stage deck, raked rows).</summary>
        static float FloorAt(Vector3 p)
        {
            float best = float.MaxValue;
            foreach (var h in Physics.RaycastAll(new Vector3(p.x, 8.6f, p.z), Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore))
                best = Mathf.Min(best, h.point.y);
            return best == float.MaxValue ? 0f : best;
        }
    }
}
