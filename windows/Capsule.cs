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
    const int PollIntervalMs = 3000;
    const int AnimIntervalMs = 50;
    const double FlashSeconds = 6.0;

    // Obsidian Aura palette
    static readonly Color BgTop = Color.FromArgb(24, 29, 44);
    static readonly Color BgBottom = Color.FromArgb(14, 17, 27);
    static readonly Color HeaderTop = Color.FromArgb(30, 36, 55);
    static readonly Color HeaderBottom = Color.FromArgb(22, 26, 40);
    static readonly Color Surface = Color.FromArgb(20, 24, 37);
    static readonly Color SurfaceHover = Color.FromArgb(34, 41, 61);
    static readonly Color WellBg = Color.FromArgb(15, 18, 28);
    static readonly Color CardTop = Color.FromArgb(32, 38, 56);
    static readonly Color CardBottom = Color.FromArgb(25, 30, 45);
    static readonly Color CardHoverTop = Color.FromArgb(41, 49, 71);
    static readonly Color CardHoverBot = Color.FromArgb(32, 38, 56);
    static readonly Color EdgeIdle = Color.FromArgb(52, 61, 86);
    static readonly Color EdgeHover = Color.FromArgb(84, 98, 134);
    static readonly Color InnerHighlight = Color.FromArgb(22, 255, 255, 255);
    static readonly Color Divider = Color.FromArgb(40, 47, 68);
    static readonly Color Ink = Color.FromArgb(244, 247, 253);
    static readonly Color Secondary = Color.FromArgb(168, 179, 202);
    static readonly Color Subtle = Color.FromArgb(112, 124, 150);
    static readonly Color Purple = Color.FromArgb(190, 162, 255);
    static readonly Color PurpleDeep = Color.FromArgb(132, 98, 245);
    static readonly Color Blue = Color.FromArgb(106, 202, 255);
    static readonly Color BlueDeep = Color.FromArgb(44, 146, 245);
    static readonly Color Green = Color.FromArgb(88, 232, 178);
    static readonly Color Gold = Color.FromArgb(255, 204, 102);
    static readonly Color Red = Color.FromArgb(255, 122, 138);
    static readonly Color OffDot = Color.FromArgb(74, 82, 104);

    static Color StateColor(string state) {
        switch (state) {
            case "working": return Blue;
            case "pending": return Gold;
            case "reply": return Green;
            case "interrupted":
            case "error": return Red;
            default: return Secondary;
        }
    }

    static Color BlendColor(Color a, Color b, float t) {
        if (t <= 0f) return a;
        if (t >= 1f) return b;
        int alpha = (int)Math.Round(a.A + (b.A - a.A) * t);
        int red = (int)Math.Round(a.R + (b.R - a.R) * t);
        int green = (int)Math.Round(a.G + (b.G - a.G) * t);
        int blue = (int)Math.Round(a.B + (b.B - a.B) * t);
        return Color.FromArgb(alpha, red, green, blue);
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
                if (enabled) {
                    key.SetValue(RunRegName, "\"" + Application.ExecutablePath + "\"", RegistryValueKind.String);
                } else {
                    key.DeleteValue(RunRegName, false);
                }
            }
        } catch (Exception) {
            // Ignore registry permission errors gracefully.
        }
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
            DrawBrandLogo(g, 0f, 0f, size);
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
        var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(baseIconBmp, new Rectangle(0, 0, 32, 32));

            float cx = 24.5f;
            float cy = 24.5f;
            float r = 6.0f;
            using (var ring = new SolidBrush(BgBottom)) {
                g.FillEllipse(ring, cx - r - 1.8f, cy - r - 1.8f, (r + 1.8f) * 2f, (r + 1.8f) * 2f);
            }
            if (stateKey == "working") {
                using (var b = new SolidBrush(Blue)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
                using (var core = new SolidBrush(Color.FromArgb(232, 248, 255))) {
                    g.FillEllipse(core, cx - 2.3f, cy - 2.3f, 4.6f, 4.6f);
                }
            } else if (stateKey == "pending") {
                using (var b = new SolidBrush(Gold)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
            } else if (stateKey == "reply") {
                using (var b = new SolidBrush(Green)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
                using (var pen = new Pen(Color.FromArgb(14, 28, 22), 1.9f)) {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new[] {
                        new PointF(cx - 3.0f, cy + 0.1f),
                        new PointF(cx - 0.8f, cy + 2.4f),
                        new PointF(cx + 3.2f, cy - 2.2f)
                    });
                }
            } else if (stateKey == "error" || stateKey == "interrupted") {
                using (var b = new SolidBrush(Red)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
            } else if (stateKey == "offline") {
                using (var b = new SolidBrush(OffDot)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
            } else {
                using (var bg = new SolidBrush(Surface)) g.FillEllipse(bg, cx - r, cy - r, r * 2f, r * 2f);
                using (var pen = new Pen(Secondary, 2.0f)) g.DrawEllipse(pen, cx - r + 1.2f, cy - r + 1.2f, (r - 1.2f) * 2f, (r - 1.2f) * 2f);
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

    static void FillRound(Graphics g, float x, float y, float w, float h, float r, Color fill, Color border) {
        if (w < 0.5f || h < 0.5f) return;
        using (var path = RoundPath(x, y, w, h, r)) {
            if (!fill.IsEmpty && fill.A > 0) {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            }
            if (!border.IsEmpty && border.A > 0) {
                using (var p = new Pen(border, 1f)) g.DrawPath(p, path);
            }
        }
    }

    static void FillGradientRound(Graphics g, float x, float y, float w, float h, float r,
                                  Color top, Color bottom, Color border, bool topSheen) {
        if (w < 1f || h < 1f) return;
        var rect = new RectangleF(x, y, w, h);
        using (var path = RoundPath(x, y, w, h, r)) {
            using (var brush = new LinearGradientBrush(rect, top, bottom, LinearGradientMode.Vertical)) {
                g.FillPath(brush, path);
            }
            if (topSheen && w > 8f && h > 4f) {
                GraphicsState st = g.Save();
                try {
                    g.SetClip(path, CombineMode.Intersect);
                    using (var sheenPen = new Pen(InnerHighlight, 1f)) {
                        float inset = Math.Min(r * 0.65f, 8f);
                        g.DrawLine(sheenPen, x + inset, y + 0.8f, x + w - inset, y + 0.8f);
                    }
                } finally {
                    g.Restore(st);
                }
            }
            if (!border.IsEmpty && border.A > 0) {
                using (var p = new Pen(border, 1f)) g.DrawPath(p, path);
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

    static void DrawPill(Graphics g, float x, float y, float w, float h, string text,
                         Color fg, Color bg, Color border, string fontFamily, float fontSize, bool bold) {
        FillRound(g, x, y, w, h, h / 2f, bg, border);
        DrawText(g, text, new RectangleF(x, y, w, h), fontSize, fg, fontFamily, bold, false, true);
    }

    static void DrawBrandLogo(Graphics g, float x, float y, float size) {
        float r = size * 0.24f;
        using (var path = RoundPath(x + 0.5f, y + 0.5f, size - 1f, size - 1f, r))
        using (var bg = new LinearGradientBrush(
            new RectangleF(x, y, size, size),
            Color.FromArgb(35, 44, 72),
            Color.FromArgb(16, 20, 32),
            LinearGradientMode.ForwardDiagonal))
        using (var border = new Pen(Color.FromArgb(98, 114, 158), Math.Max(0.9f, size * 0.045f))) {
            g.FillPath(bg, path);
            DrawAmbientGlow(g, x + size * 0.30f, y + size * 0.45f, size * 0.32f, size * 0.32f, Color.FromArgb(72, PurpleDeep));
            DrawAmbientGlow(g, x + size * 0.66f, y + size * 0.49f, size * 0.30f, size * 0.30f, Color.FromArgb(62, BlueDeep));
            g.DrawPath(border, path);
        }
        DrawAgyIcon(g, x + size * 0.305f, y + size * 0.475f, size * 0.21f, Purple);
        DrawCodexIcon(g, x + size * 0.655f, y + size * 0.48f, size * 0.17f, Blue);
        float dr = Math.Max(1.8f, size * 0.11f);
        float dx = x + size * 0.79f;
        float dy = y + size * 0.785f;
        using (var ring = new SolidBrush(Color.FromArgb(16, 20, 32))) {
            g.FillEllipse(ring, dx - dr - 0.9f, dy - dr - 0.9f, (dr + 0.9f) * 2f, (dr + 0.9f) * 2f);
        }
        using (var dot = new SolidBrush(Green)) {
            g.FillEllipse(dot, dx - dr, dy - dr, dr * 2f, dr * 2f);
        }
    }

    static void DrawAgyIcon(Graphics g, float cx, float cy, float r, Color color) {
        float k = r * 0.30f;
        var pts = new[] {
            new PointF(cx, cy - r),
            new PointF(cx + k, cy - k),
            new PointF(cx + r, cy),
            new PointF(cx + k, cy + k),
            new PointF(cx, cy + r),
            new PointF(cx - k, cy + k),
            new PointF(cx - r, cy),
            new PointF(cx - k, cy - k)
        };
        using (var b = new SolidBrush(color)) g.FillPolygon(b, pts);
    }

    static void DrawCodexIcon(Graphics g, float cx, float cy, float r, Color color) {
        float sw = Math.Max(1.35f, r * 0.38f);
        using (var pen = new Pen(color, sw)) {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            g.DrawLines(pen, new[] {
                new PointF(cx - r * 0.74f, cy - r * 0.68f),
                new PointF(cx + r * 0.10f, cy - r * 0.04f),
                new PointF(cx - r * 0.74f, cy + r * 0.60f)
            });
            g.DrawLine(pen, cx + r * 0.18f, cy + r * 0.72f, cx + r * 0.88f, cy + r * 0.72f);
        }
    }

    static void DrawStatusGlyph(Graphics g, float cx, float cy, float r, string state, bool panelOpen, bool connected, float phase) {
        if (!connected) {
            using (var b = new SolidBrush(OffDot)) g.FillEllipse(b, cx - r * 0.62f, cy - r * 0.62f, r * 1.24f, r * 1.24f);
            return;
        }
        if (string.IsNullOrEmpty(state)) {
            if (panelOpen) {
                using (var p = new Pen(Secondary, 1.45f)) g.DrawEllipse(p, cx - r * 0.66f, cy - r * 0.66f, r * 1.32f, r * 1.32f);
            } else {
                using (var b = new SolidBrush(OffDot)) g.FillEllipse(b, cx - r * 0.56f, cy - r * 0.56f, r * 1.12f, r * 1.12f);
            }
            return;
        }
        Color c = StateColor(state);
        float pulse = (float)(0.5 + 0.5 * Math.Sin(phase));
        if (state == "reply") {
            using (var halo = new SolidBrush(Color.FromArgb(42, c))) g.FillEllipse(halo, cx - r - 0.8f, cy - r - 0.8f, (r + 0.8f) * 2f, (r + 0.8f) * 2f);
            using (var ring = new Pen(Color.FromArgb(195, c), 1.0f)) g.DrawEllipse(ring, cx - r, cy - r, r * 2f, r * 2f);
            using (var pen = new Pen(c, 1.55f)) {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[] {
                    new PointF(cx - r * 0.44f, cy + r * 0.04f),
                    new PointF(cx - r * 0.12f, cy + r * 0.36f),
                    new PointF(cx + r * 0.48f, cy - r * 0.32f)
                });
            }
        } else if (state == "working") {
            float hr = r + 1.1f + pulse * 1.5f;
            int ha = (int)(26 + pulse * 30);
            using (var halo = new SolidBrush(Color.FromArgb(ha, c))) g.FillEllipse(halo, cx - hr, cy - hr, hr * 2f, hr * 2f);
            float startDeg = ((phase * 115f) - 55f) % 360f;
            using (var track = new Pen(Color.FromArgb(55, c), 1.35f)) g.DrawEllipse(track, cx - r, cy - r, r * 2f, r * 2f);
            using (var arc = new Pen(c, 1.55f)) {
                arc.StartCap = LineCap.Round;
                arc.EndCap = LineCap.Round;
                g.DrawArc(arc, cx - r, cy - r, r * 2f, r * 2f, startDeg, 220f);
            }
            using (var dot = new SolidBrush(Color.FromArgb(225, 245, 255))) {
                g.FillEllipse(dot, cx - r * 0.36f, cy - r * 0.36f, r * 0.72f, r * 0.72f);
            }
        } else if (state == "pending") {
            float hr = r + 0.8f + pulse * 1.6f;
            int ha = (int)(30 + pulse * 38);
            using (var halo = new SolidBrush(Color.FromArgb(ha, c))) g.FillEllipse(halo, cx - hr, cy - hr, hr * 2f, hr * 2f);
            using (var ring = new Pen(c, 1.25f)) g.DrawEllipse(ring, cx - r * 0.86f, cy - r * 0.86f, r * 1.72f, r * 1.72f);
            using (var hand = new Pen(c, 1.3f)) {
                hand.StartCap = LineCap.Round;
                hand.EndCap = LineCap.Round;
                g.DrawLine(hand, cx, cy - r * 0.42f, cx, cy + r * 0.04f);
                g.DrawLine(hand, cx, cy + r * 0.04f, cx + r * 0.36f, cy + r * 0.24f);
            }
        } else if (state == "error") {
            using (var halo = new SolidBrush(Color.FromArgb(44, c))) g.FillEllipse(halo, cx - r, cy - r, r * 2f, r * 2f);
            using (var ring = new Pen(Color.FromArgb(205, c), 1.0f)) g.DrawEllipse(ring, cx - r, cy - r, r * 2f, r * 2f);
            using (var pen = new Pen(c, 1.6f)) {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, cx, cy - r * 0.48f, cx, cy + r * 0.10f);
            }
            using (var dot = new SolidBrush(c)) g.FillEllipse(dot, cx - 1.0f, cy + r * 0.30f, 2.0f, 2.0f);
        } else if (state == "interrupted") {
            using (var halo = new SolidBrush(Color.FromArgb(42, c))) g.FillEllipse(halo, cx - r, cy - r, r * 2f, r * 2f);
            using (var ring = new Pen(c, 1.2f)) g.DrawEllipse(ring, cx - r * 0.88f, cy - r * 0.88f, r * 1.76f, r * 1.76f);
            using (var slash = new Pen(c, 1.35f)) {
                slash.StartCap = LineCap.Round;
                slash.EndCap = LineCap.Round;
                g.DrawLine(slash, cx - r * 0.42f, cy + r * 0.42f, cx + r * 0.42f, cy - r * 0.42f);
            }
        } else {
            using (var b = new SolidBrush(c)) g.FillEllipse(b, cx - r * 0.56f, cy - r * 0.56f, r * 1.12f, r * 1.12f);
        }
    }

    static void DrawTokenBarsIcon(Graphics g, float x, float y, float size) {
        FillGradientRound(g, x, y, size, size, 7f, Color.FromArgb(44, 52, 76), Color.FromArgb(26, 31, 48), EdgeIdle, true);
        float bw = 3.6f;
        float gap = 3.0f;
        float startX = x + (size - (bw * 3f + gap * 2f)) / 2f;
        float baseY = y + size - 6.0f;
        float h1 = size * 0.34f;
        float h2 = size * 0.56f;
        float h3 = size * 0.42f;
        FillRound(g, startX, baseY - h1, bw, h1, 1.6f, Purple, Color.Empty);
        FillRound(g, startX + bw + gap, baseY - h2, bw, h2, 1.6f, Blue, Color.Empty);
        FillRound(g, startX + (bw + gap) * 2f, baseY - h3, bw, h3, 1.6f, Green, Color.Empty);
    }

    static void DrawRefreshIcon(Graphics g, float cx, float cy, float r, Color color, float spinDeg) {
        GraphicsState st = g.Save();
        try {
            if (Math.Abs(spinDeg) > 0.01f) {
                g.TranslateTransform(cx, cy);
                g.RotateTransform(spinDeg);
                g.TranslateTransform(-cx, -cy);
            }
            using (var pen = new Pen(color, 1.45f)) {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawArc(pen, cx - r, cy - r, r * 2f, r * 2f, -35f, 285f);
                float tx = cx + r * 0.82f;
                float ty = cy - r * 0.57f;
                g.DrawLines(pen, new[] {
                    new PointF(tx - 3.6f, ty + 0.1f),
                    new PointF(tx + 0.2f, ty + 0.6f),
                    new PointF(tx + 0.4f, ty - 3.2f)
                });
            }
        } finally {
            g.Restore(st);
        }
    }

    static void DrawPinIcon(Graphics g, float cx, float cy, float r, bool pinned, Color color) {
        using (var pen = new Pen(color, 1.35f)) {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            if (pinned) {
                using (var b = new SolidBrush(color)) {
                    var head = new[] {
                        new PointF(cx - r * 0.55f, cy - r * 0.78f),
                        new PointF(cx + r * 0.55f, cy - r * 0.78f),
                        new PointF(cx + r * 0.34f, cy - r * 0.10f),
                        new PointF(cx + r * 0.68f, cy + r * 0.22f),
                        new PointF(cx - r * 0.68f, cy + r * 0.22f),
                        new PointF(cx - r * 0.34f, cy - r * 0.10f)
                    };
                    g.FillPolygon(b, head);
                }
                g.DrawLine(pen, cx, cy + r * 0.22f, cx, cy + r * 0.90f);
            } else {
                var head = new[] {
                    new PointF(cx - r * 0.50f, cy - r * 0.72f),
                    new PointF(cx + r * 0.50f, cy - r * 0.72f),
                    new PointF(cx + r * 0.30f, cy - r * 0.08f),
                    new PointF(cx + r * 0.62f, cy + r * 0.22f),
                    new PointF(cx - r * 0.62f, cy + r * 0.22f),
                    new PointF(cx - r * 0.30f, cy - r * 0.08f)
                };
                g.DrawPolygon(pen, head);
                g.DrawLine(pen, cx, cy + r * 0.22f, cx, cy + r * 0.86f);
            }
        }
    }

    static void DrawCalendarIcon(Graphics g, float x, float y, float size, Color color) {
        using (var pen = new Pen(color, 1.2f)) {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            using (var path = RoundPath(x, y + 1.5f, size, size - 1.5f, 2f)) g.DrawPath(pen, path);
            g.DrawLine(pen, x, y + 4.8f, x + size, y + 4.8f);
            g.DrawLine(pen, x + size * 0.28f, y, x + size * 0.28f, y + 2.6f);
            g.DrawLine(pen, x + size * 0.72f, y, x + size * 0.72f, y + 2.6f);
        }
        using (var b = new SolidBrush(color)) {
            g.FillRectangle(b, x + size * 0.24f, y + size * 0.62f, 1.8f, 1.8f);
            g.FillRectangle(b, x + size * 0.60f, y + size * 0.62f, 1.8f, 1.8f);
        }
    }

    static void DrawText(Graphics g, string text, RectangleF box, float size, Color color,
                         string family, bool bold, bool right, bool center) {
        using (var font = new Font(family, size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
        using (var brush = new SolidBrush(color))
        using (var fmt = StringFormat.GenericTypographic) {
            fmt.FormatFlags = StringFormatFlags.NoWrap;
            fmt.Trimming = StringTrimming.EllipsisCharacter;
            fmt.Alignment = center ? StringAlignment.Center : (right ? StringAlignment.Far : StringAlignment.Near);
            fmt.LineAlignment = StringAlignment.Center;
            g.DrawString(text, font, brush, box, fmt);
        }
    }

    static void DrawText(Graphics g, string text, RectangleF box, float size, Color color, bool bold, bool right) {
        DrawText(g, text, box, size, color, "Microsoft YaHei UI", bold, right, false);
    }

    sealed class DarkMenuColors : ProfessionalColorTable {
        public override Color ToolStripDropDownBackground { get { return Surface; } }
        public override Color ImageMarginGradientBegin { get { return Surface; } }
        public override Color ImageMarginGradientMiddle { get { return Surface; } }
        public override Color ImageMarginGradientEnd { get { return Surface; } }
        public override Color MenuBorder { get { return EdgeIdle; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuItemSelected { get { return SurfaceHover; } }
        public override Color SeparatorDark { get { return Divider; } }
        public override Color SeparatorLight { get { return Surface; } }
        public override Color CheckBackground { get { return CardTop; } }
        public override Color CheckSelectedBackground { get { return EdgeIdle; } }
    }

    sealed class DarkMenuRenderer : ToolStripProfessionalRenderer {
        public DarkMenuRenderer() : base(new DarkMenuColors()) {
            RoundedEdges = true;
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            e.TextColor = e.Item.Enabled ? Ink : Subtle;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = e.ImageRectangle;
            float cx = r.Left + r.Width / 2f;
            float cy = r.Top + r.Height / 2f;
            using (var pen = new Pen(Green, 1.8f)) {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[] {
                    new PointF(cx - 4f, cy),
                    new PointF(cx - 1f, cy + 3f),
                    new PointF(cx + 4.5f, cy - 3f)
                });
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
        internal const int CompactW = 344;
        internal const int HeaderH = 46;
        internal const int ExpandedW = 384;
        internal const int ExpandedHeaderH = 48;
        internal const int TokenH = 388;
        const int HitToggle = 1;
        const int HitTokenLink = 2;
        const int HitBack = 3;
        const int HitDaily = 4;
        const int HitRefresh = 5;
        const int HitPin = 6;
        const int HitTab0 = 10;
        const int HitTab1 = 11;
        const int HitTab2 = 12;
        const int HitSelectTool = 20;
        const int HitChoiceOption = 21;
        const int HitCancelPrompt = 22;
        const int HitSendText = 23;

        readonly System.Windows.Forms.Timer pollTimer;
        readonly System.Windows.Forms.Timer animTimer;
        readonly ContextMenuStrip menu;
        readonly Font menuFont;
        readonly ToolStripMenuItem toggleItem;
        readonly ToolStripMenuItem tokenItem;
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
        RectangleF replyInputFrame;
        RectangleF replyBoxRect;
        RectangleF sendBtnRect;
        RectangleF eventsDividerYBox;
        float eventsHeaderY;
        float eventsStartY;
        int visibleEventRows;
        RectangleF tokenBarRect;
        int layoutHeight = HeaderH;

        PowerModeChangedEventHandler powerHandler;
        EventHandler displayHandler;

        Source source;
        View current;
        Usage usage;
        string connection = "未配置 source.conf";
        string replyTool = "AGY";
        string sendFeedback = "";
        Color sendFeedbackColor = Secondary;
        DateTime feedbackUntil = DateTime.MinValue;
        string armedKey = "";
        DateTime armedUntil = DateTime.MinValue;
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
                string tmpBase = Path.Combine(Path.GetTempPath(), "ac-preview-" + Guid.NewGuid().ToString("N"));
                sourcePath = tmpBase + ".conf";
                journal = new Journal(tmpBase + ".tsv");
                prefsPath = tmpBase + ".ini";
                prefs = new Prefs { TopMost = true, Tab = 1 };
            } else {
                sourcePath = Path.Combine(exeDir, "source.conf");
                journal = new Journal(Path.Combine(exeDir, "token-daily.tsv"));
                prefsPath = Path.Combine(exeDir, "capsule-prefs.ini");
                prefs = Prefs.Load(prefsPath);
            }
            tab = prefs.Tab;

            baseAppIcon = LoadBaseAppIcon();
            baseAppBitmap = baseAppIcon.ToBitmap();

            Text = BrandTitle;
            Icon = baseAppIcon;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = prefs.TopMost;
            BackColor = BgBottom;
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
                BackColor = WellBg,
                ForeColor = Ink,
                Font = replyFont,
                MaxLength = 500,
                Visible = false,
                TabStop = true
            };
            replyBox.KeyDown += delegate(object sender, KeyEventArgs ke) {
                if (ke.KeyCode == Keys.Enter) {
                    ke.SuppressKeyPress = true;
                    ke.Handled = true;
                    SendReplyTextAsync();
                } else if (ke.KeyCode == Keys.Escape) {
                    ke.SuppressKeyPress = true;
                    ke.Handled = true;
                    ActiveControl = null;
                }
            };
            replyBox.GotFocus += delegate { Invalidate(); };
            replyBox.LostFocus += delegate { Invalidate(); };
            replyBox.HandleCreated += delegate { UpdateCueBanner(); };
            Controls.Add(replyBox);

            menu = new ContextMenuStrip();
            menu.Renderer = new DarkMenuRenderer();
            menu.ShowImageMargin = true;
            menuFont = new Font("Microsoft YaHei UI", 9f);
            menu.Font = menuFont;
            menu.BackColor = Surface;
            menu.ForeColor = Ink;

            toggleItem = new ToolStripMenuItem("展开详情");
            toggleItem.Click += delegate {
                Show();
                EnsureOnScreen();
                ToggleExpanded();
            };

            tokenItem = new ToolStripMenuItem("Token 仪表盘");
            tokenItem.Click += delegate {
                Show();
                EnsureOnScreen();
                expanded = true;
                tokenView = true;
                ComputeLayout();
                ApplySize(true);
                LayoutControls();
                Invalidate();
            };

            refreshItem = new ToolStripMenuItem("立即刷新");
            refreshItem.Click += delegate {
                if (usage != null) usage.Key = "";
                Poll();
            };

            autoStartItem = new ToolStripMenuItem("开机自启");
            autoStartItem.Click += delegate {
                SetAutoStart(!IsAutoStartEnabled());
            };

            pinItem = new ToolStripMenuItem("置顶显示");
            pinItem.Click += delegate {
                TopMost = !TopMost;
                SavePrefs();
                UpdateTooltip();
                ApplyDwmBorderColor(hovered);
                Invalidate();
            };

            hideItem = new ToolStripMenuItem("隐藏到托盘");
            hideItem.Click += delegate {
                if (Visible) {
                    Hide();
                    SyncAnimTimer();
                } else {
                    Show();
                    EnsureOnScreen();
                    BringToFront();
                    SyncAnimTimer();
                }
            };

            resetPosItem = new ToolStripMenuItem("重置位置");
            resetPosItem.Click += delegate {
                Show();
                ResetPosition();
                SavePrefs();
                SyncAnimTimer();
            };

            exitItem = new ToolStripMenuItem("退出挂件");
            exitItem.Click += delegate { Close(); };

            menu.Items.Add(toggleItem);
            menu.Items.Add(tokenItem);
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
                autoStartItem.Checked = IsAutoStartEnabled();
                pinItem.Checked = TopMost;
                hideItem.Text = Visible ? "隐藏到托盘" : "显示悬浮窗";
            };
            ContextMenuStrip = menu;

            tip = new ToolTip {
                AutoPopDelay = 12000,
                InitialDelay = 450,
                ReshowDelay = 200,
                ShowAlways = true
            };

            if (!isPreview) {
                tray = new NotifyIcon {
                    Visible = true,
                    ContextMenuStrip = menu,
                    Text = SafeTrayText(BrandTitle + " · 未配置 source.conf")
                };
                UpdateTrayIcon("offline");
                tray.MouseClick += delegate(object sender, MouseEventArgs me) {
                    if (me.Button != MouseButtons.Left) return;
                    if (!Visible) {
                        Show();
                        EnsureOnScreen();
                        BringToFront();
                        Activate();
                        SyncAnimTimer();
                    } else {
                        ToggleExpanded();
                        BringToFront();
                    }
                };
                tray.MouseDoubleClick += delegate(object sender, MouseEventArgs me) {
                    if (me.Button != MouseButtons.Left) return;
                    Show();
                    EnsureOnScreen();
                    expanded = true;
                    tokenView = true;
                    ComputeLayout();
                    ApplySize(true);
                    LayoutControls();
                    BringToFront();
                    SyncAnimTimer();
                    Invalidate();
                };
            }

            pollTimer = new System.Windows.Forms.Timer { Interval = PollIntervalMs };
            pollTimer.Tick += delegate {
                ExpireTransientUi();
                Poll();
            };

            animTimer = new System.Windows.Forms.Timer { Interval = AnimIntervalMs };
            animTimer.Tick += delegate {
                if (IsDisposed || !NeedsAnimation()) {
                    animTimer.Stop();
                    return;
                }
                animPhase += 0.14f;
                if (animPhase > 628.3185f) animPhase -= 628.3185f;
                if (armedKey.Length > 0 && DateTime.UtcNow >= armedUntil) {
                    armedKey = "";
                }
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
                            EnsureOnScreen();
                            Invalidate();
                        }));
                    }
                } catch (Exception) { }
            };

            Shown += delegate {
                if (previewMode) return;
                ApplyDarkHint();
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
                if (tray != null) {
                    tray.Visible = false;
                    tray.Dispose();
                }
                if (trayIcon != null) trayIcon.Dispose();
                if (baseAppBitmap != null) baseAppBitmap.Dispose();
                if (baseAppIcon != null) baseAppIcon.Dispose();
                if (replyFont != null) replyFont.Dispose();
                pollTimer.Dispose();
                animTimer.Dispose();
                tip.Dispose();
                menu.Dispose();
                menuFont.Dispose();
                stopEvent.Dispose();
            };
        }

        bool NeedsAnimation() {
            if (IsDisposed || !Visible) return false;
            if (busy || sending) return true;
            if (IsFlashing("AGY") || IsFlashing("Codex")) return true;
            if (armedKey.Length > 0) return true;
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
            if (NeedsAnimation()) {
                if (!animTimer.Enabled) animTimer.Start();
            } else {
                if (animTimer.Enabled) animTimer.Stop();
            }
        }

        void UpdateCueBanner() {
            try {
                if (replyBox != null && replyBox.IsHandleCreated) {
                    string cue = source == null
                        ? "请先在 EXE 旁配置 source.conf"
                        : ("输入给 " + replyTool + " 的简短回复，Enter 发送…");
                    SendMessage(replyBox.Handle, EM_SETCUEBANNER, (IntPtr)1, cue);
                }
            } catch (Exception) { }
        }

        void ExpireTransientUi() {
            bool dirty = false;
            if (sendFeedback.Length > 0 && feedbackUntil != DateTime.MinValue && DateTime.UtcNow >= feedbackUntil) {
                sendFeedback = "";
                feedbackUntil = DateTime.MinValue;
                dirty = true;
            }
            if (armedKey.Length > 0 && DateTime.UtcNow >= armedUntil) {
                armedKey = "";
                dirty = true;
            }
            SyncAnimTimer();
            if (dirty) Invalidate();
        }

        void SetFeedback(string msg, Color color, double seconds) {
            sendFeedback = msg;
            sendFeedbackColor = color;
            feedbackUntil = seconds > 0 ? DateTime.UtcNow.AddSeconds(seconds) : DateTime.MinValue;
            Invalidate();
        }

        void SavePrefs() {
            if (previewMode) return;
            prefs.HasPos = true;
            prefs.X = Left;
            prefs.Y = Top;
            prefs.TopMost = TopMost;
            prefs.Tab = tab;
            prefs.Save(prefsPath);
        }

        void UpdateTrayIcon(string stateKey) {
            if (tray == null || baseAppBitmap == null) return;
            if (stateKey == lastTrayStateKey && trayIcon != null) return;
            try {
                Icon next = BuildTrayStatusIcon(baseAppBitmap, stateKey);
                Icon prev = trayIcon;
                trayIcon = next;
                tray.Icon = next;
                lastTrayStateKey = stateKey;
                if (prev != null) prev.Dispose();
            } catch (Exception) {
                if (tray.Icon == null && baseAppIcon != null) tray.Icon = baseAppIcon;
            }
        }

        bool IsFlashing(string tool) {
            DateTime until;
            if (!flashUntil.TryGetValue(tool, out until)) return false;
            return DateTime.UtcNow < until;
        }

        float FlashStrength(string tool) {
            DateTime until;
            if (!flashUntil.TryGetValue(tool, out until)) return 0f;
            double rem = (until - DateTime.UtcNow).TotalSeconds;
            if (rem <= 0.0) return 0f;
            float ratio = (float)Math.Min(1.0, rem / FlashSeconds);
            // Smooth cosine ease-out
            return (float)(0.5 - 0.5 * Math.Cos(ratio * Math.PI));
        }

        void StartWakeListener() {
            if (wakeEvent == null) return;
            var t = new Thread(delegate() {
                WaitHandle[] handles = new WaitHandle[] { wakeEvent, stopEvent };
                while (true) {
                    int idx = WaitHandle.WaitAny(handles);
                    if (idx == 1) break;
                    try {
                        if (!IsDisposed && IsHandleCreated) {
                            BeginInvoke(new MethodInvoker(OnWakeSignal));
                        }
                    } catch (Exception) {
                        break;
                    }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        void OnWakeSignal() {
            if (IsDisposed) return;
            Show();
            EnsureOnScreen();
            bool prevTop = TopMost;
            TopMost = true;
            BringToFront();
            TopMost = prevTop;
            if (usage != null) usage.Key = "";
            SyncAnimTimer();
            Poll();
            Invalidate();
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
                return BlendColor(isHover ? EdgeHover : EdgeIdle, Color.FromArgb(180, Green), fs * 0.72f);
            }
            if (current != null && current.Prompts.Count > 0) {
                return BlendColor(isHover ? EdgeHover : EdgeIdle, Gold, isHover ? 0.65f : 0.48f);
            }
            string agg = AggregateTrayState(current);
            if (agg == "working") {
                return BlendColor(isHover ? EdgeHover : EdgeIdle, Blue, isHover ? 0.55f : 0.36f);
            }
            return isHover ? EdgeHover : EdgeIdle;
        }

        void ApplyDarkHint() {
            if (!IsHandleCreated) return;
            try {
                int dark = 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            } catch (Exception) { }
            try {
                int pref = 2;
                int hr = DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int));
                if (hr == 0) {
                    dwmRounded = true;
                    Region old = Region;
                    Region = null;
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
                Color c = ComputeAccentBorderColor(isHover);
                int cr = ColorRef(c);
                DwmSetWindowAttribute(Handle, 34, ref cr, sizeof(int));
            } catch (Exception) { }
        }

        int Px(float dip) {
            return (int)Math.Round(dip * scale);
        }

        int LogicalWidth {
            get { return expanded ? ExpandedW : CompactW; }
        }

        float CurrentHeaderH {
            get { return expanded ? ExpandedHeaderH : HeaderH; }
        }

        void ComputeLayout() {
            hits.Clear();
            promptLayouts.Clear();
            if (!expanded) {
                layoutHeight = HeaderH;
                return;
            }
            float w = ExpandedW;
            hits.Add(new HitRegion { Rect = new RectangleF(w - 102f, 11f, 26f, 26f), Kind = HitRefresh });
            hits.Add(new HitRegion { Rect = new RectangleF(w - 71f, 11f, 26f, 26f), Kind = HitPin });
            hits.Add(new HitRegion { Rect = new RectangleF(0f, 0f, w, ExpandedHeaderH), Kind = HitToggle });

            if (tokenView) {
                hits.Add(new HitRegion { Rect = new RectangleF(14f, 56f, 94f, 26f), Kind = HitBack });
                hits.Add(new HitRegion { Rect = new RectangleF(w - 108f, 56f, 94f, 26f), Kind = HitDaily });
                if (!dailyView) {
                    float tw = (w - 28f) / 3f;
                    hits.Add(new HitRegion { Rect = new RectangleF(14f, 90f, tw, 28f), Kind = HitTab0 });
                    hits.Add(new HitRegion { Rect = new RectangleF(14f + tw, 90f, tw, 28f), Kind = HitTab1 });
                    hits.Add(new HitRegion { Rect = new RectangleF(14f + tw * 2f, 90f, tw, 28f), Kind = HitTab2 });
                }
                layoutHeight = TokenH;
                return;
            }

            // Two 46px structured agent cards
            hits.Add(new HitRegion { Rect = new RectangleF(14f, 58f, w - 28f, 46f), Kind = HitSelectTool, Tool = "AGY" });
            hits.Add(new HitRegion { Rect = new RectangleF(14f, 110f, w - 28f, 46f), Kind = HitSelectTool, Tool = "Codex" });

            float y = 164f;
            bool hasPrompts = false;
            if (current != null && current.Prompts.Count > 0) {
                string[] tools = new[] { "AGY", "Codex" };
                for (int t = 0; t < tools.Length; t++) {
                    PromptInfo pr;
                    if (!current.Prompts.TryGetValue(tools[t], out pr) || pr.Options.Count == 0) continue;
                    hasPrompts = true;
                    float cardH = 36f + pr.Options.Count * 30f + Math.Max(0, pr.Options.Count - 1) * 5f + 10f;
                    var pl = new PromptLayout {
                        Prompt = pr,
                        CardRect = new RectangleF(14f, y, w - 28f, cardH),
                        CancelRect = new RectangleF(w - 60f, y + 8f, 38f, 20f)
                    };
                    hits.Add(new HitRegion { Rect = pl.CancelRect, Kind = HitCancelPrompt, Tool = pr.Tool, Hash = pr.Hash });
                    float oy = y + 36f;
                    for (int i = 0; i < pr.Options.Count; i++) {
                        var rc = new RectangleF(22f, oy, w - 44f, 30f);
                        pl.OptionRects.Add(rc);
                        hits.Add(new HitRegion { Rect = rc, Kind = HitChoiceOption, Tool = pr.Tool, Hash = pr.Hash, Index = i });
                        oy += 35f;
                    }
                    promptLayouts.Add(pl);
                    y += cardH + 8f;
                }
            }

            // Inline reply bar (74px)
            replyCardRect = new RectangleF(14f, y, w - 28f, 74f);
            hits.Add(new HitRegion { Rect = new RectangleF(22f, y + 7f, 58f, 22f), Kind = HitSelectTool, Tool = "AGY" });
            hits.Add(new HitRegion { Rect = new RectangleF(85f, y + 7f, 66f, 22f), Kind = HitSelectTool, Tool = "Codex" });
            replyInputFrame = new RectangleF(22f, y + 34f, w - 108f, 32f);
            replyBoxRect = new RectangleF(31f, y + 41f, w - 126f, 18f);
            sendBtnRect = new RectangleF(w - 80f, y + 34f, 58f, 32f);
            hits.Add(new HitRegion { Rect = sendBtnRect, Kind = HitSendText });
            y += 74f + 10f;

            // Recent session events
            eventsDividerYBox = new RectangleF(14f, y + 0.5f, w - 28f, 1f);
            y += 6f;
            eventsHeaderY = y;
            y += 22f;
            eventsStartY = y;
            int maxRows = hasPrompts ? 3 : 5;
            int evCount = current == null ? 0 : current.Events.Count;
            visibleEventRows = Math.Min(evCount, maxRows);
            int rows = Math.Max(1, visibleEventRows);
            y += rows * 26f;

            // Bottom Token telemetry card (54px)
            tokenBarRect = new RectangleF(14f, y + 10f, w - 28f, 54f);
            hits.Add(new HitRegion { Rect = tokenBarRect, Kind = HitTokenLink });
            layoutHeight = (int)Math.Ceiling(y + 10f + 54f + 12f);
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
            ComputeLayout();
            ApplySize(false);
            LayoutControls();
            if (prefs.HasPos) {
                Location = new Point(prefs.X, prefs.Y);
                EnsureOnScreen();
            } else {
                ResetPosition();
            }
            ready = true;
            UpdateTooltip();
        }

        void ResetPosition() {
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int margin = Px(16);
            Location = new Point(
                Math.Max(wa.Left, wa.Right - Width - margin),
                Math.Max(wa.Top, wa.Bottom - Height - margin)
            );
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
                    scale = next;
                    ComputeLayout();
                    ApplySize(true);
                    LayoutControls();
                    Invalidate();
                    return;
                }
            }
            base.WndProc(ref m);
        }

        void ApplySize(bool keepAnchor) {
            int tw = Px(LogicalWidth);
            int th = Px(layoutHeight);
            if (Width == tw && Height == th) {
                if (!dwmRounded) UpdateRegion();
                return;
            }
            if (keepAnchor && ready) {
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                bool nearRight = (wa.Right - Right) <= (Left - wa.Left);
                bool nearBottom = (wa.Bottom - Bottom) <= (Top - wa.Top);
                int nx = nearRight ? (Right - tw) : Left;
                int ny = nearBottom ? (Bottom - th) : Top;
                nx = Math.Max(wa.Left, Math.Min(nx, wa.Right - tw));
                ny = Math.Max(wa.Top, Math.Min(ny, wa.Bottom - th));
                SetBounds(nx, ny, tw, th);
            } else {
                Size = new Size(tw, th);
            }
            if (!dwmRounded) UpdateRegion();
        }

        void UpdateRegion() {
            if (Width <= 0 || Height <= 0) return;
            float r = expanded ? Px(14) : (Height / 2f);
            using (var path = RoundPath(0, 0, Width, Height, r)) {
                Region old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        void ToggleExpanded() {
            expanded = !expanded;
            if (!expanded) {
                tokenView = false;
                armedKey = "";
            }
            ComputeLayout();
            ApplySize(true);
            LayoutControls();
            UpdateTooltip();
            Invalidate();
        }

        void SnapToEdge() {
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int snap = Px(24);
            int margin = Px(10);
            int x = Left;
            int y = Top;
            if (Math.Abs(x - wa.Left) <= snap) x = wa.Left + margin;
            else if (Math.Abs((x + Width) - wa.Right) <= snap) x = wa.Right - Width - margin;
            if (Math.Abs(y - wa.Top) <= snap) y = wa.Top + margin;
            else if (Math.Abs((y + Height) - wa.Bottom) <= snap) y = wa.Bottom - Height - margin;
            x = Math.Max(wa.Left, Math.Min(x, wa.Right - Width));
            y = Math.Max(wa.Top, Math.Min(y, wa.Bottom - Height));
            Location = new Point(x, y);
            SavePrefs();
        }

        int HitTestIndex(Point p) {
            if (!expanded) return -2;
            float x = p.X / scale;
            float y = p.Y / scale;
            for (int i = 0; i < hits.Count; i++) {
                if (hits[i].Rect.Contains(x, y)) return i;
            }
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            pointerDown = true;
            dragging = false;
            dragCursor = Control.MousePosition;
            dragStart = Location;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            int nextHot = HitTestIndex(e.Location);
            bool needPaint = false;
            if (!hovered) {
                hovered = true;
                ApplyDwmBorderColor(true);
                needPaint = true;
            }
            if (nextHot != hotIdx) {
                hotIdx = nextHot;
                needPaint = true;
            }
            if (!dragging) {
                Cursor want = (!expanded || nextHot >= 0) ? Cursors.Hand : Cursors.Default;
                if (Cursor != want) Cursor = want;
            }
            if (needPaint) Invalidate();
            if (!pointerDown) return;
            Point cur = Control.MousePosition;
            int dx = cur.X - dragCursor.X;
            int dy = cur.Y - dragCursor.Y;
            int threshold = Math.Max(4, Px(5));
            if (!dragging && (Math.Abs(dx) >= threshold || Math.Abs(dy) >= threshold)) {
                dragging = true;
                Cursor = Cursors.SizeAll;
            }
            if (dragging) Location = new Point(dragStart.X + dx, dragStart.Y + dy);
        }

        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || !pointerDown) return;
            bool wasDrag = dragging;
            pointerDown = false;
            dragging = false;
            Capture = false;
            if (wasDrag) {
                Cursor = (!expanded || HitTestIndex(e.Location) >= 0) ? Cursors.Hand : Cursors.Default;
                SnapToEdge();
                return;
            }
            if (!ClientRectangle.Contains(e.Location)) {
                Cursor = Cursors.Default;
                return;
            }
            int idx = HitTestIndex(e.Location);
            if (idx == -2) {
                ToggleExpanded();
                return;
            }
            if (idx < 0 || idx >= hits.Count) {
                Cursor = Cursors.Default;
                return;
            }
            HitRegion h = hits[idx];
            Cursor = Cursors.Hand;
            if (h.Kind == HitToggle) {
                ToggleExpanded();
            } else if (h.Kind == HitRefresh) {
                if (usage != null) usage.Key = "";
                Poll();
            } else if (h.Kind == HitPin) {
                TopMost = !TopMost;
                SavePrefs();
                UpdateTooltip();
                ApplyDwmBorderColor(hovered);
                Invalidate();
            } else if (h.Kind == HitTokenLink) {
                tokenView = true;
                ComputeLayout();
                ApplySize(true);
                LayoutControls();
                Invalidate();
            } else if (h.Kind == HitBack) {
                tokenView = false;
                ComputeLayout();
                ApplySize(true);
                LayoutControls();
                Invalidate();
            } else if (h.Kind == HitDaily) {
                dailyView = !dailyView;
                ComputeLayout();
                Invalidate();
            } else if (h.Kind == HitTab0 || h.Kind == HitTab1 || h.Kind == HitTab2) {
                tab = h.Kind - HitTab0;
                SavePrefs();
                Invalidate();
            } else if (h.Kind == HitSelectTool) {
                if (h.Tool == "AGY" || h.Tool == "Codex") {
                    replyTool = h.Tool;
                    UpdateCueBanner();
                    Invalidate();
                }
            } else if (h.Kind == HitChoiceOption) {
                HandleChoiceClick(h.Tool, h.Hash, h.Index);
            } else if (h.Kind == HitCancelPrompt) {
                SendActionAsync(BuildSendCancelJson(h.Tool, h.Hash), false);
            } else if (h.Kind == HitSendText) {
                SendReplyTextAsync();
            }
        }

        void HandleChoiceClick(string tool, string hash, int index) {
            if (current == null || sending || source == null) return;
            PromptInfo pr;
            if (!current.Prompts.TryGetValue(tool, out pr) || pr.Hash != hash) {
                SetFeedback("选项已更新，正在刷新", Gold, 3.0);
                Poll();
                return;
            }
            if (index < 0 || index >= pr.Options.Count) return;
            ChoiceOption opt = pr.Options[index];
            string key = tool + ":" + hash + ":" + index.ToString(Inv);
            if (pr.Risky && !(armedKey == key && DateTime.UtcNow < armedUntil)) {
                armedKey = key;
                armedUntil = DateTime.UtcNow.AddSeconds(5);
                SetFeedback("再次点击确认：" + opt.Label, Gold, 5.0);
                SyncAnimTimer();
                return;
            }
            armedKey = "";
            SendActionAsync(BuildSendChoiceJson(tool, hash, index), false);
        }

        void SendReplyTextAsync() {
            if (sending || replyBox == null) return;
            if (source == null) {
                SetFeedback("请先配置 source.conf", Gold, 3.0);
                return;
            }
            if (current == null) {
                SetFeedback("等待 WSL 启动", Gold, 2.5);
                return;
            }
            if (!(current.Panes.ContainsKey(replyTool) && current.Panes[replyTool])) {
                SetFeedback("请先在 WSL 打开 " + replyTool, Gold, 3.0);
                return;
            }
            string txt = replyBox.Text.Trim();
            if (txt.Length == 0) {
                SetFeedback("请输入内容", Gold, 2.5);
                return;
            }
            SendActionAsync(BuildSendTextJson(replyTool, txt), true);
        }

        async void SendActionAsync(string jsonPayload, bool clearInputOnOk) {
            if (sending || IsDisposed || source == null) return;
            Source activeSource = source;
            sending = true;
            SetFeedback("发送中…", Blue, 0);
            SyncAnimTimer();
            var clock = Stopwatch.StartNew();
            bool ok = false;
            string msg = "发送失败";
            try {
                string stdout = await Task.Run(delegate {
                    return SendToSource(activeSource, InvokeWsl, jsonPayload, clock);
                });
                ParseSendResult(stdout, out ok, out msg);
            } catch (Exception) {
                ok = false;
                msg = "WSL 通信失败";
            } finally {
                sending = false;
            }
            if (IsDisposed) return;
            armedKey = "";
            SetFeedback(msg, ok ? Green : Red, 4.0);
            if (ok && clearInputOnOk && replyBox != null) replyBox.Text = "";
            SyncAnimTimer();
            await Task.Delay(250);
            if (!IsDisposed) Poll();
        }

        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);
            if (!pointerDown && (hovered || hotIdx != -1)) {
                hovered = false;
                hotIdx = -1;
                ApplyDwmBorderColor(false);
                Invalidate();
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if (!Capture && pointerDown) {
                pointerDown = false;
                dragging = false;
                Cursor = Cursors.Default;
            }
        }

        protected override void OnKeyDown(KeyEventArgs e) {
            base.OnKeyDown(e);
            if (replyBox != null && replyBox.Focused) return;
            if (e.KeyCode == Keys.Escape && expanded) {
                if (tokenView) {
                    tokenView = false;
                    ComputeLayout();
                    ApplySize(true);
                    LayoutControls();
                    Invalidate();
                } else {
                    ToggleExpanded();
                }
                e.Handled = true;
            } else if (e.KeyCode == Keys.F5) {
                if (usage != null) usage.Key = "";
                Poll();
                e.Handled = true;
            }
        }

        void ResetSourceState() {
            current = null;
            usage = null;
            lastSeen.Clear();
            flashUntil.Clear();
            transitionsInitialized = false;
            armedKey = "";
            UpdateCueBanner();
            SyncAnimTimer();
        }

        async void Poll() {
            if (busy || IsDisposed) return;
            Source nextSource = Source.Load(sourcePath);
            if (nextSource == null) {
                source = null;
                ResetSourceState();
                connection = "未配置 source.conf";
                if (expanded && !tokenView) {
                    ComputeLayout();
                    ApplySize(true);
                    LayoutControls();
                }
                ApplyDwmBorderColor(hovered);
                UpdateTooltip();
                SyncAnimTimer();
                Invalidate();
                return;
            }
            if (!nextSource.Same(source)) {
                source = nextSource;
                ResetSourceState();
            }

            busy = true;
            SyncAnimTimer();
            var clock = Stopwatch.StartNew();
            Source activeSource = source;
            Usage prevUsage = usage;
            try {
                View v = await Task.Run(delegate {
                    return Query(activeSource, InvokeWsl, prevUsage, clock);
                });
                if (IsDisposed || !activeSource.Same(source)) return;
                if (v == null) {
                    current = null;
                    if (usage != null) usage.Key = "";
                    connection = "等待 WSL 启动";
                } else {
                    List<TransitionAlert> alerts = DetectTransitions(v, lastSeen, ref transitionsInitialized);
                    current = v;
                    bool curOpen = current.Panes.ContainsKey(replyTool) && current.Panes[replyTool];
                    string other = replyTool == "AGY" ? "Codex" : "AGY";
                    bool otherOpen = current.Panes.ContainsKey(other) && current.Panes[other];
                    if (!curOpen && otherOpen) {
                        replyTool = other;
                        UpdateCueBanner();
                    }
                    if (v.Tokens != null) {
                        usage = v.Tokens;
                        journal.Update(usage);
                    }
                    connection = clock.ElapsedMilliseconds > SlowMs ? "WSL 更新较慢" : "WSL 已监控";
                    for (int i = 0; i < alerts.Count; i++) {
                        flashUntil[alerts[i].Tool] = DateTime.UtcNow.AddSeconds(FlashSeconds);
                    }
                }
            } catch (Exception) {
                if (IsDisposed || !activeSource.Same(source)) return;
                current = null;
                if (usage != null) usage.Key = "";
                connection = "连接重试中";
            } finally {
                busy = false;
            }
            if (expanded && !tokenView) {
                ComputeLayout();
                ApplySize(true);
                LayoutControls();
            }
            ApplyDwmBorderColor(hovered);
            UpdateTooltip();
            SyncAnimTimer();
            Invalidate();
        }

        string CompactStatusText(string tool) {
            if (source == null) return "未配";
            if (current == null) return "离线";
            if (current.Prompts.ContainsKey(tool)) return "待选择";
            EventItem ev = LatestEvent(current, tool);
            if (ev != null) return ShortStates[ev.State];
            bool open = current.Panes.ContainsKey(tool) && current.Panes[tool];
            return open ? "空闲" : "按需";
        }

        Color CompactStatusColor(string tool) {
            if (source == null || current == null) return Subtle;
            if (current.Prompts.ContainsKey(tool)) return Gold;
            EventItem ev = LatestEvent(current, tool);
            if (ev != null) return StateColor(ev.State);
            bool open = current.Panes.ContainsKey(tool) && current.Panes[tool];
            return open ? Secondary : Subtle;
        }

        string ToolTipLine(string tool) {
            if (source == null) return tool + "：请先配置 source.conf";
            if (current == null) return tool + "：等待 WSL 连接";
            bool open = current.Panes.ContainsKey(tool) && current.Panes[tool];
            string panel = open ? "面板已打开" : "按需待启动";
            PromptInfo pr;
            if (current.Prompts.TryGetValue(tool, out pr)) {
                return tool + "：" + panel + " · 待选择 (" + pr.Options.Count + " 项)";
            }
            EventItem ev = LatestEvent(current, tool);
            if (ev == null) return tool + "：" + panel + " · 暂无会话";
            return tool + "：" + panel + " · " + States[ev.State] + " (" + LocalTime(ev.Epoch).ToString("HH:mm") + ")";
        }

        void UpdateTooltip() {
            string tokLine = "";
            if (usage != null && !usage.HubError) {
                tokLine = "\nToken 今日 " + ShortNum(usage.Days[0].Total) + " · 累计 " + ShortNum(usage.Days[7].Total);
            }
            string text = connection + (TopMost ? " · 已置顶" : "") + "\n"
                        + ToolTipLine("AGY") + "\n"
                        + ToolTipLine("Codex") + tokLine
                        + "\n左键展开 · 拖动吸附 · 右键菜单";
            if (tip.GetToolTip(this) != text) tip.SetToolTip(this, text);
            AccessibleName = BrandTitle + "，" + connection + "，" + ToolTipLine("AGY") + "，" + ToolTipLine("Codex");

            if (tray != null) {
                UpdateTrayIcon(AggregateTrayState(current));
                string shortTok = (usage != null && !usage.HubError) ? (" · 今日 " + ShortNum(usage.Days[0].Total)) : "";
                string traySummary = source == null
                    ? (BrandTitle + " · 未配置 source.conf")
                    : (BrandTitle + " · AGY " + CompactStatusText("AGY") + " / Codex " + CompactStatusText("Codex") + shortTok);
                tray.Text = SafeTrayText(traySummary);
            }
        }

        bool IsHotKind(int kind) {
            return hotIdx >= 0 && hotIdx < hits.Count && hits[hotIdx].Kind == kind;
        }

        bool IsHotRegion(int kind, string tool, int index) {
            if (hotIdx < 0 || hotIdx >= hits.Count) return false;
            HitRegion h = hits[hotIdx];
            return h.Kind == kind && h.Tool == tool && h.Index == index;
        }

        void DrawChevron(Graphics g, float cx, float cy, bool up, Color color) {
            using (var pen = new Pen(color, 1.55f)) {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                if (up) {
                    g.DrawLines(pen, new[] { new PointF(cx - 4f, cy + 2f), new PointF(cx, cy - 2f), new PointF(cx + 4f, cy + 2f) });
                } else {
                    g.DrawLines(pen, new[] { new PointF(cx - 4f, cy - 2f), new PointF(cx, cy + 2f), new PointF(cx + 4f, cy - 2f) });
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e) {
            Graphics g = e.Graphics;
            g.ScaleTransform(scale, scale);
            float w = ClientSize.Width / scale;
            float h = ClientSize.Height / scale;
            PaintSurface(g, w, h, dwmRounded, false);
        }

        internal void PaintSurface(Graphics g, float w, float h, bool flatOuter, bool drawPlaceholderText) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            float radius = expanded ? 14f : (h / 2f);
            Color topBg = (!expanded && hovered) ? Color.FromArgb(30, 36, 54) : BgTop;
            Color botBg = (!expanded && hovered) ? Color.FromArgb(18, 22, 34) : BgBottom;

            if (flatOuter) {
                using (var bg = new LinearGradientBrush(new RectangleF(0f, 0f, w, Math.Max(1f, h)), topBg, botBg, LinearGradientMode.Vertical)) {
                    g.FillRectangle(bg, 0f, 0f, w, h);
                }
                using (var pen = new Pen(InnerHighlight, 1f)) {
                    g.DrawLine(pen, 10f, 0.8f, w - 10f, 0.8f);
                }
            } else {
                Color bd = ComputeAccentBorderColor(hovered);
                FillGradientRound(g, 0.5f, 0.5f, w - 1f, h - 1f, radius, topBg, botBg, bd, true);
            }

            if (!expanded) {
                DrawCompact(g, w, h);
            } else {
                DrawExpandedHeader(g, w);
                if (tokenView) DrawTokenBody(g, w);
                else DrawStatusBody(g, w, drawPlaceholderText);
            }
        }

        void DrawCompact(Graphics g, float w, float h) {
            float cy = h / 2f;

            // Soft state-responsive ambient glows clipped softly inside pill
            bool agyPrompt = current != null && current.Prompts.ContainsKey("AGY");
            bool cdxPrompt = current != null && current.Prompts.ContainsKey("Codex");
            EventItem agyEv = LatestEvent(current, "AGY");
            EventItem cdxEv = LatestEvent(current, "Codex");
            string agyState = agyPrompt ? "pending" : (agyEv != null ? agyEv.State : null);
            string cdxState = cdxPrompt ? "pending" : (cdxEv != null ? cdxEv.State : null);
            if (agyState != null) DrawAmbientGlow(g, 105f, cy, 62f, 22f, Color.FromArgb(26, StateColor(agyState)));
            if (cdxState != null) DrawAmbientGlow(g, 240f, cy, 64f, 22f, Color.FromArgb(26, StateColor(cdxState)));

            // Brand emblem with subtle glow
            DrawAmbientGlow(g, 22f, cy, 18f, 18f, Color.FromArgb(30, PurpleDeep));
            DrawBrandLogo(g, 10f, cy - 12f, 24f);

            // AGY micro-pill
            DrawCompactAgentPill(g, 42f, 8f, 126f, 30f, "AGY", Purple, agyState,
                current != null && current.Panes.ContainsKey("AGY") && current.Panes["AGY"]);

            // Codex micro-pill
            DrawCompactAgentPill(g, 174f, 8f, 132f, 30f, "Codex", Blue, cdxState,
                current != null && current.Panes.ContainsKey("Codex") && current.Panes["Codex"]);

            // Expand chevron button
            if (hovered) FillRound(g, w - 32f, 11f, 24f, 24f, 7f, SurfaceHover, Color.FromArgb(70, EdgeHover));
            DrawChevron(g, w - 20f, cy, false, hovered ? Ink : Secondary);
        }

        void DrawCompactAgentPill(Graphics g, float x, float y, float w, float h, string tool, Color tint, string state, bool open) {
            float cy = y + h / 2f;
            float fs = FlashStrength(tool);
            Color baseBg = WellBg;
            Color edge = Color.FromArgb(38, 45, 64);
            if (state == "pending") {
                baseBg = Color.FromArgb(36, 30, 22);
                edge = Color.FromArgb(115, Gold);
            } else if (state == "working") {
                baseBg = Color.FromArgb(18, 28, 44);
                edge = Color.FromArgb(95, Blue);
            } else if (fs > 0.01f) {
                baseBg = BlendColor(WellBg, Color.FromArgb(18, 42, 34), fs);
                edge = BlendColor(edge, Color.FromArgb(145, Green), fs);
            } else if (state == "error" || state == "interrupted") {
                edge = Color.FromArgb(100, Red);
            }
            FillRound(g, x, y, w, h, h / 2f, baseBg, edge);

            DrawStatusGlyph(g, x + 13f, cy, 5.4f, state, open, current != null, animPhase);
            DrawText(g, tool, new RectangleF(x + 23f, y, tool == "AGY" ? 31f : 42f, h), 11.5f, tint, "Segoe UI Semibold", true, false, false);

            string stText = CompactStatusText(tool);
            Color stColor = CompactStatusColor(tool);
            float badgeW = stText.Length >= 3 ? 46f : 38f;
            float badgeX = x + w - badgeW - 5f;
            Color badgeBg = (state == "working" || state == "pending" || state == "reply" || state == "error" || state == "interrupted")
                ? Color.FromArgb(32, stColor)
                : Color.Transparent;
            DrawPill(g, badgeX, cy - 9.5f, badgeW, 19f, stText, stColor, badgeBg, Color.Empty, "Microsoft YaHei UI", 10.5f, true);
        }

        void DrawExpandedHeader(Graphics g, float w) {
            float hh = ExpandedHeaderH;
            float cy = hh / 2f;

            using (var hb = new LinearGradientBrush(new RectangleF(0f, 0f, w, hh), HeaderTop, HeaderBottom, LinearGradientMode.Vertical)) {
                g.FillRectangle(hb, 0f, 0f, w, hh);
            }
            DrawAmbientGlow(g, 28f, cy, 34f, 22f, Color.FromArgb(36, PurpleDeep));
            DrawAmbientGlow(g, w - 58f, cy, 42f, 22f, Color.FromArgb(18, BlueDeep));

            DrawBrandLogo(g, 14f, cy - 12f, 24f);
            DrawText(g, BrandTitle, new RectangleF(45f, 0f, 98f, hh), 12.8f, Ink, "Segoe UI Semibold", true, false, false);

            // Connection status pill
            Color connColor = source == null ? Subtle : (current != null ? Green : Gold);
            string connLabel = connection;
            if (connLabel == "未配置 source.conf") connLabel = "未配置";
            else if (connLabel == "等待 WSL 启动") connLabel = "等待 WSL";
            float pillW = 92f;
            float pillX = w - 102f - 7f - pillW;
            FillRound(g, pillX, cy - 11f, pillW, 22f, 11f, Color.FromArgb(24, connColor), Color.FromArgb(72, connColor));
            using (var dotB = new SolidBrush(connColor)) {
                g.FillEllipse(dotB, pillX + 9f, cy - 3f, 6f, 6f);
            }
            DrawText(g, connLabel, new RectangleF(pillX + 19f, cy - 11f, pillW - 25f, 22f), 10.5f, connColor, "Microsoft YaHei UI", true, false, true);

            // Refresh button
            bool hotRef = IsHotKind(HitRefresh);
            FillRound(g, w - 102f, 11f, 26f, 26f, 7f, hotRef ? SurfaceHover : Color.FromArgb(20, 255, 255, 255), hotRef ? EdgeHover : Color.Empty);
            float spinDeg = busy ? ((animPhase * 90f) % 360f) : 0f;
            DrawRefreshIcon(g, w - 89f, cy, 5.5f, hotRef ? Ink : (busy ? Blue : Secondary), spinDeg);

            // Pin button
            bool hotPin = IsHotKind(HitPin);
            Color pinBg = TopMost ? Color.FromArgb(30, Green) : (hotPin ? SurfaceHover : Color.FromArgb(20, 255, 255, 255));
            Color pinBd = TopMost ? Color.FromArgb(88, Green) : (hotPin ? EdgeHover : Color.Empty);
            FillRound(g, w - 71f, 11f, 26f, 26f, 7f, pinBg, pinBd);
            DrawPinIcon(g, w - 58f, cy, 5.8f, TopMost, TopMost ? Green : (hotPin ? Ink : Subtle));

            // Collapse chevron
            bool hotCol = hovered && IsHotKind(HitToggle);
            FillRound(g, w - 40f, 11f, 26f, 26f, 7f, hotCol ? SurfaceHover : Color.Empty, hotCol ? EdgeHover : Color.Empty);
            DrawChevron(g, w - 27f, cy, true, hotCol ? Ink : Secondary);

            // Luminous bottom divider
            using (var lp = new LinearGradientBrush(
                new PointF(0f, hh), new PointF(w, hh),
                Color.FromArgb(0, Divider), Color.FromArgb(0, Divider))) {
                var cb = new ColorBlend(3);
                cb.Colors = new[] { Color.FromArgb(0, Purple), Color.FromArgb(115, EdgeHover), Color.FromArgb(0, Blue) };
                cb.Positions = new[] { 0f, 0.5f, 1f };
                lp.InterpolationColors = cb;
                using (var p = new Pen(lp, 1f)) g.DrawLine(p, 12f, hh - 0.5f, w - 12f, hh - 0.5f);
            }
        }

        void DrawStatusBody(Graphics g, float w, bool drawPlaceholderText) {
            DrawAgentCard(g, 14f, 58f, w - 28f, 46f, "AGY", Purple, PurpleDeep);
            DrawAgentCard(g, 14f, 110f, w - 28f, 46f, "Codex", Blue, BlueDeep);

            for (int i = 0; i < promptLayouts.Count; i++) {
                DrawPromptCard(g, promptLayouts[i]);
            }

            DrawReplyBar(g, w, drawPlaceholderText);

            using (var p = new Pen(Divider, 1f)) g.DrawLine(p, eventsDividerYBox.X, eventsDividerYBox.Y, eventsDividerYBox.Right, eventsDividerYBox.Y);
            DrawText(g, "最近会话状态", new RectangleF(16f, eventsHeaderY, 150f, 20f), 11f, Secondary, true, false);
            if (visibleEventRows > 0) DrawText(g, "本地时间", new RectangleF(w - 86f, eventsHeaderY, 70f, 20f), 10.5f, Subtle, false, true);

            if (visibleEventRows == 0) {
                string msg = source == null ? "请复制 source.conf.example 为 source.conf" : (current == null ? "正在等待 WSL 连接…" : "暂无会话状态记录");
                DrawText(g, msg, new RectangleF(16f, eventsStartY, w - 32f, 26f), 11.5f, Subtle, false, false);
            } else {
                for (int i = 0; i < visibleEventRows; i++) {
                    DrawEventRow(g, 14f, eventsStartY + i * 26f, w - 28f, 26f, current.Events[i], (i % 2) == 1);
                }
            }

            DrawTokenSummaryCard(g);
        }

        void DrawAgentCard(Graphics g, float x, float y, float w, float h, string tool, Color tint, Color tintDeep) {
            float fs = FlashStrength(tool);
            bool hasPrompt = current != null && current.Prompts.ContainsKey(tool);
            bool selected = (replyTool == tool);
            bool hot = IsHotRegion(HitSelectTool, tool, 0);
            bool open = current != null && current.Panes.ContainsKey(tool) && current.Panes[tool];
            PromptInfo pr = null;
            if (current != null) current.Prompts.TryGetValue(tool, out pr);
            EventItem ev = LatestEvent(current, tool);
            string effState = pr != null ? "pending" : (ev != null ? ev.State : null);

            Color topC = hot ? CardHoverTop : CardTop;
            Color botC = hot ? CardHoverBot : CardBottom;
            Color bd = selected ? Color.FromArgb(115, tint) : (hot ? EdgeHover : Divider);
            if (hasPrompt) {
                topC = Color.FromArgb(40, 35, 29);
                bd = Color.FromArgb(150, Gold);
            } else if (fs > 0.01f) {
                topC = BlendColor(topC, Color.FromArgb(26, 48, 42), fs);
                bd = BlendColor(bd, Color.FromArgb(170, Green), fs);
            }
            FillGradientRound(g, x, y, w, h, 10f, topC, botC, bd, true);

            // Subtle left glow when active or flashing
            if (effState == "working" || effState == "pending" || fs > 0.01f) {
                Color glowC = fs > 0.01f ? Green : StateColor(effState);
                DrawAmbientGlow(g, x + 28f, y + h / 2f, 44f, 22f, Color.FromArgb(24, glowC));
            }

            // Left 3.5px rounded accent bar
            Color barColor = hasPrompt ? Gold : (fs > 0.01f ? Green : (open ? tint : OffDot));
            FillRound(g, x + 4.5f, y + 9f, 3.5f, h - 18f, 1.8f, barColor, Color.Empty);

            // 26x26 tinted squircle tool badge
            FillGradientRound(g, x + 13f, y + 10f, 26f, 26f, 7f, Color.FromArgb(46, tint), Color.FromArgb(22, tintDeep), Color.FromArgb(72, tint), false);
            if (tool == "AGY") DrawAgyIcon(g, x + 26f, y + 23f, 6.2f, tint);
            else DrawCodexIcon(g, x + 26f, y + 23f, 5.8f, tint);

            // Row 1: tool name + panel pill + right status pill
            DrawText(g, tool, new RectangleF(x + 47f, y + 5f, 46f, 20f), 12.5f, Ink, "Segoe UI Semibold", true, false, false);
            string pTag = current == null ? "未知" : (open ? "运行中" : "按需");
            Color pTagFg = open ? Green : Subtle;
            Color pTagBg = open ? Color.FromArgb(24, Green) : Color.FromArgb(24, Subtle);
            DrawPill(g, x + (tool == "AGY" ? 84f : 96f), y + 7f, 42f, 16f, pTag, pTagFg, pTagBg, Color.Empty, "Microsoft YaHei UI", 9.5f, false);

            // Right status pill
            float spW = 108f;
            float spX = x + w - spW - 9f;
            string spText;
            Color spColor;
            if (pr != null) {
                spText = "待选择 (" + pr.Options.Count + "项)";
                spColor = Gold;
            } else if (ev != null) {
                spText = ShortStates[ev.State];
                spColor = StateColor(ev.State);
            } else {
                spText = current == null ? "离线" : (open ? "空闲" : "未启动");
                spColor = Subtle;
            }
            FillRound(g, spX, y + 6f, spW, 20f, 10f, Color.FromArgb(28, spColor), Color.FromArgb(70, spColor));
            DrawStatusGlyph(g, spX + 12f, y + 16f, 4.9f, effState, open, current != null, animPhase);
            DrawText(g, spText, new RectangleF(spX + 21f, y + 6f, spW - 27f, 20f), 10.5f, spColor, "Microsoft YaHei UI", true, false, true);

            // Row 2: latest session meta + reply target badge
            string meta;
            if (current == null) meta = "等待 WSL 连接";
            else if (ev != null) meta = "#" + ev.Id + " · " + LocalTime(ev.Epoch).ToString("HH:mm") + " · " + States[ev.State];
            else meta = open ? "暂无会话状态记录" : "在 WSL 按 Enter 按需启动";
            DrawText(g, meta, new RectangleF(x + 47f, y + 25f, w - 122f, 16f), 10.2f, Secondary, "Microsoft YaHei UI", false, false, false);

            if (selected) {
                DrawPill(g, x + w - 63f, y + 27f, 54f, 14f, "回复目标", tint, Color.FromArgb(26, tint), Color.FromArgb(70, tint), "Microsoft YaHei UI", 9.0f, true);
            }
        }

        void DrawPromptCard(Graphics g, PromptLayout pl) {
            PromptInfo pr = pl.Prompt;
            Color accent = pr.Risky ? Red : Gold;
            Color tint = pr.Tool == "AGY" ? Purple : Blue;
            Color topC = pr.Risky ? Color.FromArgb(46, 26, 33) : Color.FromArgb(42, 35, 24);
            Color botC = Color.FromArgb(25, 29, 42);
            FillGradientRound(g, pl.CardRect.X, pl.CardRect.Y, pl.CardRect.Width, pl.CardRect.Height, 10f, topC, botC, Color.FromArgb(165, accent), true);

            float cy = pl.CardRect.Y + 18f;
            if (pr.Tool == "AGY") DrawAgyIcon(g, pl.CardRect.X + 16f, cy, 4.8f, tint);
            else DrawCodexIcon(g, pl.CardRect.X + 16f, cy, 4.5f, tint);

            float titleX = pl.CardRect.X + 26f;
            if (pr.Risky) {
                DrawPill(g, titleX, pl.CardRect.Y + 9f, 52f, 18f, "二次确认", Red, Color.FromArgb(42, Red), Color.FromArgb(130, Red), "Microsoft YaHei UI", 9.5f, true);
                titleX += 58f;
            }
            DrawText(g, pr.Title,
                     new RectangleF(titleX, pl.CardRect.Y + 6f, pl.CancelRect.X - titleX - 6f, 24f),
                     11.2f, pr.Risky ? Gold : Ink, true, false);

            bool hotCancel = IsHotRegion(HitCancelPrompt, pr.Tool, 0);
            FillRound(g, pl.CancelRect.X, pl.CancelRect.Y, pl.CancelRect.Width, pl.CancelRect.Height, 5f,
                      hotCancel ? SurfaceHover : WellBg, hotCancel ? EdgeHover : Divider);
            DrawText(g, "Esc", pl.CancelRect, 10f, hotCancel ? Ink : Subtle, "Consolas", false, false, true);

            for (int i = 0; i < pr.Options.Count; i++) {
                ChoiceOption opt = pr.Options[i];
                RectangleF rc = pl.OptionRects[i];
                string key = pr.Tool + ":" + pr.Hash + ":" + i.ToString(Inv);
                bool armed = (armedKey == key && DateTime.UtcNow < armedUntil);
                bool hot = IsHotRegion(HitChoiceOption, pr.Tool, i);
                bool isCur = (pr.Mode == "cursor" && i == pr.Cur);

                Color fillTop = armed ? Color.FromArgb(88, 38, 48) : (hot ? Color.FromArgb(42, 48, 68) : WellBg);
                Color fillBot = armed ? Color.FromArgb(62, 26, 34) : (hot ? Color.FromArgb(30, 36, 52) : Color.FromArgb(18, 22, 34));
                Color edge = armed ? Red : (hot ? accent : (isCur ? Color.FromArgb(130, accent) : Divider));
                FillGradientRound(g, rc.X, rc.Y, rc.Width, rc.Height, 7f, fillTop, fillBot, edge, false);

                Color badgeBg = armed ? Red : (isCur ? accent : Color.FromArgb(42, 50, 72));
                Color badgeFg = (armed || isCur) ? Color.FromArgb(18, 20, 28) : Secondary;
                FillRound(g, rc.X + 6f, rc.Y + 5f, 20f, 20f, 5f, badgeBg, Color.Empty);
                DrawText(g, opt.Key, new RectangleF(rc.X + 6f, rc.Y + 5f, 20f, 20f), 10.5f, badgeFg, "Consolas", true, false, true);

                string label = opt.Label;
                if (armed) {
                    int secLeft = Math.Max(1, (int)Math.Ceiling((armedUntil - DateTime.UtcNow).TotalSeconds));
                    label = "再次点击确认 (" + secLeft.ToString(Inv) + "s)：" + opt.Label;
                }
                Color textFg = armed ? Ink : (hot || isCur ? Ink : Secondary);
                DrawText(g, label, new RectangleF(rc.X + 34f, rc.Y, rc.Width - 42f, rc.Height), 11.2f, textFg, armed || isCur, false);
            }
        }

        void DrawReplyBar(Graphics g, float w, bool drawPlaceholderText) {
            FillGradientRound(g, replyCardRect.X, replyCardRect.Y, replyCardRect.Width, replyCardRect.Height, 10f, CardTop, CardBottom, Divider, true);

            string[] tools = new[] { "AGY", "Codex" };
            float[] px = new[] { 22f, 85f };
            float[] pw = new[] { 58f, 66f };
            for (int i = 0; i < 2; i++) {
                string t = tools[i];
                bool selected = (replyTool == t);
                Color tint = t == "AGY" ? Purple : Blue;
                Color fill = selected ? Color.FromArgb(44, tint) : WellBg;
                Color edge = selected ? Color.FromArgb(180, tint) : Divider;
                FillRound(g, px[i], replyCardRect.Y + 7f, pw[i], 22f, 11f, fill, edge);
                if (t == "AGY") DrawAgyIcon(g, px[i] + 12f, replyCardRect.Y + 18f, 4.0f, selected ? tint : Subtle);
                else DrawCodexIcon(g, px[i] + 12f, replyCardRect.Y + 18f, 3.7f, selected ? tint : Subtle);
                DrawText(g, t, new RectangleF(px[i] + 19f, replyCardRect.Y + 7f, pw[i] - 24f, 22f), 10.5f, selected ? Ink : Secondary, "Segoe UI Semibold", selected, false, true);
            }

            string hint = sendFeedback;
            Color hintColor = sendFeedbackColor;
            if (hint.Length == 0) {
                if (source == null) {
                    hint = "未配置 source.conf";
                    hintColor = Subtle;
                } else if (current != null) {
                    bool isOpen = current.Panes.ContainsKey(replyTool) && current.Panes[replyTool];
                    if (!isOpen) {
                        hint = replyTool + " 未打开";
                        hintColor = Subtle;
                    } else if (current.Prompts.ContainsKey(replyTool)) {
                        hint = "请先在上方选择";
                        hintColor = Gold;
                    } else {
                        string reason;
                        if (current.ReadyReason.TryGetValue(replyTool, out reason)) {
                            if (reason == "layer2") {
                                hint = "列表聚焦，请先进入对话";
                                hintColor = Gold;
                            } else if (reason == "welcome") {
                                hint = "等待登录/选择会话";
                                hintColor = Gold;
                            } else {
                                hint = "Enter 发送";
                                hintColor = Subtle;
                            }
                        }
                    }
                }
            }
            if (hint.Length > 0) {
                DrawText(g, hint, new RectangleF(156f, replyCardRect.Y + 7f, w - 178f, 22f), 10.2f, hintColor, false, true);
            }

            Color activeTint = replyTool == "AGY" ? Purple : Blue;
            Color activeDeep = replyTool == "AGY" ? PurpleDeep : BlueDeep;
            bool inputFocused = replyBox != null && replyBox.Focused;
            FillRound(g, replyInputFrame.X, replyInputFrame.Y, replyInputFrame.Width, replyInputFrame.Height, 8f,
                      WellBg, inputFocused ? activeTint : Divider);
            if (drawPlaceholderText) {
                DrawText(g, "输入给 " + replyTool + " 的简短回复，Enter 发送…",
                         replyBoxRect, 11.2f, Subtle, "Microsoft YaHei UI", false, false, false);
            }

            bool targetReady = (source != null && current != null && current.Panes.ContainsKey(replyTool) && current.Panes[replyTool]);
            bool hotSend = IsHotKind(HitSendText);
            Color sTop = sending ? Color.FromArgb(44, 52, 72) : (!targetReady ? Color.FromArgb(38, 45, 64) : (hotSend ? activeTint : Color.FromArgb(200, activeTint)));
            Color sBot = sending ? Color.FromArgb(32, 38, 56) : (!targetReady ? Color.FromArgb(28, 34, 50) : activeDeep);
            Color sText = targetReady && !sending ? Color.FromArgb(14, 18, 28) : Secondary;
            FillGradientRound(g, sendBtnRect.X, sendBtnRect.Y, sendBtnRect.Width, sendBtnRect.Height, 8f,
                              sTop, sBot, hotSend ? Ink : Color.FromArgb(60, activeTint), true);
            DrawText(g, sending ? "…" : "发送", sendBtnRect, 11.2f, sText, "Microsoft YaHei UI", true, false, true);
        }

        void DrawEventRow(Graphics g, float x, float y, float w, float h, EventItem item, bool alt) {
            if (alt) FillRound(g, x, y + 1f, w, h - 2f, 6f, Color.FromArgb(16, 255, 255, 255), Color.Empty);
            float cy = y + h / 2f;
            Color tint = item.Tool == "AGY" ? Purple : Blue;
            if (item.Tool == "AGY") DrawAgyIcon(g, x + 10f, cy, 4.4f, tint);
            else DrawCodexIcon(g, x + 10f, cy, 4.2f, tint);

            DrawText(g, item.Tool, new RectangleF(x + 20f, y, 42f, h), 11.2f, tint, "Segoe UI Semibold", true, false, false);
            DrawPill(g, x + 64f, cy - 8f, 64f, 16f, item.Id, Secondary, WellBg, Divider, "Consolas", 9.8f, false);
            DrawStatusGlyph(g, x + 144f, cy, 4.9f, item.State, true, true, animPhase);
            DrawText(g, ShortStates[item.State], new RectangleF(x + 156f, y, 118f, h), 11.2f, StateColor(item.State), true, false);
            DrawText(g, LocalTime(item.Epoch).ToString("HH:mm"), new RectangleF(x + w - 50f, y, 44f, h), 10.8f, Secondary, "Consolas", false, true, false);
        }

        void DrawTokenSummaryCard(Graphics g) {
            bool hot = IsHotKind(HitTokenLink);
            Color topC = hot ? CardHoverTop : CardTop;
            Color botC = hot ? CardHoverBot : CardBottom;
            Color bd = hot ? EdgeHover : Divider;
            FillGradientRound(g, tokenBarRect.X, tokenBarRect.Y, tokenBarRect.Width, tokenBarRect.Height, 10f, topC, botC, bd, true);
            DrawAmbientGlow(g, tokenBarRect.X + 26f, tokenBarRect.Y + 27f, 34f, 24f, Color.FromArgb(26, PurpleDeep));
            DrawAmbientGlow(g, tokenBarRect.Right - 46f, tokenBarRect.Y + 27f, 44f, 24f, Color.FromArgb(20, BlueDeep));

            DrawTokenBarsIcon(g, tokenBarRect.X + 10f, tokenBarRect.Y + 13f, 28f);

            string tokTitle = "Token 统计";
            string tokSub = source == null ? "配置 source.conf 后同步" : "等待同步";
            long av = 0L;
            long cv = 0L;
            if (usage != null && !usage.HubError) {
                tokTitle = "今日 " + ShortNum(usage.Days[0].Total) + "  ·  累计 " + ShortNum(usage.Days[7].Total);
                tokSub = "AGY " + ShortNum(usage.Days[7].A) + " · Codex " + ShortNum(usage.Days[7].C);
                av = usage.Days[7].A.HasValue ? usage.Days[7].A.Value : 0L;
                cv = usage.Days[7].C.HasValue ? usage.Days[7].C.Value : 0L;
            } else if (usage != null && usage.HubError) {
                tokSub = "账本暂不可读，将自动重试";
            }
            DrawText(g, tokTitle, new RectangleF(tokenBarRect.X + 46f, tokenBarRect.Y + 6f, tokenBarRect.Width - 118f, 18f), 11.8f, Ink, true, false);
            DrawText(g, tokSub, new RectangleF(tokenBarRect.X + 46f, tokenBarRect.Y + 24f, tokenBarRect.Width - 118f, 15f), 10.2f, Secondary, false, false);

            // Inline mini proportion bar
            DrawStackedHBar(g, tokenBarRect.X + 46f, tokenBarRect.Y + 42f, tokenBarRect.Width - 122f, 4f, av, cv);

            // Right pill button
            DrawPill(g, tokenBarRect.Right - 64f, tokenBarRect.Y + 16f, 54f, 22f, "明细 ›",
                     Blue, hot ? Color.FromArgb(46, Blue) : Color.FromArgb(24, Blue), Color.FromArgb(80, Blue),
                     "Microsoft YaHei UI", 10.5f, true);
        }

        static void DrawStackedHBar(Graphics g, float x, float y, float w, float h, long av, long cv) {
            float r = h / 2f;
            FillRound(g, x, y, w, h, r, Color.FromArgb(38, 44, 62), Color.Empty);
            long sum = av + cv;
            if (sum <= 0L) return;
            float gap = (av > 0 && cv > 0) ? 2f : 0f;
            float usable = Math.Max(0f, w - gap);
            float aw = av > 0 ? Math.Max(4f, (float)(usable * ((double)av / sum))) : 0f;
            if (aw > usable) aw = usable;
            if (av > 0) {
                FillGradientRound(g, x, y, aw, h, r, Purple, PurpleDeep, Color.Empty, false);
            }
            if (cv > 0) {
                float cx = x + (av > 0 ? aw + gap : 0f);
                float cw = Math.Max(0f, x + w - cx);
                if (cw >= 3f) FillGradientRound(g, cx, y, cw, h, r, Blue, BlueDeep, Color.Empty, false);
            }
        }

        void DrawTokenBody(Graphics g, float w) {
            bool hotBack = IsHotKind(HitBack);
            FillGradientRound(g, 14f, 56f, 94f, 26f, 8f, hotBack ? CardHoverTop : CardTop, hotBack ? CardHoverBot : CardBottom, hotBack ? EdgeHover : Divider, true);
            DrawText(g, "‹ 返回状态", new RectangleF(14f, 56f, 94f, 26f), 11f, Ink, "Microsoft YaHei UI", false, false, true);

            bool hotDaily = IsHotKind(HitDaily);
            FillGradientRound(g, w - 108f, 56f, 94f, 26f, 8f, hotDaily ? CardHoverTop : CardTop, hotDaily ? CardHoverBot : CardBottom, hotDaily ? Blue : Divider, true);
            if (!dailyView) {
                DrawCalendarIcon(g, w - 98f, 63f, 11f, Blue);
                DrawText(g, "每日明细", new RectangleF(w - 83f, 56f, 62f, 26f), 11f, Blue, "Microsoft YaHei UI", true, false, true);
            } else {
                DrawText(g, "趋势概览", new RectangleF(w - 108f, 56f, 94f, 26f), 11f, Blue, "Microsoft YaHei UI", true, false, true);
            }

            if (dailyView) {
                DrawDailyTable(g, w);
                return;
            }

            // Segmented tabs inside WellBg
            string[] tabLabels = new[] { "今日", "近 7 天", "累计" };
            float tw = (w - 28f) / 3f;
            FillRound(g, 14f, 90f, w - 28f, 28f, 9f, WellBg, Divider);
            for (int i = 0; i < 3; i++) {
                float tx = 14f + i * tw;
                bool active = (i == tab);
                if (active) {
                    FillGradientRound(g, tx + 2.5f, 92.5f, tw - 5f, 23f, 7f, CardHoverTop, CardBottom, EdgeHover, true);
                }
                DrawText(g, tabLabels[i], new RectangleF(tx, 90f, tw, 28f), 11.2f, active ? Ink : Secondary, "Microsoft YaHei UI", active, false, true);
            }

            Day d = usage != null ? usage.Period(tab) : new Day();

            // Hero KPI & dual breakdown card
            FillGradientRound(g, 14f, 126f, w - 28f, 136f, 10f, CardTop, CardBottom, Divider, true);
            DrawAmbientGlow(g, 76f, 152f, 72f, 34f, Color.FromArgb(24, PurpleDeep));
            DrawAmbientGlow(g, w - 82f, 156f, 76f, 34f, Color.FromArgb(22, BlueDeep));

            string syncLabel = (usage != null && !string.IsNullOrEmpty(usage.Sync)) ? (usage.Sync + " 同步") : "等待同步";
            DrawText(g, "账本合计", new RectangleF(24f, 133f, 80f, 16f), 10.8f, Secondary, false, false);
            DrawPill(g, w - 98f, 133f, 74f, 17f, syncLabel, Green, Color.FromArgb(22, Green), Color.FromArgb(62, Green), "Microsoft YaHei UI", 9.6f, false);

            DrawText(g, ShortNum(d.Total), new RectangleF(24f, 149f, 168f, 30f), 22f, Ink, "Segoe UI Semibold", true, false, false);
            DrawText(g, ExactNum(d.Total), new RectangleF(w - 160f, 155f, 136f, 20f), 11f, Subtle, "Consolas", false, true, false);

            long av = d.A.HasValue ? d.A.Value : 0L;
            long cv = d.C.HasValue ? d.C.Value : 0L;
            long sum = av + cv;
            DrawStackedHBar(g, 24f, 183f, w - 48f, 7f, av, cv);

            string pctLeft = sum > 0 ? ("AGY " + (int)Math.Round(100.0 * av / sum) + "%") : "AGY -";
            string pctRight = sum > 0 ? ("Codex " + (int)Math.Round(100.0 * cv / sum) + "%") : "Codex -";
            DrawText(g, pctLeft, new RectangleF(24f, 193f, 120f, 14f), 9.6f, Purple, "Segoe UI Semibold", true, false, false);
            DrawText(g, pctRight, new RectangleF(w - 144f, 193f, 120f, 14f), 9.6f, Blue, "Segoe UI Semibold", true, true, false);

            // Side-by-side breakdown wells (164x46 each)
            DrawBreakdownWell(g, 24f, 210f, 164f, 46f, "AGY", Purple, d.A, d.AIn, d.AOut, d.ACache);
            DrawBreakdownWell(g, 196f, 210f, 164f, 46f, "Codex", Blue, d.C, d.CIn, d.COut, d.CCache);

            // 7-day stacked bar chart card
            DrawSevenDayChartCard(g, 14f, 270f, w - 28f, 104f);
        }

        void DrawBreakdownWell(Graphics g, float x, float y, float w, float h, string tool, Color tint,
                               long? total, long? inp, long? outp, long? cache) {
            FillRound(g, x, y, w, h, 8f, WellBg, Divider);
            // 2px top color accent strip
            FillRound(g, x + 12f, y + 1f, w - 24f, 2.2f, 1.1f, tint, Color.Empty);
            if (tool == "AGY") DrawAgyIcon(g, x + 13f, y + 17f, 4.4f, tint);
            else DrawCodexIcon(g, x + 13f, y + 17f, 4.2f, tint);
            DrawText(g, tool, new RectangleF(x + 22f, y + 8f, 48f, 18f), 11f, tint, "Segoe UI Semibold", true, false, false);
            DrawText(g, ShortNum(total), new RectangleF(x + 70f, y + 8f, w - 79f, 18f), 11.8f, Ink, "Consolas", true, true, false);
            string sub = "入 " + ShortNum(inp) + " · 出 " + ShortNum(outp) + " · 缓 " + ShortNum(cache);
            DrawText(g, sub, new RectangleF(x + 9f, y + 27f, w - 18f, 15f), 9.4f, Subtle, "Microsoft YaHei UI", false, false, false);
        }

        void DrawSevenDayChartCard(Graphics g, float x, float y, float w, float h) {
            FillGradientRound(g, x, y, w, h, 10f, CardTop, CardBottom, Divider, true);
            DrawText(g, "近 7 日趋势", new RectangleF(x + 12f, y + 7f, 76f, 16f), 10.8f, Secondary, true, false);

            // Legend dots
            using (var pb = new SolidBrush(Purple)) g.FillEllipse(pb, x + 88f, y + 12f, 6f, 6f);
            DrawText(g, "AGY", new RectangleF(x + 97f, y + 7f, 32f, 16f), 9.6f, Subtle, "Segoe UI Semibold", false, false, false);
            using (var bb = new SolidBrush(Blue)) g.FillEllipse(bb, x + 128f, y + 12f, 6f, 6f);
            DrawText(g, "Codex", new RectangleF(x + 137f, y + 7f, 40f, 16f), 9.6f, Subtle, "Segoe UI Semibold", false, false, false);

            // Right badge: native Codex delta if present, else peak
            long peak = 0L;
            for (int i = 0; i < 7; i++) {
                long tv = 0L;
                if (usage != null) {
                    long? dt = usage.Days[i].Total;
                    if (dt.HasValue) tv = dt.Value;
                }
                if (tv > peak) peak = tv;
            }
            long? todayDelta = (usage != null && usage.Date != DateTime.MinValue) ? journal.TodayDelta(usage.Date) : null;
            string rightInfo = todayDelta.HasValue && todayDelta.Value > 0
                ? ("今日增量 +" + ShortNum(todayDelta.Value))
                : ("峰值 " + ShortNum(peak > 0 ? (long?)peak : null));
            DrawText(g, rightInfo, new RectangleF(x + w - 122f, y + 7f, 110f, 16f), 9.6f, todayDelta.HasValue && todayDelta.Value > 0 ? Green : Subtle, "Consolas", false, true, false);

            float chartX = x + 14f;
            float chartW = w - 28f;
            float chartTop = y + 29f;
            float chartBot = y + h - 22f;
            float chartH = chartBot - chartTop;

            // Subtle dashed mid & base gridlines
            using (var gp = new Pen(Color.FromArgb(46, EdgeHover), 1f)) {
                gp.DashStyle = DashStyle.Dash;
                g.DrawLine(gp, chartX, chartTop + chartH * 0.5f, chartX + chartW, chartTop + chartH * 0.5f);
            }
            using (var bp = new Pen(Divider, 1f)) {
                g.DrawLine(bp, chartX, chartBot, chartX + chartW, chartBot);
            }

            DateTime baseDate = (usage != null && usage.Date != DateTime.MinValue) ? usage.Date : DateTime.Now.Date;
            float slotW = chartW / 7f;
            float barW = Math.Min(26f, slotW - 14f);

            for (int col = 0; col < 7; col++) {
                int dayIdx = 6 - col; // oldest left -> today right
                bool isToday = (dayIdx == 0);
                float cx = chartX + col * slotW + slotW / 2f;
                float bx = cx - barW / 2f;

                if (isToday) {
                    FillRound(g, bx - 5f, chartTop - 2f, barW + 10f, chartH + 19f, 6f, Color.FromArgb(14, Blue), Color.Empty);
                }

                long av = 0L;
                long cv = 0L;
                if (usage != null) {
                    av = usage.Days[dayIdx].A.HasValue ? usage.Days[dayIdx].A.Value : 0L;
                    cv = usage.Days[dayIdx].C.HasValue ? usage.Days[dayIdx].C.Value : 0L;
                }
                long tot = av + cv;
                if (peak > 0 && tot > 0) {
                    float totalH = Math.Max(4f, (float)(chartH * ((double)tot / peak)));
                    float aH = av > 0 ? Math.Max(2f, totalH * ((float)av / tot)) : 0f;
                    float cH = cv > 0 ? Math.Max(2f, totalH - aH) : 0f;
                    float curY = chartBot;
                    if (cH > 0f) {
                        curY -= cH;
                        FillGradientRound(g, bx, curY, barW, cH, 3f, Blue, BlueDeep, Color.Empty, false);
                    }
                    if (aH > 0f) {
                        float gap = cH > 0f ? 2.0f : 0f;
                        curY -= aH;
                        float drawH = Math.Max(2f, aH - gap);
                        if (drawH > 2.0f) {
                            FillGradientRound(g, bx, curY, barW, drawH, 3f, Purple, PurpleDeep, Color.Empty, false);
                        } else {
                            FillRound(g, bx, curY, barW, drawH, 1.5f, Purple, Color.Empty);
                        }
                    }
                } else {
                    FillRound(g, bx, chartBot - 3f, barW, 3f, 1.5f, Color.FromArgb(40, EdgeIdle), Color.Empty);
                }

                string lbl = isToday ? "今日" : baseDate.AddDays(-dayIdx).ToString("MM/dd", Inv);
                DrawText(g, lbl, new RectangleF(cx - slotW / 2f, chartBot + 3f, slotW, 15f), 9.4f, isToday ? Ink : Subtle, isToday ? "Microsoft YaHei UI" : "Consolas", isToday, false, true);
            }
        }

        void DrawDailyTable(Graphics g, float w) {
            FillGradientRound(g, 14f, 90f, w - 28f, 284f, 10f, CardTop, CardBottom, Divider, true);
            DrawText(g, "日期", new RectangleF(26f, 98f, 54f, 20f), 10.6f, Subtle, true, false);
            DrawText(g, "AGY", new RectangleF(82f, 98f, 64f, 20f), 10.6f, Purple, true, true);
            DrawText(g, "Codex", new RectangleF(150f, 98f, 64f, 20f), 10.6f, Blue, true, true);
            DrawText(g, "WSL累计", new RectangleF(218f, 98f, 70f, 20f), 10.6f, Secondary, true, true);
            DrawText(g, "观测增量", new RectangleF(292f, 98f, 66f, 20f), 10.6f, Green, true, true);
            using (var p = new Pen(Divider, 1f)) g.DrawLine(p, 22f, 121.5f, w - 22f, 121.5f);

            var list = journal.Recent(8);
            if (list.Count == 0) {
                DrawText(g, "暂无每日记录", new RectangleF(26f, 134f, w - 52f, 24f), 12f, Secondary, false, false);
            } else {
                string todayKey = DateTime.Now.ToString("yyyy-MM-dd", Inv);
                for (int i = 0; i < list.Count; i++) {
                    float y = 126f + i * 27f;
                    string dk = list[i].Key;
                    JournalRow r = list[i].Value;
                    bool isToday = (dk == todayKey);
                    if (isToday) {
                        FillRound(g, 20f, y, w - 40f, 24f, 6f, Color.FromArgb(20, Green), Color.FromArgb(44, Green));
                        FillRound(g, 22f, y + 5f, 2.8f, 14f, 1.4f, Green, Color.Empty);
                    } else if ((i % 2) == 1) {
                        FillRound(g, 20f, y, w - 40f, 24f, 6f, Color.FromArgb(14, 255, 255, 255), Color.Empty);
                    }
                    string dLabel = isToday ? "今天" : dk.Substring(5).Replace('-', '/');
                    DrawText(g, dLabel, new RectangleF(29f, y, 50f, 24f), 10.8f, isToday ? Ink : Secondary, isToday, false);
                    DrawText(g, ShortNum(r.HubAgy), new RectangleF(82f, y, 64f, 24f), 10.8f, Ink, "Consolas", false, true, false);
                    DrawText(g, ShortNum(r.HubCodex), new RectangleF(150f, y, 64f, 24f), 10.8f, Ink, "Consolas", false, true, false);
                    DrawText(g, ShortNum(r.CodexSnap), new RectangleF(218f, y, 70f, 24f), 10.8f, Secondary, "Consolas", false, true, false);
                    string dStr = r.CodexDelta.HasValue ? ("+" + ShortNum(r.CodexDelta.Value)) : "-";
                    DrawText(g, dStr, new RectangleF(292f, y, 66f, 24f), 10.8f, Green, "Consolas", false, true, false);
                }
            }

            using (var p = new Pen(Divider, 1f)) g.DrawLine(p, 22f, 344.5f, w - 22f, 344.5f);
            long? nativeSnap = usage != null ? usage.Native : null;
            string foot = (usage != null && usage.SaveError)
                ? "记录未保存，将自动重试"
                : ("Codex 累计 " + ExactNum(nativeSnap) + " · 保存于 token-daily.tsv");
            DrawText(g, foot, new RectangleF(24f, 349f, w - 48f, 20f), 10.0f, usage != null && usage.SaveError ? Red : Subtle, false, false);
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

        internal void LoadSamplePreviewData(string mode) {
            source = Source.Config("distribution=Demo-WSL\nuser=demo\n");
            connection = "WSL 已监控";
            long nowEp = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            var v = new View();
            v.Panes["AGY"] = true;
            v.Panes["Codex"] = true;
            v.Events.Add(new EventItem { Tool = "AGY", Id = "a3f92c10", State = "working", Epoch = nowEp - 12 });
            v.Events.Add(new EventItem { Tool = "Codex", Id = "8be41d7a", State = "reply", Epoch = nowEp - 180 });
            v.Events.Add(new EventItem { Tool = "AGY", Id = "71c04e22", State = "reply", Epoch = nowEp - 960 });
            v.Ready["AGY"] = true; v.ReadyReason["AGY"] = "ok";
            v.Ready["Codex"] = true; v.ReadyReason["Codex"] = "ok";

            var u = new Usage {
                Date = DateTime.Now.Date,
                Sync = DateTime.Now.ToString("HH:mm"),
                Native = 1845200L,
                Key = "0123456789abcdef0123"
            };
            long[][] agyDays = new[] {
                new[] { 128000L, 42000L, 260000L },
                new[] { 94000L, 31000L, 180000L },
                new[] { 160000L, 54000L, 310000L },
                new[] { 72000L, 21000L, 110000L },
                new[] { 112000L, 39000L, 215000L },
                new[] { 48000L, 15000L, 84000L },
                new[] { 142000L, 46000L, 278000L }
            };
            long[][] cdxDays = new[] {
                new[] { 86000L, 29000L, 120000L },
                new[] { 118000L, 44000L, 195000L },
                new[] { 62000L, 22000L, 95000L },
                new[] { 98000L, 35000L, 160000L },
                new[] { 44000L, 16000L, 68000L },
                new[] { 78000L, 25000L, 112000L },
                new[] { 54000L, 19000L, 88000L }
            };
            long aInAll = 0, aOutAll = 0, aCacheAll = 0, cInAll = 0, cOutAll = 0, cCacheAll = 0;
            for (int i = 0; i < 7; i++) {
                u.Days[i].AIn = agyDays[i][0]; u.Days[i].AOut = agyDays[i][1]; u.Days[i].ACache = agyDays[i][2];
                u.Days[i].CIn = cdxDays[i][0]; u.Days[i].COut = cdxDays[i][1]; u.Days[i].CCache = cdxDays[i][2];
                aInAll += agyDays[i][0]; aOutAll += agyDays[i][1]; aCacheAll += agyDays[i][2];
                cInAll += cdxDays[i][0]; cOutAll += cdxDays[i][1]; cCacheAll += cdxDays[i][2];
            }
            u.Days[7].AIn = aInAll + 920000L; u.Days[7].AOut = aOutAll + 310000L; u.Days[7].ACache = aCacheAll + 1850000L;
            u.Days[7].CIn = cInAll + 680000L; u.Days[7].COut = cOutAll + 240000L; u.Days[7].CCache = cCacheAll + 1120000L;
            v.Tokens = u;
            usage = u;
            current = v;
            journal.Update(u);

            if (mode == "compact") {
                expanded = false; tokenView = false; dailyView = false;
                animPhase = 0.9f;
            } else if (mode == "prompt") {
                expanded = true; tokenView = false; dailyView = false;
                var pr = new PromptInfo {
                    Tool = "AGY",
                    Hash = "0123456789ab",
                    Mode = "cursor",
                    Risky = true,
                    Cur = 0,
                    Title = "Run command: git status && pytest"
                };
                pr.Options.Add(new ChoiceOption { Index = 0, Key = "1", Label = "Allow once" });
                pr.Options.Add(new ChoiceOption { Index = 1, Key = "2", Label = "Allow for session" });
                pr.Options.Add(new ChoiceOption { Index = 2, Key = "3", Label = "Deny" });
                v.Prompts["AGY"] = pr;
                armedKey = "AGY:0123456789ab:0";
                armedUntil = DateTime.UtcNow.AddSeconds(4);
                sendFeedback = "再次点击确认：Allow once";
                sendFeedbackColor = Gold;
            } else if (mode == "tokens") {
                expanded = true; tokenView = true; dailyView = false; tab = 1;
            } else if (mode == "daily") {
                expanded = true; tokenView = true; dailyView = true;
            }
        }
    }

    internal static void RenderPreviewSuite(string outDir) {
        Directory.CreateDirectory(outDir);
        string[] modes = new[] { "compact", "prompt", "tokens", "daily" };
        string[] names = new[] { "1-compact.png", "2-expanded-prompt.png", "3-token-overview.png", "4-token-daily.png" };
        for (int i = 0; i < modes.Length; i++) {
            using (var w = new Widget(null, true)) {
                w.LoadSamplePreviewData(modes[i]);
                using (Bitmap bmp = w.CapturePreviewBitmap(1.5f)) {
                    bmp.Save(Path.Combine(outDir, names[i]), ImageFormat.Png);
                }
            }
        }
    }

    internal static Icon TestLoadBaseIcon() {
        return LoadBaseAppIcon();
    }

    internal static Icon TestBuildTrayIcon(Bitmap baseBmp, string stateKey) {
        return BuildTrayStatusIcon(baseBmp, stateKey);
    }

    [STAThread]
    static int Main() {
        bool createdNew;
        using (var mutex = new Mutex(true, MutexName, out createdNew)) {
            if (!createdNew) {
                try {
                    using (var existingWake = EventWaitHandle.OpenExisting(WakeEventName)) {
                        existingWake.Set();
                    }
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
