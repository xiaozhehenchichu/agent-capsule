using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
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
    const int PollIntervalMs = 3000;

    static readonly Color Surface = Color.FromArgb(24, 27, 36);
    static readonly Color SurfaceHover = Color.FromArgb(32, 36, 48);
    static readonly Color CardBg = Color.FromArgb(35, 39, 51);
    static readonly Color CardHover = Color.FromArgb(44, 49, 64);
    static readonly Color EdgeIdle = Color.FromArgb(64, 71, 88);
    static readonly Color EdgeHover = Color.FromArgb(96, 105, 130);
    static readonly Color Divider = Color.FromArgb(49, 54, 68);
    static readonly Color Ink = Color.FromArgb(245, 247, 251);
    static readonly Color Secondary = Color.FromArgb(172, 181, 198);
    static readonly Color Subtle = Color.FromArgb(124, 133, 152);
    static readonly Color Blue = Color.FromArgb(118, 194, 255);
    static readonly Color Purple = Color.FromArgb(192, 172, 255);
    static readonly Color Green = Color.FromArgb(98, 224, 180);
    static readonly Color Gold = Color.FromArgb(252, 202, 112);
    static readonly Color Red = Color.FromArgb(250, 132, 144);
    static readonly Color OffDot = Color.FromArgb(80, 86, 102);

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
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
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
        var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(baseIconBmp, new Rectangle(0, 0, 32, 32));

            float cx = 24.5f;
            float cy = 24.5f;
            float r = 6.0f;
            using (var ring = new SolidBrush(Color.FromArgb(24, 28, 40))) {
                g.FillEllipse(ring, cx - r - 1.8f, cy - r - 1.8f, (r + 1.8f) * 2f, (r + 1.8f) * 2f);
            }
            if (stateKey == "working") {
                using (var b = new SolidBrush(Blue)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
                using (var core = new SolidBrush(Color.FromArgb(225, 245, 255))) {
                    g.FillEllipse(core, cx - 2.3f, cy - 2.3f, 4.6f, 4.6f);
                }
            } else if (stateKey == "pending") {
                using (var b = new SolidBrush(Gold)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
            } else if (stateKey == "reply") {
                using (var b = new SolidBrush(Green)) g.FillEllipse(b, cx - r, cy - r, r * 2f, r * 2f);
                using (var pen = new Pen(Color.FromArgb(18, 30, 26), 1.9f)) {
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
        if (d < 1f) {
            path.AddRectangle(new RectangleF(x, y, w, h));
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
        using (var path = RoundPath(x, y, w, h, r)) {
            if (!fill.IsEmpty) {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            }
            if (!border.IsEmpty) {
                using (var p = new Pen(border, 1f)) g.DrawPath(p, path);
            }
        }
    }

    static void DrawBrandLogo(Graphics g, float x, float y, float size) {
        float r = size * 0.24f;
        using (var path = RoundPath(x + 0.5f, y + 0.5f, size - 1f, size - 1f, r))
        using (var bg = new LinearGradientBrush(
            new RectangleF(x, y, size, size),
            Color.FromArgb(40, 48, 72),
            Color.FromArgb(21, 25, 37),
            LinearGradientMode.ForwardDiagonal))
        using (var border = new Pen(Color.FromArgb(92, 106, 146), Math.Max(0.9f, size * 0.045f))) {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }
        DrawAgyIcon(g, x + size * 0.31f, y + size * 0.48f, size * 0.20f, Purple);
        DrawCodexIcon(g, x + size * 0.65f, y + size * 0.48f, size * 0.16f, Blue);
        float dr = Math.Max(1.6f, size * 0.105f);
        float dx = x + size * 0.78f;
        float dy = y + size * 0.78f;
        using (var ring = new SolidBrush(Color.FromArgb(22, 26, 38))) {
            g.FillEllipse(ring, dx - dr - 0.8f, dy - dr - 0.8f, (dr + 0.8f) * 2f, (dr + 0.8f) * 2f);
        }
        using (var dot = new SolidBrush(Green)) {
            g.FillEllipse(dot, dx - dr, dy - dr, dr * 2f, dr * 2f);
        }
    }

    static void DrawAgyIcon(Graphics g, float cx, float cy, float r, Color color) {
        float k = r * 0.32f;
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
        float sw = Math.Max(1.35f, r * 0.36f);
        using (var pen = new Pen(color, sw)) {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            g.DrawLines(pen, new[] {
                new PointF(cx - r * 0.72f, cy - r * 0.68f),
                new PointF(cx + r * 0.08f, cy - r * 0.05f),
                new PointF(cx - r * 0.72f, cy + r * 0.58f)
            });
            g.DrawLine(pen, cx + r * 0.20f, cy + r * 0.72f, cx + r * 0.85f, cy + r * 0.72f);
        }
    }

    static void DrawStatusGlyph(Graphics g, float cx, float cy, float r, string state, bool panelOpen, bool connected) {
        if (!connected) {
            using (var b = new SolidBrush(OffDot)) g.FillEllipse(b, cx - r * 0.68f, cy - r * 0.68f, r * 1.36f, r * 1.36f);
            return;
        }
        if (string.IsNullOrEmpty(state)) {
            if (panelOpen) {
                using (var p = new Pen(Secondary, 1.5f)) g.DrawEllipse(p, cx - r * 0.68f, cy - r * 0.68f, r * 1.36f, r * 1.36f);
            } else {
                using (var b = new SolidBrush(OffDot)) g.FillEllipse(b, cx - r * 0.62f, cy - r * 0.62f, r * 1.24f, r * 1.24f);
            }
            return;
        }
        Color c = StateColor(state);
        if (state == "reply") {
            using (var halo = new SolidBrush(Color.FromArgb(46, c))) g.FillEllipse(halo, cx - r, cy - r, r * 2f, r * 2f);
            using (var ring = new Pen(Color.FromArgb(190, c), 1.0f)) g.DrawEllipse(ring, cx - r, cy - r, r * 2f, r * 2f);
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
            using (var halo = new SolidBrush(Color.FromArgb(44, c))) g.FillEllipse(halo, cx - r - 1.2f, cy - r - 1.2f, (r + 1.2f) * 2f, (r + 1.2f) * 2f);
            using (var arc = new Pen(c, 1.4f)) {
                arc.StartCap = LineCap.Round;
                arc.EndCap = LineCap.Round;
                g.DrawArc(arc, cx - r, cy - r, r * 2f, r * 2f, -55f, 235f);
            }
            using (var dot = new SolidBrush(c)) g.FillEllipse(dot, cx - r * 0.42f, cy - r * 0.42f, r * 0.84f, r * 0.84f);
        } else if (state == "pending") {
            using (var halo = new SolidBrush(Color.FromArgb(42, c))) g.FillEllipse(halo, cx - r, cy - r, r * 2f, r * 2f);
            using (var ring = new Pen(c, 1.25f)) g.DrawEllipse(ring, cx - r * 0.85f, cy - r * 0.85f, r * 1.7f, r * 1.7f);
            using (var hand = new Pen(c, 1.3f)) {
                hand.StartCap = LineCap.Round;
                hand.EndCap = LineCap.Round;
                g.DrawLine(hand, cx, cy - r * 0.42f, cx, cy + r * 0.04f);
                g.DrawLine(hand, cx, cy + r * 0.04f, cx + r * 0.36f, cy + r * 0.24f);
            }
        } else if (state == "error") {
            using (var halo = new SolidBrush(Color.FromArgb(44, c))) g.FillEllipse(halo, cx - r, cy - r, r * 2f, r * 2f);
            using (var ring = new Pen(Color.FromArgb(200, c), 1.0f)) g.DrawEllipse(ring, cx - r, cy - r, r * 2f, r * 2f);
            using (var pen = new Pen(c, 1.6f)) {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, cx, cy - r * 0.48f, cx, cy + r * 0.12f);
            }
            using (var dot = new SolidBrush(c)) g.FillEllipse(dot, cx - 1.0f, cy + r * 0.30f, 2.0f, 2.0f);
        } else if (state == "interrupted") {
            using (var halo = new SolidBrush(Color.FromArgb(44, c))) g.FillEllipse(halo, cx - r, cy - r, r * 2f, r * 2f);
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
        FillRound(g, x, y, size, size, 6f, Color.FromArgb(46, 52, 69), Divider);
        float bw = 3.2f;
        float gap = 2.6f;
        float startX = x + (size - (bw * 3f + gap * 2f)) / 2f;
        float baseY = y + size - 5.5f;
        float h1 = size * 0.32f;
        float h2 = size * 0.52f;
        float h3 = size * 0.40f;
        FillRound(g, startX, baseY - h1, bw, h1, 1.4f, Purple, Color.Empty);
        FillRound(g, startX + bw + gap, baseY - h2, bw, h2, 1.4f, Blue, Color.Empty);
        FillRound(g, startX + (bw + gap) * 2f, baseY - h3, bw, h3, 1.4f, Green, Color.Empty);
    }

    static void DrawRefreshIcon(Graphics g, float cx, float cy, float r, Color color) {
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
        public override Color CheckBackground { get { return CardBg; } }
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
        const int CompactW = 312;
        const int HeaderH = 42;
        const int ExpandedW = 356;
        const int TokenH = 312;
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
        bool pointerDown;
        bool dragging;
        Point dragCursor;
        Point dragStart;

        public Widget(EventWaitHandle wake) {
            wakeEvent = wake;
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            sourcePath = Path.Combine(exeDir, "source.conf");
            journal = new Journal(Path.Combine(exeDir, "token-daily.tsv"));
            prefsPath = Path.Combine(exeDir, "capsule-prefs.ini");
            prefs = Prefs.Load(prefsPath);
            tab = prefs.Tab;

            baseAppIcon = LoadBaseAppIcon();
            baseAppBitmap = baseAppIcon.ToBitmap();

            Text = "AgentCapsule";
            Icon = baseAppIcon;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = prefs.TopMost;
            BackColor = Surface;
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
                BackColor = Surface,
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

            tokenItem = new ToolStripMenuItem("Token 记录");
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
                Invalidate();
            };

            hideItem = new ToolStripMenuItem("隐藏到托盘");
            hideItem.Click += delegate {
                if (Visible) {
                    Hide();
                } else {
                    Show();
                    EnsureOnScreen();
                    BringToFront();
                }
            };

            resetPosItem = new ToolStripMenuItem("重置位置");
            resetPosItem.Click += delegate {
                Show();
                ResetPosition();
                SavePrefs();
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

            tray = new NotifyIcon {
                Visible = true,
                ContextMenuStrip = menu,
                Text = SafeTrayText("AgentCapsule · 未配置 source.conf")
            };
            UpdateTrayIcon("offline");
            tray.MouseClick += delegate(object sender, MouseEventArgs me) {
                if (me.Button != MouseButtons.Left) return;
                if (!Visible) {
                    Show();
                    EnsureOnScreen();
                    BringToFront();
                    Activate();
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
                Invalidate();
            };

            pollTimer = new System.Windows.Forms.Timer { Interval = PollIntervalMs };
            pollTimer.Tick += delegate {
                ExpireTransientUi();
                Poll();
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
                if (powerHandler != null) SystemEvents.PowerModeChanged -= powerHandler;
                if (displayHandler != null) SystemEvents.DisplaySettingsChanged -= displayHandler;
                if (tray != null) {
                    tray.Visible = false;
                    tray.Dispose();
                }
                if (trayIcon != null) trayIcon.Dispose();
                if (baseAppBitmap != null) baseAppBitmap.Dispose();
                if (baseAppIcon != null) baseAppIcon.Dispose();
                if (replyFont != null) replyFont.Dispose();
                pollTimer.Dispose();
                tip.Dispose();
                menu.Dispose();
                menuFont.Dispose();
                stopEvent.Dispose();
            };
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
            if (dirty) Invalidate();
        }

        void SetFeedback(string msg, Color color, double seconds) {
            sendFeedback = msg;
            sendFeedbackColor = color;
            feedbackUntil = seconds > 0 ? DateTime.UtcNow.AddSeconds(seconds) : DateTime.MinValue;
            Invalidate();
        }

        void SavePrefs() {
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
                Color c = isHover ? EdgeHover : EdgeIdle;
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

        void ComputeLayout() {
            hits.Clear();
            promptLayouts.Clear();
            if (!expanded) {
                layoutHeight = HeaderH;
                return;
            }
            float w = ExpandedW;
            hits.Add(new HitRegion { Rect = new RectangleF(w - 82f, 9f, 24f, 24f), Kind = HitRefresh });
            hits.Add(new HitRegion { Rect = new RectangleF(w - 55f, 9f, 24f, 24f), Kind = HitPin });
            hits.Add(new HitRegion { Rect = new RectangleF(0f, 0f, w, HeaderH), Kind = HitToggle });

            if (tokenView) {
                hits.Add(new HitRegion { Rect = new RectangleF(12f, 48f, 96f, 24f), Kind = HitBack });
                hits.Add(new HitRegion { Rect = new RectangleF(w - 102f, 48f, 90f, 24f), Kind = HitDaily });
                if (!dailyView) {
                    float tw = (w - 24f) / 3f;
                    hits.Add(new HitRegion { Rect = new RectangleF(12f, 78f, tw, 24f), Kind = HitTab0 });
                    hits.Add(new HitRegion { Rect = new RectangleF(12f + tw, 78f, tw, 24f), Kind = HitTab1 });
                    hits.Add(new HitRegion { Rect = new RectangleF(12f + tw * 2f, 78f, tw, 24f), Kind = HitTab2 });
                }
                layoutHeight = TokenH;
                return;
            }

            hits.Add(new HitRegion { Rect = new RectangleF(12f, 50f, w - 24f, 28f), Kind = HitSelectTool, Tool = "AGY" });
            hits.Add(new HitRegion { Rect = new RectangleF(12f, 82f, w - 24f, 28f), Kind = HitSelectTool, Tool = "Codex" });

            float y = 116f;
            bool hasPrompts = false;
            if (current != null && current.Prompts.Count > 0) {
                string[] tools = new[] { "AGY", "Codex" };
                for (int t = 0; t < tools.Length; t++) {
                    PromptInfo pr;
                    if (!current.Prompts.TryGetValue(tools[t], out pr) || pr.Options.Count == 0) continue;
                    hasPrompts = true;
                    float cardH = 32f + pr.Options.Count * 28f + Math.Max(0, pr.Options.Count - 1) * 4f + 8f;
                    var pl = new PromptLayout {
                        Prompt = pr,
                        CardRect = new RectangleF(12f, y, w - 24f, cardH),
                        CancelRect = new RectangleF(w - 54f, y + 7f, 36f, 18f)
                    };
                    hits.Add(new HitRegion { Rect = pl.CancelRect, Kind = HitCancelPrompt, Tool = pr.Tool, Hash = pr.Hash });
                    float oy = y + 32f;
                    for (int i = 0; i < pr.Options.Count; i++) {
                        var rc = new RectangleF(20f, oy, w - 40f, 28f);
                        pl.OptionRects.Add(rc);
                        hits.Add(new HitRegion { Rect = rc, Kind = HitChoiceOption, Tool = pr.Tool, Hash = pr.Hash, Index = i });
                        oy += 32f;
                    }
                    promptLayouts.Add(pl);
                    y += cardH + 8f;
                }
            }

            replyCardRect = new RectangleF(12f, y, w - 24f, 68f);
            hits.Add(new HitRegion { Rect = new RectangleF(20f, y + 6f, 48f, 20f), Kind = HitSelectTool, Tool = "AGY" });
            hits.Add(new HitRegion { Rect = new RectangleF(72f, y + 6f, 56f, 20f), Kind = HitSelectTool, Tool = "Codex" });
            replyInputFrame = new RectangleF(20f, y + 30f, w - 92f, 30f);
            replyBoxRect = new RectangleF(27f, y + 37f, w - 106f, 18f);
            sendBtnRect = new RectangleF(w - 66f, y + 30f, 46f, 30f);
            hits.Add(new HitRegion { Rect = sendBtnRect, Kind = HitSendText });
            y += 68f + 8f;

            eventsDividerYBox = new RectangleF(12f, y + 0.5f, w - 24f, 1f);
            y += 4f;
            eventsHeaderY = y;
            y += 24f;
            eventsStartY = y;
            int maxRows = hasPrompts ? 4 : 6;
            int evCount = current == null ? 0 : current.Events.Count;
            visibleEventRows = Math.Min(evCount, maxRows);
            int rows = Math.Max(1, visibleEventRows);
            y += rows * 26f;

            tokenBarRect = new RectangleF(12f, y + 8f, w - 24f, 44f);
            hits.Add(new HitRegion { Rect = tokenBarRect, Kind = HitTokenLink });
            layoutHeight = (int)Math.Ceiling(y + 8f + 44f + 10f);
        }

        void LayoutControls() {
            if (replyBox == null) return;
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
                UpdateTooltip();
                Invalidate();
                return;
            }
            if (!nextSource.Same(source)) {
                source = nextSource;
                ResetSourceState();
            }

            busy = true;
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
                        flashUntil[alerts[i].Tool] = DateTime.UtcNow.AddSeconds(6);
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
            UpdateTooltip();
            Invalidate();
        }

        string CompactStatusText(string tool) {
            if (source == null) return "未配";
            if (current == null) return "离线";
            if (current.Prompts.ContainsKey(tool)) return "待选择";
            EventItem ev = LatestEvent(current, tool);
            if (ev != null) return ShortStates[ev.State];
            bool open = current.Panes.ContainsKey(tool) && current.Panes[tool];
            return open ? "空闲" : "未开";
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
            string panel = open ? "面板已打开" : "面板未打开";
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
            AccessibleName = "AgentCapsule，" + connection + "，" + ToolTipLine("AGY") + "，" + ToolTipLine("Codex");

            if (tray != null) {
                UpdateTrayIcon(AggregateTrayState(current));
                string shortTok = (usage != null && !usage.HubError) ? (" · 今日 " + ShortNum(usage.Days[0].Total)) : "";
                string traySummary = source == null
                    ? "AgentCapsule · 未配置 source.conf"
                    : ("AgentCapsule · AGY " + CompactStatusText("AGY") + " / Codex " + CompactStatusText("Codex") + shortTok);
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
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            float w = ClientSize.Width / scale;
            float h = ClientSize.Height / scale;
            Color bg = (!expanded && hovered) ? SurfaceHover : Surface;
            if (dwmRounded) {
                using (var b = new SolidBrush(bg)) g.FillRectangle(b, 0f, 0f, w, h);
            } else {
                float radius = expanded ? 14f : (h / 2f);
                Color bd = hovered ? EdgeHover : EdgeIdle;
                FillRound(g, 0.5f, 0.5f, w - 1f, h - 1f, radius, bg, bd);
            }

            if (!expanded) {
                DrawCompact(g, w);
            } else {
                DrawExpandedHeader(g, w);
                using (var p = new Pen(Divider, 1f)) g.DrawLine(p, 12f, HeaderH + 0.5f, w - 12f, HeaderH + 0.5f);
                if (tokenView) DrawTokenBody(g, w);
                else DrawStatusBody(g, w);
            }
        }

        void DrawCompact(Graphics g, float w) {
            float cy = HeaderH / 2f;
            DrawBrandLogo(g, 10f, cy - 9f, 18f);
            using (var p = new Pen(Divider, 1f)) g.DrawLine(p, 34f, 13f, 34f, HeaderH - 13f);

            bool agyOpen = current != null && current.Panes.ContainsKey("AGY") && current.Panes["AGY"];
            bool agyPrompt = current != null && current.Prompts.ContainsKey("AGY");
            EventItem agyEv = LatestEvent(current, "AGY");
            DrawStatusGlyph(g, 46f, cy, 6.2f, agyPrompt ? "pending" : (agyEv != null ? agyEv.State : null), agyOpen, current != null);
            DrawText(g, "AGY", new RectangleF(57f, 0f, 32f, HeaderH), 12f, Purple, "Segoe UI Semibold", false, false, false);
            DrawText(g, CompactStatusText("AGY"), new RectangleF(89f, 0f, 52f, HeaderH), 12f, CompactStatusColor("AGY"), true, false);

            using (var p = new Pen(Divider, 1f)) g.DrawLine(p, 148f, 12f, 148f, HeaderH - 12f);

            bool cdxOpen = current != null && current.Panes.ContainsKey("Codex") && current.Panes["Codex"];
            bool cdxPrompt = current != null && current.Prompts.ContainsKey("Codex");
            EventItem cdxEv = LatestEvent(current, "Codex");
            DrawStatusGlyph(g, 161f, cy, 6.2f, cdxPrompt ? "pending" : (cdxEv != null ? cdxEv.State : null), cdxOpen, current != null);
            DrawText(g, "Codex", new RectangleF(172f, 0f, 44f, HeaderH), 12f, Blue, "Segoe UI Semibold", false, false, false);
            DrawText(g, CompactStatusText("Codex"), new RectangleF(216f, 0f, 56f, HeaderH), 12f, CompactStatusColor("Codex"), true, false);

            DrawChevron(g, w - 20f, cy, false, hovered ? Ink : Secondary);
        }

        void DrawExpandedHeader(Graphics g, float w) {
            float cy = HeaderH / 2f;
            DrawBrandLogo(g, 12f, cy - 9f, 18f);

            bool agyOpen = current != null && current.Panes.ContainsKey("AGY") && current.Panes["AGY"];
            bool agyPrompt = current != null && current.Prompts.ContainsKey("AGY");
            EventItem agyEv = LatestEvent(current, "AGY");
            DrawStatusGlyph(g, 44f, cy, 5.6f, agyPrompt ? "pending" : (agyEv != null ? agyEv.State : null), agyOpen, current != null);
            DrawText(g, "AGY", new RectangleF(54f, 0f, 34f, HeaderH), 12f, Purple, "Segoe UI Semibold", false, false, false);

            using (var p = new Pen(Divider, 1f)) g.DrawLine(p, 91f, 13f, 91f, HeaderH - 13f);

            bool cdxOpen = current != null && current.Panes.ContainsKey("Codex") && current.Panes["Codex"];
            bool cdxPrompt = current != null && current.Prompts.ContainsKey("Codex");
            EventItem cdxEv = LatestEvent(current, "Codex");
            DrawStatusGlyph(g, 103f, cy, 5.6f, cdxPrompt ? "pending" : (cdxEv != null ? cdxEv.State : null), cdxOpen, current != null);
            DrawText(g, "Codex", new RectangleF(113f, 0f, 42f, HeaderH), 12f, Blue, "Segoe UI Semibold", false, false, false);

            Color connColor = current != null ? Green : Gold;
            DrawText(g, connection, new RectangleF(154f, 0f, 114f, HeaderH), 11f, connColor, false, true);

            if (IsHotKind(HitRefresh)) FillRound(g, w - 82f, 9f, 24f, 24f, 6f, CardHover, Color.Empty);
            DrawRefreshIcon(g, w - 70f, cy, 5.4f, IsHotKind(HitRefresh) ? Ink : (busy ? Blue : Secondary));

            if (IsHotKind(HitPin)) FillRound(g, w - 55f, 9f, 24f, 24f, 6f, CardHover, Color.Empty);
            DrawPinIcon(g, w - 43f, cy, 5.8f, TopMost, TopMost ? Green : (IsHotKind(HitPin) ? Ink : Subtle));

            DrawChevron(g, w - 17f, cy, true, (hovered && IsHotKind(HitToggle)) ? Ink : Secondary);
        }

        void DrawStatusBody(Graphics g, float w) {
            DrawSummaryCard(g, 12f, 50f, w - 24f, 28f, "AGY", Purple);
            DrawSummaryCard(g, 12f, 82f, w - 24f, 28f, "Codex", Blue);

            for (int i = 0; i < promptLayouts.Count; i++) {
                DrawPromptCard(g, promptLayouts[i]);
            }

            DrawReplyBar(g, w);

            using (var p = new Pen(Divider, 1f)) g.DrawLine(p, eventsDividerYBox.X, eventsDividerYBox.Y, eventsDividerYBox.Right, eventsDividerYBox.Y);
            DrawText(g, "最近会话状态", new RectangleF(14f, eventsHeaderY, 150f, 22f), 11.5f, Secondary, true, false);
            if (visibleEventRows > 0) DrawText(g, "本地时间", new RectangleF(w - 84f, eventsHeaderY, 70f, 22f), 11f, Subtle, false, true);

            if (visibleEventRows == 0) {
                string msg = source == null ? "请复制 source.conf.example 为 source.conf" : (current == null ? "正在等待 WSL 连接…" : "暂无会话状态记录");
                DrawText(g, msg, new RectangleF(14f, eventsStartY, w - 28f, 26f), 12f, Secondary, false, false);
            } else {
                for (int i = 0; i < visibleEventRows; i++) {
                    DrawEventRow(g, 14f, eventsStartY + i * 26f, w - 28f, 26f, current.Events[i]);
                }
            }

            Color barFill = IsHotKind(HitTokenLink) ? CardHover : CardBg;
            Color barEdge = IsHotKind(HitTokenLink) ? EdgeHover : Divider;
            FillRound(g, tokenBarRect.X, tokenBarRect.Y, tokenBarRect.Width, tokenBarRect.Height, 8f, barFill, barEdge);
            DrawTokenBarsIcon(g, tokenBarRect.X + 9f, tokenBarRect.Y + 10f, 24f);

            string tokTitle = "Token 统计";
            string tokSub = source == null ? "配置 source.conf 后同步" : "等待同步";
            if (usage != null && !usage.HubError) {
                tokTitle = "今日 " + ShortNum(usage.Days[0].Total) + "  ·  累计 " + ShortNum(usage.Days[7].Total);
                tokSub = "AGY " + ShortNum(usage.Days[7].A) + " / Codex " + ShortNum(usage.Days[7].C);
            } else if (usage != null && usage.HubError) {
                tokSub = "账本暂不可读，将自动重试";
            }
            DrawText(g, tokTitle, new RectangleF(tokenBarRect.X + 41f, tokenBarRect.Y + 4f, tokenBarRect.Width - 102f, 18f), 12f, Ink, true, false);
            DrawText(g, tokSub, new RectangleF(tokenBarRect.X + 41f, tokenBarRect.Y + 23f, tokenBarRect.Width - 102f, 16f), 10.5f, Secondary, false, false);
            DrawText(g, "明细 →", new RectangleF(tokenBarRect.Right - 66f, tokenBarRect.Y, 56f, 44f), 11.5f, Blue, true, true);
        }

        void DrawPromptCard(Graphics g, PromptLayout pl) {
            PromptInfo pr = pl.Prompt;
            Color accent = pr.Risky ? Red : Gold;
            Color tint = pr.Tool == "AGY" ? Purple : Blue;
            FillRound(g, pl.CardRect.X, pl.CardRect.Y, pl.CardRect.Width, pl.CardRect.Height, 8f, CardBg, Color.FromArgb(145, accent));

            float cy = pl.CardRect.Y + 16f;
            if (pr.Tool == "AGY") DrawAgyIcon(g, pl.CardRect.X + 14f, cy, 4.4f, tint);
            else DrawCodexIcon(g, pl.CardRect.X + 14f, cy, 4.2f, tint);

            string titlePrefix = pr.Risky ? "[确认] " : "";
            DrawText(g, titlePrefix + pr.Title,
                     new RectangleF(pl.CardRect.X + 24f, pl.CardRect.Y + 5f, pl.CardRect.Width - 78f, 22f),
                     11.2f, pr.Risky ? Gold : Ink, true, false);

            bool hotCancel = IsHotRegion(HitCancelPrompt, pr.Tool, 0);
            FillRound(g, pl.CancelRect.X, pl.CancelRect.Y, pl.CancelRect.Width, pl.CancelRect.Height, 4f,
                      hotCancel ? SurfaceHover : Surface, Divider);
            DrawText(g, "Esc", pl.CancelRect, 10f, hotCancel ? Ink : Subtle, "Consolas", false, false, true);

            for (int i = 0; i < pr.Options.Count; i++) {
                ChoiceOption opt = pr.Options[i];
                RectangleF rc = pl.OptionRects[i];
                string key = pr.Tool + ":" + pr.Hash + ":" + i.ToString(Inv);
                bool armed = (armedKey == key && DateTime.UtcNow < armedUntil);
                bool hot = IsHotRegion(HitChoiceOption, pr.Tool, i);
                bool isCur = (pr.Mode == "cursor" && i == pr.Cur);

                Color fill = armed ? Color.FromArgb(72, 38, 44) : (hot ? SurfaceHover : Surface);
                Color edge = armed ? Red : (hot ? accent : (isCur ? EdgeHover : Divider));
                FillRound(g, rc.X, rc.Y, rc.Width, rc.Height, 6f, fill, edge);

                Color badgeBg = armed ? Red : (isCur ? accent : Color.FromArgb(46, 52, 69));
                Color badgeFg = (armed || isCur) ? Color.FromArgb(20, 22, 30) : Secondary;
                FillRound(g, rc.X + 6f, rc.Y + 5f, 18f, 18f, 4f, badgeBg, Color.Empty);
                DrawText(g, opt.Key, new RectangleF(rc.X + 6f, rc.Y + 5f, 18f, 18f), 10.5f, badgeFg, "Consolas", true, false, true);

                string label = armed ? ("再次点击确认：" + opt.Label) : opt.Label;
                Color textFg = armed ? Ink : (hot ? Ink : Secondary);
                DrawText(g, label, new RectangleF(rc.X + 30f, rc.Y, rc.Width - 38f, rc.Height), 11.2f, textFg, armed || isCur, false);
            }
        }

        void DrawReplyBar(Graphics g, float w) {
            FillRound(g, replyCardRect.X, replyCardRect.Y, replyCardRect.Width, replyCardRect.Height, 8f, CardBg, Divider);

            string[] tools = new[] { "AGY", "Codex" };
            float[] px = new[] { 20f, 72f };
            float[] pw = new[] { 48f, 56f };
            for (int i = 0; i < 2; i++) {
                string t = tools[i];
                bool selected = (replyTool == t);
                Color tint = t == "AGY" ? Purple : Blue;
                Color fill = selected ? Color.FromArgb(48, tint) : Surface;
                Color edge = selected ? tint : Divider;
                FillRound(g, px[i], replyCardRect.Y + 6f, pw[i], 20f, 5f, fill, edge);
                DrawText(g, t, new RectangleF(px[i], replyCardRect.Y + 6f, pw[i], 20f), 10.5f, selected ? Ink : Secondary, "Segoe UI Semibold", selected, false, true);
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
                                hint = "回车发送";
                                hintColor = Subtle;
                            }
                        }
                    }
                }
            }
            if (hint.Length > 0) {
                DrawText(g, hint, new RectangleF(134f, replyCardRect.Y + 6f, w - 154f, 20f), 10.5f, hintColor, false, true);
            }

            bool inputFocused = replyBox != null && replyBox.Focused;
            FillRound(g, replyInputFrame.X, replyInputFrame.Y, replyInputFrame.Width, replyInputFrame.Height, 6f,
                      Surface, inputFocused ? Blue : Divider);

            bool hotSend = IsHotKind(HitSendText);
            Color sendBg = sending ? Color.FromArgb(46, 52, 69) : (hotSend ? Color.FromArgb(88, 168, 232) : Color.FromArgb(52, 108, 158));
            FillRound(g, sendBtnRect.X, sendBtnRect.Y, sendBtnRect.Width, sendBtnRect.Height, 6f,
                      sendBg, hotSend ? Blue : Divider);
            DrawText(g, sending ? "…" : "发送", sendBtnRect, 11.2f, Ink, "Microsoft YaHei UI", true, false, true);
        }

        void DrawSummaryCard(Graphics g, float x, float y, float w, float h, string tool, Color tint) {
            bool flash = IsFlashing(tool);
            bool hasPrompt = current != null && current.Prompts.ContainsKey(tool);
            bool selected = (replyTool == tool);
            Color border = flash ? Color.FromArgb(145, Green) : (hasPrompt ? Color.FromArgb(130, Gold) : (selected ? Color.FromArgb(95, tint) : Color.Empty));
            Color fill = flash ? Color.FromArgb(34, 48, 49) : CardBg;
            FillRound(g, x, y, w, h, 7f, fill, border);

            float cy = y + h / 2f;
            if (tool == "AGY") DrawAgyIcon(g, x + 14f, cy, 5.5f, tint);
            else DrawCodexIcon(g, x + 14f, cy, 5.2f, tint);

            DrawText(g, tool, new RectangleF(x + 24f, y, 36f, h), 12f, tint, "Segoe UI Semibold", false, false, false);
            bool open = current != null && current.Panes.ContainsKey(tool) && current.Panes[tool];
            string pText = current == null ? "未知" : (open ? "面板已打开" : "面板未打开");
            DrawText(g, pText, new RectangleF(x + 62f, y, 68f, h), 11f, open ? Secondary : Subtle, false, false);

            PromptInfo pr;
            if (current != null && current.Prompts.TryGetValue(tool, out pr)) {
                DrawText(g, "待选择 (" + pr.Options.Count + " 项)", new RectangleF(x + 132f, y, w - 160f, h), 11f, Gold, true, true);
                DrawStatusGlyph(g, x + w - 15f, cy, 5.6f, "pending", open, true);
                return;
            }
            EventItem ev = LatestEvent(current, tool);
            if (ev == null) {
                DrawText(g, current == null ? "—" : "暂无会话", new RectangleF(x + 132f, y, w - 144f, h), 11.5f, Subtle, false, true);
            } else {
                string label = States[ev.State] + " " + LocalTime(ev.Epoch).ToString("HH:mm");
                DrawText(g, label, new RectangleF(x + 132f, y, w - 160f, h), 11f, StateColor(ev.State), true, true);
                DrawStatusGlyph(g, x + w - 15f, cy, 5.6f, ev.State, open, true);
            }
        }

        void DrawEventRow(Graphics g, float x, float y, float w, float h, EventItem item) {
            float cy = y + h / 2f;
            Color tint = item.Tool == "AGY" ? Purple : Blue;
            if (item.Tool == "AGY") DrawAgyIcon(g, x + 6f, cy, 4.4f, tint);
            else DrawCodexIcon(g, x + 6f, cy, 4.2f, tint);

            DrawText(g, item.Tool, new RectangleF(x + 15f, y, 40f, h), 11.5f, tint, "Segoe UI Semibold", false, false, false);
            DrawText(g, item.Id, new RectangleF(x + 56f, y, 66f, h), 11f, Subtle, "Consolas", false, false, false);
            DrawStatusGlyph(g, x + 132f, cy, 5.1f, item.State, true, true);
            DrawText(g, ShortStates[item.State], new RectangleF(x + 144f, y, 118f, h), 11.5f, StateColor(item.State), true, false);
            DrawText(g, LocalTime(item.Epoch).ToString("HH:mm"), new RectangleF(x + w - 48f, y, 48f, h), 11f, Secondary, "Consolas", false, true, false);
        }

        void DrawTokenBody(Graphics g, float w) {
            FillRound(g, 12f, 48f, 96f, 24f, 6f, IsHotKind(HitBack) ? CardHover : CardBg, Color.Empty);
            DrawText(g, "← 返回状态", new RectangleF(12f, 48f, 96f, 24f), 11.5f, Ink, "Microsoft YaHei UI", false, false, true);

            FillRound(g, w - 102f, 48f, 90f, 24f, 6f, IsHotKind(HitDaily) ? CardHover : CardBg, Color.Empty);
            if (!dailyView) {
                DrawCalendarIcon(g, w - 94f, 54f, 11f, Blue);
                DrawText(g, "每日明细", new RectangleF(w - 80f, 48f, 64f, 24f), 11.5f, Blue, "Microsoft YaHei UI", true, false, true);
            } else {
                DrawText(g, "返回概览", new RectangleF(w - 102f, 48f, 90f, 24f), 11.5f, Blue, "Microsoft YaHei UI", true, false, true);
            }

            if (dailyView) {
                DrawDailyTable(g, w);
                return;
            }

            string[] tabLabels = new[] { "今日", "近 7 天", "累计" };
            float tw = (w - 24f) / 3f;
            FillRound(g, 12f, 78f, w - 24f, 24f, 6f, CardBg, Color.Empty);
            for (int i = 0; i < 3; i++) {
                float tx = 12f + i * tw;
                if (i == tab) FillRound(g, tx + 2f, 80f, tw - 4f, 20f, 5f, SurfaceHover, EdgeIdle);
                DrawText(g, tabLabels[i], new RectangleF(tx, 78f, tw, 24f), 11.5f, i == tab ? Ink : Secondary, "Microsoft YaHei UI", i == tab, false, true);
            }

            Day d = usage != null ? usage.Period(tab) : new Day();
            FillRound(g, 12f, 112f, w - 24f, 136f, 8f, CardBg, Divider);

            string syncLabel = (usage != null && !string.IsNullOrEmpty(usage.Sync)) ? (usage.Sync + " 同步") : "等待 WSL 同步";
            DrawText(g, "账本合计", new RectangleF(22f, 118f, 80f, 18f), 11.5f, Secondary, false, false);
            DrawText(g, syncLabel, new RectangleF(w - 122f, 118f, 100f, 18f), 10.5f, Subtle, false, true);
            DrawText(g, ShortNum(d.Total), new RectangleF(22f, 135f, 160f, 24f), 18f, Ink, "Segoe UI Semibold", true, false, false);
            DrawText(g, ExactNum(d.Total), new RectangleF(w - 150f, 139f, 128f, 18f), 11f, Subtle, "Consolas", false, true, false);

            using (var p = new Pen(Divider, 1f)) g.DrawLine(p, 22f, 162.5f, w - 22f, 162.5f);

            float barX = 22f;
            float barY = 169f;
            float barW = w - 44f;
            float barH = 5f;
            FillRound(g, barX, barY, barW, barH, 2.5f, Color.FromArgb(46, 51, 66), Color.Empty);
            long av = d.A.HasValue ? d.A.Value : 0L;
            long cv = d.C.HasValue ? d.C.Value : 0L;
            long sum = av + cv;
            if (sum > 0) {
                float gap = (av > 0 && cv > 0) ? 2f : 0f;
                float usable = barW - gap;
                float aw = (float)(usable * ((double)av / sum));
                float cw = usable - aw;
                if (av > 0) FillRound(g, barX, barY, Math.Max(3f, aw), barH, 2.5f, Purple, Color.Empty);
                if (cv > 0) {
                    float cx = barX + (av > 0 ? Math.Max(3f, aw) + gap : 0f);
                    float finalCw = Math.Max(0f, Math.Min(cw, barX + barW - cx));
                    if (finalCw >= 2f) FillRound(g, cx, barY, finalCw, barH, 2.5f, Blue, Color.Empty);
                }
            }

            DrawAgyIcon(g, 27f, 189f, 4.4f, Purple);
            DrawText(g, "AGY", new RectangleF(36f, 180f, 40f, 18f), 11.5f, Purple, "Segoe UI Semibold", false, false, false);
            DrawText(g, ShortNum(d.A), new RectangleF(76f, 180f, 60f, 18f), 11.5f, Ink, true, false);
            DrawText(g, "输入 " + ShortNum(d.AIn) + " · 输出 " + ShortNum(d.AOut) + " · 缓存 " + ShortNum(d.ACache),
                     new RectangleF(134f, 180f, w - 156f, 18f), 10.5f, Subtle, false, true);

            DrawCodexIcon(g, 27f, 211f, 4.2f, Blue);
            DrawText(g, "Codex", new RectangleF(36f, 202f, 40f, 18f), 11.5f, Blue, "Segoe UI Semibold", false, false, false);
            DrawText(g, ShortNum(d.C), new RectangleF(76f, 202f, 60f, 18f), 11.5f, Ink, true, false);
            DrawText(g, "输入 " + ShortNum(d.CIn) + " · 输出 " + ShortNum(d.COut) + " · 缓存 " + ShortNum(d.CCache),
                     new RectangleF(134f, 202f, w - 156f, 18f), 10.5f, Subtle, false, true);

            string note = (usage == null || (!d.A.HasValue && !d.C.HasValue))
                ? "等待 WSL 记账器上报用量"
                : (usage.HubError ? "账本暂不可读，将自动重试" : "分别统计 · 按会话真实增量汇总");
            DrawText(g, note, new RectangleF(22f, 225f, w - 44f, 18f), 10.5f, usage != null && usage.HubError ? Red : Subtle, false, false);

            FillRound(g, 12f, 256f, w - 24f, 44f, 8f, CardBg, Color.Empty);
            long? nativeSnap = usage != null ? usage.Native : null;
            long? todayDelta = (usage != null && usage.Date != DateTime.MinValue) ? journal.TodayDelta(usage.Date) : null;
            DrawText(g, "WSL Codex 累计", new RectangleF(22f, 261f, 140f, 16f), 11f, Secondary, false, false);
            DrawText(g, ExactNum(nativeSnap), new RectangleF(w - 150f, 261f, 128f, 16f), 11.5f, Ink, "Consolas", false, true, false);
            DrawText(g, "今日观测增量", new RectangleF(22f, 279f, 140f, 16f), 10.5f, Subtle, false, false);
            string deltaStr = todayDelta.HasValue ? ("+" + ExactNum(todayDelta.Value)) : "-";
            DrawText(g, deltaStr, new RectangleF(w - 150f, 279f, 128f, 16f), 11f, Green, "Consolas", false, true, false);
        }

        void DrawDailyTable(Graphics g, float w) {
            DrawText(g, "日期", new RectangleF(14f, 80f, 52f, 20f), 11f, Subtle, true, false);
            DrawText(g, "AGY", new RectangleF(68f, 80f, 64f, 20f), 11f, Purple, true, true);
            DrawText(g, "Codex", new RectangleF(136f, 80f, 62f, 20f), 11f, Blue, true, true);
            DrawText(g, "WSL 累计", new RectangleF(202f, 80f, 70f, 20f), 11f, Secondary, true, true);
            DrawText(g, "观测增量", new RectangleF(276f, 80f, 66f, 20f), 11f, Subtle, true, true);
            using (var p = new Pen(Divider, 1f)) g.DrawLine(p, 12f, 101.5f, w - 12f, 101.5f);

            var list = journal.Recent(7);
            if (list.Count == 0) {
                DrawText(g, "暂无每日记录", new RectangleF(14f, 112f, w - 28f, 24f), 12f, Secondary, false, false);
            } else {
                string todayKey = DateTime.Now.ToString("yyyy-MM-dd", Inv);
                for (int i = 0; i < list.Count; i++) {
                    float y = 106f + i * 24f;
                    string dk = list[i].Key;
                    JournalRow r = list[i].Value;
                    string dLabel = dk == todayKey ? "今天" : dk.Substring(5).Replace('-', '/');
                    DrawText(g, dLabel, new RectangleF(14f, y, 52f, 22f), 11f, dk == todayKey ? Ink : Secondary, dk == todayKey, false);
                    DrawText(g, ShortNum(r.HubAgy), new RectangleF(68f, y, 64f, 22f), 11f, Ink, "Consolas", false, true, false);
                    DrawText(g, ShortNum(r.HubCodex), new RectangleF(136f, y, 62f, 22f), 11f, Ink, "Consolas", false, true, false);
                    DrawText(g, ShortNum(r.CodexSnap), new RectangleF(202f, y, 70f, 22f), 11f, Secondary, "Consolas", false, true, false);
                    string dStr = r.CodexDelta.HasValue ? ("+" + ShortNum(r.CodexDelta.Value)) : "-";
                    DrawText(g, dStr, new RectangleF(276f, y, 66f, 22f), 11f, Green, "Consolas", false, true, false);
                }
            }
            string foot = (usage != null && usage.SaveError) ? "记录未保存，将自动重试" : "末列仅为 Codex 观测值 · 保存于 token-daily.tsv";
            DrawText(g, foot, new RectangleF(14f, 282f, w - 28f, 18f), 10.5f, usage != null && usage.SaveError ? Red : Subtle, false, false);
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
