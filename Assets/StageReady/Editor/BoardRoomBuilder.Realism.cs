// Stage Ready - Board Room: photographic pass (scanned props, artwork, skirting, HDRI sky, baked GI, probes, post).
using UnityEngine;
using static StageReady.EditorTools.SRKit;

namespace StageReady.EditorTools
{
    public static partial class BoardRoomBuilder
    {
        public static string BuildBakeCapture()
        {
            string log = Build();
            log += SRLook.BakeOpenScene() + "\n";
            log += SRScreenshots.CaptureBoardRoom();
            return log;
        }

        static void BuildRealism()
        {
            var shell = gContextual.Find("Shell");
            // ---- skirting boards (painted MDF) along the plain walls
            var skirtMat = Lit("M_BR_Skirting", new Color(0.86f, 0.85f, 0.83f), 0.45f);
            var sk = Group("Skirting", shell);
            float dz0 = DoorZ - DoorW / 2f - 0.06f, dz1 = DoorZ + DoorW / 2f + 0.06f;
            BoxMinMax("Skirting_Left_A", sk, new Vector3(-HalfW, 0f, -HalfL), new Vector3(-HalfW + 0.015f, 0.1f, dz0), skirtMat, 1f, true, Col.None);
            BoxMinMax("Skirting_Left_B", sk, new Vector3(-HalfW, 0f, dz1), new Vector3(-HalfW + 0.015f, 0.1f, HalfL - 0.12f), skirtMat, 1f, true, Col.None);
            BoxMinMax("Skirting_Right", sk, new Vector3(HalfW - 0.015f, 0f, -HalfL), new Vector3(HalfW, 0.1f, HalfL - 0.12f), skirtMat, 1f, true, Col.None);

            // ---- artwork: generated abstract canvases in thin dark frames
            for (int i = 0; i < 2; i++)
            {
                var art = shell.Find($"Artwork_{i + 1}");
                var r = art ? art.GetComponent<Renderer>() : null;
                if (r) r.sharedMaterial = Lit($"M_BR_ArtCanvas_{i + 1}", Color.white, 0.15f, 0f, Tex($"T_Art_{i + 1}.jpg"));
            }
            var corridorArt = gContextual.Find("Corridor/Corridor_Artwork");
            if (corridorArt) corridorArt.GetComponent<Renderer>().sharedMaterial = Lit("M_BR_ArtCanvas_3", Color.white, 0.15f, 0f, Tex("T_Art_3.jpg"));

            // ---- scanned props (Poly Haven, CC0)
            var props = Group("Scanned_Props", gFundamental);
            if (SRProps.Has("modern_wooden_cabinet"))
            {
                var credenza = SRProps.Place("modern_wooden_cabinet", "Credenza_LeftWall", props, new Vector3(-HalfW + 0.28f, 0f, 1.35f), 90f, 0.7f);
                // decorations stand on the credenza's real top surface (not sunk into it)
                if (SRProps.Has("ceramic_vase_03"))
                    SRProps.SitOn(SRProps.Place("ceramic_vase_03", "Credenza_Vase", props, new Vector3(-HalfW + 0.28f, 0.7f, 1.95f), 20f, 0.36f, true, false), credenza);
                if (SRProps.Has("potted_plant_04"))
                    SRProps.SitOn(SRProps.Place("potted_plant_04", "Credenza_Succulent", props, new Vector3(-HalfW + 0.28f, 0.7f, 0.8f), 0f, 0.24f, true, false), credenza);
            }
            if (SRProps.Has("wall_clock_off")) // clock model textures do not map cleanly; left out
            {
                var clock = SRProps.Place("wall_clock", "WallClock", props, new Vector3(HalfW - 0.04f, 2.2f, -2.4f), -90f, 0f, true, false);
                if (clock) clock.transform.position = new Vector3(HalfW - 0.035f, 2.3f, -2.4f);
            }
            if (SRProps.Has("stationery_supplies"))
            {
                var tableGo = SRProps.FindDeep(root, "BoardTable")?.gameObject;
                var st = SRProps.Place("stationery_supplies", "Table_Stationery", props, new Vector3(0.05f, TableTop, 0.9f), 75f, 0f, false, false);
                SRProps.SitOn(st, tableGo);
                Log.AppendLine($"Stationery: {SRProps.SitOnParts(st, tableGo)} loose pieces settled onto the table");
                SRKit.MakeStatic(st);
            }

            // ---- sky, light modes, probes, reflections, post-processing, lightmap settings
            SRLook.HdriSky("canary_wharf_2k", 1.0f, 120f, Color.white);
            RenderSettings.sun = gLighting.Find("Sun_Directional")?.GetComponent<Light>();
            Log.AppendLine(SRLook.ClassifyLights(root, 0.5f));
            Log.AppendLine(SRLook.PrepareGI(root, outdoorLayer));

            var probes = Group("LightProbes", gLighting);
            int n = SRLook.LightProbeGrid(probes, "Probes_Room", new Bounds(new Vector3(0f, 1.5f, 0f), new Vector3(5.6f, 3f, 8.6f)), new Vector3(0.8f, 0f, 0.95f), new[] { 0.35f, 1.0f, 1.6f, 2.5f });
            n += SRLook.LightProbeGrid(probes, "Probes_Corridor", new Bounds(new Vector3(-5.3f, 1.35f, DoorZ), new Vector3(4.2f, 2.6f, 1.5f)), new Vector3(0.9f, 0f, 0.7f), new[] { 0.4f, 1.3f, 2.3f });
            Log.AppendLine($"Light probes: {n}");

            var refl = Group("ReflectionProbes", gLighting);
            SRLook.ReflectionProbe(refl, "Reflection_Room", new Vector3(0f, CeilY / 2f, 0f), new Vector3(2 * HalfW + 0.1f, CeilY + 0.1f, 2 * HalfL + 0.1f), 2);
            SRLook.ReflectionProbe(refl, "Reflection_Corridor", new Vector3(-5.35f, 1.35f, DoorZ), new Vector3(4.5f, 2.75f, 1.85f), 1);

            var profile = SRLook.PostProfile("BoardRoom", -0.35f, 12f, 4f, 1f, 0.3f, 0.16f);
            SRLook.GlobalVolume(gEffects, profile);
            Log.AppendLine($"Post-processing on {SRLook.EnableCameraPost(gXR)} camera(s).");
            SRLook.LightingSettingsFor("BoardRoom", 18f, 2048, 256);
        }
    }
}
