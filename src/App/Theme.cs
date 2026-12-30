using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    internal sealed class ThemePalette
    {
        public string Id;
        public string Name;
        public bool Dark;
        public bool Glass;
        public Color Bg, SideFrom, SideTo, Card, Border, Text, Muted, Accent, Accent2, Accent3, Success, Warning, Danger;
        public Color AccentText, OnAccent, OnAccent2, OnAccent3;
    }

    /// <summary>Central palette (6 switchable presets), DPI scale, cached fonts, text and shape helpers.</summary>
    internal static class Theme
    {
        // ---- DPI ----
        public static float S = 1f;

        // ---- Active palette slots (mutable; Theme.Apply swaps all of them) ----
        public static string ThemeId = "dopamine";
        public static string ThemeName = "多巴胺";
        public static bool IsDark = false;
        public static bool Glass = false;
        public static Color PrimaryFrom = Color.FromArgb(255, 92, 138);
        public static Color PrimaryTo = Color.FromArgb(255, 135, 110);
        public static Color PrimaryFg = Color.FromArgb(46, 27, 54);
        public static Color Bg = Color.FromArgb(255, 247, 242);
        public static Color Sidebar = Color.FromArgb(255, 233, 240);
        public static Color SidebarFrom = Color.FromArgb(255, 233, 240);
        public static Color SidebarTo = Color.FromArgb(255, 242, 230);
        public static Color Card = Color.White;
        public static Color CardHover = Color.FromArgb(255, 240, 244);
        public static Color Surface = Color.FromArgb(249, 238, 241);
        public static Color SurfaceHi = Color.FromArgb(255, 240, 244);
        public static Color Input = Color.FromArgb(248, 236, 240);
        public static Color Border = Color.FromArgb(241, 221, 230);
        public static Color BorderHi = Color.FromArgb(214, 194, 205);
        public static Color Divider = Color.FromArgb(245, 231, 237);
        public static Color Text = Color.FromArgb(46, 27, 54);
        public static Color TextSoft = Color.FromArgb(76, 59, 86);
        public static Color Muted = Color.FromArgb(122, 100, 128);
        public static Color Dim = Color.FromArgb(158, 139, 163);
        public static Color Accent = Color.FromArgb(255, 92, 138);
        public static Color AccentHi = Color.FromArgb(255, 128, 163);
        public static Color AccentLo = Color.FromArgb(232, 74, 122);
        public static Color Accent2 = Color.FromArgb(255, 178, 63);
        public static Color Accent3 = Color.FromArgb(108, 140, 255);
        public static Color AccentText = Color.FromArgb(201, 44, 98);
        public static Color OnAccent = Color.FromArgb(46, 27, 54);
        public static Color OnAccent2 = Color.FromArgb(59, 36, 8);
        public static Color OnAccent3 = Color.FromArgb(20, 24, 58);
        public static Color AccentInk = Color.FromArgb(46, 27, 54);
        public static Color Sky = Color.FromArgb(255, 178, 63);
        public static Color Success = Color.FromArgb(22, 168, 119);
        public static Color SuccessText = Color.FromArgb(18, 128, 92);
        public static Color Warning = Color.FromArgb(245, 158, 11);
        public static Color WarningSoft = Color.FromArgb(137, 96, 38);
        public static Color Danger = Color.FromArgb(239, 71, 111);
        public static Color DangerText = Color.FromArgb(199, 42, 82);
        public static Color Track = Color.FromArgb(255, 226, 235);
        public static Color TrackOff = Color.FromArgb(230, 218, 234);
        public static Color RowHover = Color.FromArgb(255, 243, 246);
        public static Color RowSep = Color.FromArgb(247, 235, 240);
        public static Color Knob = Color.White;
        public static Color DisabledBg = Color.FromArgb(243, 231, 236);
        public static Color DisabledText = Color.FromArgb(178, 162, 184);
        public static Color SelectedBg = Color.FromArgb(255, 234, 241);
        public static Color SelectedBorder = Color.FromArgb(255, 170, 194);
        public static Color BannerBg = Color.FromArgb(255, 246, 228);
        public static Color BannerBorder = Color.FromArgb(244, 210, 158);
        public static Color BannerText = Color.FromArgb(138, 94, 32);
        public static Color ErrorBg = Color.FromArgb(255, 238, 242);
        public static Color ErrorBorder = Color.FromArgb(250, 184, 199);
        public static Color CloseHover = Color.FromArgb(239, 71, 111);
        public static Color CardTint = Color.FromArgb(255, 250, 251);
        public static Color ShadowColor = Color.FromArgb(120, 60, 90);
        public static Color Incognito = Color.FromArgb(70, 40, 80);

        public static float ShadowStrength = 1f;
        public static float Pulse = 0f;
        public static float BackdropTime = 0f;

        private static readonly Dictionary<string, ThemePalette> Palettes = new Dictionary<string, ThemePalette>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<ThemePalette> PaletteOrder = new List<ThemePalette>();
        private static bool _palettesBuilt;

        // ---- Fonts ----
        private static string _uiFamily = "Microsoft YaHei UI";
        private static string _monoFamily = "Consolas";
        private static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>();
        private static readonly Dictionary<string, Font> NativeFontCache = new Dictionary<string, Font>();

        public static readonly StringFormat SfLeft = BuildSf(StringAlignment.Near, StringAlignment.Near, false, false);
        public static readonly StringFormat SfCenter = BuildSf(StringAlignment.Center, StringAlignment.Near, false, false);
        public static readonly StringFormat SfRight = BuildSf(StringAlignment.Far, StringAlignment.Near, false, false);
        public static readonly StringFormat SfEllipsisLeft = BuildSf(StringAlignment.Near, StringAlignment.Center, false, true);
        public static readonly StringFormat SfEllipsisCenter = BuildSf(StringAlignment.Center, StringAlignment.Center, false, true);
        public static readonly StringFormat SfEllipsisRight = BuildSf(StringAlignment.Far, StringAlignment.Center, false, true);

        // ---- Palette setup ----
        private static void EnsurePalettes()
        {
            if (_palettesBuilt) return;
            _palettesBuilt = true;
            AddPalette("dopamine", "多巴胺", false, "FFF7F2", "FFE9F0", "FFF2E6", "FFFFFF", "F1DDE6", "2E1B36", "7A6480", "FF5C8A", "FFB23F", "6C8CFF", "16A877", "F59E0B", "EF476F", "C92C62", "2E1B36", "3B2408", "141A3A");
            AddPalette("peach", "蜜桃汽水", false, "FFF3EC", "FFE3D5", "FFF1E9", "FFFFFF", "F5D8C9", "3A2230", "806872", "FF7A59", "FFB38A", "FF4D8D", "1FA66F", "F5A524", "EF476F", "C73F24", "3A2230", "42240F", "3E0F21");
            AddPalette("macaron", "马卡龙", false, "F7F3FF", "ECE4FF", "FFEAF5", "FFFFFF", "E4D9F5", "2D2350", "736B8F", "8B6CFF", "FF8FB1", "5AD1B9", "22B08A", "F5A623", "FF6B81", "6244DC", "1F1838", "4A1A2A", "0E3B34");
            AddPalette("matcha", "抹茶奶盖", false, "F3FAEF", "E4F5DD", "F7FBEC", "FFFFFF", "D7EBCF", "22382B", "5F7B6E", "2FB37A", "9AC97A", "FFD166", "1E9E66", "E8A23A", "F06464", "167A4E", "173023", "24331A", "3A2E08");
            AddPalette("lemon", "海盐柠檬", false, "FFFCEB", "FFF2B8", "E9F9FF", "FFFFFF", "F0E5BD", "2C3242", "6A7282", "FF8A5B", "FFD43B", "37B5C9", "1FA77A", "E7A21B", "EF5A6F", "C45328", "2C3242", "3B3008", "0B2F36");
            AddPalette("miku", "初音未来", false, "F0FFFB", "D5FBF3", "FFE2F2", "FFFFFF", "CDEFEA", "14343A", "4E7274", "1FC8C0", "FF5FA8", "6D7CFF", "10A774", "E6A21A", "EB4D70", "087D77", "0E2B2D", "3B0D22", "10163D");
            AddPalette("glass", "毛玻璃", false, "EAF3FF", "E6EEFF", "F3ECFF", "F4F8FF", "C9D8F2", "1E2A44", "5F7089", "3D6DFF", "7C9CFF", "56D4E8", "1FA97C", "E8A317", "EF5A6F", "2B55D9", "FFFFFF", "14214A", "0B2F3A");
            if (Palettes.ContainsKey("glass")) Palettes["glass"].Glass = true;
        }

        private static void AddPalette(string id, string name, bool dark, string bg, string sideFrom, string sideTo, string card, string border, string text, string muted, string accent, string accent2, string accent3, string success, string warning, string danger, string accentText, string onAccent, string onAccent2, string onAccent3)
        {
            ThemePalette p = new ThemePalette();
            p.Id = id; p.Name = name; p.Dark = dark;
            p.Bg = Hex(bg); p.SideFrom = Hex(sideFrom); p.SideTo = Hex(sideTo); p.Card = Hex(card); p.Border = Hex(border);
            p.Text = Hex(text); p.Muted = Hex(muted); p.Accent = Hex(accent); p.Accent2 = Hex(accent2); p.Accent3 = Hex(accent3);
            p.Success = Hex(success); p.Warning = Hex(warning); p.Danger = Hex(danger);
            p.AccentText = Hex(accentText); p.OnAccent = Hex(onAccent); p.OnAccent2 = Hex(onAccent2); p.OnAccent3 = Hex(onAccent3);
            Palettes[id] = p;
            PaletteOrder.Add(p);
        }

        private static Color Hex(string hex)
        {
            int v = int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
        }

        public static IList<ThemePalette> AllPalettes { get { EnsurePalettes(); return PaletteOrder; } }

        public static ThemePalette GetPalette(string id)
        {
            EnsurePalettes();
            ThemePalette p;
            if (!string.IsNullOrEmpty(id) && Palettes.TryGetValue(id, out p)) return p;
            return Palettes["dopamine"];
        }

        public static void Apply(string id)
        {
            ThemePalette p = GetPalette(id);
            ThemeId = p.Id;
            ThemeName = p.Name;
            IsDark = p.Dark;
            Glass = p.Glass;
            Bg = p.Bg;
            SidebarFrom = p.SideFrom;
            SidebarTo = p.SideTo;
            Sidebar = Mix(p.SideFrom, p.SideTo, 0.5f);
            Card = p.Card;
            Border = p.Border;
            Text = p.Text;
            Muted = p.Muted;
            Accent = p.Accent;
            Accent2 = p.Accent2;
            Accent3 = p.Accent3;
            AccentText = p.AccentText;
            OnAccent = p.OnAccent;
            OnAccent2 = p.OnAccent2;
            OnAccent3 = p.OnAccent3;
            AccentInk = p.OnAccent;
            Sky = p.Accent2;
            // Primary button gradient & foreground tuned for WCAG: glass uses a deeper blue gradient with white text;
            // every light theme (including miku: teal -> pink gradient) uses its dark ink OnAccent for contrast.
            if (p.Glass) { PrimaryFrom = Hex("1F3FC2"); PrimaryTo = Hex("2C55E0"); }
            else if (p.Id == "miku") { PrimaryFrom = p.Accent; PrimaryTo = p.Accent2; } // teal -> Miku pink, deep ink label
            else { PrimaryFrom = p.Accent; PrimaryTo = Mix(p.Accent, p.Accent2, 0.55f); }
            PrimaryFg = p.OnAccent;
            Success = p.Success;
            Warning = p.Warning;
            Danger = p.Danger;

            CardHover = Mix(p.Card, p.Accent, 0.08f);
            Surface = Mix(p.Card, p.Border, 0.34f);
            SurfaceHi = Mix(p.Card, p.Accent, 0.09f);
            Input = Mix(p.Card, p.Border, 0.48f);
            BorderHi = Mix(p.Border, p.Text, 0.20f);
            Divider = Mix(p.Border, p.Card, 0.30f);
            TextSoft = Mix(p.Text, p.Muted, 0.36f);
            Dim = Mix(p.Muted, p.Card, 0.26f);
            AccentHi = Mix(p.Accent, Color.White, 0.20f);
            AccentLo = Mix(p.Accent, Color.Black, 0.10f);
            SuccessText = Mix(p.Success, p.Text, 0.38f);
            WarningSoft = Mix(p.Warning, p.Text, 0.56f);
            DangerText = Mix(p.Danger, p.Text, 0.26f);
            Track = Mix(p.Card, p.Accent, 0.13f);
            TrackOff = Mix(p.Card, p.Muted, 0.26f);
            RowHover = Mix(p.Card, p.Accent, 0.065f);
            RowSep = Mix(p.Card, p.Border, 0.62f);
            Knob = Color.White;
            DisabledBg = Mix(p.Card, p.Border, 0.58f);
            DisabledText = Mix(p.Muted, p.Card, 0.42f);
            SelectedBg = Mix(p.Card, p.Accent, 0.115f);
            SelectedBorder = Mix(p.Card, p.Accent, 0.46f);
            BannerBg = Mix(p.Card, p.Warning, 0.13f);
            BannerBorder = Mix(p.Card, p.Warning, 0.42f);
            BannerText = Mix(p.Warning, p.Text, 0.60f);
            ErrorBg = Mix(p.Card, p.Danger, 0.10f);
            ErrorBorder = Mix(p.Card, p.Danger, 0.42f);
            CloseHover = p.Danger;
            CardTint = Mix(p.Card, p.Accent, 0.045f);
            ShadowColor = Mix(p.Text, p.Accent, 0.35f);
            ShadowStrength = 1f;
        }

        public static void Init()
        {
            float s = 1f;
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    s = g.DpiX / 96f;
                }
            }
            catch (Exception) { s = 1f; }

            // Test-only hook: MEMGUARD_UI_SCALE lets QA simulate 125% / 150% on a 100% display.
            string env = Environment.GetEnvironmentVariable("MEMGUARD_UI_SCALE");
            if (!string.IsNullOrEmpty(env))
            {
                float ov;
                if (float.TryParse(env.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out ov) && ov >= 0.75f && ov <= 2.5f)
                {
                    s = ov;
                }
            }
            if (s <= 0f) s = 1f;
            S = s;
            PickFonts();
            Apply(ThemeId);
        }

        private static void PickFonts()
        {
            string ui = PickInstalled(new string[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "Tahoma" });
            if (ui != null) _uiFamily = ui;
            string mono = PickInstalled(new string[] { "Consolas", "Cascadia Mono", "Lucida Console", "Courier New" });
            if (mono != null) _monoFamily = mono;
        }

        private static string PickInstalled(string[] candidates)
        {
            try
            {
                using (InstalledFontCollection col = new InstalledFontCollection())
                {
                    FontFamily[] fams = col.Families;
                    foreach (string cand in candidates)
                    {
                        for (int i = 0; i < fams.Length; i++)
                        {
                            if (string.Equals(fams[i].Name, cand, StringComparison.OrdinalIgnoreCase)) return fams[i].Name;
                        }
                    }
                }
            }
            catch (Exception) { }
            return null;
        }

        public static string UiFamily { get { return _uiFamily; } }

        /// <summary>UI font in LOGICAL pixel units, for use inside a scaled painting transform.</summary>
        public static Font F(float px, FontStyle style)
        {
            string key = "ui|" + px.ToString("0.##", CultureInfo.InvariantCulture) + "|" + (int)style;
            Font f;
            if (!FontCache.TryGetValue(key, out f))
            {
                f = new Font(_uiFamily, px, style, GraphicsUnit.Pixel);
                FontCache[key] = f;
            }
            return f;
        }

        public static Font F(float px) { return F(px, FontStyle.Regular); }

        /// <summary>Monospace font in LOGICAL pixel units (Consolas with automatic CJK fallback).</summary>
        public static Font Mono(float px, FontStyle style)
        {
            string key = "mono|" + px.ToString("0.##", CultureInfo.InvariantCulture) + "|" + (int)style;
            Font f;
            if (!FontCache.TryGetValue(key, out f))
            {
                f = new Font(_monoFamily, px, style, GraphicsUnit.Pixel);
                FontCache[key] = f;
            }
            return f;
        }

        public static Font Mono(float px) { return Mono(px, FontStyle.Regular); }

        /// <summary>UI font in DEVICE pixels (already multiplied by DPI scale) for native controls and menus.</summary>
        public static Font Native(float px, FontStyle style)
        {
            float dev = px * S;
            string key = "nui|" + dev.ToString("0.##", CultureInfo.InvariantCulture) + "|" + (int)style;
            Font f;
            if (!NativeFontCache.TryGetValue(key, out f))
            {
                f = new Font(_uiFamily, dev, style, GraphicsUnit.Pixel);
                NativeFontCache[key] = f;
            }
            return f;
        }

        public static int Px(float logical)
        {
            return (int)Math.Round(logical * S);
        }

        public static Rectangle R(float x, float y, float w, float h)
        {
            int ix = (int)Math.Round(x * S);
            int iy = (int)Math.Round(y * S);
            int iw = Math.Max(1, (int)Math.Round(w * S));
            int ih = Math.Max(1, (int)Math.Round(h * S));
            return new Rectangle(ix, iy, iw, ih);
        }

        public static Size R(float w, float h)
        {
            return new Size(Math.Max(1, Px(w)), Math.Max(1, Px(h)));
        }

        public static void DisposeFonts()
        {
            foreach (Font f in FontCache.Values) { try { f.Dispose(); } catch (Exception) { } }
            FontCache.Clear();
            foreach (Font f in NativeFontCache.Values) { try { f.Dispose(); } catch (Exception) { } }
            NativeFontCache.Clear();
        }

        public static void Prepare(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        }

        // ---- String formats ----
        private static StringFormat BuildSf(StringAlignment align, StringAlignment lineAlign, bool wrap, bool ellipsis)
        {
            StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.Alignment = align;
            sf.LineAlignment = lineAlign;
            sf.HotkeyPrefix = HotkeyPrefix.None;
            sf.FormatFlags = wrap ? 0 : StringFormatFlags.NoWrap;
            if (!ellipsis) sf.FormatFlags |= StringFormatFlags.NoClip;
            if (ellipsis)
            {
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags |= StringFormatFlags.NoWrap;
            }
            return sf;
        }

        // ---- Text (logical coordinates; caller has applied ScaleTransform + quality hints) ----
        public static SizeF Measure(Graphics g, string text, Font font)
        {
            if (string.IsNullOrEmpty(text)) return SizeF.Empty;
            return g.MeasureString(text, font, 100000, SfLeft);
        }

        public static void Draw(Graphics g, string text, Font font, Color color, float x, float y)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (SolidBrush b = new SolidBrush(color)) g.DrawString(text, font, b, x, y, SfLeft);
        }

        public static void DrawCentered(Graphics g, string text, Font font, Color color, float cx, float y)
        {
            if (string.IsNullOrEmpty(text)) return;
            float w = Measure(g, text, font).Width;
            Draw(g, text, font, color, cx - w / 2f, y);
        }

        public static void DrawRight(Graphics g, string text, Font font, Color color, float right, float y)
        {
            if (string.IsNullOrEmpty(text)) return;
            float w = Measure(g, text, font).Width;
            Draw(g, text, font, color, right - w, y);
        }

        public static void DrawEllipsis(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment align)
        {
            if (string.IsNullOrEmpty(text)) return;
            StringFormat sf = SfEllipsisLeft;
            if (align == StringAlignment.Center) sf = SfEllipsisCenter;
            else if (align == StringAlignment.Far) sf = SfEllipsisRight;
            using (SolidBrush b = new SolidBrush(color)) g.DrawString(text, font, b, rect, sf);
        }

        public static string Ellipsize(Graphics g, string text, Font font, float maxWidth)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (Measure(g, text, font).Width <= maxWidth) return text;
            string ell = "…";
            int lo = 0; int hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                string cand = text.Substring(0, mid).TrimEnd() + ell;
                if (Measure(g, cand, font).Width <= maxWidth) lo = mid; else hi = mid - 1;
            }
            if (lo <= 0) return ell;
            return text.Substring(0, lo).TrimEnd() + ell;
        }

        /// <summary>Greedy character wrap using actual text measurement. Returns at least one line.</summary>
        public static List<string> Wrap(Graphics g, string text, Font font, float maxWidth)
        {
            List<string> lines = new List<string>();
            if (text == null) text = "";
            if (maxWidth < 12f) maxWidth = 12f;
            string[] raw = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string para in raw)
            {
                if (para.Length == 0) { lines.Add(""); continue; }
                int start = 0;
                while (start < para.Length)
                {
                    if (Measure(g, para.Substring(start), font).Width <= maxWidth)
                    {
                        lines.Add(para.Substring(start));
                        break;
                    }
                    int lo = 1; int hi = para.Length - start;
                    while (lo < hi)
                    {
                        int mid = (lo + hi + 1) / 2;
                        if (Measure(g, para.Substring(start, mid), font).Width <= maxWidth) lo = mid; else hi = mid - 1;
                    }
                    lines.Add(para.Substring(start, lo));
                    start += lo;
                }
            }
            if (lines.Count == 0) lines.Add("");
            return lines;
        }

        // ---- Shapes ----
        public static GraphicsPath Round(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 1.2f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color color)
        {
            if (color.A == 0 || r.Width <= 0f || r.Height <= 0f) return;
            using (GraphicsPath p = Round(r, radius))
            using (SolidBrush b = new SolidBrush(color))
            {
                g.FillPath(b, p);
            }
        }

        public static void FillRoundGradient(Graphics g, RectangleF r, float radius, Color c1, Color c2, float angle)
        {
            if (r.Width <= 0f || r.Height <= 0f) return;
            using (GraphicsPath p = Round(r, radius))
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 0.5f, r.Width, r.Height + 1f), c1, c2, angle))
            {
                g.FillPath(b, p);
            }
        }

        public static void StrokeRound(Graphics g, RectangleF r, float radius, Color color, float width)
        {
            if (color.A == 0 || r.Width <= 0f || r.Height <= 0f) return;
            using (GraphicsPath p = Round(r, radius))
            using (Pen pen = new Pen(color, width))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, p);
            }
        }

        public static void Circle(Graphics g, float cx, float cy, float r, Color color)
        {
            if (color.A == 0 || r <= 0f) return;
            using (SolidBrush b = new SolidBrush(color)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
        }

        /// <summary>Soft themed card with layered shadow, subtle top tint and 1px border.</summary>
        public static void DrawCard(Graphics g, RectangleF r, float radius)
        {
            if (r.Width <= 2f || r.Height <= 2f) return;
            if (Glass)
            {
                // Frosted glass card: soft blue-violet halo, translucent frost fill, mirror highlight border.
                for (int i = 4; i >= 1; i--)
                {
                    int a = (int)Math.Max(1f, 22f / (i * 0.8f + 0.5f));
                    RectangleF sr = new RectangleF(r.X - i * 0.8f + 0.5f, r.Y + i * 1.4f + 2f, r.Width + i * 1.6f - 1f, r.Height + i * 0.8f);
                    FillRound(g, sr, radius + i, Color.FromArgb(a, 96, 116, 190));
                }
                using (GraphicsPath p = Round(r, radius))
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(174, 250, 252, 255))) g.FillPath(b, p);
                    GraphicsState st = g.Save();
                    g.SetClip(p, CombineMode.Intersect);
                    using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1f, r.Width, Math.Min(r.Height, 170f) + 2f), Color.FromArgb(150, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical))
                    {
                        g.FillRectangle(lb, r.X, r.Y, r.Width, Math.Min(r.Height, 170f));
                    }
                    using (LinearGradientBrush lb2 = new LinearGradientBrush(new RectangleF(r.X, r.Bottom - 90f, r.Width, 92f), Color.FromArgb(0, 190, 208, 255), Color.FromArgb(46, 190, 208, 255), LinearGradientMode.Vertical))
                    {
                        g.FillRectangle(lb2, r.X, r.Bottom - 90f, r.Width, 92f);
                    }
                    g.Restore(st);
                }
                StrokeRound(g, new RectangleF(r.X + 0.75f, r.Y + 0.75f, r.Width - 1.5f, r.Height - 1.5f), radius, Color.FromArgb(235, 255, 255, 255), 1.5f);
                StrokeRound(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f), radius, Color.FromArgb(120, 160, 184, 232), 1f);
                return;
            }
            // layered soft shadow
            float baseA = IsDark ? 26f : 14f;
            for (int i = 3; i >= 1; i--)
            {
                int a = (int)Math.Max(1f, baseA * ShadowStrength / (i * 0.9f + 0.6f));
                if (a > 46) a = 46;
                RectangleF sr = new RectangleF(r.X - i * 0.6f + 1f, r.Y + i * 1.15f + 1.5f, r.Width + i * 1.2f - 2f, r.Height + i * 0.7f);
                FillRound(g, sr, radius + i, Color.FromArgb(a, ShadowColor));
            }
            using (GraphicsPath p = Round(r, radius))
            using (SolidBrush b = new SolidBrush(Card))
            {
                g.FillPath(b, p);
                float sheenH = Math.Min(r.Height, 150f);
                if (sheenH > 8f && CardTint.ToArgb() != Card.ToArgb())
                {
                    GraphicsState st = g.Save();
                    g.SetClip(p, CombineMode.Intersect);
                    using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1f, r.Width, sheenH + 2f), CardTint, Card, LinearGradientMode.Vertical))
                    {
                        g.FillRectangle(lb, r.X, r.Y, r.Width, sheenH);
                    }
                    g.Restore(st);
                }
            }
            StrokeRound(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f), radius, Border, 1f);
        }

        public static void HLine(Graphics g, float x1, float x2, float y, Color color)
        {
            using (Pen p = new Pen(color, 1f)) g.DrawLine(p, x1, y, x2, y);
        }

        public static Color Alpha(Color c, int a)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c.R, c.G, c.B);
        }

        public static Color Mix(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f; if (t > 1f) t = 1f;
            return Color.FromArgb((int)Math.Round(a.A + (b.A - a.A) * t), (int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        /// <summary>Turns a bright fill colour into a readable ink colour for text/icons on cards.</summary>
        public static Color Ink(Color c)
        {
            if (IsDark) return Mix(c, Color.White, 0.30f);
            return Mix(c, Text, 0.56f);
        }

        /// <summary>Ring / progress colour by pressure.</summary>
        public static Color PressureColor(PressureLevel p)
        {
            if (p == PressureLevel.Critical) return Danger;
            if (p == PressureLevel.High) return Warning;
            return Accent;
        }

        /// <summary>Readable status text colour by pressure.</summary>
        public static Color PressureTextColor(PressureLevel p)
        {
            if (p == PressureLevel.Critical) return DangerText;
            if (p == PressureLevel.High) return WarningSoft;
            return SuccessText;
        }

        public static Color SurfaceColor(SurfaceKind kind)
        {
            switch (kind)
            {
                case SurfaceKind.Sidebar: return Sidebar;
                case SurfaceKind.Bg: return Bg;
                case SurfaceKind.Surface: return Surface;
                default: return Card;
            }
        }

        /// <summary>Re-applies cached palette colours across a control tree after a theme switch and repaints.</summary>
        public static void RefreshTree(Control root)
        {
            if (root == null) return;
            try
            {
                IThemeAware ta = root as IThemeAware;
                if (ta != null) ta.ApplyTheme();
                root.Invalidate();
                for (int i = 0; i < root.Controls.Count; i++) RefreshTree(root.Controls[i]);
            }
            catch (Exception) { }
        }

        // ---- Paint helpers for the shared visual language ----
        private static Bitmap _bdBmp;
        private static string _bdKey = "";

        /// <summary>Paints the themed soft backdrop. Rendered into a cached bitmap (re-rendered on theme/size change or ~5x/s while the ambient drift runs) so full-page repaints stay cheap.</summary>
        public static void PaintBackdrop(Graphics g, float w, float h)
        {
            try
            {
                Bitmap bmp = EnsureBackdrop(w, h, true);
                GraphicsState st = g.Save();
                g.ResetTransform();
                g.DrawImageUnscaled(bmp, 0, 0);
                g.Restore(st);
            }
            catch (Exception)
            {
                try { DrawBackdropRaw(g, w, h); } catch (Exception) { }
            }
        }

        /// <summary>
        /// Paints the slice of the current themed page backdrop that lies under a child control, using the child's
        /// device-pixel offset from the page origin. Custom-painted children (e.g. the header update pill) use this so
        /// their background blends seamlessly into the page gradient instead of showing a rectangular BackColor block.
        /// Reuses the cached page backdrop as-is (same theme &amp; size) so it matches what the parent is displaying.
        /// </summary>
        public static void PaintBackdropForChild(Graphics g, float pageW, float pageH, int offsetX, int offsetY)
        {
            try
            {
                Bitmap bmp = EnsureBackdrop(pageW, pageH, false);
                GraphicsState st = g.Save();
                g.ResetTransform();
                g.DrawImageUnscaled(bmp, -offsetX, -offsetY);
                // Mirror the page-wide pulse tint when a theme switch is fading, so the child area matches the parent
                // during the ~0.23s pulse (MainForm invalidates backdrop children on pulse/ambient frames).
                if (Pulse > 0.01f)
                {
                    int a = (int)(Math.Min(1f, Pulse) * (IsDark ? 40f : 44f));
                    if (a > 0)
                    {
                        Color pc = Mix(Accent, Color.White, 0.35f);
                        using (SolidBrush sb = new SolidBrush(Color.FromArgb(a, pc)))
                        {
                            g.FillRectangle(sb, -offsetX, -offsetY, bmp.Width, bmp.Height);
                        }
                    }
                }
                g.Restore(st);
            }
            catch (Exception)
            {
                try { g.Clear(Bg); } catch (Exception) { }
            }
        }

        private static Bitmap EnsureBackdrop(float w, float h, bool allowTimeRefresh)
        {
            int pw = Math.Max(1, (int)Math.Round(w * S));
            int ph = Math.Max(1, (int)Math.Round(h * S));
            string key = ThemeId + "|" + pw + "x" + ph + "|" + ((int)(BackdropTime * 5f)).ToString(CultureInfo.InvariantCulture);
            bool sizeAndThemeMatch = _bdBmp != null && _bdBmp.Width == pw && _bdBmp.Height == ph && _bdKey.StartsWith(ThemeId + "|", StringComparison.Ordinal);
            bool refreshTime = allowTimeRefresh && _bdKey != key;
            if (_bdBmp == null || !sizeAndThemeMatch || refreshTime)
            {
                Bitmap bmp = new Bitmap(pw, ph);
                using (Graphics bg = Graphics.FromImage(bmp))
                {
                    Theme.Prepare(bg);
                    bg.ScaleTransform((float)pw / Math.Max(1f, w), (float)ph / Math.Max(1f, h));
                    DrawBackdropRaw(bg, w, h);
                }
                Bitmap old = _bdBmp;
                _bdBmp = bmp;
                _bdKey = key;
                if (old != null) { try { old.Dispose(); } catch (Exception) { } }
            }
            return _bdBmp;
        }

        private static void DrawBackdropRaw(Graphics g, float w, float h)
        {
            float ph = BackdropTime;
            if (Glass)
            {
                // Icy blue -> pale violet -> creamy white wash + luminous blue/violet/cyan glass blobs.
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0f, 0f, Math.Max(2f, w), Math.Max(2f, h)), Color.FromArgb(232, 242, 255), Color.FromArgb(243, 236, 255), 30f))
                {
                    g.FillRectangle(lb, 0f, 0f, w, h);
                }
                using (LinearGradientBrush lb2 = new LinearGradientBrush(new RectangleF(w * 0.35f, h * 0.45f, w * 0.7f, h * 0.6f), Color.FromArgb(0, 255, 249, 240), Color.FromArgb(170, 255, 249, 238), 55f))
                {
                    g.FillRectangle(lb2, 0f, h * 0.35f, w, h * 0.65f);
                }
                float x1 = w * 0.86f + (float)Math.Sin(ph * 0.16f) * 44f;
                float y1 = Math.Max(160f, h * 0.16f) + (float)Math.Cos(ph * 0.12f) * 24f;
                DrawBlob(g, x1, y1, 280f, 160f, Accent2, 92);
                float x2 = w * 0.09f + (float)Math.Cos(ph * 0.13f + 1.3f) * 42f;
                float y2 = h * 0.93f + (float)Math.Sin(ph * 0.15f + 0.7f) * 26f;
                DrawBlob(g, x2, y2, 300f, 175f, Color.FromArgb(182, 156, 255), 96);
                float x3 = w * 0.55f + (float)Math.Sin(ph * 0.10f + 2.1f) * 70f;
                float y3 = h * 0.52f + (float)Math.Cos(ph * 0.11f + 0.4f) * 40f;
                DrawBlob(g, x3, y3, 260f, 155f, Accent3, 70);
                DrawBlob(g, w * 0.30f + (float)Math.Cos(ph * 0.09f) * 36f, h * 0.30f, 190f, 120f, Color.White, 130);
                return;
            }
            Color g2 = Mix(Bg, IsDark ? Accent3 : Accent2, IsDark ? 0.055f : 0.10f);
            using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0f, 0f, Math.Max(2f, w), Math.Max(2f, h)), Bg, g2, 35f))
            {
                g.FillRectangle(lb, 0f, 0f, w, h);
            }
            int a1 = IsDark ? 44 : 74;
            int a2 = IsDark ? 36 : 62;
            int a3 = IsDark ? 26 : 44;
            float bx1 = w * 0.86f + (float)Math.Sin(ph * 0.16f) * 44f;
            float by1 = Math.Max(160f, h * 0.16f) + (float)Math.Cos(ph * 0.12f) * 24f;
            DrawBlob(g, bx1, by1, 270f, 145f, Accent, a1);
            float bx2 = w * 0.09f + (float)Math.Cos(ph * 0.13f + 1.3f) * 42f;
            float by2 = h * 0.93f + (float)Math.Sin(ph * 0.15f + 0.7f) * 26f;
            DrawBlob(g, bx2, by2, 290f, 165f, Accent2, a2);
            float bx3 = w * 0.55f + (float)Math.Sin(ph * 0.10f + 2.1f) * 70f;
            float by3 = h * 0.52f + (float)Math.Cos(ph * 0.11f + 0.4f) * 40f;
            DrawBlob(g, bx3, by3, 250f, 150f, Accent3, a3);
        }
        private static void DrawBlob(Graphics g, float cx, float cy, float rx, float ry, Color c, int alpha)
        {
            try
            {
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddEllipse(cx - rx, cy - ry, rx * 2f, ry * 2f);
                    using (PathGradientBrush b = new PathGradientBrush(p))
                    {
                        b.CenterColor = Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c);
                        b.SurroundColors = new Color[] { Color.FromArgb(0, c) };
                        g.FillPath(b, p);
                    }
                }
            }
            catch (Exception) { }
        }

        public static void PaintPulse(Graphics g, float w, float h)
        {
            if (Pulse <= 0.01f) return;
            int a = (int)(Math.Min(1f, Pulse) * (IsDark ? 40f : 44f));
            if (a <= 0) return;
            Color pc = Mix(Accent, Color.White, 0.35f);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(a, pc))) g.FillRectangle(b, 0f, 0f, w, h);
        }

        // ---- Formatting (always invariant, no thousands separators, no comma decimals) ----
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>1 decimal GB: "12.4 GB".</summary>
        public static string Gb1(long bytes)
        {
            if (bytes < 0) bytes = 0;
            return (bytes / 1073741824.0).ToString("0.0", Inv) + " GB";
        }

        /// <summary>GB with 1-2 decimals (e.g. "1.24 GB", "12.4 GB"), MB rounded when below 1 GB.</summary>
        public static string Bytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            double gb = bytes / 1073741824.0;
            if (gb >= 1.0)
            {
                if (gb >= 100.0) return gb.ToString("0.0", Inv) + " GB";
                return gb.ToString("0.0#", Inv) + " GB";
            }
            double mb = bytes / 1048576.0;
            return ((long)Math.Round(mb)).ToString("0", Inv) + " MB";
        }

        public static string DurationMs(int ms)
        {
            if (ms < 0) ms = 0;
            if (ms < 1000) return ms.ToString("0", Inv) + " 毫秒";
            double sec = ms / 1000.0;
            if (sec >= 60.0) return (sec / 60.0).ToString("0.0", Inv) + " 分钟";
            return sec.ToString("0.0", Inv) + " 秒";
        }

        public static string Clock(DateTime t)
        {
            DateTime now = DateTime.Now;
            if (t.Date == now.Date) return t.ToString("HH:mm", Inv);
            return t.ToString("MM-dd HH:mm", Inv);
        }

        public static string Percent(int value)
        {
            if (value < 0) value = 0;
            return value.ToString("0", Inv) + "%";
        }

        public static string Count(int value)
        {
            return value.ToString("0", Inv);
        }

        public static string Countdown(DateTime? next)
        {
            if (!next.HasValue) return "已暂停";
            TimeSpan ts = next.Value - DateTime.Now;
            if (ts.TotalSeconds <= 0) return "即将开始";
            int total = (int)Math.Ceiling(ts.TotalSeconds);
            int m = total / 60;
            int s = total % 60;
            if (m > 0) return "约 " + m.ToString("0", Inv) + " 分 " + s.ToString("0", Inv) + " 秒后";
            return "约 " + s.ToString("0", Inv) + " 秒后";
        }

        public static string TriggerModeLabel(string mode)
        {
            return mode == "interval" ? "固定周期" : "智能守护";
        }

        public static string PressureLabel(PressureLevel p)
        {
            if (p == PressureLevel.Critical) return "内存紧张";
            if (p == PressureLevel.High) return "接近上限";
            return "内存充足";
        }
    }
}
