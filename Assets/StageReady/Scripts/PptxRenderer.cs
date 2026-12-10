using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace StageReady
{
    /// <summary>
    /// Renders a PowerPoint (.pptx) file to slide images inside the app (Quest or PC, no Office needed).
    /// Supported: slide size, backgrounds (colour / picture / gradient as its first colour), layout and
    /// master decorations, text boxes and placeholders (size, bold, italic, underline, colour, alignment,
    /// bullets and numbering, autofit), pictures (with cropping), rectangles / rounded rectangles / ellipses,
    /// straight lines, groups, rotation and tables. Not supported: charts, SmartArt, video, custom fonts
    /// (a clean sans-serif is used), animations.
    /// </summary>
    public static class PptxRenderer
    {
        static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
        static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
        static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        static readonly XNamespace PR = "http://schemas.openxmlformats.org/package/2006/relationships";
        const int RenderLayer = 31;
        /// <summary>Keep the slide textures CPU-readable (editor preview / saving PNGs). Off at runtime to save memory.</summary>
        public static bool KeepReadable;

        /// <summary>Title and other text of each slide from the last Render (same order as the textures).</summary>
        public static readonly List<string> LastTitles = new List<string>();
        public static readonly List<string> LastTexts = new List<string>();
        /// <summary>Mean brightness / contrast of each slide just drawn (0..1), for the self-test.</summary>
        public static readonly List<float> LastLuma = new List<float>(), LastContrast = new List<float>();
        /// <summary>Slides of the last Render that came out blank however they were drawn (a rendering problem on this device).</summary>
        public static int LastBlankCount { get; private set; }
        /// <summary>How the slides were drawn on this device the last time it worked (log / self-test).</summary>
        public static string LastMethod { get; private set; } = "";

        static void ReadText(Part slide)
        {
            string title = null;
            var sb = new StringBuilder();
            foreach (var sp in slide.root.Descendants(P + "sp"))
            {
                var ph = sp.Descendants(P + "ph").FirstOrDefault();
                string type = ph != null ? ((string)ph.Attribute("type") ?? "body") : null;
                var paras = sp.Descendants(A + "p").Select(p => string.Concat(p.Descendants(A + "t").Select(t => t.Value)).Trim()).Where(t => t.Length > 0).ToList();
                if (paras.Count == 0) continue;
                if ((type == "title" || type == "ctrTitle") && title == null) title = string.Join(" ", paras);
                else foreach (var line in paras) sb.AppendLine(line);
            }
            LastTitles.Add(title ?? "");
            LastTexts.Add(sb.ToString());
        }

        /// <summary>Renders every slide; one slide per frame. Calls progress(done, total) and done(textures).</summary>
        public static IEnumerator Render(string path, int width, Action<int, int> progress, Action<List<Texture2D>, string> done)
        {
            var result = new List<Texture2D>();
            LastTitles.Clear(); LastTexts.Clear(); LastLuma.Clear(); LastContrast.Clear();
            LastBlankCount = 0;
            Deck deck = null;
            string error = null;
            try { deck = new Deck(path); }
            catch (Exception e) { error = "Could not open " + Path.GetFileName(path) + ": " + e.Message; }
            if (deck == null) { done(result, error); yield break; }

            int height = Mathf.RoundToInt(width * (float)deck.cy / deck.cx);
            var rig = new RenderRig(width, height);
            try
            {
                for (int i = 0; i < deck.slides.Count; i++)
                {
                    progress?.Invoke(i, deck.slides.Count);
                    Texture2D tex = null;
                    try { tex = rig.Draw(deck, deck.slides[i], i); }
                    catch (Exception e) { Debug.LogWarning($"[StageReady] Slide {i + 1}: {e.Message}"); }
                    if (tex && rig.LastBlank)
                    {
                        // nothing came back from the GPU: at app start the headset's renderer can still be busy
                        // setting up, so give it a few frames and draw this slide once more
                        for (int f = 0; f < 10; f++) yield return null;
                        Texture2D again = null;
                        try { again = rig.Draw(deck, deck.slides[i], i); }
                        catch (Exception e) { Debug.LogWarning($"[StageReady] Slide {i + 1} (retry): {e.Message}"); }
                        if (again) { Kill(tex); tex = again; }
                    }
                    if (tex)
                    {
                        result.Add(tex);
                        LastLuma.Add(rig.LastMean); LastContrast.Add(rig.LastContrast);
                        if (rig.LastBlank) LastBlankCount++;
                        try { ReadText(deck.slides[i]); } catch { LastTitles.Add(""); LastTexts.Add(""); }
                    }
                    yield return null;
                }
            }
            finally
            {
                rig.Dispose();
                deck.Dispose();
            }
            done(result, result.Count == 0 ? "No slides could be drawn from " + Path.GetFileName(path) : null);
        }

        // ================================================================== package model
        class Part
        {
            public string path;
            public XElement root;
            public Dictionary<string, string> rels = new Dictionary<string, string>();   // rId -> part path
        }

        class Deck : IDisposable
        {
            public long cx = 12192000, cy = 6858000;
            public readonly List<Part> slides = new List<Part>();
            readonly ZipArchive m_Zip;
            readonly Dictionary<string, Part> m_Parts = new Dictionary<string, Part>();
            readonly Dictionary<string, Texture2D> m_Images = new Dictionary<string, Texture2D>();

            public Deck(string file)
            {
                m_Zip = new ZipArchive(new MemoryStream(File.ReadAllBytes(file)), ZipArchiveMode.Read);
                var pres = Get("ppt/presentation.xml");
                var sz = pres.root.Element(P + "sldSz");
                if (sz != null) { cx = L(sz, "cx", cx); cy = L(sz, "cy", cy); }
                var list = pres.root.Element(P + "sldIdLst");
                if (list == null) return;
                foreach (var id in list.Elements(P + "sldId"))
                {
                    string rid = (string)id.Attribute(R + "id");
                    if (rid != null && pres.rels.TryGetValue(rid, out var target)) { var s = Get(target); if (s != null) slides.Add(s); }
                }
            }

            public Part Get(string path)
            {
                if (path == null) return null;
                if (m_Parts.TryGetValue(path, out var cached)) return cached;
                var entry = m_Zip.GetEntry(path);
                if (entry == null) { m_Parts[path] = null; return null; }
                var part = new Part { path = path };
                using (var s = entry.Open()) part.root = XDocument.Load(s).Root;
                string dir = Path.GetDirectoryName(path).Replace('\\', '/');
                string relPath = dir + "/_rels/" + Path.GetFileName(path) + ".rels";
                var relEntry = m_Zip.GetEntry(relPath);
                if (relEntry != null)
                {
                    XElement rr;
                    using (var s = relEntry.Open()) rr = XDocument.Load(s).Root;
                    foreach (var rel in rr.Elements(PR + "Relationship"))
                    {
                        if ((string)rel.Attribute("TargetMode") == "External") continue;
                        part.rels[(string)rel.Attribute("Id")] = Resolve(dir, (string)rel.Attribute("Target"));
                    }
                }
                m_Parts[path] = part;
                return part;
            }

            public string RelOfType(Part part, string typeSuffix)
            {
                // the .rels file again, to read the relationship Type
                string dir = Path.GetDirectoryName(part.path).Replace('\\', '/');
                var relEntry = m_Zip.GetEntry(dir + "/_rels/" + Path.GetFileName(part.path) + ".rels");
                if (relEntry == null) return null;
                XElement rr;
                using (var s = relEntry.Open()) rr = XDocument.Load(s).Root;
                var rel = rr.Elements(PR + "Relationship").FirstOrDefault(x => ((string)x.Attribute("Type") ?? "").EndsWith(typeSuffix));
                return rel == null ? null : Resolve(dir, (string)rel.Attribute("Target"));
            }

            public Texture2D Image(string path)
            {
                if (path == null) return null;
                if (m_Images.TryGetValue(path, out var t)) return t;
                Texture2D tex = null;
                var entry = m_Zip.GetEntry(path);
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (entry != null && (ext == ".png" || ext == ".jpg" || ext == ".jpeg"))
                {
                    using (var s = entry.Open())
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                        if (!tex.LoadImage(ms.ToArray())) { Kill(tex); tex = null; }
                        else tex.wrapMode = TextureWrapMode.Clamp;
                    }
                }
                m_Images[path] = tex;
                return tex;
            }

            static string Resolve(string dir, string target)
            {
                if (target.StartsWith("/")) return target.TrimStart('/');
                var parts = new List<string>(dir.Split('/'));
                foreach (var seg in target.Split('/'))
                {
                    if (seg == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
                    else if (seg != "." && seg.Length > 0) parts.Add(seg);
                }
                return string.Join("/", parts);
            }

            public void Dispose()
            {
                foreach (var t in m_Images.Values) if (t) Kill(t);
                m_Images.Clear();
                m_Zip.Dispose();
            }
        }

        // ================================================================== theme / inheritance context for one slide
        class Ctx
        {
            public Deck deck;
            public Part slide, layout, master, theme;
            public Dictionary<string, string> clrMap = new Dictionary<string, string>();
            public Dictionary<string, Color> scheme = new Dictionary<string, Color>();
            public float pxPerEmu;

            public Color Scheme(string name)
            {
                if (clrMap.TryGetValue(name, out var mapped)) name = mapped;
                return scheme.TryGetValue(name, out var c) ? c : Color.black;
            }
        }

        // ================================================================== rendering rig (offscreen UI canvas + camera)
        class RenderRig : IDisposable
        {
            readonly GameObject m_Root;
            readonly Camera m_Cam;
            readonly RectTransform m_Canvas;
            /// <summary>Plain (single-sample) picture of the slide: what is read back to the CPU.</summary>
            readonly RenderTexture m_Plain;
            /// <summary>Multisampled target (smoother edges), resolved into m_Plain before reading. Made on first use.</summary>
            RenderTexture m_Msaa;
            readonly int m_W, m_H;

            /// <summary>Brightness / contrast of the slide just drawn, and whether it came out blank every way it was tried.</summary>
            public float LastMean { get; private set; }
            public float LastContrast { get; private set; }
            public bool LastBlank { get; private set; }

            /// <summary>
            /// Ways to get the slide drawn into a texture. The Quest (Vulkan) gave pure black pictures with the
            /// multisampled render request the PC uses, while a plain Camera.Render into a single-sample texture works
            /// there (the headset test pictures are taken that way). Each slide is checked; a blank result tries the
            /// next way, and the way that worked is used first from then on.
            /// </summary>
            enum Way { Camera, Request, CameraMsaa, RequestMsaa }
            static int s_GoodWay = -1;

            static Way[] Ways => Application.isMobilePlatform
                ? new[] { Way.Camera, Way.Request, Way.CameraMsaa, Way.RequestMsaa }
                : new[] { Way.RequestMsaa, Way.Request, Way.Camera, Way.CameraMsaa };
            static Sprite s_Circle;
            static TMP_FontAsset s_Font;
            static bool s_FontTried;

            /// <summary>A dynamic font with full Unicode coverage (bullets, smart quotes, dashes): Arial on Windows, Roboto on Quest.</summary>
            static TMP_FontAsset SlideFont()
            {
                if (s_FontTried) return s_Font;
                s_FontTried = true;
                foreach (var (family, style) in new[] { ("Arial", "Regular"), ("Segoe UI", "Regular"), ("Roboto", "Regular"), ("Noto Sans", "Regular") })
                {
                    try { s_Font = TMP_FontAsset.CreateFontAsset(family, style, 90); } catch { s_Font = null; }
                    if (s_Font) break;
                }
                if (!s_Font)
                {
                    try
                    {
                        var legacy = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                        if (legacy) s_Font = TMP_FontAsset.CreateFontAsset(legacy);
                    }
                    catch { s_Font = null; }
                }
                if (s_Font)
                {
                    s_Font.hideFlags = HideFlags.DontSave;
                    var def = TMP_Settings.defaultFontAsset;
                    if (def) s_Font.fallbackFontAssetTable = new List<TMP_FontAsset> { def };
                }
                return s_Font;
            }

            public RenderRig(int w, int h)
            {
                m_W = w; m_H = h;
                m_Root = new GameObject("PptxRenderRig") { hideFlags = HideFlags.HideAndDontSave };
                m_Root.transform.position = new Vector3(0, -20000f, 0);
                m_Plain = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "PptxSlide", antiAliasing = 1 };
                m_Plain.Create();
                m_Cam = m_Root.AddComponent<Camera>();
                m_Cam.enabled = false;
                m_Cam.orthographic = true;
                m_Cam.clearFlags = CameraClearFlags.SolidColor;
                m_Cam.backgroundColor = Color.white;
                m_Cam.cullingMask = 1 << RenderLayer;
                m_Cam.nearClipPlane = 0.01f; m_Cam.farClipPlane = 10f;
                m_Cam.allowHDR = false;
                m_Cam.allowMSAA = true;
                // never an XR (stereo) camera: on the headset an XR camera ignores the target texture and the slides came out black
                m_Cam.stereoTargetEye = StereoTargetEyeMask.None;
                var urp = m_Root.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                urp.allowXRRendering = false;
                urp.renderPostProcessing = false;
                urp.renderShadows = false;
                urp.requiresDepthTexture = false;
                urp.requiresColorTexture = false;
                m_Cam.targetTexture = m_Plain;

                var cgo = new GameObject("Canvas", typeof(RectTransform));
                cgo.transform.SetParent(m_Root.transform, false);
                cgo.layer = RenderLayer;
                var canvas = cgo.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = m_Cam;
                canvas.planeDistance = 1f;
                m_Canvas = (RectTransform)cgo.transform;
            }

            public Texture2D Draw(Deck deck, Part slide, int index)
            {
                var ctx = MakeCtx(deck, slide);
                ctx.pxPerEmu = (float)m_W / deck.cx;

                for (int i = m_Canvas.childCount - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(m_Canvas.GetChild(i).gameObject);
                var page = NewRect("Slide", m_Canvas);
                page.anchorMin = page.anchorMax = new Vector2(0, 1);
                page.pivot = new Vector2(0, 1);
                page.anchoredPosition = Vector2.zero;
                page.sizeDelta = new Vector2(m_W, m_H);
                // canvas may be scaled to the camera; size it explicitly to pixels
                m_Canvas.GetComponent<Canvas>().scaleFactor = 1f;

                DrawBackground(ctx, page);
                // decorations from master and layout (non-placeholder shapes), then the slide
                bool showMaster = (string)slide.root.Attribute("showMasterSp") != "0" && (string)ctx.layout?.root.Attribute("showMasterSp") != "0";
                if (showMaster && ctx.master != null) DrawTree(ctx, ctx.master, page, true);
                if (ctx.layout != null) DrawTree(ctx, ctx.layout, page, true);
                DrawTree(ctx, slide, page, false);

                SetLayer(m_Root.transform);
                Canvas.ForceUpdateCanvases();
                foreach (var t in page.GetComponentsInChildren<TMP_Text>(true)) t.ForceMeshUpdate(true, true);
                Canvas.ForceUpdateCanvases();

                var tex = new Texture2D(m_W, m_H, TextureFormat.RGB24, true) { name = $"Slide {index + 1}" };
                var order = Ways.ToList();
                if (s_GoodWay >= 0 && order.Remove((Way)s_GoodWay)) order.Insert(0, (Way)s_GoodWay);
                LastBlank = true; LastMean = 0f; LastContrast = 0f;
                string used = "none";
                foreach (var way in order)
                {
                    try
                    {
                        if (!RenderWith(way)) continue;
                        ReadBack(tex);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[StageReady] Slide {index + 1}: drawing with {way} failed: {e.Message}");
                        continue;
                    }
                    used = way.ToString();
                    // health check: a picture that is one flat colour of nothing (black, or the magenta the target was
                    // cleared to) means the GPU never drew into it - a rendering problem, not the slide's design
                    bool blank = Measure(tex, out float mean, out float contrast);
                    LastMean = mean; LastContrast = contrast;
                    if (!blank) { LastBlank = false; s_GoodWay = (int)way; LastMethod = used; break; }
                    Debug.LogWarning($"[StageReady] Slide {index + 1}: drawing with {way} gave a blank picture on {SystemInfo.graphicsDeviceType}; trying another way");
                }
                Debug.Log($"[StageReady] Slide {index + 1} rendered {m_W}x{m_H}: mean brightness {LastMean:0.00}, contrast {LastContrast:0.00} ({SystemInfo.graphicsDeviceType}, {used}{(LastBlank ? ", BLANK" : "")})");
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.anisoLevel = 4;
                tex.Apply(true, !KeepReadable);
                return tex;
            }

            static readonly Color k_Sentinel = new Color(1f, 0f, 1f, 1f);

            RenderTexture Msaa()
            {
                if (m_Msaa) return m_Msaa;
                m_Msaa = new RenderTexture(m_W, m_H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "PptxSlideMSAA", antiAliasing = 4 };
                m_Msaa.Create();
                return m_Msaa;
            }

            static void Clear(RenderTexture rt)
            {
                var cb = new CommandBuffer { name = "PptxClear" };
                cb.SetRenderTarget(rt);
                cb.ClearRenderTarget(true, true, k_Sentinel);
                Graphics.ExecuteCommandBuffer(cb);
                cb.Release();
            }

            /// <summary>Draws the slide into m_Plain one way. False if that way is not available here.</summary>
            bool RenderWith(Way way)
            {
                bool msaa = way == Way.CameraMsaa || way == Way.RequestMsaa;
                bool request = way == Way.Request || way == Way.RequestMsaa;
                var target = msaa ? Msaa() : m_Plain;
                if (!target) return false;
                // start from a known colour, so a render that silently does nothing can't pass for the previous slide
                Clear(m_Plain);
                if (msaa) Clear(target);
                m_Cam.targetTexture = target;
                if (request)
                {
                    if (GraphicsSettings.currentRenderPipeline == null) return false;
                    var req = new RenderPipeline.StandardRequest { destination = target };
                    if (!RenderPipeline.SupportsRenderRequest(m_Cam, req)) return false;
                    RenderPipeline.SubmitRenderRequest(m_Cam, req);
                }
                else
                {
                    // the same call the headset test pictures use (SRAutoTest.Shot), which draws fine on Quest
                    m_Cam.enabled = true;
                    try { m_Cam.Render(); }
                    finally { m_Cam.enabled = false; }
                }
                // resolve the multisampled picture into a plain texture: reading an MSAA target back directly
                // returns black on some GPUs (Quest / Vulkan)
                if (msaa) Graphics.Blit(target, m_Plain);
                m_Cam.targetTexture = m_Plain;
                return true;
            }

            void ReadBack(Texture2D tex)
            {
                var prev = RenderTexture.active;
                RenderTexture.active = m_Plain;
                tex.ReadPixels(new Rect(0, 0, m_W, m_H), 0, 0, false);
                RenderTexture.active = prev;
            }

            /// <summary>Mean brightness and contrast of the picture (0..1); true if it is blank (flat black or flat sentinel).</summary>
            static bool Measure(Texture2D tex, out float mean, out float contrast)
            {
                var px = tex.GetPixels32(0);
                long sum = 0; int n = 0, lo = 255, hi = 0;
                int sentinel = 0, black = 0;
                for (int i = 0; i < px.Length; i += 97)
                {
                    var p = px[i];
                    int l = (p.r * 3 + p.g * 6 + p.b) / 10;
                    sum += l; n++; lo = Mathf.Min(lo, l); hi = Mathf.Max(hi, l);
                    if (p.r > 245 && p.g < 10 && p.b > 245) sentinel++;
                    if (p.r < 3 && p.g < 3 && p.b < 3) black++;
                }
                mean = n > 0 ? sum / (float)n / 255f : 0f;
                contrast = (hi - lo) / 255f;
                return n == 0 || sentinel == n || black == n;
            }

            static void SetLayer(Transform t)
            {
                t.gameObject.layer = RenderLayer;
                for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i));
            }

            public void Dispose()
            {
                if (m_Cam) m_Cam.targetTexture = null;
                if (RenderTexture.active == m_Plain || (m_Msaa && RenderTexture.active == m_Msaa)) RenderTexture.active = null;
                if (m_Plain) { m_Plain.Release(); Kill(m_Plain); }
                if (m_Msaa) { m_Msaa.Release(); Kill(m_Msaa); }
                if (m_Root) Kill(m_Root);
            }

            // ---------------------------------------------------------------- context
            static Ctx MakeCtx(Deck deck, Part slide)
            {
                var ctx = new Ctx { deck = deck, slide = slide };
                ctx.layout = deck.Get(deck.RelOfType(slide, "/slideLayout"));
                ctx.master = ctx.layout != null ? deck.Get(deck.RelOfType(ctx.layout, "/slideMaster")) : null;
                ctx.theme = ctx.master != null ? deck.Get(deck.RelOfType(ctx.master, "/theme")) : null;
                var map = ctx.master?.root.Element(P + "clrMap");
                var ovr = slide.root.Element(P + "clrMapOvr")?.Element(A + "overrideClrMapping");
                foreach (var src in new[] { map, ovr })
                    if (src != null) foreach (var a in src.Attributes()) ctx.clrMap[a.Name.LocalName] = a.Value;
                var cs = ctx.theme?.root.Descendants(A + "clrScheme").FirstOrDefault();
                if (cs != null)
                    foreach (var e in cs.Elements())
                    {
                        var c = e.Elements().FirstOrDefault();
                        if (c == null) continue;
                        string v = c.Name.LocalName == "sysClr" ? (string)c.Attribute("lastClr") : (string)c.Attribute("val");
                        if (Hex(v, out var col)) ctx.scheme[e.Name.LocalName] = col;
                    }
                return ctx;
            }

            // ---------------------------------------------------------------- background
            void DrawBackground(Ctx ctx, RectTransform page)
            {
                foreach (var part in new[] { ctx.slide, ctx.layout, ctx.master })
                {
                    var bg = part?.root.Element(P + "cSld")?.Element(P + "bg");
                    if (bg == null) continue;
                    var bgPr = bg.Element(P + "bgPr");
                    if (bgPr != null)
                    {
                        var blip = bgPr.Element(A + "blipFill");
                        if (blip != null && DrawPicture(ctx, part, blip, page, Rect(0, 0, page.sizeDelta.x, page.sizeDelta.y), 0f)) return;
                        if (Fill(ctx, bgPr, out var c)) { Box(page, Rect(0, 0, page.sizeDelta.x, page.sizeDelta.y), c, 0); return; }
                    }
                    var bgRef = bg.Element(P + "bgRef");
                    if (bgRef != null && ColorOf(ctx, bgRef, out var rc)) { Box(page, Rect(0, 0, page.sizeDelta.x, page.sizeDelta.y), rc, 0); return; }
                }
                Box(page, Rect(0, 0, page.sizeDelta.x, page.sizeDelta.y), ctx.Scheme("bg1"), 0);
            }

            // ---------------------------------------------------------------- shape tree
            delegate Rect XfrmMap(Rect r);

            void DrawTree(Ctx ctx, Part part, RectTransform page, bool decorationsOnly)
            {
                var tree = part.root.Element(P + "cSld")?.Element(P + "spTree");
                if (tree == null) return;
                DrawChildren(ctx, part, tree, page, r => r, decorationsOnly);
            }

            void DrawChildren(Ctx ctx, Part part, XElement container, RectTransform page, XfrmMap map, bool decorationsOnly)
            {
                foreach (var el in container.Elements())
                {
                    try
                    {
                        switch (el.Name.LocalName)
                        {
                            case "sp": DrawShape(ctx, part, el, page, map, decorationsOnly); break;
                            case "cxnSp": if (!IsPlaceholder(el)) DrawLine(ctx, el, page, map); break;
                            case "pic": if (!decorationsOnly || !IsPlaceholder(el)) DrawPic(ctx, part, el, page, map); break;
                            case "grpSp": DrawGroup(ctx, part, el, page, map, decorationsOnly); break;
                            case "graphicFrame": if (!decorationsOnly) DrawFrame(ctx, el, page, map); break;
                            case "AlternateContent":
                                var fb = el.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback");
                                if (fb != null) DrawChildren(ctx, part, fb, page, map, decorationsOnly);
                                break;
                        }
                    }
                    catch (Exception e) { Debug.LogWarning("[StageReady] pptx shape skipped: " + e.Message); }
                }
            }

            static bool IsPlaceholder(XElement el) => el.Descendants(P + "ph").Any();

            void DrawGroup(Ctx ctx, Part part, XElement grp, RectTransform page, XfrmMap map, bool decorationsOnly)
            {
                var x = grp.Element(P + "grpSpPr")?.Element(A + "xfrm");
                XfrmMap child = map;
                if (x != null)
                {
                    Rect outer = XRect(x, "off", "ext"), inner = XRect(x, "chOff", "chExt");
                    if (inner.width > 0 && inner.height > 0)
                    {
                        float sx = outer.width / inner.width, sy = outer.height / inner.height;
                        child = r => map(new Rect(outer.x + (r.x - inner.x) * sx, outer.y + (r.y - inner.y) * sy, r.width * sx, r.height * sy));
                    }
                }
                DrawChildren(ctx, part, grp, page, child, decorationsOnly);
            }

            void DrawShape(Ctx ctx, Part part, XElement sp, RectTransform page, XfrmMap map, bool decorationsOnly)
            {
                var ph = sp.Descendants(P + "ph").FirstOrDefault();
                if (decorationsOnly && ph != null) return;           // layout/master placeholders are templates, not content
                var spPr = sp.Element(P + "spPr");
                var xfrm = spPr?.Element(A + "xfrm");
                XElement layoutPh = null, masterPh = null;
                if (ph != null) FindPlaceholder(ctx, ph, out layoutPh, out masterPh);
                if (xfrm == null) xfrm = layoutPh?.Element(P + "spPr")?.Element(A + "xfrm") ?? masterPh?.Element(P + "spPr")?.Element(A + "xfrm");
                if (xfrm == null) return;
                Rect r = Px(ctx, map(XRect(xfrm, "off", "ext")));
                float rot = F(xfrm, "rot", 0) / 60000f;

                string geom = (string)spPr?.Element(A + "prstGeom")?.Attribute("prst") ?? "rect";
                if (spPr != null && spPr.Element(A + "noFill") == null)
                {
                    var blip = spPr.Element(A + "blipFill");
                    if (blip != null) DrawPicture(ctx, part, blip, page, r, rot);
                    else if (Fill(ctx, spPr, out var fill) || StyleFill(ctx, sp, out fill))
                        Box(page, r, fill, rot, geom == "ellipse" ? Circle() : null);
                }
                var line = spPr?.Element(A + "ln");
                if (line != null && line.Element(A + "noFill") == null && Fill(ctx, line, out var lc) && geom != "ellipse")
                    Outline(page, r, lc, Mathf.Max(1f, F(line, "w", 12700) * ctx.pxPerEmu), rot);

                var body = sp.Element(P + "txBody");
                Color? styleText = null;
                var fontRef = sp.Element(P + "style")?.Element(A + "fontRef");
                if (fontRef != null && ColorOf(ctx, fontRef, out var fc)) styleText = fc;
                if (body != null) DrawText(ctx, body, ph, layoutPh, masterPh, page, r, rot, null, 18f, styleText);
            }

            void FindPlaceholder(Ctx ctx, XElement ph, out XElement layoutPh, out XElement masterPh)
            {
                string type = (string)ph.Attribute("type") ?? "body";
                string idx = (string)ph.Attribute("idx");
                layoutPh = Match(ctx.layout, type, idx);
                string mType = type == "ctrTitle" ? "title" : type == "subTitle" ? "body" : type;
                masterPh = Match(ctx.master, mType, null) ?? (type != "title" && type != "ctrTitle" ? Match(ctx.master, "body", null) : null);
            }

            static XElement Match(Part part, string type, string idx)
            {
                if (part == null) return null;
                var all = part.root.Descendants(P + "sp").Where(s => s.Descendants(P + "ph").Any()).ToList();
                XElement byIdx = idx == null ? null : all.FirstOrDefault(s => (string)s.Descendants(P + "ph").First().Attribute("idx") == idx);
                if (byIdx != null) return byIdx;
                return all.FirstOrDefault(s => ((string)s.Descendants(P + "ph").First().Attribute("type") ?? "body") == type);
            }

            void DrawPic(Ctx ctx, Part part, XElement pic, RectTransform page, XfrmMap map)
            {
                var spPr = pic.Element(P + "spPr");
                var xfrm = spPr?.Element(A + "xfrm");
                if (xfrm == null) return;
                Rect r = Px(ctx, map(XRect(xfrm, "off", "ext")));
                DrawPicture(ctx, part, pic.Element(P + "blipFill"), page, r, F(xfrm, "rot", 0) / 60000f);
            }

            bool DrawPicture(Ctx ctx, Part part, XElement blipFill, RectTransform page, Rect r, float rot)
            {
                var blip = blipFill?.Element(A + "blip");
                string rid = (string)blip?.Attribute(R + "embed");
                if (rid == null || !part.rels.TryGetValue(rid, out var target)) return false;
                var tex = ctx.deck.Image(target);
                if (!tex) return false;
                var rt = NewRect("Picture", page);
                Place(rt, r, rot);
                var img = rt.gameObject.AddComponent<RawImage>();
                img.texture = tex;
                var src = blipFill.Element(A + "srcRect");
                if (src != null)
                {
                    float l = F(src, "l", 0) / 100000f, t = F(src, "t", 0) / 100000f, rr = F(src, "r", 0) / 100000f, b = F(src, "b", 0) / 100000f;
                    img.uvRect = new Rect(l, b, 1f - l - rr, 1f - t - b);
                }
                var alpha = blip.Element(A + "alphaModFix");
                if (alpha != null) img.color = new Color(1, 1, 1, F(alpha, "amt", 100000) / 100000f);
                return true;
            }

            void DrawLine(Ctx ctx, XElement cxn, RectTransform page, XfrmMap map)
            {
                var spPr = cxn.Element(P + "spPr");
                var xfrm = spPr?.Element(A + "xfrm");
                if (xfrm == null) return;
                Rect r = Px(ctx, map(XRect(xfrm, "off", "ext")));
                var ln = spPr.Element(A + "ln");
                Color c;
                if (!(ln != null && Fill(ctx, ln, out c)) && !StyleLine(ctx, cxn, out c)) return;
                float w = Mathf.Max(1f, F(ln, "w", 12700) * ctx.pxPerEmu);
                bool flipV = (string)xfrm.Attribute("flipV") == "1";
                Vector2 a = new Vector2(r.xMin, flipV ? r.yMax : r.yMin), b = new Vector2(r.xMax, flipV ? r.yMin : r.yMax);
                float len = Vector2.Distance(a, b);
                if (len < 0.5f) return;
                var mid = (a + b) / 2f;
                float ang = Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg;
                var rt = NewRect("Line", page);
                Place(rt, new Rect(mid.x - len / 2f, mid.y - w / 2f, len, w), ang);
                rt.gameObject.AddComponent<Image>().color = c;
            }

            // ---------------------------------------------------------------- tables
            void DrawFrame(Ctx ctx, XElement frame, RectTransform page, XfrmMap map)
            {
                var tbl = frame.Descendants(A + "tbl").FirstOrDefault();
                var xfrm = frame.Element(P + "xfrm");
                if (tbl == null || xfrm == null) return;
                Rect area = map(XRect(xfrm, "off", "ext"));
                var cols = tbl.Element(A + "tblGrid")?.Elements(A + "gridCol").Select(g => F(g, "w", 0)).ToList() ?? new List<float>();
                float y = area.y;
                int rowIndex = 0;
                foreach (var tr in tbl.Elements(A + "tr"))
                {
                    float h = F(tr, "h", 370840);
                    float x = area.x;
                    int ci = 0;
                    foreach (var tc in tr.Elements(A + "tc"))
                    {
                        float w = ci < cols.Count ? cols[ci] : area.width / Mathf.Max(1, tr.Elements(A + "tc").Count());
                        int span = (int)F(tc, "gridSpan", 1);
                        for (int s = 1; s < span && ci + s < cols.Count; s++) w += cols[ci + s];
                        if ((string)tc.Attribute("hMerge") != "1" && (string)tc.Attribute("vMerge") != "1")
                        {
                            Rect cell = Px(ctx, new Rect(x, y, w, h));
                            var tcPr = tc.Element(A + "tcPr");
                            Color fill;
                            if (tcPr != null && Fill(ctx, tcPr, out fill)) Box(page, cell, fill, 0);
                            else Box(page, cell, rowIndex == 0 ? ctx.Scheme("accent1") : (rowIndex % 2 == 1 ? new Color(0.91f, 0.93f, 0.96f) : new Color(0.97f, 0.98f, 0.99f)), 0);
                            Outline(page, cell, new Color(1, 1, 1, 0.9f), 1.5f, 0);
                            var body = tc.Element(A + "txBody");
                            if (body != null) DrawText(ctx, body, null, null, null, page, cell, 0, rowIndex == 0 ? Color.white : (Color?)null, 18f);
                        }
                        x += w; ci += Mathf.Max(1, span);
                    }
                    y += h; rowIndex++;
                }
            }

            // ---------------------------------------------------------------- text
            void DrawText(Ctx ctx, XElement body, XElement ph, XElement layoutPh, XElement masterPh, RectTransform page, Rect r, float rot,
                Color? forcedColor = null, float defaultPt = 18f, Color? styleColor = null)
            {
                var paras = body.Elements(A + "p").ToList();
                if (!paras.Any(p => p.Descendants(A + "t").Any(t => t.Value.Length > 0))) return;

                string phType = (string)ph?.Attribute("type") ?? (ph != null ? "body" : null);
                bool isTitle = phType == "title" || phType == "ctrTitle";
                bool isBodyPh = ph != null && !isTitle && phType != "subTitle" && phType != "dt" && phType != "ftr" && phType != "sldNum";
                var masterTx = ctx.master?.root.Element(P + "txStyles");
                var styleRoot = isTitle ? masterTx?.Element(P + "titleStyle") : ph != null ? masterTx?.Element(P + "bodyStyle") : masterTx?.Element(P + "otherStyle");
                // list styles from the most specific to the most general
                var chain = new List<XElement>
                {
                    body.Element(A + "lstStyle"),
                    layoutPh?.Element(P + "txBody")?.Element(A + "lstStyle"),
                    masterPh?.Element(P + "txBody")?.Element(A + "lstStyle"),
                    styleRoot,
                }.Where(x => x != null).ToList();
                if (ph == null) chain.Add(ctx.theme?.root.Descendants(A + "objectDefaults").FirstOrDefault());   // rarely useful

                var bodyPr = body.Element(A + "bodyPr");
                var bodyPrChain = new[] { bodyPr, layoutPh?.Element(P + "txBody")?.Element(A + "bodyPr"), masterPh?.Element(P + "txBody")?.Element(A + "bodyPr") };
                string anchor = bodyPrChain.Select(b => (string)b?.Attribute("anchor")).FirstOrDefault(a => a != null) ?? (isTitle ? "ctr" : "t");
                bool wrap = bodyPrChain.Select(b => (string)b?.Attribute("wrap")).FirstOrDefault(a => a != null) != "none";
                float scale = 1f;
                var auto = bodyPr?.Element(A + "normAutofit");
                if (auto != null) scale = F(auto, "fontScale", 100000) / 100000f;
                float ptToPx = ctx.pxPerEmu * 12700f;
                float lIns = F(bodyPr, "lIns", 91440) * ctx.pxPerEmu, rIns = F(bodyPr, "rIns", 91440) * ctx.pxPerEmu;
                float tIns = F(bodyPr, "tIns", 45720) * ctx.pxPerEmu, bIns = F(bodyPr, "bIns", 45720) * ctx.pxPerEmu;

                var sb = new StringBuilder();
                float baseSize = -1f;
                var numbering = new Dictionary<int, int>();
                foreach (var p in paras)
                {
                    var pPr = p.Element(A + "pPr");
                    int lvl = (int)F(pPr, "lvl", 0);
                    string lvlName = $"lvl{lvl + 1}pPr";
                    XElement Lvl(XElement list) => list?.Element(A + lvlName);
                    string Attr(string name) => (string)pPr?.Attribute(name) ?? chain.Select(c => (string)Lvl(c)?.Attribute(name)).FirstOrDefault(v => v != null);
                    XElement Child(string name) => pPr?.Element(A + name) ?? chain.Select(c => Lvl(c)?.Element(A + name)).FirstOrDefault(v => v != null);
                    XElement DefR(string attr) => chain.Select(c => Lvl(c)?.Element(A + "defRPr")).FirstOrDefault(d => d?.Attribute(attr) != null);

                    string algn = Attr("algn") ?? "l";
                    string tag = algn == "ctr" ? "center" : algn == "r" ? "right" : algn == "just" ? "justified" : "left";
                    sb.Append("<align=").Append(tag).Append('>');

                    // bullets
                    string bullet = null;
                    bool buNone = Child("buNone") != null;
                    var buChar = Child("buChar");
                    var buAuto = Child("buAutoNum");
                    bool hasText = p.Descendants(A + "t").Any(t => t.Value.Trim().Length > 0);
                    if (hasText && !buNone)
                    {
                        if (buAuto != null)
                        {
                            numbering.TryGetValue(lvl, out int n); n++; numbering[lvl] = n;
                            string scheme = (string)buAuto.Attribute("type") ?? "arabicPeriod";
                            bullet = scheme.StartsWith("alphaLc") ? ((char)('a' + (n - 1) % 26)) + "." : scheme.StartsWith("alphaUc") ? ((char)('A' + (n - 1) % 26)) + "." : n + ".";
                        }
                        else if (buChar != null) bullet = (string)buChar.Attribute("char") ?? "•";
                        else if (isBodyPh && pPr?.Element(A + "buNone") == null && chain.Any(c => Lvl(c)?.Element(A + "buChar") != null)) bullet = "•";
                    }
                    else if (buAuto == null) numbering.Remove(lvl);
                    float marL = F(pPr, "marL", float.NaN);
                    if (float.IsNaN(marL)) { var m = Attr("marL"); marL = m != null ? float.Parse(m, CultureInfo.InvariantCulture) : (bullet != null ? 342900f * (lvl + 1) : 0f); }
                    float marPx = marL * ctx.pxPerEmu;
                    if (marPx > 0.5f) sb.Append($"<margin-left={marPx:0}>");
                    if (bullet != null) sb.Append($"<line-indent={-Mathf.Min(marPx, 0.4f * 72f * ptToPx):0}>").Append(Escape(bullet)).Append("  ");

                    // runs
                    var runs = p.Elements().Where(e => e.Name == A + "r" || e.Name == A + "fld" || e.Name == A + "br").ToList();
                    if (runs.Count == 0)
                    {
                        // empty paragraph keeps its line height
                        float ept = F(p.Element(A + "endParaRPr"), "sz", float.NaN) / 100f;
                        if (float.IsNaN(ept)) ept = F(DefR("sz"), "sz", (isTitle ? 44f : ph != null ? 28f : defaultPt) * 100f) / 100f;
                        if (baseSize < 0) baseSize = ept * scale * ptToPx;
                        sb.Append($"<size={ept * scale * ptToPx / Mathf.Max(1f, baseSize) * 100f:0}%>​</size>");
                    }
                    foreach (var run in runs)
                    {
                        if (run.Name == A + "br") { sb.Append('\n'); continue; }
                        var rPr = run.Element(A + "rPr");
                        float pt = F(rPr, "sz", float.NaN) / 100f;
                        if (float.IsNaN(pt)) { var d = DefR("sz"); pt = d != null ? F(d, "sz", defaultPt * 100f) / 100f : (isTitle ? 44f : ph != null ? 28f : defaultPt); }
                        float px = pt * scale * ptToPx;
                        if (baseSize < 0) baseSize = px;
                        bool bold = Bool(rPr, "b") ?? Bool(DefR("b"), "b") ?? false;
                        bool italic = Bool(rPr, "i") ?? Bool(DefR("i"), "i") ?? false;
                        string u = (string)rPr?.Attribute("u") ?? (string)DefR("u")?.Attribute("u");
                        Color col;
                        if (forcedColor.HasValue) col = forcedColor.Value;
                        else if (rPr != null && Fill(ctx, rPr, out col)) { }
                        else if (styleColor.HasValue) col = styleColor.Value;
                        else
                        {
                            var dr = chain.Select(c => Lvl(c)?.Element(A + "defRPr")).FirstOrDefault(x => x != null && Fill(ctx, x, out _));
                            if (dr == null || !Fill(ctx, dr, out col)) col = styleColor ?? ctx.Scheme("tx1");
                        }
                        string cap = (string)rPr?.Attribute("cap") ?? (string)DefR("cap")?.Attribute("cap");
                        string text = run.Element(A + "t")?.Value ?? "";
                        if (cap == "all") text = text.ToUpperInvariant();
                        sb.Append($"<size={px / baseSize * 100f:0.#}%><color=#{ColorUtility.ToHtmlStringRGBA(col)}>");
                        if (bold) sb.Append("<b>");
                        if (italic) sb.Append("<i>");
                        if (u != null && u != "none") sb.Append("<u>");
                        sb.Append(Escape(text));
                        if (u != null && u != "none") sb.Append("</u>");
                        if (italic) sb.Append("</i>");
                        if (bold) sb.Append("</b>");
                        sb.Append("</color></size>");
                    }
                    if (bullet != null) sb.Append("</line-indent>");
                    if (marPx > 0.5f) sb.Append("</margin>");
                    sb.Append('\n');
                }
                if (baseSize < 0) return;

                var rt = NewRect("Text", page);
                Place(rt, new Rect(r.x + lIns, r.y + tIns, Mathf.Max(4f, r.width - lIns - rIns), Mathf.Max(4f, r.height - tIns - bIns)), rot);
                var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
                var font = SlideFont();
                if (font) tmp.font = font;
                tmp.richText = true;
                tmp.color = forcedColor ?? styleColor ?? ctx.Scheme("tx1");   // bullets / numbers use the text colour
                tmp.text = sb.ToString().TrimEnd('\n');
                tmp.fontSize = baseSize;
                tmp.enableAutoSizing = true;      // safety net if the text is longer than the box
                tmp.fontSizeMax = baseSize;
                tmp.fontSizeMin = baseSize * 0.4f;
                tmp.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
                tmp.overflowMode = TextOverflowModes.Overflow;
                tmp.lineSpacing = 0f;
                tmp.paragraphSpacing = baseSize * 0.25f;
                tmp.alignment = anchor == "ctr" ? TextAlignmentOptions.MidlineLeft : anchor == "b" ? TextAlignmentOptions.BottomLeft : TextAlignmentOptions.TopLeft;
                tmp.raycastTarget = false;
            }

            static string Escape(string s) => s.Replace("<", "<​");

            // ---------------------------------------------------------------- primitives
            RectTransform NewRect(string name, Transform parent)
            {
                var go = new GameObject(name, typeof(RectTransform));
                go.layer = RenderLayer;
                go.transform.SetParent(parent, false);
                return (RectTransform)go.transform;
            }

            static void Place(RectTransform rt, Rect r, float rotDeg)
            {
                rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(r.width, r.height);
                rt.anchoredPosition = new Vector2(r.x + r.width / 2f, -(r.y + r.height / 2f));
                rt.localRotation = Quaternion.Euler(0, 0, -rotDeg);
            }

            void Box(RectTransform page, Rect r, Color c, float rot, Sprite sprite = null)
            {
                var rt = NewRect("Fill", page);
                Place(rt, r, rot);
                var img = rt.gameObject.AddComponent<Image>();
                img.color = c;
                img.raycastTarget = false;
                if (sprite) img.sprite = sprite;
            }

            void Outline(RectTransform page, Rect r, Color c, float w, float rot)
            {
                var holder = NewRect("Outline", page);
                Place(holder, r, rot);
                foreach (var e in new[] { new Rect(0, 0, r.width, w), new Rect(0, r.height - w, r.width, w), new Rect(0, 0, w, r.height), new Rect(r.width - w, 0, w, r.height) })
                {
                    var rt = NewRect("Edge", holder);
                    rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
                    rt.pivot = new Vector2(0, 1);
                    rt.sizeDelta = new Vector2(e.width, e.height);
                    rt.anchoredPosition = new Vector2(e.x, -e.y);
                    rt.gameObject.AddComponent<Image>().color = c;
                }
            }

            static Sprite Circle()
            {
                if (s_Circle) return s_Circle;
                const int N = 256;
                var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                var px = new Color32[N * N];
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                        float a = Mathf.Clamp01((1f - Mathf.Sqrt(dx * dx + dy * dy)) * N * 0.5f);
                        px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255));
                    }
                t.SetPixels32(px); t.Apply();
                s_Circle = Sprite.Create(t, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f));
                s_Circle.hideFlags = HideFlags.HideAndDontSave;
                return s_Circle;
            }

            static Rect Px(Ctx ctx, Rect emu) => new Rect(emu.x * ctx.pxPerEmu, emu.y * ctx.pxPerEmu, emu.width * ctx.pxPerEmu, emu.height * ctx.pxPerEmu);

            static Rect Rect(float x, float y, float w, float h) => new Rect(x, y, w, h);
        }

        // ================================================================== colours
        static bool Fill(Ctx ctx, XElement owner, out Color c)
        {
            c = Color.clear;
            if (owner == null) return false;
            var solid = owner.Element(A + "solidFill");
            if (solid != null) return ColorOf(ctx, solid, out c);
            var grad = owner.Element(A + "gradFill");
            var gs = grad?.Element(A + "gsLst")?.Elements(A + "gs").ToList();
            if (gs != null && gs.Count > 0)
            {
                // average of the first and last stop: a fair flat stand-in for a gradient
                if (ColorOf(ctx, gs[0], out var c0) && ColorOf(ctx, gs[gs.Count - 1], out var c1)) { c = Color.Lerp(c0, c1, 0.5f); return true; }
            }
            return false;
        }

        static bool StyleFill(Ctx ctx, XElement sp, out Color c)
        {
            c = Color.clear;
            var fr = sp.Element(P + "style")?.Element(A + "fillRef");
            if (fr == null || (string)fr.Attribute("idx") == "0") return false;
            return ColorOf(ctx, fr, out c);
        }

        static bool StyleLine(Ctx ctx, XElement sp, out Color c)
        {
            c = Color.clear;
            var lr = sp.Element(P + "style")?.Element(A + "lnRef");
            if (lr == null || (string)lr.Attribute("idx") == "0") return false;
            return ColorOf(ctx, lr, out c);
        }

        static bool ColorOf(Ctx ctx, XElement holder, out Color c)
        {
            c = Color.clear;
            var e = holder.Elements().FirstOrDefault(x => x.Name.LocalName.EndsWith("Clr"));
            if (e == null) return false;
            switch (e.Name.LocalName)
            {
                case "srgbClr": if (!Hex((string)e.Attribute("val"), out c)) return false; break;
                case "sysClr": if (!Hex((string)e.Attribute("lastClr"), out c)) c = Color.black; break;
                case "schemeClr": c = (string)e.Attribute("val") == "phClr" ? Color.gray : ctx.Scheme((string)e.Attribute("val")); break;
                case "prstClr":
                    switch ((string)e.Attribute("val"))
                    {
                        case "white": c = Color.white; break;
                        case "black": c = Color.black; break;
                        case "red": c = Color.red; break;
                        case "blue": c = Color.blue; break;
                        case "green": c = new Color(0, 0.5f, 0); break;
                        case "yellow": c = Color.yellow; break;
                        case "gray": case "grey": c = Color.gray; break;
                        default: c = Color.black; break;
                    }
                    break;
                case "scrgbClr":
                    c = new Color(F(e, "r", 0) / 100000f, F(e, "g", 0) / 100000f, F(e, "b", 0) / 100000f); break;
                default: return false;
            }
            // modifiers
            foreach (var m in e.Elements())
            {
                float v = F(m, "val", 0) / 100000f;
                switch (m.Name.LocalName)
                {
                    case "alpha": c.a = v; break;
                    case "lumMod": c = HslMod(c, v, 0f); break;
                    case "lumOff": c = HslMod(c, 1f, v); break;
                    case "tint": c = Color.Lerp(Color.white, c, v); break;
                    case "shade": c = new Color(c.r * v, c.g * v, c.b * v, c.a); break;
                }
            }
            return true;
        }

        static Color HslMod(Color c, float mul, float add)
        {
            float max = Mathf.Max(c.r, c.g, c.b), min = Mathf.Min(c.r, c.g, c.b);
            float l = (max + min) / 2f, s = 0f, h = 0f;
            float d = max - min;
            if (d > 1e-5f)
            {
                s = l > 0.5f ? d / (2f - max - min) : d / (max + min);
                if (max == c.r) h = (c.g - c.b) / d + (c.g < c.b ? 6f : 0f);
                else if (max == c.g) h = (c.b - c.r) / d + 2f;
                else h = (c.r - c.g) / d + 4f;
                h /= 6f;
            }
            l = Mathf.Clamp01(l * mul + add);
            if (s < 1e-5f) return new Color(l, l, l, c.a);
            float q = l < 0.5f ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            return new Color(Hue(p, q, h + 1f / 3f), Hue(p, q, h), Hue(p, q, h - 1f / 3f), c.a);
        }

        static float Hue(float p, float q, float t)
        {
            if (t < 0) t += 1; if (t > 1) t -= 1;
            if (t < 1f / 6f) return p + (q - p) * 6f * t;
            if (t < 0.5f) return q;
            if (t < 2f / 3f) return p + (q - p) * (2f / 3f - t) * 6f;
            return p;
        }

        static bool Hex(string v, out Color c)
        {
            c = Color.black;
            return v != null && v.Length == 6 && ColorUtility.TryParseHtmlString("#" + v, out c);
        }

        static void Kill(UnityEngine.Object o)
        {
            if (!o) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }

        // ================================================================== small XML helpers
        static Rect XRect(XElement xfrm, string off, string ext)
        {
            var o = xfrm.Element(A + off); var e = xfrm.Element(A + ext);
            return new Rect(F(o, "x", 0), F(o, "y", 0), F(e, "cx", 0), F(e, "cy", 0));
        }

        static float F(XElement e, string attr, float def)
        {
            var a = e?.Attribute(attr);
            return a != null && float.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : def;
        }

        static long L(XElement e, string attr, long def)
        {
            var a = e?.Attribute(attr);
            return a != null && long.TryParse(a.Value, out var v) ? v : def;
        }

        static bool? Bool(XElement e, string attr)
        {
            var a = (string)e?.Attribute(attr);
            if (a == null) return null;
            return a == "1" || a == "true";
        }
    }
}
