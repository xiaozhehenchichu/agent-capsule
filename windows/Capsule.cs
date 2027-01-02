using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

static partial class Capsule {
    const string MutexName = @"Local\AgentCapsuleTokens1";
    const string WakeEventName = @"Local\AgentCapsuleWake1";
    const string RunRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunRegName = "AgentCapsule";
    const string BrandTitle = "AgentCapsule";
    const int AnimIntervalMs = 50;
    const double FlashSeconds = 6.0;

    sealed class ThemePalette {
        public string Id;
        public string DisplayName;
        public bool IsLight;
        public Color BgTop;
        public Color BgBot;
        public Color HeaderTop;
        public Color HeaderBot;
        public Color Surface;
        public Color SurfaceHover;
        public Color WellBg;
        public Color CardTop;
        public Color CardBot;
        public Color CardHoverTop;
        public Color CardHoverBot;
        public Color EdgeIdle;
        public Color EdgeHover;
        public Color InnerHighlight;
        public Color Divider;
        public Color RowAlt;
        public Color Ink;
        public Color Secondary;
        public Color Subtle;
        public Color Agy;
        public Color AgyDeep;
        public Color Codex;
        public Color CodexDeep;
        public Color Green;
        public Color Gold;
        public Color Red;
        public Color OffDot;
        public Color OnAccentInk;

        public Color StateColor(string state) {
            switch (state) {
                case "working": return Codex;
                case "pending": return Gold;
                case "reply": return Green;
                case "interrupted":
                case "error": return Red;
                default: return Secondary;
            }
        }

        public static ThemePalette Get(string id) {
            if (id == "porcelain") return Porcelain;
            if (id == "midnight") return Midnight;
            return Obsidian;
        }

        public static string NextThemeId(string id) {
            if (id == "obsidian") return "porcelain";
            if (id == "porcelain") return "midnight";
            return "obsidian";
        }

        public static readonly ThemePalette Obsidian = new ThemePalette {
            Id = "obsidian",
            DisplayName = "曜石钛金",
            IsLight = false,
            BgTop = Color.FromArgb(19, 21, 27),
            BgBot = Color.FromArgb(11, 12, 16),
            HeaderTop = Color.FromArgb(24, 27, 35),
            HeaderBot = Color.FromArgb(17, 19, 25),
            Surface = Color.FromArgb(19, 21, 27),
            SurfaceHover = Color.FromArgb(32, 36, 47),
            WellBg = Color.FromArgb(14, 16, 21),
            CardTop = Color.FromArgb(28, 31, 40),
            CardBot = Color.FromArgb(21, 24, 32),
            CardHoverTop = Color.FromArgb(36, 40, 52),
            CardHoverBot = Color.FromArgb(27, 31, 41),
            EdgeIdle = Color.FromArgb(43, 48, 62),
            EdgeHover = Color.FromArgb(73, 82, 106),
            InnerHighlight = Color.FromArgb(24, 255, 255, 255),
            Divider = Color.FromArgb(37, 42, 55),
            RowAlt = Color.FromArgb(12, 255, 255, 255),
            Ink = Color.FromArgb(244, 246, 250),
            Secondary = Color.FromArgb(161, 170, 191),
            Subtle = Color.FromArgb(108, 117, 140),
            Agy = Color.FromArgb(194, 162, 255),
            AgyDeep = Color.FromArgb(139, 92, 246),
            Codex = Color.FromArgb(90, 200, 250),
            CodexDeep = Color.FromArgb(14, 165, 233),
            Green = Color.FromArgb(52, 211, 153),
            Gold = Color.FromArgb(251, 191, 36),
            Red = Color.FromArgb(248, 113, 113),
            OffDot = Color.FromArgb(68, 75, 94),
            OnAccentInk = Color.FromArgb(12, 14, 20)
        };

        public static readonly ThemePalette Porcelain = new ThemePalette {
            Id = "porcelain",
            DisplayName = "瓷白磨砂",
            IsLight = true,
            BgTop = Color.FromArgb(248, 250, 253),
            BgBot = Color.FromArgb(238, 242, 248),
            HeaderTop = Color.FromArgb(255, 255, 255),
            HeaderBot = Color.FromArgb(245, 248, 252),
            Surface = Color.FromArgb(248, 250, 253),
            SurfaceHover = Color.FromArgb(229, 235, 244),
            WellBg = Color.FromArgb(231, 236, 245),
            CardTop = Color.FromArgb(255, 255, 255),
            CardBot = Color.FromArgb(245, 247, 252),
            CardHoverTop = Color.FromArgb(255, 255, 255),
            CardHoverBot = Color.FromArgb(238, 243, 250),
            EdgeIdle = Color.FromArgb(208, 215, 229),
            EdgeHover = Color.FromArgb(162, 175, 198),
            InnerHighlight = Color.FromArgb(215, 255, 255, 255),
            Divider = Color.FromArgb(216, 222, 234),
            RowAlt = Color.FromArgb(12, 20, 28, 48),
            Ink = Color.FromArgb(20, 24, 36),
            Secondary = Color.FromArgb(72, 82, 102),
            Subtle = Color.FromArgb(118, 129, 152),
            Agy = Color.FromArgb(124, 58, 237),
            AgyDeep = Color.FromArgb(109, 40, 217),
            Codex = Color.FromArgb(2, 132, 199),
            CodexDeep = Color.FromArgb(3, 105, 161),
            Green = Color.FromArgb(5, 150, 105),
            Gold = Color.FromArgb(202, 120, 6),
            Red = Color.FromArgb(220, 38, 38),
            OffDot = Color.FromArgb(172, 180, 198),
            OnAccentInk = Color.FromArgb(255, 255, 255)
        };

        public static readonly ThemePalette Midnight = new ThemePalette {
            Id = "midnight",
            DisplayName = "深海极光",
            IsLight = false,
            BgTop = Color.FromArgb(22, 27, 46),
            BgBot = Color.FromArgb(12, 16, 28),
            HeaderTop = Color.FromArgb(29, 36, 58),
            HeaderBot = Color.FromArgb(20, 25, 42),
            Surface = Color.FromArgb(20, 25, 42),
            SurfaceHover = Color.FromArgb(35, 43, 68),
            WellBg = Color.FromArgb(14, 18, 32),
            CardTop = Color.FromArgb(32, 39, 64),
            CardBot = Color.FromArgb(24, 30, 50),
            CardHoverTop = Color.FromArgb(41, 50, 80),
            CardHoverBot = Color.FromArgb(31, 39, 62),
            EdgeIdle = Color.FromArgb(50, 62, 92),
            EdgeHover = Color.FromArgb(86, 104, 148),
            InnerHighlight = Color.FromArgb(26, 255, 255, 255),
            Divider = Color.FromArgb(42, 52, 78),
            RowAlt = Color.FromArgb(14, 160, 190, 255),
            Ink = Color.FromArgb(242, 246, 255),
            Secondary = Color.FromArgb(164, 178, 208),
            Subtle = Color.FromArgb(108, 124, 158),
            Agy = Color.FromArgb(196, 168, 255),
            AgyDeep = Color.FromArgb(124, 92, 252),
            Codex = Color.FromArgb(104, 204, 255),
            CodexDeep = Color.FromArgb(38, 142, 248),
            Green = Color.FromArgb(80, 232, 182),
            Gold = Color.FromArgb(255, 204, 102),
            Red = Color.FromArgb(255, 122, 138),
            OffDot = Color.FromArgb(72, 84, 114),
            OnAccentInk = Color.FromArgb(12, 16, 28)
        };
    }

    sealed class UiCache : IDisposable {
        readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>(StringComparer.Ordinal);
        public readonly StringFormat Left;
        public readonly StringFormat Center;
        public readonly StringFormat Right;

        public UiCache() {
            Left = MakeFormat(StringAlignment.Near);
            Center = MakeFormat(StringAlignment.Center);
            Right = MakeFormat(StringAlignment.Far);
        }

        static StringFormat MakeFormat(StringAlignment align) {
            var fmt = new StringFormat(StringFormat.GenericTypographic);
            fmt.FormatFlags = StringFormatFlags.NoWrap;
            fmt.Trimming = StringTrimming.EllipsisCharacter;
            fmt.Alignment = align;
            fmt.LineAlignment = StringAlignment.Center;
            return fmt;
        }

        public Font GetFont(string family, float sizePx, bool bold) {
            int keySize = (int)Math.Round(sizePx * 10f);
            string key = family + "|" + keySize + "|" + (bold ? "B" : "R");
            Font f;
            if (fonts.TryGetValue(key, out f)) return f;
            f = new Font(family, sizePx, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            fonts[key] = f;
            return f;
        }

        public void DrawText(Graphics g, string text, RectangleF box, float size, Color color,
                             string family, bool bold, bool right, bool center) {
            Font f = GetFont(family, size, bold);
            StringFormat fmt = center ? Center : (right ? Right : Left);
            using (var brush = new SolidBrush(color)) {
                g.DrawString(text, f, brush, box, fmt);
            }
        }

        public void Dispose() {
            foreach (var kv in fonts) {
                kv.Value.Dispose();
            }
            fonts.Clear();
            Left.Dispose();
            Center.Dispose();
            Right.Dispose();
        }
    }

    static Color BlendColor(Color a, Color b, float t) {
        if (t <= 0f) return a;
        if (t >= 1f) return b;
        return Color.FromArgb(
            (int)Math.Round(a.A + (b.A - a.A) * t),
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    static bool IsAutoStartEnabled() {
        try {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegPath, false)) {
                if (key == null) return false;
                object val = key.GetValue(RunRegName);
                if (val == null) return false;
                string expected = "\"" + Application.ExecutablePath + "\"";
                return string.Equals(val.ToString().Trim(), expected, StringComparison.OrdinalIgnoreCase);
            }
        } catch (Exception) {
            return false;
        }
    }

    static void SetAutoStart(bool enabled) {
        try {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegPath, true)) {
                if (key == null) return;
                if (enabled) key.SetValue(RunRegName, "\"" + Application.ExecutablePath + "\"", RegistryValueKind.String);
                else key.DeleteValue(RunRegName, false);
            }
        } catch (Exception) { }
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

    const int EM_SETCUEBANNER = 0x1501;

    static int ColorRef(Color c) {
        return (c.B << 16) | (c.G << 8) | c.R;
    }

    static Icon CreateManagedIconFromBitmap(Bitmap bmp) {
        IntPtr hIcon = bmp.GetHicon();
        try {
            using (Icon tmp = Icon.FromHandle(hIcon)) {
                return (Icon)tmp.Clone();
            }
        } finally {
            DestroyIcon(hIcon);
        }
    }

