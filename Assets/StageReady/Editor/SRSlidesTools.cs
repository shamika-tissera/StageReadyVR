// Stage Ready - getting your slides into the app.
//   Stage Ready > Slides > Send to Quest (USB)...        copies a .pptx (or slide images) to the headset over USB (adb)
//   Stage Ready > Slides > Add Slides for PC Play Mode... copies them to Documents\StageReady\Slides
//   Stage Ready > Slides > Open PC Slides Folder
//   Stage Ready > Slides > Preview PowerPoint Render...   draws a .pptx here and saves the slide PNGs, to check the look
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace StageReady.EditorTools
{
    public static class SRSlidesTools
    {
        static string PcFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "StageReady", "Slides");
        // the headset app is built as com.stageready.app (SRBuildApk.BuildDemo)
        static string QuestFolder => "/sdcard/Android/data/com.stageready.app/files/Slides";
        static readonly string[] Filter = { "PowerPoint or slide images", "pptx,png,jpg,jpeg" };

        // ------------------------------------------------------------------ PC
        [MenuItem("Stage Ready/Slides/Open PC Slides Folder", priority = 140)]
        static void OpenPcFolder()
        {
            Directory.CreateDirectory(PcFolder);
            EditorUtility.RevealInFinder(PcFolder + Path.DirectorySeparatorChar);
        }

        [MenuItem("Stage Ready/Slides/Add Slides for PC Play Mode...", priority = 141)]
        static void AddForPc()
        {
            string file = EditorUtility.OpenFilePanelWithFilters("Choose your PowerPoint (.pptx) or a slide image", "", Filter);
            if (string.IsNullOrEmpty(file)) return;
            Debug.Log(CopyToPc(file));
        }

        public static string CopyToPc(string file)
        {
            Directory.CreateDirectory(PcFolder);
            var files = SlideSet(file);
            ClearSlides(PcFolder);
            foreach (var f in files)
            {
                string dst = Path.Combine(PcFolder, Path.GetFileName(f));
                File.Copy(f, dst, true);
                File.SetLastWriteTime(dst, DateTime.Now);
            }
            return $"Copied {files.Length} file(s) to {PcFolder}. In Play mode open the menu and choose 'Reload my slides'.";
        }

        // ------------------------------------------------------------------ Quest (adb over USB)
        [MenuItem("Stage Ready/Slides/Send to Quest (USB)...", priority = 142)]
        static void SendToQuest()
        {
            string file = EditorUtility.OpenFilePanelWithFilters("Choose your PowerPoint (.pptx) or a slide image", "", Filter);
            if (string.IsNullOrEmpty(file)) return;
            string result = PushToQuest(file);
            EditorUtility.DisplayDialog("Stage Ready - slides", result, "OK");
        }

        public static string PushToQuest(string file)
        {
            string adb = FindAdb();
            if (adb == null) return "Could not find adb. Install Android build support in Unity Hub or Meta Quest Developer Hub.";
            var (code, devices) = Run(adb, "devices");
            var lines = devices.Split('\n').Skip(1).Where(l => l.Contains("\tdevice")).ToList();
            if (lines.Count == 0)
                return "No headset found. Connect the Quest with USB, put it on and allow USB debugging, then try again.\n\n" + devices.Trim();
            var files = SlideSet(file);
            var sb = new StringBuilder();
            Run(adb, $"shell mkdir -p \"{QuestFolder}\"");
            Run(adb, $"shell \"rm -f '{QuestFolder}'/*.pptx '{QuestFolder}'/*.png '{QuestFolder}'/*.jpg '{QuestFolder}'/*.jpeg\"");
            foreach (var f in files)
            {
                var (c, outp) = Run(adb, $"push \"{f}\" \"{QuestFolder}/\"");
                sb.AppendLine((c == 0 ? "Sent " : "FAILED ") + Path.GetFileName(f) + (c == 0 ? "" : ": " + outp.Trim()));
            }
            sb.AppendLine();
            sb.AppendLine($"Headset folder: {QuestFolder}");
            sb.AppendLine("In the headset: open the menu and choose 'Reload my slides' (or restart Stage Ready).");
            return sb.ToString();
        }

        static string FindAdb()
        {
            var candidates = new System.Collections.Generic.List<string>();
            try
            {
                var t = Type.GetType("UnityEditor.Android.AndroidExternalToolsSettings, UnityEditor.Android.Extensions");
                var sdk = t?.GetProperty("sdkRootPath")?.GetValue(null) as string;
                if (!string.IsNullOrEmpty(sdk)) candidates.Add(Path.Combine(sdk, "platform-tools", "adb.exe"));
            }
            catch { }
            candidates.Add(Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer", "SDK", "platform-tools", "adb.exe"));
            candidates.Add(@"C:\Program Files\Meta Quest Developer Hub\resources\bin\adb.exe");
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", "adb.exe"));
            return candidates.FirstOrDefault(File.Exists);
        }

        static (int, string) Run(string exe, string args)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            using (var p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit(60000);
                return (p.HasExited ? p.ExitCode : -1, o);
            }
        }

        /// <summary>A .pptx goes alone; an image brings all images from its folder (the whole exported deck).</summary>
        static string[] SlideSet(string file)
        {
            if (Path.GetExtension(file).Equals(".pptx", StringComparison.OrdinalIgnoreCase)) return new[] { file };
            string dir = Path.GetDirectoryName(file);
            return Directory.GetFiles(dir).Where(f => new[] { ".png", ".jpg", ".jpeg" }.Contains(Path.GetExtension(f).ToLowerInvariant())).ToArray();
        }

        static void ClearSlides(string folder)
        {
            foreach (var f in Directory.GetFiles(folder))
                if (new[] { ".pptx", ".png", ".jpg", ".jpeg" }.Contains(Path.GetExtension(f).ToLowerInvariant())) File.Delete(f);
        }

        // ------------------------------------------------------------------ preview
        [MenuItem("Stage Ready/Slides/Preview PowerPoint Render...", priority = 160)]
        static void PreviewMenu()
        {
            string file = EditorUtility.OpenFilePanel("Choose a PowerPoint file", "", "pptx");
            if (string.IsNullOrEmpty(file)) return;
            string outDir = Preview(file);
            EditorUtility.RevealInFinder(outDir + Path.DirectorySeparatorChar);
        }

        /// <summary>Bridge: renders "&lt;project&gt;/Claude outputs/test.pptx" to PNGs in "&lt;project&gt;/Claude outputs/pptx_preview".</summary>
        public static string PreviewTestDeck() => "Saved to " + Preview(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Claude outputs", "test.pptx"));

        /// <summary>Bridge: puts the sample deck into the PC Slides folder (for a Play mode test).</summary>
        public static string CopyTestDeckToPc() => CopyToPc(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Claude outputs", "test.pptx"));

        public static string Preview(string pptx)
        {
            string outDir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Claude outputs", "pptx_preview");
            Directory.CreateDirectory(outDir);
            foreach (var f in Directory.GetFiles(outDir, "*.png")) File.Delete(f);
            PptxRenderer.KeepReadable = true;
            string error = null;
            System.Collections.Generic.List<Texture2D> slides = null;
            try
            {
                Drain(PptxRenderer.Render(pptx, 1600, null, (s, e) => { slides = s; error = e; }));
                for (int i = 0; i < slides.Count; i++)
                {
                    File.WriteAllBytes(Path.Combine(outDir, $"slide_{i + 1:00}.png"), slides[i].EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(slides[i]);
                }
            }
            finally { PptxRenderer.KeepReadable = false; }
            Debug.Log($"[StageReady] Preview: {slides?.Count ?? 0} slides -> {outDir}" + (error != null ? " (" + error + ")" : ""));
            return outDir + (error != null ? "  " + error : "");
        }

        static void Drain(IEnumerator e)
        {
            while (e.MoveNext())
                if (e.Current is IEnumerator inner) Drain(inner);
        }
    }
}
