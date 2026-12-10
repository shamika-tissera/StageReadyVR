using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// The speaker's own slides, shown on every SlideCarousel screen (LED wall, board room screen, monitors).
    /// Put ONE of these in the Slides folder:
    ///   * a PowerPoint file (.pptx) - drawn inside the app, no Office needed (the newest .pptx is used), or
    ///   * slide images (.png / .jpg), shown in file-name order (Slide1, Slide2 ... Slide10 sort correctly).
    /// Folder:
    ///   Quest:   Android/data/&lt;package&gt;/files/Slides  (Unity: Stage Ready > Slides > Send to Quest (USB))
    ///   Windows: Documents\StageReady\Slides           (Unity: Stage Ready > Slides > Add Slides for PC Play Mode)
    /// With nothing there, the built-in sample slides play. Menu "Reload my slides" re-reads the folder.
    /// </summary>
    public static class SlideLibrary
    {
        /// <summary>Width of a rendered / loaded slide in pixels (keeps memory low on Quest 2).</summary>
        public const int SlideWidth = 1600;
        static readonly string[] s_ImageExt = { ".png", ".jpg", ".jpeg" };

        static Texture2D[] s_Slides = Array.Empty<Texture2D>();
        static bool s_Started;

        /// <summary>Raised when a new set of slides is ready (screens swap to it).</summary>
        public static event Action Changed;
        /// <summary>Raised whenever Status changes (menu text).</summary>
        public static event Action StatusChanged;

        public static string Status { get; private set; } = "";
        public static string Source { get; private set; } = "";
        public static bool Busy { get; private set; }

        public static string Folder
        {
            get
            {
                if (Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer)
                    return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "StageReady", "Slides");
                return Path.Combine(Application.persistentDataPath, "Slides");
            }
        }

        /// <summary>The current custom slides (empty = use the samples). Starts loading on first use.</summary>
        public static Texture2D[] Slides
        {
            get { EnsureLoaded(); return s_Slides; }
        }

        public static bool HasCustom => s_Slides.Length > 0;

        /// <summary>Slide titles and text of your .pptx (empty for image slides and the samples). Used for questions.</summary>
        public static string[] Titles { get; private set; } = Array.Empty<string>();
        public static string[] Texts { get; private set; } = Array.Empty<string>();

        public static void EnsureLoaded()
        {
            if (s_Started) return;
            s_Started = true;
            Reload();
        }

        /// <summary>Re-reads the Slides folder in the background (a .pptx is drawn one slide per frame).</summary>
        public static void Reload()
        {
            s_Started = true;
            if (Busy || !Application.isPlaying) return;
            SlideLibraryRunner.Run(LoadRoutine());
        }

        static void SetStatus(string s)
        {
            Status = s;
            StatusChanged?.Invoke();
        }

        static IEnumerator LoadRoutine()
        {
            Busy = true;
            var list = new List<Texture2D>();
            string source = "";
            string error = null;
            try
            {
                Directory.CreateDirectory(Folder);
                WriteReadme();
            }
            catch (Exception e) { error = "Could not open the Slides folder: " + e.Message; }

            string[] files = Array.Empty<string>();
            if (error == null)
            {
                try { files = Directory.GetFiles(Folder); }
                catch (Exception e) { error = e.Message; }
            }

            var pptx = files.Where(f => Path.GetExtension(f).Equals(".pptx", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(f).StartsWith("~$"))
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            bool deckBlank = false;
            if (error == null && pptx != null)
            {
                source = Path.GetFileName(pptx);
                SetStatus($"Opening {source}...");
                yield return null;
                yield return PptxRenderer.Render(pptx, SlideWidth,
                    (i, n) => SetStatus($"Preparing {source}: slide {i + 1} of {n}"),
                    (slides, err) => { list = slides; error = err; });
                // every slide came out blank: this device could not draw the deck. Black screens are worse than
                // anything else, so drop them and use slide images from the folder (or the samples) instead.
                deckBlank = list.Count > 0 && PptxRenderer.LastBlankCount >= list.Count;
                if (!deckBlank && list.Count > 0) s_BlankRetries = 0;
                if (deckBlank)
                {
                    foreach (var t in list) if (t) UnityEngine.Object.Destroy(t);
                    list = new List<Texture2D>();
                    error = $"{source} could not be drawn on this device. Export the slides as PNG images (PowerPoint: File > Export > PNG) into the Slides folder.";
                    Debug.LogWarning("[StageReady] " + error);
                    pptx = null;   // titles / texts no longer match
                    source = "";
                }
            }
            if (list.Count == 0)
            {
                var images = files.Where(f => s_ImageExt.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .OrderBy(f => NaturalKey(Path.GetFileNameWithoutExtension(f)), StringComparer.OrdinalIgnoreCase).ToList();
                for (int i = 0; i < images.Count; i++)
                {
                    SetStatus($"Loading slide {i + 1} of {images.Count}");
                    Texture2D tex = null;
                    try { tex = LoadImage(images[i]); }
                    catch (Exception e) { Debug.LogWarning($"[StageReady] {Path.GetFileName(images[i])}: {e.Message}"); }
                    if (tex) list.Add(tex);
                    yield return null;
                }
                if (images.Count > 0) source = $"{images.Count} image(s)";
            }

            var old = s_Slides;
            s_Slides = list.ToArray();
            bool fromPptx = pptx != null && error == null && PptxRenderer.LastTitles.Count == s_Slides.Length;
            Titles = fromPptx ? PptxRenderer.LastTitles.ToArray() : Array.Empty<string>();
            Texts = fromPptx ? PptxRenderer.LastTexts.ToArray() : Array.Empty<string>();
            Source = source;
            Busy = false;
            Changed?.Invoke();
            foreach (var t in old) if (t && !s_Slides.Contains(t)) UnityEngine.Object.Destroy(t);

            if (error != null && s_Slides.Length == 0) SetStatus(error);
            else if (s_Slides.Length > 0) SetStatus($"{s_Slides.Length} slides from {source}");
            else SetStatus("Sample slides. Add your .pptx (or PNG/JPG slides) to the Slides folder.");
            Debug.Log($"[StageReady] Slides folder: {Folder} - {Status}");

            // the deck came out blank: right at app start the headset's renderer may not be ready yet, so try the
            // whole deck again a little later (twice at most) before settling for the fallback
            if (deckBlank && s_BlankRetries < 2)
            {
                s_BlankRetries++;
                SlideLibraryRunner.Run(ReloadLater(3f));
            }
        }

        static int s_BlankRetries;

        static IEnumerator ReloadLater(float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            Reload();
        }

        static void WriteReadme()
        {
            string readme = Path.Combine(Folder, "README.txt");
            if (File.Exists(readme)) return;
            File.WriteAllText(readme,
                "Stage Ready - your slides\r\n\r\n" +
                "Put your PowerPoint file (.pptx) here. Stage Ready draws the slides itself (charts and SmartArt are not drawn).\r\n" +
                "Or put slide images here instead (PowerPoint: File > Export > PNG, All slides); they show in file-name order.\r\n" +
                "If both are here, the newest .pptx wins. Then choose 'Reload my slides' in the menu.\r\n");
        }

        static string NaturalKey(string name) => Regex.Replace(name, @"\d+", m => m.Value.PadLeft(10, '0'));

        static Texture2D LoadImage(string path)
        {
            var src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!src.LoadImage(File.ReadAllBytes(path)))
            {
                UnityEngine.Object.Destroy(src);
                return null;
            }
            int w = src.width, h = src.height;
            float scale = Mathf.Min(1f, (float)SlideWidth / w);
            int tw = Mathf.Max(1, Mathf.RoundToInt(w * scale)), th = Mathf.Max(1, Mathf.RoundToInt(h * scale));
            var rt = RenderTexture.GetTemporary(tw, th, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(src, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(tw, th, TextureFormat.RGB24, true) { name = Path.GetFileNameWithoutExtension(path) };
            tex.ReadPixels(new Rect(0, 0, tw, th), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.Destroy(src);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.anisoLevel = 4;
            tex.Apply(true, true);
            return tex;
        }
    }
}