    static Bitmap RenderFallbackAppBitmap(int size) {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            DrawBrandLogo(g, 0f, 0f, size, ThemePalette.Obsidian);
        }
        return bmp;
    }

    static Icon LoadBaseAppIcon() {
        try {
            Icon assoc = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (assoc != null && assoc.Width > 0) return assoc;
        } catch (Exception) { }
        using (Bitmap bmp = RenderFallbackAppBitmap(32)) {
            return CreateManagedIconFromBitmap(bmp);
        }
    }

    static Icon BuildTrayStatusIcon(Bitmap baseIconBmp, string stateKey) {
        ThemePalette th = ThemePalette.Obsidian;
        var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(baseIconBmp, new Rectangle(0, 0, 32, 32));

            float cx = 24.5f, cy = 24.5f, r = 6.0f;
            using (var ring = new SolidBrush(th.BgBot)) {
                g.FillEllipse(ring, cx - r - 1.8f, cy - r - 1.8f, (r + 1.8f) * 2f, (r + 1.8f) * 2f);
            }
            if (stateKey == "working") {
                using (var b = new SolidBrush(th.Codex)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
                using (var core = new SolidBrush(Color.FromArgb(236, 249, 255))) g.FillEllipse(core, cx - 2.3f, cy - 2.3f, 4.6f, 4.6f);
            } else if (stateKey == "pending") {
                using (var b = new SolidBrush(th.Gold)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
            } else if (stateKey == "reply") {
                using (var b = new SolidBrush(th.Green)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
                using (var pen = new Pen(Color.FromArgb(12, 26, 20), 1.9f)) {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new[] { new PointF(cx - 3.0f, cy + 0.1f), new PointF(cx - 0.8f, cy + 2.4f), new PointF(cx + 3.2f, cy - 2.2f) });
                }
            } else if (stateKey == "error" || stateKey == "interrupted") {
                using (var b = new SolidBrush(th.Red)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
            } else if (stateKey == "offline") {
                using (var b = new SolidBrush(th.OffDot)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
            } else {
                using (var bg = new SolidBrush(th.Surface)) g.FillEllipse(bg, cx - r, cy - r, r * 2f, r * 2f);
                using (var pen = new Pen(th.Secondary, 2.0f)) g.DrawEllipse(pen, cx - r + 1.2f, cy - r + 1.2f, (r - 1.2f) * 2f, (r - 1.2f) * 2f);
            }
        }
        try {
            return CreateManagedIconFromBitmap(bmp);
        } finally {
            bmp.Dispose();
        }
    }

    static GraphicsPath RoundPath(float x, float y, float w, float h, float r) {
        var path = new GraphicsPath();
        float d = Math.Min(r * 2f, Math.Min(w, h));
        if (d < 1f || w < 1f || h < 1f) {
            path.AddRectangle(new RectangleF(x, y, Math.Max(0.1f, w), Math.Max(0.1f, h)));
            return path;
        }
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    static void FillRound(Graphics g, float x, float y, float w, float h, float r, Color fill, Color border, float borderW) {
        if (w < 0.5f || h < 0.5f) return;
        using (var path = RoundPath(x, y, w, h, r)) {
            if (!fill.IsEmpty && fill.A > 0) {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            }
            if (!border.IsEmpty && border.A > 0) {
                using (var p = new Pen(border, borderW)) g.DrawPath(p, path);
            }
        }
    }

    static void FillRound(Graphics g, float x, float y, float w, float h, float r, Color fill, Color border) {
        FillRound(g, x, y, w, h, r, fill, border, 1f);
    }

    static void FillGradientRound(Graphics g, float x, float y, float w, float h, float r,
                                  Color top, Color bottom, Color border, Color sheenColor, float borderW) {
        if (w < 1f || h < 1f) return;
        var rect = new RectangleF(x, y, w, h);
        using (var path = RoundPath(x, y, w, h, r)) {
            using (var brush = new LinearGradientBrush(rect, top, bottom, LinearGradientMode.Vertical)) {
                g.FillPath(brush, path);
            }
            if (!sheenColor.IsEmpty && sheenColor.A > 0 && w > 8f && h > 4f) {
                GraphicsState st = g.Save();
                try {
                    g.SetClip(path, CombineMode.Intersect);
                    using (var sp = new Pen(sheenColor, 1f)) {
                        float inset = Math.Min(r * 0.65f, 7f);
                        g.DrawLine(sp, x + inset, y + 0.8f, x + w - inset, y + 0.8f);
                    }
                } finally {
                    g.Restore(st);
                }
            }
            if (!border.IsEmpty && border.A > 0) {
                using (var p = new Pen(border, borderW)) g.DrawPath(p, path);
            }
        }
    }

    static void DrawAmbientGlow(Graphics g, float cx, float cy, float rx, float ry, Color centerColor) {
        if (rx < 1f || ry < 1f || centerColor.A == 0) return;
        using (var path = new GraphicsPath()) {
            path.AddEllipse(cx - rx, cy - ry, rx * 2f, ry * 2f);
            using (var pgb = new PathGradientBrush(path)) {
                pgb.CenterPoint = new PointF(cx, cy);
                pgb.CenterColor = centerColor;
                pgb.SurroundColors = new[] { Color.FromArgb(0, centerColor) };
                g.FillPath(pgb, path);
            }
        }
    }

    static void DrawPill(UiCache ui, Graphics g, float x, float y, float w, float h, string text,
                         Color fg, Color bg, Color border, string fontFamily, float fontSize, bool bold) {
        FillRound(g, x, y, w, h, h / 2f, bg, border);
        ui.DrawText(g, text, new RectangleF(x, y, w, h), fontSize, fg, fontFamily, bold, false, true);
    }

    // Studio geometric brand logo matching the v8 Smoked Titanium capsule-lens .ico
    static void DrawBrandLogo(Graphics g, float x, float y, float size, ThemePalette th) {
        float r = size * 0.23f;
        using (var path = RoundPath(x + 0.5f, y + 0.5f, size - 1f, size - 1f, r))
        using (var bg = new LinearGradientBrush(
            new RectangleF(x, y, size, size),
            Color.FromArgb(40, 44, 56),
            Color.FromArgb(14, 16, 22),
            LinearGradientMode.ForwardDiagonal))
        using (var border = new Pen(Color.FromArgb(108, 118, 144), Math.Max(0.9f, size * 0.042f))) {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }
        // Horizontal capsule lens
        float lw = size * 0.76f;
        float lh = size * 0.50f;
        float lx = x + (size - lw) / 2f;
        float ly = y + (size - lh) / 2f - size * 0.01f;
        FillRound(g, lx, ly, lw, lh, lh / 2f, Color.FromArgb(13, 15, 22), Color.FromArgb(118, 130, 160), Math.Max(0.7f, size * 0.03f));
        DrawAmbientGlow(g, lx + lw * 0.30f, ly + lh * 0.5f, lw * 0.30f, lh * 0.45f, Color.FromArgb(92, Color.FromArgb(139, 92, 246)));
        DrawAmbientGlow(g, lx + lw * 0.70f, ly + lh * 0.5f, lw * 0.30f, lh * 0.45f, Color.FromArgb(84, Color.FromArgb(14, 165, 233)));
        DrawAgyIcon(g, lx + lw * 0.29f, ly + lh * 0.5f, lh * 0.32f, Color.FromArgb(220, 198, 255));
        DrawCodexIcon(g, lx + lw * 0.71f, ly + lh * 0.5f, lh * 0.27f, Color.FromArgb(124, 218, 255));
        // Emerald signal jewel
        float dr = Math.Max(1.8f, size * 0.11f);
        float dx = x + size * 0.80f;
        float dy = y + size * 0.80f;
        using (var ring = new SolidBrush(th.IsLight ? Color.FromArgb(245, 248, 252) : Color.FromArgb(12, 14, 20))) {
            g.FillEllipse(ring, dx - dr - 0.9f, dy - dr - 0.9f, (dr + 0.9f) * 2f, (dr + 0.9f) * 2f);
        }
        using (var dot = new SolidBrush(th.Green)) {
            g.FillEllipse(dot, dx - dr, dy - dr, dr * 2f, dr * 2f);
        }
    }

    static void DrawAgyIcon(Graphics g, float cx, float cy, float r, Color color) {
        float k = r * 0.29f;
        var pts = new[] {
            new PointF(cx, cy - r), new PointF(cx + k, cy - k),
            new PointF(cx + r, cy), new PointF(cx + k, cy + k),
            new PointF(cx, cy + r), new PointF(cx - k, cy + k),
            new PointF(cx - r, cy), new PointF(cx - k, cy - k)
        };
        using (var b = new SolidBrush(color)) g.FillPolygon(b, pts);
    }

    static void DrawCodexIcon(Graphics g, float cx, float cy, float r, Color color) {
        float sw = Math.Max(1.3f, r * 0.36f);
        using (var pen = new Pen(color, sw)) {
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
            g.DrawLines(pen, new[] {
                new PointF(cx - r * 0.72f, cy - r * 0.66f),
                new PointF(cx + r * 0.12f, cy - r * 0.04f),
                new PointF(cx - r * 0.72f, cy + r * 0.58f)
            });
            g.DrawLine(pen, cx + r * 0.16f, cy + r * 0.72f, cx + r * 0.86f, cy + r * 0.72f);
        }
    }

    static void DrawStatusGlyph(Graphics g, ThemePalette th, float cx, float cy, float r,
                                string state, bool panelOpen, bool connected, float phase) {
        if (!connected) {
            using (var b = new SolidBrush(th.OffDot)) g.FillEllipse(b, cx - r * 0.58f, cy - r * 0.58f, r * 1.16f, r * 1.16f);
            return;
        }
        if (string.IsNullOrEmpty(state)) {
            if (panelOpen) {
                using (var p = new Pen(th.Secondary, 1.4f)) g.DrawEllipse(p, cx - r * 0.64f, cy - r * 0.64f, r * 1.28f, r * 1.28f);
            } else {
                using (var b = new SolidBrush(th.OffDot)) g.FillEllipse(b, cx - r * 0.54f, cy - r * 0.54f, r * 1.08f, r * 1.08f);
            }
            return;
        }
        Color c = th.StateColor(state);
        float pulse = (float)(0.5 + 0.5 * Math.Sin(phase));
        if (state == "reply") {
            using (var halo = new SolidBrush(Color.FromArgb(th.IsLight ? 28 : 40, c))) g.FillEllipse(halo, cx - r - 0.6f, cy - r - 0.6f, (r + 0.6f) * 2f, (r + 0.6f) * 2f);
            using (var ring = new Pen(Color.FromArgb(190, c), 1.0f)) g.DrawEllipse(ring, cx - r, cy - r, r * 2f, r * 2f);
            using (var pen = new Pen(c, 1.5f)) {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[] {
                    new PointF(cx - r * 0.42f, cy + r * 0.04f),
                    new PointF(cx - r * 0.10f, cy + r * 0.36f),
                    new PointF(cx + r * 0.46f, cy - r * 0.30f)
                });
            }
        } else if (state == "working") {
            float hr = r + 0.9f + pulse * 1.4f;
            using (var halo = new SolidBrush(Color.FromArgb((int)((th.IsLight ? 18 : 26) + pulse * 24), c))) g.FillEllipse(halo, cx - hr, cy - hr, hr * 2f, hr * 2f);
            using (var track = new Pen(Color.FromArgb(th.IsLight ? 45 : 55, c), 1.3f)) g.DrawEllipse(track, cx - r, cy - r, r * 2f, r * 2f);
            float startDeg = ((phase * 115f) - 55f) % 360f;
            using (var arc = new Pen(c, 1.55f)) {
                arc.StartCap = LineCap.Round; arc.EndCap = LineCap.Round;
                g.DrawArc(arc, cx - r, cy - r, r * 2f, r * 2f, startDeg, 215f);
            }
            using (var dot = new SolidBrush(c)) g.FillEllipse(dot, cx - r * 0.34f, cy - r * 0.34f, r * 0.68f, r * 0.68f);
        } else if (state == "pending") {
            float hr = r + 0.8f + pulse * 1.5f;
            using (var halo = new SolidBrush(Color.FromArgb((int)((th.IsLight ? 20 : 28) + pulse * 30), c))) g.FillEllipse(halo, cx - hr, cy - hr, hr * 2f, hr * 2f);
            using (var ring = new Pen(c, 1.25f)) g.DrawEllipse(ring, cx - r * 0.86f, cy - r * 0.86f, r * 1.72f, r * 1.72f);
            using (var hand = new Pen(c, 1.25f)) {
                hand.StartCap = LineCap.Round; hand.EndCap = LineCap.Round;
                g.DrawLine(hand, cx, cy - r * 0.40f, cx, cy + r * 0.04f);
                g.DrawLine(hand, cx, cy + r * 0.04f, cx + r * 0.34f, cy + r * 0.24f);
            }
        } else if (state == "error") {
            using (var halo = new SolidBrush(Color.FromArgb(34, c))) g.FillEllipse(halo, cx - r, cy - r, r * 2f, r * 2f);
            using (var ring = new Pen(Color.FromArgb(200, c), 1.0f)) g.DrawEllipse(ring, cx - r, cy - r, r * 2f, r * 2f);
            using (var pen = new Pen(c, 1.55f)) { pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; g.DrawLine(pen, cx, cy - r * 0.44f, cx, cy + r * 0.10f); }
            using (var dot = new SolidBrush(c)) g.FillEllipse(dot, cx - 0.95f, cy + r * 0.28f, 1.9f, 1.9f);
        } else if (state == "interrupted") {
            using (var halo = new SolidBrush(Color.FromArgb(34, c))) g.FillEllipse(halo, cx - r, cy - r, r * 2f, r * 2f);
            using (var ring = new Pen(c, 1.15f)) g.DrawEllipse(ring, cx - r * 0.86f, cy - r * 0.86f, r * 1.72f, r * 1.72f);
            using (var slash = new Pen(c, 1.3f)) { slash.StartCap = LineCap.Round; slash.EndCap = LineCap.Round; g.DrawLine(slash, cx - r * 0.40f, cy + r * 0.40f, cx + r * 0.40f, cy - r * 0.40f); }
        } else {
            using (var b = new SolidBrush(c)) g.FillEllipse(b, cx - r * 0.54f, cy - r * 0.54f, r * 1.08f, r * 1.08f);
        }
    }

    static void DrawMiniBarsGlyph(Graphics g, float x, float y, float size, ThemePalette th) {
        float bw = Math.Max(2.0f, size * 0.20f);
        float gap = Math.Max(1.4f, size * 0.14f);
        float sx = x + (size - (bw * 3f + gap * 2f)) / 2f;
        float by = y + size - 1f;
        FillRound(g, sx, by - size * 0.46f, bw, size * 0.46f, 1f, th.Agy, Color.Empty);
        FillRound(g, sx + bw + gap, by - size * 0.82f, bw, size * 0.82f, 1f, th.Codex, Color.Empty);
        FillRound(g, sx + (bw + gap) * 2f, by - size * 0.62f, bw, size * 0.62f, 1f, th.Green, Color.Empty);
    }

    static void DrawThemeIcon(Graphics g, float cx, float cy, float r, string themeId, Color color) {
        using (var pen = new Pen(color, 1.35f)) {
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
            if (themeId == "porcelain") {
                g.DrawEllipse(pen, cx - r * 0.52f, cy - r * 0.52f, r * 1.04f, r * 1.04f);
                for (int i = 0; i < 8; i++) {
                    double ang = i * Math.PI / 4.0;
                    g.DrawLine(pen,
                        cx + (float)Math.Cos(ang) * r * 0.80f, cy + (float)Math.Sin(ang) * r * 0.80f,
                        cx + (float)Math.Cos(ang) * r * 1.08f, cy + (float)Math.Sin(ang) * r * 1.08f);
                }
            } else if (themeId == "midnight") {
                DrawAgyIcon(g, cx, cy, r * 0.95f, color);
            } else {
                // Crisp solid crescent moon (circle punched by offset circle)
                using (var b = new SolidBrush(color)) {
                    g.FillEllipse(b, cx - r * 0.80f, cy - r * 0.80f, r * 1.60f, r * 1.60f);
                }
                using (var cut = new SolidBrush(Color.FromArgb(21, 23, 30))) {
                    g.FillEllipse(cut, cx - r * 0.36f, cy - r * 1.02f, r * 1.38f, r * 1.38f);
                }
            }
        }
    }

    static void DrawRefreshIcon(Graphics g, float cx, float cy, float r, Color color, float spinDeg) {
        GraphicsState st = g.Save();
        try {
            if (Math.Abs(spinDeg) > 0.01f) { g.TranslateTransform(cx, cy); g.RotateTransform(spinDeg); g.TranslateTransform(-cx, -cy); }
            using (var pen = new Pen(color, 1.38f)) {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                g.DrawArc(pen, cx - r, cy - r, r * 2f, r * 2f, -35f, 285f);
                float tx = cx + r * 0.82f, ty = cy - r * 0.57f;
                g.DrawLines(pen, new[] { new PointF(tx - 3.3f, ty + 0.1f), new PointF(tx + 0.2f, ty + 0.5f), new PointF(tx + 0.4f, ty - 2.9f) });
            }
        } finally {
            g.Restore(st);
        }
    }

    static void DrawPinIcon(Graphics g, float cx, float cy, float r, bool pinned, Color color) {
        using (var pen = new Pen(color, 1.3f)) {
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
            var head = new[] {
                new PointF(cx - r * 0.52f, cy - r * 0.74f), new PointF(cx + r * 0.52f, cy - r * 0.74f),
                new PointF(cx + r * 0.30f, cy - r * 0.08f), new PointF(cx + r * 0.64f, cy + r * 0.22f),
                new PointF(cx - r * 0.64f, cy + r * 0.22f), new PointF(cx - r * 0.30f, cy - r * 0.08f)
            };
            if (pinned) { using (var b = new SolidBrush(color)) g.FillPolygon(b, head); }
            else g.DrawPolygon(pen, head);
            g.DrawLine(pen, cx, cy + r * 0.22f, cx, cy + r * 0.86f);
        }
    }

    static void DrawChevron(Graphics g, float cx, float cy, bool up, Color color) {
        using (var pen = new Pen(color, 1.5f)) {
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
            if (up) g.DrawLines(pen, new[] { new PointF(cx - 3.8f, cy + 1.8f), new PointF(cx, cy - 1.8f), new PointF(cx + 3.8f, cy + 1.8f) });
            else g.DrawLines(pen, new[] { new PointF(cx - 3.8f, cy - 1.8f), new PointF(cx, cy + 1.8f), new PointF(cx + 3.8f, cy - 1.8f) });
        }
    }

    static void DrawStackedHBar(Graphics g, float x, float y, float w, float h, long av, long cv, ThemePalette th) {
        float r = h / 2f;
        FillRound(g, x, y, w, h, r, th.WellBg, Color.Empty);
        long sum = av + cv;
        if (sum <= 0L) return;
        float gap = (av > 0 && cv > 0) ? 2f : 0f;
        float usable = Math.Max(0f, w - gap);
        float aw = av > 0 ? Math.Max(4f, (float)(usable * ((double)av / sum))) : 0f;
        if (aw > usable) aw = usable;
        if (av > 0) FillGradientRound(g, x, y, aw, h, r, th.Agy, th.AgyDeep, Color.Empty, Color.Empty, 1f);
        if (cv > 0) {
            float cx = x + (av > 0 ? aw + gap : 0f);
            float cw = Math.Max(0f, x + w - cx);
            if (cw >= 3f) FillGradientRound(g, cx, y, cw, h, r, th.Codex, th.CodexDeep, Color.Empty, Color.Empty, 1f);
        }
    }

    static void DrawCompositionBar(Graphics g, float x, float y, float w, float h, long? inp, long? outp, long? cache, ThemePalette th) {
        float r = h / 2f;
        FillRound(g, x, y, w, h, r, th.IsLight ? Color.FromArgb(212, 220, 234) : Color.FromArgb(30, 35, 48), Color.Empty);
        long vi = inp.HasValue ? inp.Value : 0L;
        long vo = outp.HasValue ? outp.Value : 0L;
        long vc = cache.HasValue ? cache.Value : 0L;
        long sum = vi + vo + vc;
        if (sum <= 0L) return;
        float cur = x;
        float[] vals = new[] { (float)vi, (float)vo, (float)vc };
        Color[] cols = new[] { th.Codex, th.Gold, th.Agy };
        for (int i = 0; i < 3; i++) {
            if (vals[i] <= 0f) continue;
            float seg = Math.Max(3f, w * (vals[i] / sum));
            if (cur + seg > x + w) seg = (x + w) - cur;
            if (seg >= 1.5f) FillRound(g, cur, y, seg, h, r, cols[i], Color.Empty);
            cur += seg + 1.2f;
            if (cur >= x + w) break;
        }
    }

    sealed class ThemeMenuColors : ProfessionalColorTable {
        readonly ThemePalette th;
        public ThemeMenuColors(ThemePalette palette) { th = palette; }
        public override Color ToolStripDropDownBackground { get { return th.Surface; } }
        public override Color ImageMarginGradientBegin { get { return th.Surface; } }
        public override Color ImageMarginGradientMiddle { get { return th.Surface; } }
        public override Color ImageMarginGradientEnd { get { return th.Surface; } }
        public override Color MenuBorder { get { return th.EdgeIdle; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuItemSelected { get { return th.SurfaceHover; } }
        public override Color SeparatorDark { get { return th.Divider; } }
        public override Color SeparatorLight { get { return th.Surface; } }
        public override Color CheckBackground { get { return th.CardTop; } }
        public override Color CheckSelectedBackground { get { return th.EdgeIdle; } }
    }

    sealed class ThemeMenuRenderer : ToolStripProfessionalRenderer {
        readonly ThemePalette th;
        public ThemeMenuRenderer(ThemePalette palette) : base(new ThemeMenuColors(palette)) {
            th = palette;
            RoundedEdges = true;
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            e.TextColor = e.Item.Enabled ? th.Ink : th.Subtle;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = e.ImageRectangle;
            float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f;
            using (var pen = new Pen(th.Green, 1.8f)) {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[] { new PointF(cx - 4f, cy), new PointF(cx - 1f, cy + 3f), new PointF(cx + 4.5f, cy - 3f) });
            }
        }
    }

    sealed class HitRegion {
        public RectangleF Rect;
        public int Kind;
        public string Tool;
        public string Hash;
        public int Index;
    }

    sealed class PromptLayout {
        public PromptInfo Prompt;
        public RectangleF CardRect;
        public RectangleF CancelRect;
        public readonly List<RectangleF> OptionRects = new List<RectangleF>();
    }

    sealed class Widget : Form {
        internal const int CompactW = 368;
        internal const int HeaderH = 44;
        internal const int ExpandedW = 388;
        internal const int ExpandedHeaderH = 42;
        internal const int TokenH = 408;

        const int HitToggle = 1;
        const int HitTokenLink = 2;
        const int HitBack = 3;
        const int HitDaily = 4;
        const int HitRefresh = 5;
        const int HitPin = 6;
        const int HitTheme = 7;
        const int HitToggleTarget = 8;
        const int HitCompactToken = 9;
        const int HitTab0 = 10;
        const int HitTab1 = 11;
        const int HitTab2 = 12;
        const int HitSelectTool = 20;
        const int HitChoiceOption = 21;
        const int HitCancelPrompt = 22;
        const int HitSendText = 23;
        const int HitChartBar = 30;
        const int HitHeroCopy = 31;

        readonly UiCache ui = new UiCache();
        readonly System.Windows.Forms.Timer pollTimer;
        readonly System.Windows.Forms.Timer animTimer;
        readonly ContextMenuStrip menu;
        readonly Font menuFont;
        readonly ToolStripMenuItem toggleItem;
        readonly ToolStripMenuItem tokenItem;
        readonly ToolStripMenuItem mobileRelayItem;
        readonly ToolStripMenuItem themeItem;
        readonly ToolStripMenuItem refreshItem;
        readonly ToolStripMenuItem autoStartItem;
        readonly ToolStripMenuItem pinItem;
        readonly ToolStripMenuItem hideItem;
        readonly ToolStripMenuItem resetPosItem;
        readonly ToolStripMenuItem exitItem;
        readonly ToolTip tip;
        readonly Journal journal;
        readonly string sourcePath;
        readonly string prefsPath;
        readonly Prefs prefs;
        readonly EventWaitHandle wakeEvent;
        readonly ManualResetEvent stopEvent = new ManualResetEvent(false);

        readonly TextBox replyBox;
        Font replyFont;
        float replyFontScale;

        readonly NotifyIcon tray;
        readonly Icon baseAppIcon;
        readonly Bitmap baseAppBitmap;
        Icon trayIcon;
        string lastTrayStateKey = "";

        readonly Dictionary<string, EventItem> lastSeen = new Dictionary<string, EventItem>();
        readonly Dictionary<string, DateTime> flashUntil = new Dictionary<string, DateTime>();
        bool transitionsInitialized;

        readonly List<HitRegion> hits = new List<HitRegion>();
        readonly List<PromptLayout> promptLayouts = new List<PromptLayout>();
        RectangleF replyCardRect;
        RectangleF replyTargetRect;
        RectangleF replyInputFrame;
        RectangleF replyBoxRect;
        RectangleF sendBtnRect;
        float replyHintY;
        bool hasReplyHint;
        float eventsHeaderY;
        float eventsStartY;
        int visibleEventRows;
        RectangleF tokenBarRect;
        int layoutHeight = HeaderH;

        PowerModeChangedEventHandler powerHandler;
        EventHandler displayHandler;

        ThemePalette theme;
        Source source;
        TcpLanRelay lanRelay;
        View current;
        Usage usage;
        string connection = "未配置 source.conf";
        string replyTool = "AGY";
        string sendFeedback = "";
        Color sendFeedbackColor;
        DateTime feedbackUntil = DateTime.MinValue;
        DateTime copyFlashUntil = DateTime.MinValue;
        string armedKey = "";
        DateTime armedUntil = DateTime.MinValue;
        int hoverChartCol = -1;
        bool busy;
        bool sending;
        bool ready;
        bool expanded;
        bool tokenView;
        bool dailyView;
        bool dwmRounded;
        int tab;
        bool hovered;
        int hotIdx = -1;
        float scale = 1f;
        float animPhase;
        bool previewMode;
        bool pointerDown;
        bool dragging;
        Point dragCursor;
        Point dragStart;

        public Widget(EventWaitHandle wake) : this(wake, false) { }

        internal Widget(EventWaitHandle wake, bool isPreview) {
            wakeEvent = wake;
            previewMode = isPreview;
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            if (isPreview) {
                string tmpBase = Path.Combine(Path.GetTempPath(), "ac-prev8-" + Guid.NewGuid().ToString("N"));
                sourcePath = tmpBase + ".conf";
                journal = new Journal(tmpBase + ".tsv");
                prefsPath = tmpBase + ".ini";
                prefs = new Prefs { TopMost = true, Tab = 1, Theme = "obsidian" };
            } else {
                sourcePath = Path.Combine(exeDir, "source.conf");
                journal = new Journal(Path.Combine(exeDir, "token-daily.tsv"));
                prefsPath = Path.Combine(exeDir, "capsule-prefs.ini");
                prefs = Prefs.Load(prefsPath);
            }
            tab = prefs.Tab;
            theme = ThemePalette.Get(prefs.Theme);
            sendFeedbackColor = theme.Secondary;

            baseAppIcon = LoadBaseAppIcon();
            baseAppBitmap = baseAppIcon.ToBitmap();

            Text = BrandTitle;
            Icon = baseAppIcon;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = prefs.TopMost;
            BackColor = theme.BgBot;
            Cursor = Cursors.Hand;
            KeyPreview = true;

            SetStyle(ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.UserPaint
                     | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw, true);

            replyFont = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            replyFontScale = 1f;
            replyBox = new TextBox {
                BorderStyle = BorderStyle.None,
                BackColor = theme.WellBg,
                ForeColor = theme.Ink,
                Font = replyFont,
                MaxLength = 500,
                Visible = false,
                TabStop = true
            };
            replyBox.KeyDown += delegate(object sender, KeyEventArgs ke) {
                if (ke.KeyCode == Keys.Enter) {
                    ke.SuppressKeyPress = true; ke.Handled = true;
                    SendReplyTextAsync();
                } else if (ke.KeyCode == Keys.Escape) {
                    ke.SuppressKeyPress = true; ke.Handled = true;
                    ActiveControl = null;
                }
            };
            replyBox.GotFocus += delegate { Invalidate(); };
            replyBox.LostFocus += delegate { Invalidate(); };
            replyBox.HandleCreated += delegate { UpdateCueBanner(); };
            Controls.Add(replyBox);

            menu = new ContextMenuStrip();
            menuFont = new Font("Microsoft YaHei UI", 9f);
            menu.Font = menuFont;
            ApplyMenuTheme();

            toggleItem = new ToolStripMenuItem("展开详情");
            toggleItem.Click += delegate { Show(); EnsureOnScreen(); ToggleExpanded(); UpdatePollInterval(); };

            tokenItem = new ToolStripMenuItem("Token 仪表盘");
            tokenItem.Click += delegate {
                Show(); EnsureOnScreen();
                expanded = true; tokenView = true;
                ComputeLayout(); ApplySize(true); LayoutControls(); UpdatePollInterval(); Invalidate();
            };

            mobileRelayItem = new ToolStripMenuItem("手机远程中继 (LAN :8766)");
            mobileRelayItem.Click += delegate {
                prefs.MobileLan = !prefs.MobileLan;
                ApplyLanRelay();
                SavePrefs();
            };

            themeItem = new ToolStripMenuItem("切换主题");
            themeItem.Click += delegate { CycleTheme(); };

            refreshItem = new ToolStripMenuItem("立即刷新");
            refreshItem.Click += delegate { if (usage != null) usage.Key = ""; Poll(); };

            autoStartItem = new ToolStripMenuItem("开机自启");
            autoStartItem.Click += delegate { SetAutoStart(!IsAutoStartEnabled()); };

            pinItem = new ToolStripMenuItem("置顶显示");
            pinItem.Click += delegate { TopMost = !TopMost; SavePrefs(); UpdateTooltip(); ApplyDwmBorderColor(hovered); Invalidate(); };

            hideItem = new ToolStripMenuItem("隐藏到托盘");
            hideItem.Click += delegate {
                if (Visible) Hide(); else { Show(); EnsureOnScreen(); BringToFront(); }
                UpdatePollInterval(); SyncAnimTimer();
            };

            resetPosItem = new ToolStripMenuItem("重置位置");
            resetPosItem.Click += delegate { Show(); ResetPosition(); SavePrefs(); UpdatePollInterval(); SyncAnimTimer(); };

            exitItem = new ToolStripMenuItem("退出挂件");
            exitItem.Click += delegate { Close(); };

            menu.Items.Add(toggleItem);
            menu.Items.Add(tokenItem);
            menu.Items.Add(mobileRelayItem);
            menu.Items.Add(themeItem);
            menu.Items.Add(refreshItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(autoStartItem);
            menu.Items.Add(pinItem);
            menu.Items.Add(hideItem);
            menu.Items.Add(resetPosItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);
            menu.Opening += delegate {
                toggleItem.Text = expanded ? "收起胶囊" : "展开详情";
                bool relayOn = (lanRelay != null && lanRelay.IsRunning);
                mobileRelayItem.Checked = relayOn;
                if (relayOn) mobileRelayItem.Text = "手机远程中继 (LAN :" + lanRelay.ActivePort.ToString(Inv) + " 运行中)";
                else if (prefs.MobileLan && lanRelay != null && lanRelay.LastError.Length > 0) mobileRelayItem.Text = "手机远程中继 (端口占用)";
                else mobileRelayItem.Text = "手机远程中继 (LAN :8766)";
                themeItem.Text = "切换主题（当前：" + theme.DisplayName + "）";
                autoStartItem.Checked = IsAutoStartEnabled();
                pinItem.Checked = TopMost;
                hideItem.Text = Visible ? "隐藏到托盘" : "显示悬浮窗";
            };
            ContextMenuStrip = menu;

            tip = new ToolTip { AutoPopDelay = 12000, InitialDelay = 450, ReshowDelay = 200, ShowAlways = true };

            if (!isPreview) {
                tray = new NotifyIcon {
                    Visible = true,
                    ContextMenuStrip = menu,
                    Text = SafeTrayText(BrandTitle + " · 未配置 source.conf")
                };
                UpdateTrayIcon("offline");
                tray.MouseClick += delegate(object sender, MouseEventArgs me) {
                    if (me.Button != MouseButtons.Left) return;
                    if (!Visible) { Show(); EnsureOnScreen(); BringToFront(); Activate(); }
                    else { ToggleExpanded(); BringToFront(); }
                    UpdatePollInterval(); SyncAnimTimer();
                };
                tray.MouseDoubleClick += delegate(object sender, MouseEventArgs me) {
                    if (me.Button != MouseButtons.Left) return;
                    Show(); EnsureOnScreen();
                    expanded = true; tokenView = true;
                    ComputeLayout(); ApplySize(true); LayoutControls(); BringToFront();
                    UpdatePollInterval(); SyncAnimTimer(); Invalidate();
                };
            }

            pollTimer = new System.Windows.Forms.Timer { Interval = 2500 };
            pollTimer.Tick += delegate { ExpireTransientUi(); Poll(); };

            animTimer = new System.Windows.Forms.Timer { Interval = AnimIntervalMs };
            animTimer.Tick += delegate {
                if (IsDisposed || !NeedsAnimation()) { animTimer.Stop(); return; }
                animPhase += 0.14f;
                if (animPhase > 628.3185f) animPhase -= 628.3185f;
                if (armedKey.Length > 0 && DateTime.UtcNow >= armedUntil) armedKey = "";
                Invalidate();
            };

            powerHandler = delegate(object sender, PowerModeChangedEventArgs pe) {
                if (pe.Mode != PowerModes.Resume) return;
                try {
                    if (!IsDisposed && IsHandleCreated) {
                        BeginInvoke(new MethodInvoker(delegate {
                            if (IsDisposed) return;
                            if (usage != null) usage.Key = "";
                            Poll();
                        }));
                    }
                } catch (Exception) { }
            };

            displayHandler = delegate {
                try {
                    if (!IsDisposed && IsHandleCreated) {
                        BeginInvoke(new MethodInvoker(delegate {
                            if (IsDisposed) return;
                            EnsureOnScreen(); Invalidate();
                        }));
                    }
                } catch (Exception) { }
            };

            Shown += delegate {
                if (previewMode) return;
                ApplyDarkHint();
                ApplyLanRelay();
                SystemEvents.PowerModeChanged += powerHandler;
                SystemEvents.DisplaySettingsChanged += displayHandler;
                StartWakeListener();
                Poll();
                pollTimer.Start();
            };

            FormClosed += delegate {
                stopEvent.Set();
                pollTimer.Stop();
                animTimer.Stop();
                if (!previewMode) {
                    if (powerHandler != null) SystemEvents.PowerModeChanged -= powerHandler;
                    if (displayHandler != null) SystemEvents.DisplaySettingsChanged -= displayHandler;
                }
                if (tray != null) { tray.Visible = false; tray.Dispose(); }
                if (lanRelay != null) { lanRelay.Dispose(); lanRelay = null; }
                if (trayIcon != null) trayIcon.Dispose();
                if (baseAppBitmap != null) baseAppBitmap.Dispose();
                if (baseAppIcon != null) baseAppIcon.Dispose();
                if (replyFont != null) replyFont.Dispose();
                ui.Dispose();
                pollTimer.Dispose();
                animTimer.Dispose();
                tip.Dispose();
                menu.Dispose();
                menuFont.Dispose();
                stopEvent.Dispose();
            };
        }

        void ApplyLanRelay() {
            if (previewMode) return;
            if (prefs.MobileLan) {
                if (lanRelay == null) lanRelay = new TcpLanRelay(8766, "127.0.0.1", 8765);
                if (!lanRelay.IsRunning) lanRelay.Start(System.Net.IPAddress.Any);
            } else {
                if (lanRelay != null) {
                    lanRelay.Dispose();
                    lanRelay = null;
                }
            }
        }

        void ApplyMenuTheme() {
            menu.Renderer = new ThemeMenuRenderer(theme);
            menu.BackColor = theme.Surface;
            menu.ForeColor = theme.Ink;
        }

        void CycleTheme() {
            theme = ThemePalette.Get(ThemePalette.NextThemeId(theme.Id));
            prefs.Theme = theme.Id;
            BackColor = theme.BgBot;
            if (replyBox != null) {
                replyBox.BackColor = theme.WellBg;
                replyBox.ForeColor = theme.Ink;
            }
            ApplyMenuTheme();
            ApplyDarkHint();
            SavePrefs();
            Invalidate();
        }

        void UpdatePollInterval() {
            if (previewMode || IsDisposed) return;
            int target = 3500;
            if (!Visible || current == null) target = 6000;
            else if (expanded || busy || sending || AggregateTrayState(current) == "working" || AggregateTrayState(current) == "pending") target = 2000;
            if (pollTimer.Interval != target) pollTimer.Interval = target;
        }

        bool NeedsAnimation() {
            if (IsDisposed || !Visible) return false;
            if (busy || sending || IsFlashing("AGY") || IsFlashing("Codex") || armedKey.Length > 0 || copyFlashUntil > DateTime.UtcNow) return true;
            if (current != null) {
                if (current.Prompts.Count > 0) return true;
                EventItem a = LatestEvent(current, "AGY");
                if (a != null && (a.State == "working" || a.State == "pending")) return true;
                EventItem c = LatestEvent(current, "Codex");
                if (c != null && (c.State == "working" || c.State == "pending")) return true;
            }
            return false;
        }

        void SyncAnimTimer() {
            if (previewMode || IsDisposed) return;
            if (NeedsAnimation()) { if (!animTimer.Enabled) animTimer.Start(); }
            else { if (animTimer.Enabled) animTimer.Stop(); }
        }

        void UpdateCueBanner() {
            try {
                if (replyBox != null && replyBox.IsHandleCreated) {
                    string cue = source == null
                        ? "请先配置 source.conf"
                        : ("发给 " + replyTool + " 的简短指令…");
                    SendMessage(replyBox.Handle, EM_SETCUEBANNER, (IntPtr)1, cue);
                }
            } catch (Exception) { }
        }

        void ExpireTransientUi() {
            bool dirty = false;
            if (sendFeedback.Length > 0 && feedbackUntil != DateTime.MinValue && DateTime.UtcNow >= feedbackUntil) {
                sendFeedback = ""; feedbackUntil = DateTime.MinValue; dirty = true;
            }
            if (armedKey.Length > 0 && DateTime.UtcNow >= armedUntil) {
                armedKey = ""; dirty = true;
            }
            if (copyFlashUntil != DateTime.MinValue && DateTime.UtcNow >= copyFlashUntil) {
                copyFlashUntil = DateTime.MinValue; dirty = true;
            }
            SyncAnimTimer();
            if (dirty) {
                if (expanded && !tokenView) { ComputeLayout(); ApplySize(true); LayoutControls(); }
                Invalidate();
            }
        }

        void SetFeedback(string msg, Color color, double seconds) {
            sendFeedback = msg; sendFeedbackColor = color;
            feedbackUntil = seconds > 0 ? DateTime.UtcNow.AddSeconds(seconds) : DateTime.MinValue;
            if (expanded && !tokenView) { ComputeLayout(); ApplySize(true); LayoutControls(); }
            Invalidate();
        }

        void SavePrefs() {
            if (previewMode) return;
            prefs.HasPos = true; prefs.X = Left; prefs.Y = Top;
            prefs.TopMost = TopMost; prefs.Tab = tab; prefs.Theme = theme.Id;
            prefs.Save(prefsPath);
        }

        void UpdateTrayIcon(string stateKey) {
            if (tray == null || baseAppBitmap == null) return;
            if (stateKey == lastTrayStateKey && trayIcon != null) return;
            try {
                Icon next = BuildTrayStatusIcon(baseAppBitmap, stateKey);
                Icon prev = trayIcon;
                trayIcon = next; tray.Icon = next; lastTrayStateKey = stateKey;
                if (prev != null) prev.Dispose();
            } catch (Exception) {
                if (tray.Icon == null && baseAppIcon != null) tray.Icon = baseAppIcon;
            }
        }

        bool IsFlashing(string tool) {
            DateTime until;
            return flashUntil.TryGetValue(tool, out until) && DateTime.UtcNow < until;
        }

        float FlashStrength(string tool) {
            DateTime until;
            if (!flashUntil.TryGetValue(tool, out until)) return 0f;
            double rem = (until - DateTime.UtcNow).TotalSeconds;
            if (rem <= 0.0) return 0f;
            float ratio = (float)Math.Min(1.0, rem / FlashSeconds);
            return (float)(0.5 - 0.5 * Math.Cos(ratio * Math.PI));
        }

        void StartWakeListener() {
            if (wakeEvent == null) return;
            var t = new Thread(delegate() {
                WaitHandle[] handles = new WaitHandle[] { wakeEvent, stopEvent };
                while (true) {
                    if (WaitHandle.WaitAny(handles) == 1) break;
                    try {
                        if (!IsDisposed && IsHandleCreated) BeginInvoke(new MethodInvoker(OnWakeSignal));
                    } catch (Exception) { break; }
                }
            });
            t.IsBackground = true; t.Start();
        }

        void OnWakeSignal() {
            if (IsDisposed) return;
            Show(); EnsureOnScreen();
            bool prevTop = TopMost; TopMost = true; BringToFront(); TopMost = prevTop;
            if (usage != null) usage.Key = "";
            UpdatePollInterval(); SyncAnimTimer(); Poll(); Invalidate();
        }

        protected override CreateParams CreateParams {
            get {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000;
                cp.ExStyle |= 0x00000080;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            ApplyDarkHint();
        }

        Color ComputeAccentBorderColor(bool isHover) {
            if (IsFlashing("AGY") || IsFlashing("Codex")) {
                float fs = Math.Max(FlashStrength("AGY"), FlashStrength("Codex"));
                return BlendColor(isHover ? theme.EdgeHover : theme.EdgeIdle, theme.Green, fs * 0.72f);
            }
            if (current != null && current.Prompts.Count > 0) {
                return BlendColor(isHover ? theme.EdgeHover : theme.EdgeIdle, theme.Gold, isHover ? 0.65f : 0.45f);
            }
            if (AggregateTrayState(current) == "working") {
                return BlendColor(isHover ? theme.EdgeHover : theme.EdgeIdle, theme.Codex, isHover ? 0.55f : 0.35f);
            }
            return isHover ? theme.EdgeHover : theme.EdgeIdle;
        }

        void ApplyDarkHint() {
            if (!IsHandleCreated) return;
            try {
                int dark = theme.IsLight ? 0 : 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            } catch (Exception) { }
            try {
                int pref = 2; // DWMWCP_ROUND (8px concentric radius on Win11)
                int hr = DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int));
                if (hr == 0) {
                    dwmRounded = true;
                    Region old = Region; Region = null;
                    if (old != null) old.Dispose();
                    ApplyDwmBorderColor(hovered);
                } else {
                    dwmRounded = false;
                }
            } catch (Exception) {
                dwmRounded = false;
            }
        }

        void ApplyDwmBorderColor(bool isHover) {
            if (!dwmRounded || !IsHandleCreated) return;
            try {
                int cr = ColorRef(ComputeAccentBorderColor(isHover));
                DwmSetWindowAttribute(Handle, 34, ref cr, sizeof(int));
            } catch (Exception) { }
        }

        int Px(float dip) { return (int)Math.Round(dip * scale); }
        int LogicalWidth { get { return expanded ? ExpandedW : CompactW; } }

        string ComputeReplyHint(out Color color) {
            if (sendFeedback.Length > 0) { color = sendFeedbackColor; return sendFeedback; }
            if (source == null) { color = theme.Subtle; return "未配置 source.conf"; }
            if (current != null) {
                bool isOpen = current.Panes.ContainsKey(replyTool) && current.Panes[replyTool];
                if (!isOpen) { color = theme.Subtle; return replyTool + " 尚未启动，请先在 WSL 中打开"; }
                if (current.Prompts.ContainsKey(replyTool)) { color = theme.Gold; return "上方存在待选菜单，请优先选择"; }
                string reason;
                if (current.ReadyReason.TryGetValue(replyTool, out reason)) {
                    if (reason == "layer2") { color = theme.Gold; return "当前聚焦会话列表，请先进入对话"; }
                    if (reason == "welcome") { color = theme.Gold; return "等待登录或选择会话"; }
                }
            }
            color = theme.Subtle;
            return "";
        }

        void ComputeLayout() {
            hits.Clear();
            promptLayouts.Clear();
            if (!expanded) {
                hits.Add(new HitRegion { Rect = new RectangleF(266f, 7f, 68f, 30f), Kind = HitCompactToken });
                layoutHeight = HeaderH;
                return;
            }
            float w = ExpandedW;
            hits.Add(new HitRegion { Rect = new RectangleF(w - 122f, 9f, 24f, 24f), Kind = HitTheme });
            hits.Add(new HitRegion { Rect = new RectangleF(w - 93f, 9f, 24f, 24f), Kind = HitRefresh });
            hits.Add(new HitRegion { Rect = new RectangleF(w - 64f, 9f, 24f, 24f), Kind = HitPin });
            hits.Add(new HitRegion { Rect = new RectangleF(0f, 0f, w, ExpandedHeaderH), Kind = HitToggle });

            if (tokenView) {
                hits.Add(new HitRegion { Rect = new RectangleF(12f, 50f, 68f, 26f), Kind = HitBack });
                float tw = 196f / 3f;
                hits.Add(new HitRegion { Rect = new RectangleF(86f, 50f, tw, 26f), Kind = HitTab0 });
                hits.Add(new HitRegion { Rect = new RectangleF(86f + tw, 50f, tw, 26f), Kind = HitTab1 });
                hits.Add(new HitRegion { Rect = new RectangleF(86f + tw * 2f, 50f, tw, 26f), Kind = HitTab2 });
                hits.Add(new HitRegion { Rect = new RectangleF(w - 100f, 50f, 88f, 26f), Kind = HitDaily });
                if (!dailyView) {
                    hits.Add(new HitRegion { Rect = new RectangleF(12f, 84f, w - 24f, 152f), Kind = HitHeroCopy });
                    float chartX = 24f, chartW = w - 48f;
                    float slotW = chartW / 7f;
                    for (int col = 0; col < 7; col++) {
                        hits.Add(new HitRegion { Rect = new RectangleF(chartX + col * slotW, 272f, slotW, 92f), Kind = HitChartBar, Index = col });
                    }
                }
                layoutHeight = TokenH;
                return;
            }

            // 2-column Bento tiles (178 x 74 each)
            hits.Add(new HitRegion { Rect = new RectangleF(12f, 50f, 178f, 74f), Kind = HitSelectTool, Tool = "AGY" });
            hits.Add(new HitRegion { Rect = new RectangleF(198f, 50f, 178f, 74f), Kind = HitSelectTool, Tool = "Codex" });

            float y = 132f;
            bool hasPrompts = false;
            if (current != null && current.Prompts.Count > 0) {
                string[] tools = new[] { "AGY", "Codex" };
                for (int t = 0; t < tools.Length; t++) {
                    PromptInfo pr;
                    if (!current.Prompts.TryGetValue(tools[t], out pr) || pr.Options.Count == 0) continue;
                    hasPrompts = true;
                    float cardH = 34f + pr.Options.Count * 30f + Math.Max(0, pr.Options.Count - 1) * 5f + 10f;
                    var pl = new PromptLayout {
                        Prompt = pr,
                        CardRect = new RectangleF(12f, y, w - 24f, cardH),
                        CancelRect = new RectangleF(w - 58f, y + 7f, 36f, 20f)
                    };
                    hits.Add(new HitRegion { Rect = pl.CancelRect, Kind = HitCancelPrompt, Tool = pr.Tool, Hash = pr.Hash });
                    float oy = y + 34f;
                    for (int i = 0; i < pr.Options.Count; i++) {
                        var rc = new RectangleF(23f, oy, w - 43f, 30f);
                        pl.OptionRects.Add(rc);
                        hits.Add(new HitRegion { Rect = rc, Kind = HitChoiceOption, Tool = pr.Tool, Hash = pr.Hash, Index = i });
                        oy += 35f;
                    }
                    promptLayouts.Add(pl);
                    y += cardH + 8f;
                }
            }

            // Unified Spotlight Command Dock (364 x 44)
            replyCardRect = new RectangleF(12f, y, w - 24f, 44f);
            replyTargetRect = new RectangleF(19f, y + 8f, 72f, 28f);
            replyInputFrame = new RectangleF(96f, y + 7f, w - 176f, 30f);
            replyBoxRect = new RectangleF(104f, y + 13f, w - 192f, 18f);
            sendBtnRect = new RectangleF(w - 75f, y + 7f, 56f, 30f);
            hits.Add(new HitRegion { Rect = replyTargetRect, Kind = HitToggleTarget });
            hits.Add(new HitRegion { Rect = sendBtnRect, Kind = HitSendText });
            y += 44f;

            Color unusedColor;
            hasReplyHint = ComputeReplyHint(out unusedColor).Length > 0;
            if (hasReplyHint) {
                replyHintY = y + 2f;
                y += 18f;
            }
            y += 8f;

            // Recent activity timeline
            eventsHeaderY = y;
            y += 20f;
            eventsStartY = y;
            int maxRows = hasPrompts ? 3 : 4;
            int evCount = current == null ? 0 : current.Events.Count;
            visibleEventRows = Math.Min(evCount, maxRows);
            int rows = Math.Max(1, visibleEventRows);
            y += rows * 25f;

            // Bottom Token Telemetry Bento card (54px)
            tokenBarRect = new RectangleF(12f, y + 8f, w - 24f, 54f);
            hits.Add(new HitRegion { Rect = tokenBarRect, Kind = HitTokenLink });
            layoutHeight = (int)Math.Ceiling(y + 8f + 54f + 12f);
        }

        void LayoutControls() {
            if (replyBox == null || previewMode) return;
            bool showBox = expanded && !tokenView;
            if (showBox) {
                if (Math.Abs(scale - replyFontScale) > 0.01f) {
                    Font old = replyFont;
                    replyFont = new Font("Microsoft YaHei UI", Math.Max(9f, 12f * scale), FontStyle.Regular, GraphicsUnit.Pixel);
                    replyBox.Font = replyFont;
                    replyFontScale = scale;
                    if (old != null) old.Dispose();
                }
                replyBox.SetBounds(Px(replyBoxRect.X), Px(replyBoxRect.Y), Math.Max(40, Px(replyBoxRect.Width)), Math.Max(16, Px(replyBoxRect.Height)));
                UpdateCueBanner();
                if (!replyBox.Visible) replyBox.Visible = true;
            } else {
                if (replyBox.Visible) {
                    if (replyBox.Focused) ActiveControl = null;
                    replyBox.Visible = false;
                }
            }
        }

        protected override void OnLoad(EventArgs e) {
            base.OnLoad(e);
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            ComputeLayout(); ApplySize(false); LayoutControls();
            if (prefs.HasPos) { Location = new Point(prefs.X, prefs.Y); EnsureOnScreen(); }
            else ResetPosition();
            ready = true; UpdateTooltip();
        }

        void ResetPosition() {
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int margin = Px(16);
            Location = new Point(Math.Max(wa.Left, wa.Right - Width - margin), Math.Max(wa.Top, wa.Bottom - Height - margin));
        }

        void EnsureOnScreen() {
            Rectangle wa = Screen.FromPoint(Location).WorkingArea;
            int x = Math.Max(wa.Left, Math.Min(Left, wa.Right - Width));
            int y = Math.Max(wa.Top, Math.Min(Top, wa.Bottom - Height));
            if (x != Left || y != Top) Location = new Point(x, y);
        }

        protected override void WndProc(ref Message m) {
            if (m.Msg == 0x02E0 && ready) {
                float next = (m.WParam.ToInt64() & 0xffff) / 96f;
                if (next > 0f && Math.Abs(next - scale) > 0.01f) {
                    scale = next; ComputeLayout(); ApplySize(true); LayoutControls(); Invalidate(); return;
                }
            }
            base.WndProc(ref m);
        }

        void ApplySize(bool keepAnchor) {
            int tw = Px(LogicalWidth);
            int th = Px(layoutHeight);
            if (Width == tw && Height == th) { if (!dwmRounded) UpdateRegion(); return; }
            if (keepAnchor && ready) {
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                bool nearRight = (wa.Right - Right) <= (Left - wa.Left);
                bool nearBottom = (wa.Bottom - Bottom) <= (Top - wa.Top);
                int nx = Math.Max(wa.Left, Math.Min(nearRight ? (Right - tw) : Left, wa.Right - tw));
                int ny = Math.Max(wa.Top, Math.Min(nearBottom ? (Bottom - th) : Top, wa.Bottom - th));
                SetBounds(nx, ny, tw, th);
            } else {
                Size = new Size(tw, th);
            }
            if (!dwmRounded) UpdateRegion();
        }

        void UpdateRegion() {
            if (Width <= 0 || Height <= 0) return;
            float r = Px(expanded ? 10 : 8);
            using (var path = RoundPath(0, 0, Width, Height, r)) {
                Region old = Region; Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        void ToggleExpanded() {
            expanded = !expanded;
            if (!expanded) { tokenView = false; armedKey = ""; hoverChartCol = -1; }
            ComputeLayout(); ApplySize(true); LayoutControls(); UpdatePollInterval(); UpdateTooltip(); Invalidate();
        }

        void SnapToEdge() {
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int snap = Px(24), margin = Px(10);
            int x = Left, y = Top;
            if (Math.Abs(x - wa.Left) <= snap) x = wa.Left + margin;
            else if (Math.Abs((x + Width) - wa.Right) <= snap) x = wa.Right - Width - margin;
            if (Math.Abs(y - wa.Top) <= snap) y = wa.Top + margin;
            else if (Math.Abs((y + Height) - wa.Bottom) <= snap) y = wa.Bottom - Height - margin;
            Location = new Point(Math.Max(wa.Left, Math.Min(x, wa.Right - Width)), Math.Max(wa.Top, Math.Min(y, wa.Bottom - Height)));
            SavePrefs();
        }

        int HitTestIndex(Point p) {
            float x = p.X / scale, y = p.Y / scale;
            for (int i = 0; i < hits.Count; i++) {
                if (hits[i].Rect.Contains(x, y)) return i;
            }
            return expanded ? -1 : -2;
        }

        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            pointerDown = true; dragging = false;
            dragCursor = Control.MousePosition; dragStart = Location; Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            int nextHot = HitTestIndex(e.Location);
            int nextChart = -1;
            if (nextHot >= 0 && nextHot < hits.Count && hits[nextHot].Kind == HitChartBar) {
                nextChart = hits[nextHot].Index;
            }
            bool needPaint = false;
            if (!hovered) { hovered = true; ApplyDwmBorderColor(true); needPaint = true; }
            if (nextHot != hotIdx || nextChart != hoverChartCol) { hotIdx = nextHot; hoverChartCol = nextChart; needPaint = true; }
            if (!dragging) {
                Cursor want = (!expanded || nextHot >= 0) ? Cursors.Hand : Cursors.Default;
                if (Cursor != want) Cursor = want;
            }
            if (needPaint) Invalidate();
            if (!pointerDown) return;
            Point cur = Control.MousePosition;
            int dx = cur.X - dragCursor.X, dy = cur.Y - dragCursor.Y;
            if (!dragging && (Math.Abs(dx) >= Math.Max(4, Px(5)) || Math.Abs(dy) >= Math.Max(4, Px(5)))) {
                dragging = true; Cursor = Cursors.SizeAll;
            }
            if (dragging) Location = new Point(dragStart.X + dx, dragStart.Y + dy);
        }

        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || !pointerDown) return;
            bool wasDrag = dragging;
            pointerDown = false; dragging = false; Capture = false;
            if (wasDrag) {
                Cursor = (!expanded || HitTestIndex(e.Location) >= 0) ? Cursors.Hand : Cursors.Default;
                SnapToEdge(); return;
            }
            if (!ClientRectangle.Contains(e.Location)) { Cursor = Cursors.Default; return; }
            int idx = HitTestIndex(e.Location);
            if (idx == -2) { ToggleExpanded(); return; }
            if (idx < 0 || idx >= hits.Count) { Cursor = Cursors.Default; return; }
            HitRegion h = hits[idx];
            Cursor = Cursors.Hand;
            if (h.Kind == HitToggle) ToggleExpanded();
            else if (h.Kind == HitCompactToken) {
                expanded = true; tokenView = true;
                ComputeLayout(); ApplySize(true); LayoutControls(); UpdatePollInterval(); Invalidate();
            } else if (h.Kind == HitTheme) CycleTheme();
            else if (h.Kind == HitRefresh) { if (usage != null) usage.Key = ""; Poll(); }
            else if (h.Kind == HitPin) { TopMost = !TopMost; SavePrefs(); UpdateTooltip(); ApplyDwmBorderColor(hovered); Invalidate(); }
            else if (h.Kind == HitTokenLink) { tokenView = true; ComputeLayout(); ApplySize(true); LayoutControls(); Invalidate(); }
            else if (h.Kind == HitBack) { tokenView = false; hoverChartCol = -1; ComputeLayout(); ApplySize(true); LayoutControls(); Invalidate(); }
            else if (h.Kind == HitDaily) { dailyView = !dailyView; hoverChartCol = -1; ComputeLayout(); Invalidate(); }
            else if (h.Kind == HitTab0 || h.Kind == HitTab1 || h.Kind == HitTab2) { tab = h.Kind - HitTab0; SavePrefs(); Invalidate(); }
            else if (h.Kind == HitHeroCopy) CopyTokenSummary();
            else if (h.Kind == HitToggleTarget) {
                replyTool = replyTool == "AGY" ? "Codex" : "AGY";
                UpdateCueBanner(); ComputeLayout(); ApplySize(true); LayoutControls(); Invalidate();
            } else if (h.Kind == HitSelectTool && (h.Tool == "AGY" || h.Tool == "Codex")) {
                replyTool = h.Tool;
                UpdateCueBanner(); ComputeLayout(); ApplySize(true); LayoutControls(); Invalidate();
            } else if (h.Kind == HitChoiceOption) HandleChoiceClick(h.Tool, h.Hash, h.Index);
            else if (h.Kind == HitCancelPrompt) SendActionAsync(BuildSendCancelJson(h.Tool, h.Hash), false);
            else if (h.Kind == HitSendText) SendReplyTextAsync();
        }

        void CopyTokenSummary() {
            if (usage == null || usage.HubError) return;
            Day d = usage.Period(tab);
            string[] labels = new[] { "今日", "近7天", "累计" };
            long sum = (d.A.HasValue ? d.A.Value : 0L) + (d.C.HasValue ? d.C.Value : 0L);
            long net = d.Net.HasValue ? d.Net.Value : 0L;
            long cache = d.CacheTotal.HasValue ? d.CacheTotal.Value : 0L;
            int hitPct = sum > 0 ? (int)Math.Round(100.0 * cache / sum) : 0;
            string cn = CnScale(d.Total);
            string cnPart = cn.Length > 0 ? (" (≈" + cn + ")") : "";
            string summary = BrandTitle + " Token " + labels[Math.Max(0, Math.Min(2, tab))] + ": "
                           + ShortNum(d.Total) + cnPart + " [" + ExactNum(d.Total) + "] · 净耗 "
                           + ShortNum(net) + " · 缓命 " + hitPct.ToString(Inv) + "% · AGY "
                           + ShortNum(d.A) + " / Codex " + ShortNum(d.C);
            try {
                Clipboard.SetText(summary);
                copyFlashUntil = DateTime.UtcNow.AddSeconds(2.0);
                SyncAnimTimer();
                Invalidate();
            } catch (Exception) { }
        }

        void HandleChoiceClick(string tool, string hash, int index) {
            if (current == null || sending || source == null) return;
            PromptInfo pr;
            if (!current.Prompts.TryGetValue(tool, out pr) || pr.Hash != hash) {
                SetFeedback("选项已更新，正在刷新", theme.Gold, 3.0); Poll(); return;
            }
            if (index < 0 || index >= pr.Options.Count) return;
            ChoiceOption opt = pr.Options[index];
            string key = tool + ":" + hash + ":" + index.ToString(Inv);
            if (pr.Risky && !(armedKey == key && DateTime.UtcNow < armedUntil)) {
                armedKey = key; armedUntil = DateTime.UtcNow.AddSeconds(5);
                SetFeedback("再次点击确认：" + opt.Label, theme.Gold, 5.0); SyncAnimTimer(); return;
            }
            armedKey = "";
            SendActionAsync(BuildSendChoiceJson(tool, hash, index), false);
        }

        void SendReplyTextAsync() {
            if (sending || replyBox == null) return;
            if (source == null) { SetFeedback("请先配置 source.conf", theme.Gold, 3.0); return; }
            if (current == null) { SetFeedback("等待 WSL 启动", theme.Gold, 2.5); return; }
            if (!(current.Panes.ContainsKey(replyTool) && current.Panes[replyTool])) {
                SetFeedback("请先在 WSL 打开 " + replyTool, theme.Gold, 3.0); return;
            }
            string txt = replyBox.Text.Trim();
            if (txt.Length == 0) { SetFeedback("请输入内容", theme.Gold, 2.5); return; }
            SendActionAsync(BuildSendTextJson(replyTool, txt), true);
        }

        async void SendActionAsync(string jsonPayload, bool clearInputOnOk) {
            if (sending || IsDisposed || source == null) return;
            Source activeSource = source;
            sending = true;
            SetFeedback("发送中…", theme.Codex, 0);
            SyncAnimTimer();
            var clock = Stopwatch.StartNew();
            bool ok = false; string msg = "发送失败";
            try {
                string stdout = await Task.Run(delegate { return SendToSource(activeSource, InvokeWsl, jsonPayload, clock); });
                ParseSendResult(stdout, out ok, out msg);
            } catch (Exception) {
                ok = false; msg = "WSL 通信失败";
            } finally {
                sending = false;
            }
            if (IsDisposed) return;
            armedKey = "";
            SetFeedback(msg, ok ? theme.Green : theme.Red, 4.0);
            if (ok && clearInputOnOk && replyBox != null) replyBox.Text = "";
            SyncAnimTimer();
            await Task.Delay(250);
            if (!IsDisposed) Poll();
        }

        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);
            if (!pointerDown && (hovered || hotIdx != -1 || hoverChartCol != -1)) {
                hovered = false; hotIdx = -1; hoverChartCol = -1;
                ApplyDwmBorderColor(false); Invalidate();
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if (!Capture && pointerDown) { pointerDown = false; dragging = false; Cursor = Cursors.Default; }
        }

        protected override void OnKeyDown(KeyEventArgs e) {
            base.OnKeyDown(e);
            if (replyBox != null && replyBox.Focused) return;
            if (e.KeyCode == Keys.Escape && expanded) {
                if (tokenView) { tokenView = false; hoverChartCol = -1; ComputeLayout(); ApplySize(true); LayoutControls(); Invalidate(); }
                else ToggleExpanded();
                e.Handled = true;
            } else if (e.KeyCode == Keys.F5) {
                if (usage != null) usage.Key = "";
                Poll(); e.Handled = true;
            } else if (expanded && e.KeyCode == Keys.Tab) {
                replyTool = replyTool == "AGY" ? "Codex" : "AGY";
                UpdateCueBanner(); ComputeLayout(); ApplySize(true); LayoutControls(); Invalidate(); e.Handled = true;
            } else if (expanded && e.KeyCode == Keys.T) {
                tokenView = !tokenView; hoverChartCol = -1;
                ComputeLayout(); ApplySize(true); LayoutControls(); Invalidate(); e.Handled = true;
            } else if (expanded && !tokenView && current != null && current.Prompts.Count > 0
                       && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D6) {
                int optIdx = (int)(e.KeyCode - Keys.D1);
                PromptInfo pr;
                if (current.Prompts.TryGetValue(replyTool, out pr) && optIdx < pr.Options.Count) {
                    HandleChoiceClick(pr.Tool, pr.Hash, optIdx); e.Handled = true;
                } else {
                    foreach (var kv in current.Prompts) {
                        if (optIdx < kv.Value.Options.Count) { HandleChoiceClick(kv.Value.Tool, kv.Value.Hash, optIdx); e.Handled = true; break; }
                    }
                }
            }
        }

        void ResetSourceState() {
            current = null; usage = null; lastSeen.Clear(); flashUntil.Clear();
            transitionsInitialized = false; armedKey = "";
            UpdateCueBanner(); SyncAnimTimer();
        }

        async void Poll() {
            if (busy || IsDisposed) return;
            Source nextSource = Source.Load(sourcePath);
            if (nextSource == null) {
                source = null; ResetSourceState(); connection = "未配置 source.conf";
                if (expanded && !tokenView) { ComputeLayout(); ApplySize(true); LayoutControls(); }
                ApplyDwmBorderColor(hovered); UpdateTooltip(); UpdatePollInterval(); SyncAnimTimer(); Invalidate(); return;
            }
            if (!nextSource.Same(source)) { source = nextSource; ResetSourceState(); }
            busy = true; SyncAnimTimer();
            var clock = Stopwatch.StartNew();
            Source activeSource = source;
            Usage prevUsage = usage;
            try {
                View v = await Task.Run(delegate { return Query(activeSource, InvokeWsl, prevUsage, clock); });
                if (IsDisposed || !activeSource.Same(source)) return;
                if (v == null) {
                    current = null; if (usage != null) usage.Key = ""; connection = "等待 WSL 启动";
                } else {
                    List<TransitionAlert> alerts = DetectTransitions(v, lastSeen, ref transitionsInitialized);
                    current = v;
                    bool curOpen = current.Panes.ContainsKey(replyTool) && current.Panes[replyTool];
                    string other = replyTool == "AGY" ? "Codex" : "AGY";
                    bool otherOpen = current.Panes.ContainsKey(other) && current.Panes[other];
                    if (!curOpen && otherOpen) { replyTool = other; UpdateCueBanner(); }
                    if (v.Tokens != null) { usage = v.Tokens; journal.Update(usage); }
                    connection = clock.ElapsedMilliseconds > SlowMs ? "WSL 更新较慢" : "WSL 已监控";
                    for (int i = 0; i < alerts.Count; i++) flashUntil[alerts[i].Tool] = DateTime.UtcNow.AddSeconds(FlashSeconds);
                }
            } catch (Exception) {
                if (IsDisposed || !activeSource.Same(source)) return;
                current = null; if (usage != null) usage.Key = ""; connection = "连接重试中";
            } finally {
                busy = false;
            }
            if (expanded && !tokenView) { ComputeLayout(); ApplySize(true); LayoutControls(); }
            ApplyDwmBorderColor(hovered); UpdateTooltip(); UpdatePollInterval(); SyncAnimTimer(); Invalidate();
        }

        string CompactStatusText(string tool) {
            if (source == null) return "未配";
            if (current == null) return "离线";
            if (current.Prompts.ContainsKey(tool)) return "待选";
            int activeCnt = CountActiveSessions(current, tool);
            EventItem ev = LatestEvent(current, tool);
            if (activeCnt >= 2 && ev != null && (ev.State == "working" || ev.State == "pending")) {
                return activeCnt.ToString(Inv) + " 并发";
            }
            if (ev != null) return ShortStates[ev.State];
            bool open = current.Panes.ContainsKey(tool) && current.Panes[tool];
            return open ? "空闲" : "按需";
        }

        Color CompactStatusColor(string tool) {
            if (source == null || current == null) return theme.Subtle;
            if (current.Prompts.ContainsKey(tool)) return theme.Gold;
            EventItem ev = LatestEvent(current, tool);
            if (ev != null) return theme.StateColor(ev.State);
            bool open = current.Panes.ContainsKey(tool) && current.Panes[tool];
            return open ? theme.Secondary : theme.Subtle;
        }

        string ToolTipLine(string tool) {
            if (source == null) return tool + "：请先配置 source.conf";
            if (current == null) return tool + "：等待 WSL 连接";
            bool open = current.Panes.ContainsKey(tool) && current.Panes[tool];
            string panel = open ? "面板已打开" : "按需待启动";
            int activeCnt = CountActiveSessions(current, tool);
            string concSuffix = activeCnt >= 2 ? (" · " + activeCnt.ToString(Inv) + " 个独立会话并发中") : "";
            PromptInfo pr;
            if (current.Prompts.TryGetValue(tool, out pr)) return tool + "：" + panel + " · 待选择 (" + pr.Options.Count + " 项)" + concSuffix;
            EventItem ev = LatestEvent(current, tool);
            if (ev == null) return tool + "：" + panel + " · 暂无会话";
            return tool + "：" + panel + " · " + States[ev.State] + " (" + LocalTime(ev.Epoch).ToString("HH:mm") + ")" + concSuffix;
        }

        void UpdateTooltip() {
            string tokLine = "";
            if (usage != null && !usage.HubError) {
                Day d0 = usage.Days[0];
                Day d7 = usage.Days[7];
                long s7 = (d7.A.HasValue ? d7.A.Value : 0L) + (d7.C.HasValue ? d7.C.Value : 0L);
                long c7 = d7.CacheTotal.HasValue ? d7.CacheTotal.Value : 0L;
                int hp = s7 > 0 ? (int)Math.Round(100.0 * c7 / s7) : 0;
                string cn0 = CnScale(d0.Total);
                string cn7 = CnScale(d7.Total);
                tokLine = "\nToken 今日 " + ShortNum(d0.Total) + (cn0.Length > 0 ? " (≈" + cn0 + ")" : "")
                        + " · 累计 " + ShortNum(d7.Total) + (cn7.Length > 0 ? " (≈" + cn7 + ")" : "")
                        + " · 缓命 " + hp.ToString(Inv) + "%";
            }
            string text = connection + (TopMost ? " · 已置顶" : "") + "\n"
                        + ToolTipLine("AGY") + "\n" + ToolTipLine("Codex") + tokLine
                        + "\n左键展开 · 拖动吸附 · 右键菜单";
            if (tip.GetToolTip(this) != text) tip.SetToolTip(this, text);
            AccessibleName = BrandTitle + "，" + connection + "，" + ToolTipLine("AGY") + "，" + ToolTipLine("Codex");
            if (tray != null) {
                UpdateTrayIcon(AggregateTrayState(current));
                string shortTok = (usage != null && !usage.HubError) ? (" · 今日 " + ShortNum(usage.Days[0].Total)) : "";
                tray.Text = SafeTrayText(source == null
                    ? (BrandTitle + " · 未配置 source.conf")
                    : (BrandTitle + " · AGY " + CompactStatusText("AGY") + " / Codex " + CompactStatusText("Codex") + shortTok));
            }
        }

        bool IsHotKind(int kind) { return hotIdx >= 0 && hotIdx < hits.Count && hits[hotIdx].Kind == kind; }
        bool IsHotRegion(int kind, string tool, int index) {
            if (hotIdx < 0 || hotIdx >= hits.Count) return false;
            HitRegion h = hits[hotIdx];
            return h.Kind == kind && h.Tool == tool && h.Index == index;
        }

        protected override void OnPaint(PaintEventArgs e) {
            Graphics g = e.Graphics;
            g.ScaleTransform(scale, scale);
            PaintSurface(g, ClientSize.Width / scale, ClientSize.Height / scale, dwmRounded, false);
        }

        internal void PaintSurface(Graphics g, float w, float h, bool flatOuter, bool drawPlaceholder) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            float radius = expanded ? 10f : 8f;
            if (flatOuter) {
                using (var bg = new LinearGradientBrush(new RectangleF(0f, 0f, w, Math.Max(1f, h)), theme.BgTop, theme.BgBot, LinearGradientMode.Vertical)) {
                    g.FillRectangle(bg, 0f, 0f, w, h);
                }
                using (var pen = new Pen(theme.InnerHighlight, 1f)) g.DrawLine(pen, 8f, 0.8f, w - 8f, 0.8f);
            } else {
                FillGradientRound(g, 0.5f, 0.5f, w - 1f, h - 1f, radius, theme.BgTop, theme.BgBot, ComputeAccentBorderColor(hovered), theme.InnerHighlight, 1f);
            }

            if (!expanded) DrawCompact(g, w, h);
            else {
                DrawExpandedHeader(g, w);
                if (tokenView) DrawTokenBody(g, w);
                else DrawStatusBody(g, w, drawPlaceholder);
            }
        }

        void DrawCompact(Graphics g, float w, float h) {
            float cy = h / 2f;
            bool agyPrompt = current != null && current.Prompts.ContainsKey("AGY");
            bool cdxPrompt = current != null && current.Prompts.ContainsKey("Codex");
            EventItem agyEv = LatestEvent(current, "AGY");
            EventItem cdxEv = LatestEvent(current, "Codex");
            string agyState = agyPrompt ? "pending" : (agyEv != null ? agyEv.State : null);
            string cdxState = cdxPrompt ? "pending" : (cdxEv != null ? cdxEv.State : null);

            // Top 2px live shimmer rail
            string agg = AggregateTrayState(current);
            if (agg == "working" || agg == "pending" || IsFlashing("AGY") || IsFlashing("Codex")) {
                Color railC = (agg == "pending") ? theme.Gold : (agg == "working" ? theme.Codex : theme.Green);
                float pos = (agg == "working") ? (float)(0.5 + 0.42 * Math.Sin(animPhase * 0.65f)) : 0.5f;
                using (var lb = new LinearGradientBrush(new PointF(0f, 0f), new PointF(w, 0f), Color.Transparent, Color.Transparent)) {
                    var cb = new ColorBlend(3);
                    cb.Colors = new[] { Color.FromArgb(0, railC), Color.FromArgb(200, railC), Color.FromArgb(0, railC) };
                    cb.Positions = new[] { 0f, Math.Max(0.08f, Math.Min(0.92f, pos)), 1f };
                    lb.InterpolationColors = cb;
                    using (var pen = new Pen(lb, 2f)) g.DrawLine(pen, 8f, 1.2f, w - 8f, 1.2f);
                }
            }

            // Studio brand mark (26x26)
            DrawBrandLogo(g, 8f, cy - 13f, 26f, theme);

            // AGY tactile dock segment (104 x 30, r=6 concentric with outer r=8!)
            DrawCompactSegment(g, 40f, 7f, 104f, 30f, "AGY", theme.Agy, agyState,
                current != null && current.Panes.ContainsKey("AGY") && current.Panes["AGY"]);

            // Codex tactile dock segment (112 x 30)
            DrawCompactSegment(g, 149f, 7f, 112f, 30f, "Codex", theme.Codex, cdxState,
                current != null && current.Panes.ContainsKey("Codex") && current.Panes["Codex"]);

            // Live Today Token Chip (68 x 30)
            bool hotTok = IsHotKind(HitCompactToken);
            FillRound(g, 266f, 7f, 68f, 30f, 6f, hotTok ? theme.CardHoverTop : theme.WellBg, hotTok ? theme.EdgeHover : theme.Divider);
            DrawMiniBarsGlyph(g, 273f, 16f, 12f, theme);
            string tokVal = (usage != null && !usage.HubError) ? ShortNum(usage.Days[0].Total) : "-";
            ui.DrawText(g, tokVal, new RectangleF(287f, 7f, 43f, 30f), 10.8f, theme.Ink, "Consolas", true, true, false);

            // Expand chevron
            DrawChevron(g, w - 19f, cy, false, hovered ? theme.Ink : theme.Secondary);
        }

        void DrawCompactSegment(Graphics g, float x, float y, float w, float h, string tool, Color tint, string state, bool open) {
            float cy = y + h / 2f;
            float fs = FlashStrength(tool);
            Color bg = theme.WellBg;
            Color edge = theme.Divider;
            Color bar = Color.Empty;
            if (state == "working") {
                bg = BlendColor(theme.WellBg, theme.Codex, theme.IsLight ? 0.12f : 0.14f);
                edge = Color.FromArgb(theme.IsLight ? 120 : 95, theme.Codex);
                bar = theme.Codex;
            } else if (state == "pending") {
                bg = BlendColor(theme.WellBg, theme.Gold, theme.IsLight ? 0.14f : 0.16f);
                edge = Color.FromArgb(135, theme.Gold);
                bar = theme.Gold;
            } else if (fs > 0.01f) {
                bg = BlendColor(theme.WellBg, theme.Green, fs * 0.20f);
                edge = BlendColor(theme.Divider, theme.Green, fs * 0.72f);
                bar = Color.FromArgb((int)(255 * fs), theme.Green);
            } else if (state == "reply") {
                bar = Color.FromArgb(180, theme.Green);
            } else if (state == "error" || state == "interrupted") {
                edge = Color.FromArgb(115, theme.Red);
                bar = theme.Red;
            }
            FillRound(g, x, y, w, h, 6f, bg, edge);
            if (!bar.IsEmpty) FillRound(g, x + 10f, y + h - 2.5f, w - 20f, 2f, 1f, bar, Color.Empty);

            DrawStatusGlyph(g, theme, x + 11f, cy, 4.8f, state, open, current != null, animPhase);
            ui.DrawText(g, tool, new RectangleF(x + 20f, y, tool == "AGY" ? 30f : 40f, h), 11.2f, tint, "Segoe UI Semibold", true, false, false);
            ui.DrawText(g, CompactStatusText(tool), new RectangleF(x + w - 45f, y, 39f, h), 10.6f, CompactStatusColor(tool), "Microsoft YaHei UI", true, true, false);
        }

        void DrawExpandedHeader(Graphics g, float w) {
            float hh = ExpandedHeaderH, cy = hh / 2f;
            using (var hb = new LinearGradientBrush(new RectangleF(0f, 0f, w, hh), theme.HeaderTop, theme.HeaderBot, LinearGradientMode.Vertical)) {
                g.FillRectangle(hb, 0f, 0f, w, hh);
            }
            DrawBrandLogo(g, 12f, cy - 11f, 22f, theme);
            ui.DrawText(g, BrandTitle, new RectangleF(40f, 0f, 92f, hh), 12.2f, theme.Ink, "Segoe UI Semibold", true, false, false);

            // Sleek inline connection indicator
            Color connColor = source == null ? theme.Subtle : (current != null ? theme.Green : theme.Gold);
            string connLabel = source == null ? "未配置" : (current != null ? "已监控" : "等待 WSL");
            float dotX = BrandTitle.Length > 8 ? 132f : 96f;
            using (var db = new SolidBrush(connColor)) g.FillEllipse(db, dotX, cy - 2.8f, 5.6f, 5.6f);
            ui.DrawText(g, connLabel, new RectangleF(dotX + 9f, 0f, 68f, hh), 10.4f, connColor, "Microsoft YaHei UI", true, false, false);

            // 4 crisp ghost icon buttons
            DrawHeaderBtn(g, w - 122f, 9f, 24f, HitTheme, false, theme.Divider);
            DrawThemeIcon(g, w - 110f, cy, 5.2f, theme.Id, IsHotKind(HitTheme) ? theme.Ink : theme.Secondary);

            DrawHeaderBtn(g, w - 93f, 9f, 24f, HitRefresh, false, theme.Divider);
            DrawRefreshIcon(g, w - 81f, cy, 5.2f, IsHotKind(HitRefresh) ? theme.Ink : (busy ? theme.Codex : theme.Secondary), busy ? ((animPhase * 90f) % 360f) : 0f);

            DrawHeaderBtn(g, w - 64f, 9f, 24f, HitPin, TopMost, theme.Green);
            DrawPinIcon(g, w - 52f, cy, 5.4f, TopMost, TopMost ? theme.Green : (IsHotKind(HitPin) ? theme.Ink : theme.Subtle));

            bool hotCol = hovered && IsHotKind(HitToggle);
            if (hotCol) FillRound(g, w - 35f, 9f, 24f, 24f, 6f, theme.SurfaceHover, theme.EdgeHover);
            DrawChevron(g, w - 23f, cy, true, hotCol ? theme.Ink : theme.Secondary);

            using (var p = new Pen(theme.Divider, 1f)) g.DrawLine(p, 0f, hh - 0.5f, w, hh - 0.5f);
        }

        void DrawHeaderBtn(Graphics g, float x, float y, float sz, int kind, bool active, Color activeColor) {
            bool hot = IsHotKind(kind);
            Color fill = active ? Color.FromArgb(theme.IsLight ? 28 : 34, activeColor) : (hot ? theme.SurfaceHover : Color.Transparent);
            Color edge = active ? Color.FromArgb(95, activeColor) : (hot ? theme.EdgeHover : Color.Transparent);
            if (!fill.IsEmpty) FillRound(g, x, y, sz, sz, 6f, fill, edge);
        }

        void DrawStatusBody(Graphics g, float w, bool drawPlaceholder) {
            // 2-Column side-by-side Agent Bento Tiles
            DrawBentoTile(g, 12f, 50f, 178f, 74f, "AGY", theme.Agy, theme.AgyDeep);
            DrawBentoTile(g, 198f, 50f, 178f, 74f, "Codex", theme.Codex, theme.CodexDeep);

            for (int i = 0; i < promptLayouts.Count; i++) DrawPromptCard(g, promptLayouts[i]);

            DrawSpotlightDock(g, w, drawPlaceholder);

            // Recent Activity Timeline
            int totalActive = CountActiveSessions(current, "AGY") + CountActiveSessions(current, "Codex");
            string timelineHdr = totalActive >= 2 ? ("最近独立会话 · " + totalActive.ToString(Inv) + " 并发") : "最近独立会话";
            ui.DrawText(g, timelineHdr, new RectangleF(14f, eventsHeaderY, 220f, 18f), 10.6f, theme.Secondary, "Microsoft YaHei UI", true, false, false);
            if (visibleEventRows > 0) ui.DrawText(g, "时间", new RectangleF(w - 64f, eventsHeaderY, 50f, 18f), 10f, theme.Subtle, "Microsoft YaHei UI", false, true, false);

            if (visibleEventRows == 0) {
                string msg = source == null ? "请复制 source.conf.example 为 source.conf" : (current == null ? "正在等待 WSL 连接…" : "暂无会话状态记录");
                ui.DrawText(g, msg, new RectangleF(14f, eventsStartY, w - 28f, 24f), 11f, theme.Subtle, "Microsoft YaHei UI", false, false, false);
            } else {
                // Connecting vertical timeline rail
                float railX = 21f;
                if (visibleEventRows > 1) {
                    using (var rp = new Pen(theme.Divider, 1.4f)) {
                        g.DrawLine(rp, railX, eventsStartY + 12.5f, railX, eventsStartY + (visibleEventRows - 1) * 25f + 12.5f);
                    }
                }
                for (int i = 0; i < visibleEventRows; i++) {
                    DrawTimelineRow(g, 12f, eventsStartY + i * 25f, w - 24f, 25f, current.Events[i], railX);
                }
            }

            DrawTokenBentoCard(g);
        }

        void DrawBentoTile(Graphics g, float x, float y, float w, float h, string tool, Color tint, Color tintDeep) {
            bool selected = (replyTool == tool);
            bool hot = IsHotRegion(HitSelectTool, tool, 0);
            bool open = current != null && current.Panes.ContainsKey(tool) && current.Panes[tool];
            float fs = FlashStrength(tool);
            PromptInfo pr = null;
            if (current != null) current.Prompts.TryGetValue(tool, out pr);
            EventItem ev = LatestEvent(current, tool);
            string effState = pr != null ? "pending" : (ev != null ? ev.State : null);

            Color topC = hot ? theme.CardHoverTop : theme.CardTop;
            Color botC = hot ? theme.CardHoverBot : theme.CardBot;
            Color bd = selected ? Color.FromArgb(theme.IsLight ? 200 : 175, tint) : (hot ? theme.EdgeHover : theme.EdgeIdle);
            float bw = selected ? 1.4f : 1.0f;
            if (pr != null) {
                topC = BlendColor(topC, theme.Gold, theme.IsLight ? 0.08f : 0.10f);
                bd = Color.FromArgb(180, theme.Gold);
                bw = 1.3f;
            } else if (fs > 0.01f) {
                topC = BlendColor(topC, theme.Green, fs * 0.18f);
                bd = BlendColor(bd, theme.Green, fs * 0.85f);
            }
            FillGradientRound(g, x, y, w, h, 9f, topC, botC, bd, theme.InnerHighlight, bw);
            // Soft top-edge accent bar when selected or active
            if (selected || pr != null || effState == "working") {
                Color tc = pr != null ? theme.Gold : tint;
                FillRound(g, x + 14f, y + 1f, w - 28f, 2.2f, 1.1f, tc, Color.Empty);
            }
            if (!theme.IsLight && (effState == "working" || pr != null || fs > 0.01f)) {
                DrawAmbientGlow(g, x + 28f, y + 24f, 40f, 24f, Color.FromArgb(24, fs > 0.01f ? theme.Green : theme.StateColor(effState)));
            }

            // Top row: emblem badge + tool name + status pill
            FillGradientRound(g, x + 10f, y + 10f, 22f, 22f, 6f, Color.FromArgb(theme.IsLight ? 28 : 42, tint), Color.FromArgb(theme.IsLight ? 14 : 18, tintDeep), Color.FromArgb(72, tint), Color.Empty, 1f);
            if (tool == "AGY") DrawAgyIcon(g, x + 21f, y + 21f, 5.2f, tint);
            else DrawCodexIcon(g, x + 21f, y + 21f, 4.9f, tint);
            ui.DrawText(g, tool, new RectangleF(x + 37f, y + 10f, 46f, 22f), 12f, theme.Ink, "Segoe UI Semibold", true, false, false);

            int activeCnt = CountActiveSessions(current, tool);
            string stText = pr != null ? "待选择"
                : ((activeCnt >= 2 && (effState == "working" || effState == "pending")) ? (activeCnt.ToString(Inv) + " 并发")
                : (ev != null ? ShortStates[ev.State] : (current == null ? "离线" : (open ? "空闲" : "按需"))));
            Color stColor = pr != null ? theme.Gold : (ev != null ? theme.StateColor(ev.State) : theme.Subtle);
            float spW = stText.Length >= 3 ? 68f : 56f;
            float spX = x + w - spW - 9f;
            FillRound(g, spX, y + 11f, spW, 20f, 10f, Color.FromArgb(theme.IsLight ? 24 : 30, stColor), Color.FromArgb(68, stColor));
            DrawStatusGlyph(g, theme, spX + 10f, y + 21f, 4.2f, effState, open, current != null, animPhase);
            ui.DrawText(g, stText, new RectangleF(spX + 18f, y + 11f, spW - 22f, 20f), 9.8f, stColor, "Microsoft YaHei UI", true, false, true);

            // Middle row: session meta / working shimmer / prompt count
            if (pr != null) {
                ui.DrawText(g, pr.Options.Count + " 个待选项等待处理", new RectangleF(x + 11f, y + 36f, w - 22f, 16f), 10f, theme.Gold, "Microsoft YaHei UI", true, false, false);
            } else if (effState == "working" && activeCnt >= 2) {
                ui.DrawText(g, activeCnt.ToString(Inv) + " 个独立会话并行中", new RectangleF(x + 11f, y + 32f, w - 22f, 14f), 9.5f, theme.Codex, "Microsoft YaHei UI", true, false, false);
                float trackX = x + 11f, trackW = w - 22f, trackY = y + 47.5f;
                FillRound(g, trackX, trackY, trackW, 2.8f, 1.4f, theme.WellBg, Color.Empty);
                float segW = trackW * 0.34f;
                float tPos = (float)(0.5 + 0.5 * Math.Sin(animPhase * 0.9f));
                FillGradientRound(g, trackX + (trackW - segW) * tPos, trackY, segW, 2.8f, 1.4f, tint, tintDeep, Color.Empty, Color.Empty, 1f);
            } else if (effState == "pending" && activeCnt >= 2) {
                ui.DrawText(g, activeCnt.ToString(Inv) + " 个独立会话等待中", new RectangleF(x + 11f, y + 35f, w - 22f, 16f), 9.8f, theme.Gold, "Microsoft YaHei UI", true, false, false);
            } else if (effState == "working") {
                float trackX = x + 11f, trackW = w - 22f, trackY = y + 42f;
                FillRound(g, trackX, trackY, trackW, 3.6f, 1.8f, theme.WellBg, Color.Empty);
                float segW = trackW * 0.34f;
                float tPos = (float)(0.5 + 0.5 * Math.Sin(animPhase * 0.9f));
                FillGradientRound(g, trackX + (trackW - segW) * tPos, trackY, segW, 3.6f, 1.8f, tint, tintDeep, Color.Empty, Color.Empty, 1f);
            } else if (ev != null) {
                ui.DrawText(g, "#" + ev.Id + " · " + LocalTime(ev.Epoch).ToString("HH:mm"), new RectangleF(x + 11f, y + 35f, w - 22f, 16f), 10f, theme.Secondary, "Consolas", false, false, false);
            } else {
                ui.DrawText(g, current == null ? "等待连接" : (open ? "暂无活跃会话" : "Enter 按需启动"), new RectangleF(x + 11f, y + 35f, w - 22f, 16f), 10f, theme.Subtle, "Microsoft YaHei UI", false, false, false);
            }

            // Bottom row: per-tool today tokens + panel state
            long? toolToday = null;
            if (usage != null && !usage.HubError) toolToday = tool == "AGY" ? usage.Days[0].A : usage.Days[0].C;
            ui.DrawText(g, "今日 " + ShortNum(toolToday), new RectangleF(x + 11f, y + 53f, 92f, 15f), 10f, theme.Secondary, "Consolas", true, false, false);
            string pTag = current == null ? "未知" : (open ? "运行中" : "按需");
            Color pFg = open ? theme.Green : theme.Subtle;
            DrawPill(ui, g, x + w - 50f, y + 53f, 40f, 14f, pTag, pFg, Color.FromArgb(theme.IsLight ? 22 : 24, pFg), Color.Empty, "Microsoft YaHei UI", 8.8f, false);
        }

        void DrawPromptCard(Graphics g, PromptLayout pl) {
            PromptInfo pr = pl.Prompt;
            Color accent = pr.Risky ? theme.Red : theme.Gold;
            Color tint = pr.Tool == "AGY" ? theme.Agy : theme.Codex;
            Color topC = BlendColor(theme.CardTop, accent, theme.IsLight ? 0.08f : 0.12f);
            FillGradientRound(g, pl.CardRect.X, pl.CardRect.Y, pl.CardRect.Width, pl.CardRect.Height, 9f, topC, theme.CardBot, Color.FromArgb(165, accent), theme.InnerHighlight, 1.1f);
            FillRound(g, pl.CardRect.X + 4f, pl.CardRect.Y + 8f, 3.5f, pl.CardRect.Height - 16f, 1.8f, accent, Color.Empty);

            float cy = pl.CardRect.Y + 17f;
            if (pr.Tool == "AGY") DrawAgyIcon(g, pl.CardRect.X + 18f, cy, 4.6f, tint);
            else DrawCodexIcon(g, pl.CardRect.X + 18f, cy, 4.3f, tint);

            float titleX = pl.CardRect.X + 28f;
            if (pr.Risky) {
                DrawPill(ui, g, titleX, pl.CardRect.Y + 8f, 50f, 18f, "二次确认", theme.Red, Color.FromArgb(theme.IsLight ? 28 : 40, theme.Red), Color.FromArgb(120, theme.Red), "Microsoft YaHei UI", 9.2f, true);
                titleX += 56f;
            }
            ui.DrawText(g, pr.Title, new RectangleF(titleX, pl.CardRect.Y + 6f, pl.CancelRect.X - titleX - 6f, 22f), 11f, pr.Risky ? accent : theme.Ink, "Microsoft YaHei UI", true, false, false);

            bool hotCancel = IsHotRegion(HitCancelPrompt, pr.Tool, 0);
            FillRound(g, pl.CancelRect.X, pl.CancelRect.Y, pl.CancelRect.Width, pl.CancelRect.Height, 5f, hotCancel ? theme.SurfaceHover : theme.WellBg, hotCancel ? theme.EdgeHover : theme.Divider);
            ui.DrawText(g, "Esc", pl.CancelRect, 9.8f, hotCancel ? theme.Ink : theme.Subtle, "Consolas", false, false, true);

            for (int i = 0; i < pr.Options.Count; i++) {
                ChoiceOption opt = pr.Options[i];
                RectangleF rc = pl.OptionRects[i];
                string key = pr.Tool + ":" + pr.Hash + ":" + i.ToString(Inv);
                bool armed = (armedKey == key && DateTime.UtcNow < armedUntil);
                bool hot = IsHotRegion(HitChoiceOption, pr.Tool, i);
                bool isCur = (pr.Mode == "cursor" && i == pr.Cur);

                Color fill = armed ? BlendColor(theme.WellBg, theme.Red, theme.IsLight ? 0.14f : 0.24f) : (hot ? theme.SurfaceHover : theme.WellBg);
                Color edge = armed ? theme.Red : (hot ? accent : (isCur ? Color.FromArgb(135, accent) : theme.Divider));
                FillRound(g, rc.X, rc.Y, rc.Width, rc.Height, 6f, fill, edge);

                Color badgeBg = armed ? theme.Red : (isCur ? accent : (theme.IsLight ? Color.FromArgb(215, 222, 236) : Color.FromArgb(40, 46, 62)));
                Color badgeFg = (armed || isCur) ? theme.OnAccentInk : theme.Secondary;
                FillRound(g, rc.X + 5f, rc.Y + 5f, 20f, 20f, 5f, badgeBg, Color.Empty);
                ui.DrawText(g, opt.Key, new RectangleF(rc.X + 5f, rc.Y + 5f, 20f, 20f), 10.2f, badgeFg, "Consolas", true, false, true);

                string label = opt.Label;
                if (armed) {
                    double rem = Math.Max(0.0, (armedUntil - DateTime.UtcNow).TotalSeconds);
                    int secLeft = Math.Max(1, (int)Math.Ceiling(rem));
                    label = "再次点击确认 (" + secLeft.ToString(Inv) + "s)：" + opt.Label;
                    // Animated shrinking countdown bar along bottom of armed button
                    float frac = (float)Math.Min(1.0, rem / 5.0);
                    FillRound(g, rc.X + 5f, rc.Bottom - 2.6f, Math.Max(6f, (rc.Width - 10f) * frac), 2.4f, 1.2f, theme.Red, Color.Empty);
                }
                ui.DrawText(g, label, new RectangleF(rc.X + 32f, rc.Y, rc.Width - 40f, rc.Height), 11f, armed || hot || isCur ? theme.Ink : theme.Secondary, "Microsoft YaHei UI", armed || isCur, false, false);
            }
        }

        void DrawSpotlightDock(Graphics g, float w, bool drawPlaceholder) {
            Color activeTint = replyTool == "AGY" ? theme.Agy : theme.Codex;
            Color activeDeep = replyTool == "AGY" ? theme.AgyDeep : theme.CodexDeep;
            FillGradientRound(g, replyCardRect.X, replyCardRect.Y, replyCardRect.Width, replyCardRect.Height, 9f, theme.CardTop, theme.CardBot, theme.EdgeIdle, theme.InnerHighlight, 1f);

            // Target switcher pill (click toggles AGY <-> Codex)
            bool hotTgt = IsHotKind(HitToggleTarget);
            FillRound(g, replyTargetRect.X, replyTargetRect.Y, replyTargetRect.Width, replyTargetRect.Height, 6f,
                      Color.FromArgb(hotTgt ? 48 : 30, activeTint), Color.FromArgb(hotTgt ? 180 : 105, activeTint));
            if (replyTool == "AGY") DrawAgyIcon(g, replyTargetRect.X + 12f, replyTargetRect.Y + 14f, 4.1f, activeTint);
            else DrawCodexIcon(g, replyTargetRect.X + 12f, replyTargetRect.Y + 14f, 3.8f, activeTint);
            ui.DrawText(g, replyTool, new RectangleF(replyTargetRect.X + 20f, replyTargetRect.Y, replyTargetRect.Width - 24f, replyTargetRect.Height), 10.6f, theme.Ink, "Segoe UI Semibold", true, false, true);

            // Seamless input well
            bool inputFocused = replyBox != null && replyBox.Focused;
            FillRound(g, replyInputFrame.X, replyInputFrame.Y, replyInputFrame.Width, replyInputFrame.Height, 6f, theme.WellBg, inputFocused ? activeTint : theme.Divider);
            if (drawPlaceholder) {
                ui.DrawText(g, "发给 " + replyTool + " 的简短指令…", replyBoxRect, 11f, theme.Subtle, "Microsoft YaHei UI", false, false, false);
            }

            // Gradient send button
            bool targetReady = (source != null && current != null && current.Panes.ContainsKey(replyTool) && current.Panes[replyTool]);
            bool hotSend = IsHotKind(HitSendText);
            Color sTop = (sending || !targetReady) ? theme.SurfaceHover : (hotSend ? activeTint : BlendColor(activeTint, activeDeep, 0.25f));
            Color sBot = (sending || !targetReady) ? theme.CardBot : activeDeep;
            Color sText = (targetReady && !sending) ? theme.OnAccentInk : theme.Secondary;
            FillGradientRound(g, sendBtnRect.X, sendBtnRect.Y, sendBtnRect.Width, sendBtnRect.Height, 6f, sTop, sBot, hotSend ? theme.Ink : Color.FromArgb(75, activeTint), theme.InnerHighlight, 1f);
            ui.DrawText(g, sending ? "…" : "发送", sendBtnRect, 11f, sText, "Microsoft YaHei UI", true, false, true);

            if (hasReplyHint) {
                Color hc;
                string hint = ComputeReplyHint(out hc);
                ui.DrawText(g, hint, new RectangleF(16f, replyHintY, w - 32f, 16f), 9.8f, hc, "Microsoft YaHei UI", false, false, false);
            }
        }

        void DrawTimelineRow(Graphics g, float x, float y, float w, float h, EventItem item, float railX) {
            float cy = y + h / 2f;
            Color stColor = theme.StateColor(item.State);
            Color tint = item.Tool == "AGY" ? theme.Agy : theme.Codex;

            // Node on timeline rail
            using (var halo = new SolidBrush(Color.FromArgb(theme.IsLight ? 36 : 48, stColor))) g.FillEllipse(halo, railX - 5.2f, cy - 5.2f, 10.4f, 10.4f);
            using (var core = new SolidBrush(stColor)) g.FillEllipse(core, railX - 2.6f, cy - 2.6f, 5.2f, 5.2f);

            ui.DrawText(g, item.Tool, new RectangleF(x + 22f, y, 42f, h), 10.8f, tint, "Segoe UI Semibold", true, false, false);
            DrawPill(ui, g, x + 66f, cy - 7.5f, 64f, 15f, item.Id, theme.Secondary, theme.WellBg, theme.Divider, "Consolas", 9.6f, false);
            ui.DrawText(g, ShortStates[item.State], new RectangleF(x + 140f, y, 120f, h), 10.8f, stColor, "Microsoft YaHei UI", true, false, false);
            ui.DrawText(g, LocalTime(item.Epoch).ToString("HH:mm"), new RectangleF(x + w - 50f, y, 44f, h), 10.4f, theme.Secondary, "Consolas", false, true, false);
        }

        void DrawTokenBentoCard(Graphics g) {
            bool hot = IsHotKind(HitTokenLink);
            FillGradientRound(g, tokenBarRect.X, tokenBarRect.Y, tokenBarRect.Width, tokenBarRect.Height, 9f,
                              hot ? theme.CardHoverTop : theme.CardTop, hot ? theme.CardHoverBot : theme.CardBot,
                              hot ? theme.EdgeHover : theme.EdgeIdle, theme.InnerHighlight, 1f);

            string tokTitle = "Token 统计";
            string tokSub = source == null ? "配置 source.conf 后同步" : "等待同步";
            if (usage != null && !usage.HubError) {
                tokTitle = "今日 " + ShortNum(usage.Days[0].Total) + " · 累计 " + ShortNum(usage.Days[7].Total);
                tokSub = "AGY " + ShortNum(usage.Days[7].A) + "  /  Codex " + ShortNum(usage.Days[7].C);
            } else if (usage != null && usage.HubError) {
                tokSub = "账本暂不可读，将自动重试";
            }
            ui.DrawText(g, tokTitle, new RectangleF(tokenBarRect.X + 12f, tokenBarRect.Y + 8f, 186f, 19f), 11.4f, theme.Ink, "Microsoft YaHei UI", true, false, false);
            ui.DrawText(g, tokSub, new RectangleF(tokenBarRect.X + 12f, tokenBarRect.Y + 28f, 186f, 16f), 9.8f, theme.Secondary, "Consolas", false, false, false);

            // Inline 7-day mini sparkline
            float spX = tokenBarRect.X + 206f, spBot = tokenBarRect.Y + 41f, spH = 26f;
            long peak = 0L;
            for (int i = 0; i < 7; i++) {
                long tv = (usage != null && usage.Days[i].Total.HasValue) ? usage.Days[i].Total.Value : 0L;
                if (tv > peak) peak = tv;
            }
            for (int col = 0; col < 7; col++) {
                int di = 6 - col;
                float bx = spX + col * 10.4f;
                long av = (usage != null && usage.Days[di].A.HasValue) ? usage.Days[di].A.Value : 0L;
                long cv = (usage != null && usage.Days[di].C.HasValue) ? usage.Days[di].C.Value : 0L;
                long tot = av + cv;
                if (peak > 0 && tot > 0) {
                    float th_ = Math.Max(3f, (float)(spH * ((double)tot / peak)));
                    float cH = cv > 0 ? Math.Max(1.5f, th_ * ((float)cv / tot)) : 0f;
                    float aH = av > 0 ? Math.Max(1.5f, th_ - cH) : 0f;
                    float cy = spBot;
                    if (cH > 0f) { cy -= cH; FillRound(g, bx, cy, 7f, cH, 1.5f, theme.Codex, Color.Empty); }
                    if (aH > 0f) { cy -= aH + (cH > 0f ? 1f : 0f); FillRound(g, bx, cy, 7f, aH, 1.5f, theme.Agy, Color.Empty); }
                } else {
                    FillRound(g, bx, spBot - 2.5f, 7f, 2.5f, 1.2f, theme.Divider, Color.Empty);
                }
            }

            DrawPill(ui, g, tokenBarRect.Right - 72f, tokenBarRect.Y + 16f, 60f, 22f, "仪表盘 ›",
                     theme.Codex, Color.FromArgb(hot ? 42 : 24, theme.Codex), Color.FromArgb(78, theme.Codex),
                     "Microsoft YaHei UI", 10f, true);
        }

        void DrawTokenBody(Graphics g, float w) {
            // Single-row toolbar: ‹ 返回 | 今日/近7天/累计 | 每日明细/趋势概览
            bool hotBack = IsHotKind(HitBack);
            FillGradientRound(g, 12f, 50f, 68f, 26f, 7f, hotBack ? theme.CardHoverTop : theme.CardTop, hotBack ? theme.CardHoverBot : theme.CardBot, hotBack ? theme.EdgeHover : theme.EdgeIdle, theme.InnerHighlight, 1f);
            ui.DrawText(g, "‹ 返回", new RectangleF(12f, 50f, 68f, 26f), 10.6f, theme.Ink, "Microsoft YaHei UI", false, false, true);

            string[] tabLabels = new[] { "今日", "近7天", "累计" };
            float segX = 86f, segW = 196f, tw = segW / 3f;
            FillRound(g, segX, 50f, segW, 26f, 7f, theme.WellBg, theme.Divider);
            for (int i = 0; i < 3; i++) {
                float tx = segX + i * tw;
                bool active = (!dailyView && i == tab);
                if (active) FillGradientRound(g, tx + 2f, 52f, tw - 4f, 22f, 5.5f, theme.CardHoverTop, theme.CardBot, theme.EdgeHover, theme.InnerHighlight, 1f);
                ui.DrawText(g, tabLabels[i], new RectangleF(tx, 50f, tw, 26f), 10.6f, active ? theme.Ink : theme.Secondary, "Microsoft YaHei UI", active, false, true);
            }

            bool hotDaily = IsHotKind(HitDaily);
            FillGradientRound(g, w - 100f, 50f, 88f, 26f, 7f, hotDaily ? theme.CardHoverTop : theme.CardTop, hotDaily ? theme.CardHoverBot : theme.CardBot, hotDaily ? theme.Codex : theme.EdgeIdle, theme.InnerHighlight, 1f);
            ui.DrawText(g, dailyView ? "趋势概览" : "每日明细", new RectangleF(w - 100f, 50f, 88f, 26f), 10.6f, theme.Codex, "Microsoft YaHei UI", true, false, true);

            if (dailyView) { DrawDailyTable(g, w); return; }

            Day d = usage != null ? usage.Period(tab) : new Day();

            // Hero Telemetry Bento Card (84..236, h=152)
            FillGradientRound(g, 12f, 84f, w - 24f, 152f, 10f, theme.CardTop, theme.CardBot, theme.EdgeIdle, theme.InnerHighlight, 1f);
            if (!theme.IsLight) {
                DrawAmbientGlow(g, 74f, 114f, 68f, 34f, Color.FromArgb(24, theme.AgyDeep));
                DrawAmbientGlow(g, w - 76f, 116f, 68f, 34f, Color.FromArgb(20, theme.CodexDeep));
            }
            string syncLabel = (usage != null && !string.IsNullOrEmpty(usage.Sync)) ? (usage.Sync + " 同步") : "等待同步";
            bool copied = copyFlashUntil > DateTime.UtcNow;
            long av = d.A.HasValue ? d.A.Value : 0L;
            long cv = d.C.HasValue ? d.C.Value : 0L;
            long sum = av + cv;
            ui.DrawText(g, "账本合计", new RectangleF(24f, 92f, 56f, 16f), 10.2f, theme.Secondary, "Microsoft YaHei UI", false, false, false);
            if (sum > 0) {
                long net = d.Net.HasValue ? d.Net.Value : 0L;
                long cache = d.CacheTotal.HasValue ? d.CacheTotal.Value : 0L;
                int hitPct = (int)Math.Round(100.0 * cache / sum);
                DrawPill(ui, g, 82f, 92f, 174f, 17f, "净耗 " + ShortNum(net) + " · 缓命 " + hitPct.ToString(Inv) + "%",
                         theme.Codex, Color.FromArgb(theme.IsLight ? 22 : 24, theme.Codex), Color.FromArgb(62, theme.Codex),
                         "Microsoft YaHei UI", 9.2f, false);
            }
            DrawPill(ui, g, w - 98f, 92f, 74f, 17f, copied ? "✓ 已复制" : syncLabel, theme.Green,
                     Color.FromArgb(copied ? 36 : (theme.IsLight ? 24 : 22), theme.Green),
                     Color.FromArgb(copied ? 120 : 62, theme.Green), "Microsoft YaHei UI", 9.4f, copied);

            ui.DrawText(g, ShortNum(d.Total), new RectangleF(24f, 108f, 175f, 32f), 24f, theme.Ink, "Segoe UI Semibold", true, false, false);
            ui.DrawText(g, ExactNum(d.Total), new RectangleF(w - 170f, 108f, 146f, 16f), 10.5f, theme.Secondary, "Consolas", false, true, false);
            string cn = CnScale(d.Total);
            if (cn.Length > 0) {
                ui.DrawText(g, "≈ " + cn, new RectangleF(w - 188f, 124f, 164f, 15f), 9.4f, theme.Subtle, "Microsoft YaHei UI", false, true, false);
            }

            DrawStackedHBar(g, 24f, 144f, w - 48f, 8f, av, cv, theme);
            ui.DrawText(g, sum > 0 ? ("AGY " + (int)Math.Round(100.0 * av / sum) + "%") : "AGY -", new RectangleF(24f, 155f, 120f, 14f), 9.6f, theme.Agy, "Segoe UI Semibold", true, false, false);
            ui.DrawText(g, sum > 0 ? ("Codex " + (int)Math.Round(100.0 * cv / sum) + "%") : "Codex -", new RectangleF(w - 144f, 155f, 120f, 14f), 9.6f, theme.Codex, "Segoe UI Semibold", true, true, false);

            DrawBreakdownWell(g, 24f, 174f, 166f, 52f, "AGY", theme.Agy, d.A, d.AIn, d.AOut, d.ACache);
            DrawBreakdownWell(g, 198f, 174f, 166f, 52f, "Codex", theme.Codex, d.C, d.CIn, d.COut, d.CCache);

            // Interactive 7-day stacked bar chart card (244..396, h=152)
            DrawInteractiveChartCard(g, 12f, 244f, w - 24f, 152f);
        }

        void DrawBreakdownWell(Graphics g, float x, float y, float w, float h, string tool, Color tint,
                               long? total, long? inp, long? outp, long? cache) {
            FillRound(g, x, y, w, h, 8f, theme.WellBg, theme.Divider);
            FillRound(g, x + 12f, y + 1f, w - 24f, 2f, 1f, tint, Color.Empty);
            if (tool == "AGY") DrawAgyIcon(g, x + 13f, y + 16f, 4.2f, tint);
            else DrawCodexIcon(g, x + 13f, y + 16f, 4.0f, tint);
            ui.DrawText(g, tool, new RectangleF(x + 22f, y + 7f, 48f, 18f), 10.8f, tint, "Segoe UI Semibold", true, false, false);
            ui.DrawText(g, ShortNum(total), new RectangleF(x + 70f, y + 7f, w - 79f, 18f), 11.4f, theme.Ink, "Consolas", true, true, false);
            DrawCompositionBar(g, x + 10f, y + 27f, w - 20f, 4f, inp, outp, cache, theme);
            ui.DrawText(g, "入" + ShortNum(inp) + " · 出" + ShortNum(outp) + " · 缓" + ShortNum(cache), new RectangleF(x + 8f, y + 34f, w - 16f, 14f), 8.6f, theme.Subtle, "Microsoft YaHei UI", false, false, false);
        }

        void DrawInteractiveChartCard(Graphics g, float x, float y, float w, float h) {
            FillGradientRound(g, x, y, w, h, 10f, theme.CardTop, theme.CardBot, theme.EdgeIdle, theme.InnerHighlight, 1f);
            DateTime baseDate = (usage != null && usage.Date != DateTime.MinValue) ? usage.Date : DateTime.Now.Date;
            long peak = 0L;
            for (int i = 0; i < 7; i++) {
                long tv = (usage != null && usage.Days[i].Total.HasValue) ? usage.Days[i].Total.Value : 0L;
                if (tv > peak) peak = tv;
            }
            long? nativeSnap = usage != null ? usage.Native : null;
            long? todayDelta = (usage != null && usage.Date != DateTime.MinValue) ? journal.TodayDelta(usage.Date) : null;

            if (hoverChartCol >= 0 && hoverChartCol < 7) {
                int di = 6 - hoverChartCol;
                string lbl = di == 0 ? "今日" : baseDate.AddDays(-di).ToString("MM/dd", Inv);
                long hav = (usage != null && usage.Days[di].A.HasValue) ? usage.Days[di].A.Value : 0L;
                long hcv = (usage != null && usage.Days[di].C.HasValue) ? usage.Days[di].C.Value : 0L;
                string callout = lbl + " · AGY " + ShortNum(hav) + " · Codex " + ShortNum(hcv) + " · 合计 " + ShortNum(hav + hcv);
                DrawPill(ui, g, x + 12f, y + 8f, w - 24f, 19f, callout, theme.Ink, theme.WellBg, theme.EdgeHover, "Microsoft YaHei UI", 9.8f, true);
            } else {
                ui.DrawText(g, "近 7 日趋势", new RectangleF(x + 12f, y + 9f, 76f, 16f), 10.6f, theme.Secondary, "Microsoft YaHei UI", true, false, false);
                using (var pb = new SolidBrush(theme.Agy)) g.FillEllipse(pb, x + 86f, y + 14f, 5.5f, 5.5f);
                ui.DrawText(g, "AGY", new RectangleF(x + 94f, y + 9f, 30f, 16f), 9.4f, theme.Subtle, "Segoe UI Semibold", false, false, false);
                using (var bb = new SolidBrush(theme.Codex)) g.FillEllipse(bb, x + 124f, y + 14f, 5.5f, 5.5f);
                ui.DrawText(g, "Codex", new RectangleF(x + 132f, y + 9f, 38f, 16f), 9.4f, theme.Subtle, "Segoe UI Semibold", false, false, false);
                ui.DrawText(g, "峰值 " + ShortNum(peak > 0 ? (long?)peak : null), new RectangleF(x + w - 110f, y + 9f, 98f, 16f), 9.4f, theme.Subtle, "Consolas", false, true, false);
            }

            float chartX = x + 12f, chartW = w - 24f, chartTop = y + 34f, chartBot = y + h - 42f, chartH = chartBot - chartTop;
            using (var gp = new Pen(Color.FromArgb(theme.IsLight ? 80 : 48, theme.EdgeHover), 1f)) {
                gp.DashStyle = DashStyle.Dash;
                g.DrawLine(gp, chartX, chartTop + chartH * 0.5f, chartX + chartW, chartTop + chartH * 0.5f);
            }
            using (var bp = new Pen(theme.Divider, 1f)) g.DrawLine(bp, chartX, chartBot, chartX + chartW, chartBot);

            float slotW = chartW / 7f, barW = Math.Min(26f, slotW - 14f);
            for (int col = 0; col < 7; col++) {
                int di = 6 - col;
                bool isToday = (di == 0), isHotCol = (col == hoverChartCol);
                float cx = chartX + col * slotW + slotW / 2f, bx = cx - barW / 2f;
                if (isHotCol || isToday) {
                    Color hi = isHotCol ? Color.FromArgb(theme.IsLight ? 28 : 26, theme.Agy) : Color.FromArgb(theme.IsLight ? 18 : 16, theme.Codex);
                    FillRound(g, bx - 6f, chartTop - 2f, barW + 12f, chartH + 21f, 6f, hi, isHotCol ? Color.FromArgb(90, theme.EdgeHover) : Color.Empty);
                }
                long av = (usage != null && usage.Days[di].A.HasValue) ? usage.Days[di].A.Value : 0L;
                long cv = (usage != null && usage.Days[di].C.HasValue) ? usage.Days[di].C.Value : 0L;
                long tot = av + cv;
                if (peak > 0 && tot > 0) {
                    float totalH = Math.Max(4f, (float)(chartH * ((double)tot / peak)));
                    float aH = av > 0 ? Math.Max(2f, totalH * ((float)av / tot)) : 0f;
                    float cH = cv > 0 ? Math.Max(2f, totalH - aH) : 0f;
                    float curY = chartBot;
                    if (cH > 0f) { curY -= cH; FillGradientRound(g, bx, curY, barW, cH, 3f, theme.Codex, theme.CodexDeep, Color.Empty, Color.Empty, 1f); }
                    if (aH > 0f) {
                        float gap = cH > 0f ? 2f : 0f; curY -= aH;
                        FillGradientRound(g, bx, curY, barW, Math.Max(2f, aH - gap), 3f, theme.Agy, theme.AgyDeep, Color.Empty, Color.Empty, 1f);
                    }
                } else {
                    FillRound(g, bx, chartBot - 3f, barW, 3f, 1.5f, theme.Divider, Color.Empty);
                }
                string dLbl = isToday ? "今日" : baseDate.AddDays(-di).ToString("MM/dd", Inv);
                ui.DrawText(g, dLbl, new RectangleF(cx - slotW / 2f, chartBot + 4f, slotW, 14f), 9.2f, (isToday || isHotCol) ? theme.Ink : theme.Subtle, isToday ? "Microsoft YaHei UI" : "Consolas", isToday || isHotCol, false, true);
            }

            // Compact native Codex footer strip
            using (var p = new Pen(theme.Divider, 1f)) g.DrawLine(p, x + 12f, y + h - 24f, x + w - 12f, y + h - 24f);
            ui.DrawText(g, "WSL Codex 累计 " + ExactNum(nativeSnap), new RectangleF(x + 12f, y + h - 20f, 200f, 16f), 9.6f, theme.Secondary, "Consolas", false, false, false);
            string dStr = todayDelta.HasValue ? ("今日增量 +" + ExactNum(todayDelta.Value)) : "今日增量 -";
            ui.DrawText(g, dStr, new RectangleF(x + w - 154f, y + h - 20f, 142f, 16f), 9.6f, todayDelta.HasValue && todayDelta.Value > 0 ? theme.Green : theme.Subtle, "Consolas", false, true, false);
        }

        void DrawDailyTable(Graphics g, float w) {
            FillGradientRound(g, 12f, 84f, w - 24f, 312f, 10f, theme.CardTop, theme.CardBot, theme.EdgeIdle, theme.InnerHighlight, 1f);
            ui.DrawText(g, "日期", new RectangleF(24f, 94f, 52f, 20f), 10.4f, theme.Subtle, "Microsoft YaHei UI", true, false, false);
            ui.DrawText(g, "AGY", new RectangleF(80f, 94f, 64f, 20f), 10.4f, theme.Agy, "Microsoft YaHei UI", true, true, false);
            ui.DrawText(g, "Codex", new RectangleF(148f, 94f, 64f, 20f), 10.4f, theme.Codex, "Microsoft YaHei UI", true, true, false);
            ui.DrawText(g, "WSL累计", new RectangleF(216f, 94f, 70f, 20f), 10.4f, theme.Secondary, "Microsoft YaHei UI", true, true, false);
            ui.DrawText(g, "观测增量", new RectangleF(290f, 94f, 70f, 20f), 10.4f, theme.Green, "Microsoft YaHei UI", true, true, false);
            using (var p = new Pen(theme.Divider, 1f)) g.DrawLine(p, 20f, 117f, w - 20f, 117f);

            var list = journal.Recent(8);
            if (list.Count == 0) {
                ui.DrawText(g, "暂无每日记录", new RectangleF(24f, 130f, w - 48f, 24f), 11.5f, theme.Secondary, "Microsoft YaHei UI", false, false, false);
            } else {
                string todayKey = DateTime.Now.ToString("yyyy-MM-dd", Inv);
                for (int i = 0; i < list.Count; i++) {
                    float ry = 123f + i * 29f;
                    string dk = list[i].Key;
                    JournalRow r = list[i].Value;
                    bool isToday = (dk == todayKey);
                    if (isToday) {
                        FillRound(g, 18f, ry, w - 36f, 25f, 6f, Color.FromArgb(theme.IsLight ? 24 : 20, theme.Green), Color.FromArgb(52, theme.Green));
                        FillRound(g, 20f, ry + 5f, 2.8f, 15f, 1.4f, theme.Green, Color.Empty);
                    } else if ((i % 2) == 1) {
                        FillRound(g, 18f, ry, w - 36f, 25f, 6f, theme.RowAlt, Color.Empty);
                    }
                    ui.DrawText(g, isToday ? "今天" : dk.Substring(5).Replace('-', '/'), new RectangleF(28f, ry, 48f, 25f), 10.6f, isToday ? theme.Ink : theme.Secondary, "Microsoft YaHei UI", isToday, false, false);
                    ui.DrawText(g, ShortNum(r.HubAgy), new RectangleF(80f, ry, 64f, 25f), 10.6f, theme.Ink, "Consolas", false, true, false);
                    ui.DrawText(g, ShortNum(r.HubCodex), new RectangleF(148f, ry, 64f, 25f), 10.6f, theme.Ink, "Consolas", false, true, false);
                    ui.DrawText(g, ShortNum(r.CodexSnap), new RectangleF(216f, ry, 70f, 25f), 10.6f, theme.Secondary, "Consolas", false, true, false);
                    ui.DrawText(g, r.CodexDelta.HasValue ? ("+" + ShortNum(r.CodexDelta.Value)) : "-", new RectangleF(290f, ry, 70f, 25f), 10.6f, theme.Green, "Consolas", false, true, false);
                }
            }
            using (var p = new Pen(theme.Divider, 1f)) g.DrawLine(p, 20f, 364f, w - 20f, 364f);
            long? nativeSnap = usage != null ? usage.Native : null;
            string nCn = CnScale(nativeSnap);
            string foot = (usage != null && usage.SaveError) ? "记录未保存，将自动重试"
                        : ("Codex 累计 " + ExactNum(nativeSnap) + (nCn.Length > 0 ? " (≈" + nCn + ")" : "") + " · 保存于 token-daily.tsv");
            ui.DrawText(g, foot, new RectangleF(22f, 369f, w - 44f, 20f), 9.8f, usage != null && usage.SaveError ? theme.Red : theme.Subtle, "Microsoft YaHei UI", false, false, false);
        }

        internal Bitmap CapturePreviewBitmap(float previewScale) {
            float prevScale = scale;
            scale = previewScale;
            ComputeLayout();
            int pw = Math.Max(1, (int)Math.Ceiling(LogicalWidth * previewScale));
            int ph = Math.Max(1, (int)Math.Ceiling(layoutHeight * previewScale));
            var bmp = new Bitmap(pw, ph, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp)) {
                g.Clear(Color.Transparent);
                g.ScaleTransform(previewScale, previewScale);
                PaintSurface(g, LogicalWidth, layoutHeight, false, expanded && !tokenView);
            }
            scale = prevScale;
            return bmp;
        }

        internal void LoadSamplePreviewData(string mode, string themeId) {
            theme = ThemePalette.Get(themeId);
            source = Source.Config("distribution=Demo-WSL\nuser=demo\n");
            connection = "WSL 已监控";
            long nowEp = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            var v = new View();
            v.Panes["AGY"] = true; v.Panes["Codex"] = true;
            v.Events.Add(new EventItem { Tool = "AGY", Id = "a3f92c10", State = "working", Epoch = nowEp - 12 });
            v.Events.Add(new EventItem { Tool = "AGY", Id = "b5e109f4", State = "working", Epoch = nowEp - 45 });
            v.Events.Add(new EventItem { Tool = "Codex", Id = "8be41d7a", State = "reply", Epoch = nowEp - 180 });
            v.Events.Add(new EventItem { Tool = "AGY", Id = "71c04e22", State = "reply", Epoch = nowEp - 960 });
            v.Ready["AGY"] = true; v.ReadyReason["AGY"] = "ok";
            v.Ready["Codex"] = true; v.ReadyReason["Codex"] = "ok";

            var u = new Usage { Date = DateTime.Now.Date, Sync = DateTime.Now.ToString("HH:mm"), Native = 1845200L, Key = "0123456789abcdef0123" };
            long[][] agyDays = new[] {
                new[] { 128000L, 42000L, 260000L }, new[] { 94000L, 31000L, 180000L }, new[] { 160000L, 54000L, 310000L },
                new[] { 72000L, 21000L, 110000L }, new[] { 112000L, 39000L, 215000L }, new[] { 48000L, 15000L, 84000L }, new[] { 142000L, 46000L, 278000L }
            };
            long[][] cdxDays = new[] {
                new[] { 86000L, 29000L, 120000L }, new[] { 118000L, 44000L, 195000L }, new[] { 62000L, 22000L, 95000L },
                new[] { 98000L, 35000L, 160000L }, new[] { 44000L, 16000L, 68000L }, new[] { 78000L, 25000L, 112000L }, new[] { 54000L, 19000L, 88000L }
            };
            long aI = 0, aO = 0, aC = 0, cI = 0, cO = 0, cC = 0;
            for (int i = 0; i < 7; i++) {
                u.Days[i].AIn = agyDays[i][0]; u.Days[i].AOut = agyDays[i][1]; u.Days[i].ACache = agyDays[i][2];
                u.Days[i].CIn = cdxDays[i][0]; u.Days[i].COut = cdxDays[i][1]; u.Days[i].CCache = cdxDays[i][2];
                aI += agyDays[i][0]; aO += agyDays[i][1]; aC += agyDays[i][2];
                cI += cdxDays[i][0]; cO += cdxDays[i][1]; cC += cdxDays[i][2];
            }
            u.Days[7].AIn = aI + 920000L; u.Days[7].AOut = aO + 310000L; u.Days[7].ACache = aC + 1850000L;
            u.Days[7].CIn = cI + 680000L; u.Days[7].COut = cO + 240000L; u.Days[7].CCache = cC + 1120000L;
            v.Tokens = u; usage = u; current = v; journal.Update(u);
            sendFeedback = ""; hoverChartCol = -1;

            if (mode == "compact") {
                expanded = false; tokenView = false; dailyView = false; animPhase = 0.9f;
            } else if (mode == "bento") {
                expanded = true; tokenView = false; dailyView = false;
                var pr = new PromptInfo { Tool = "AGY", Hash = "0123456789ab", Mode = "cursor", Risky = true, Cur = 0, Title = "Run command: git status && pytest" };
                pr.Options.Add(new ChoiceOption { Index = 0, Key = "1", Label = "Allow once" });
                pr.Options.Add(new ChoiceOption { Index = 1, Key = "2", Label = "Allow for session" });
                pr.Options.Add(new ChoiceOption { Index = 2, Key = "3", Label = "Deny" });
                v.Prompts["AGY"] = pr;
                armedKey = "AGY:0123456789ab:0";
                armedUntil = DateTime.UtcNow.AddSeconds(3.6);
                sendFeedback = "再次点击确认：Allow once";
                sendFeedbackColor = theme.Gold;
            } else if (mode == "concurrent") {
                expanded = true; tokenView = false; dailyView = false; animPhase = 0.9f;
            } else if (mode == "tokens") {
                expanded = true; tokenView = true; dailyView = false; tab = 1; hoverChartCol = 4;
            } else if (mode == "tokens_cum") {
                u.Days[7].AIn = 17747311L; u.Days[7].AOut = 4062560L; u.Days[7].ACache = 161875146L;
                u.Days[7].CIn = 67118L; u.Days[7].COut = 2327L; u.Days[7].CCache = 459383L;
                expanded = true; tokenView = true; dailyView = false; tab = 2; hoverChartCol = -1;
            } else if (mode == "daily") {
                expanded = true; tokenView = true; dailyView = true;
            }
        }
    }

    internal static void RenderPreviewSuite(string outDir) {
        Directory.CreateDirectory(outDir);
        string[,] specs = new[,] {
            { "compact", "obsidian", "1-compact-obsidian.png" },
            { "bento", "obsidian", "2-bento-obsidian.png" },
            { "bento", "porcelain", "3-bento-porcelain.png" },
            { "tokens", "obsidian", "4-token-overview.png" },
            { "daily", "obsidian", "5-token-daily.png" },
            { "concurrent", "obsidian", "6-bento-concurrent.png" },
            { "tokens_cum", "obsidian", "7-token-cumulative.png" }
        };
        for (int i = 0; i < specs.GetLength(0); i++) {
            using (var w = new Widget(null, true)) {
                w.LoadSamplePreviewData(specs[i, 0], specs[i, 1]);
                using (Bitmap bmp = w.CapturePreviewBitmap(1.5f)) {
                    bmp.Save(Path.Combine(outDir, specs[i, 2]), ImageFormat.Png);
                }
            }
        }
    }

    internal static Icon TestLoadBaseIcon() { return LoadBaseAppIcon(); }
    internal static Icon TestBuildTrayIcon(Bitmap baseBmp, string stateKey) { return BuildTrayStatusIcon(baseBmp, stateKey); }

    [STAThread]
    static int Main() {
        bool createdNew;
        using (var mutex = new Mutex(true, MutexName, out createdNew)) {
            if (!createdNew) {
                try {
                    using (var existingWake = EventWaitHandle.OpenExisting(WakeEventName)) existingWake.Set();
                } catch (Exception) { }
                return 0;
            }
            bool wakeCreated;
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName, out wakeCreated)) {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Widget(wake));
            }
        }
        return 0;
    }
}
