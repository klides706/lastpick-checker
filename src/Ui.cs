using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace LastPickChecker
{
    /// <summary>Палитра и шрифты интерфейса (02.12.2026: тёмная тема в цветах сайта LastPick).</summary>
    public static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(11, 13, 18);
        public static readonly Color Surface = Color.FromArgb(18, 21, 29);
        public static readonly Color Surface2 = Color.FromArgb(24, 28, 39);
        public static readonly Color Hover = Color.FromArgb(31, 36, 50);
        public static readonly Color Line = Color.FromArgb(37, 42, 57);
        public static readonly Color Fg = Color.FromArgb(234, 236, 242);
        public static readonly Color Dim = Color.FromArgb(152, 160, 180);
        public static readonly Color Faint = Color.FromArgb(98, 106, 126);

        /// <summary>Фирменный оранжевый сайта: #FF6A00 → #FFAD33.</summary>
        public static readonly Color Accent = Color.FromArgb(255, 106, 0);
        public static readonly Color Accent2 = Color.FromArgb(255, 173, 51);
        public static readonly Color Ok = Color.FromArgb(62, 207, 142);

        public static Color Level(Sev s)
        {
            switch (s)
            {
                case Sev.Critical: return Color.FromArgb(255, 92, 112);
                case Sev.High: return Color.FromArgb(255, 150, 64);
                case Sev.Medium: return Color.FromArgb(242, 201, 76);
                case Sev.Low: return Color.FromArgb(110, 180, 255);
                default: return Color.FromArgb(128, 136, 156);
            }
        }

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        /// <summary>Цвет под контролом: у карточки — её заливка, иначе фон родителя.</summary>
        public static Color BgOf(Control c)
        {
            if (c.Parent is Card) return ((Card)c.Parent).Fill;
            return c.Parent != null ? c.Parent.BackColor : Bg;
        }

        public static void DarkScrollbars(Control c)
        {
            try { Native.SetWindowTheme(c.Handle, "DarkMode_Explorer", null); }
            catch { }
        }
    }

    /// <summary>Скруглённая кнопка: основная (оранжевый градиент) или вторичная (контур).</summary>
    public class FlatButton : Control
    {
        public bool Primary;
        private bool _hover, _down;

        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
            ForeColor = Theme.Fg;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Smooth(g);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float rad = Height * 0.22f;
            using (GraphicsPath path = Theme.Round(r, rad))
            {
                if (Primary)
                {
                    Color a = Theme.Accent, b = Theme.Accent2;
                    if (!Enabled) { a = Theme.Surface2; b = Theme.Surface2; }
                    else if (_down) { a = Theme.Mix(a, Color.Black, 0.15f); b = Theme.Mix(b, Color.Black, 0.15f); }
                    else if (_hover) { a = Theme.Mix(a, Color.White, 0.08f); b = Theme.Mix(b, Color.White, 0.08f); }
                    using (LinearGradientBrush br = new LinearGradientBrush(new RectangleF(0, 0, Width, Height), a, b, LinearGradientMode.Horizontal))
                        g.FillPath(br, path);
                    if (!Enabled)
                        using (Pen pen = new Pen(Theme.Line)) g.DrawPath(pen, path);
                }
                else
                {
                    Color fill = _down ? Theme.Surface : (_hover ? Theme.Hover : Theme.Surface2);
                    using (SolidBrush br = new SolidBrush(fill)) g.FillPath(br, path);
                    using (Pen pen = new Pen(_hover ? Theme.Mix(Theme.Line, Theme.Accent, 0.35f) : Theme.Line)) g.DrawPath(pen, path);
                }
            }
            Color fg = Primary ? (Enabled ? Color.FromArgb(24, 12, 2) : Theme.Faint) : (Enabled ? Theme.Fg : Theme.Faint);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Карточка: скруглённый фон с тонкой рамкой. Дочерние элементы рисуются поверх.</summary>
    public class Card : Panel
    {
        public Color Fill = Theme.Surface;
        public Color Border = Theme.Line;
        public Color AccentBar = Color.Empty;
        public int Radius = 12;

        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.BgOf(this));
            Theme.Smooth(g);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Theme.Round(r, Radius))
            {
                using (SolidBrush br = new SolidBrush(Fill)) g.FillPath(br, path);
                if (AccentBar != Color.Empty)
                {
                    Region old = g.Clip;
                    g.SetClip(path);
                    using (SolidBrush ab = new SolidBrush(AccentBar)) g.FillRectangle(ab, 0, 0, 5, Height);
                    Rectangle gr = new Rectangle(5, 0, Math.Max(2, Width / 2), Height);
                    using (LinearGradientBrush glow = new LinearGradientBrush(new Rectangle(gr.X - 1, 0, gr.Width + 2, Height),
                        Color.FromArgb(34, AccentBar), Color.FromArgb(0, AccentBar), LinearGradientMode.Horizontal))
                        g.FillRectangle(glow, gr);
                    g.Clip = old;
                }
                using (Pen pen = new Pen(Border)) g.DrawPath(pen, path);
            }
        }
    }

    /// <summary>Полоса прогресса: скруглённая дорожка и оранжевая заливка.</summary>
    public class ProgressLine : Control
    {
        private float _value;
        public float Value { get { return _value; } set { _value = Math.Max(0, Math.Min(1, value)); Invalidate(); } }

        public ProgressLine()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.BgOf(this));
            Theme.Smooth(g);
            RectangleF track = new RectangleF(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Theme.Round(track, Height / 2f))
            using (SolidBrush b = new SolidBrush(Theme.Surface2)) g.FillPath(b, p);
            float w = (Width - 1) * _value;
            if (w >= Height)
            {
                RectangleF fill = new RectangleF(0, 0, w, Height - 1);
                using (GraphicsPath p = Theme.Round(fill, Height / 2f))
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(0, 0, Math.Max(1, w), Height), Theme.Accent, Theme.Accent2, LinearGradientMode.Horizontal))
                    g.FillPath(b, p);
            }
        }
    }

    /// <summary>Плитка-счётчик: число, подпись, цветная полоска. Клик — фильтр списка по уровню.</summary>
    public class KpiTile : Control
    {
        public Sev Level;
        public int Count;
        public string Caption = "";
        public bool Selected;
        private bool _hover;

        public KpiTile()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.BgOf(this));
            Theme.Smooth(g);
            Color lc = Theme.Level(Level);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Theme.Round(r, 10))
            {
                Color fill = Selected ? Theme.Mix(Theme.Surface, lc, 0.14f) : (_hover ? Theme.Surface2 : Theme.Surface);
                using (SolidBrush br = new SolidBrush(fill)) g.FillPath(br, path);
                using (Pen pen = new Pen(Selected ? lc : Theme.Line, Selected ? 1.5f : 1f)) g.DrawPath(pen, path);
            }
            float dpi = g.DpiX / 96f;
            float s = Height / 66f;                        // 66 px (при 100 %) — обычная высота плитки
            float k = Math.Min(1f, s / dpi);              // в компактном режиме цифра чуть меньше
            using (SolidBrush dot = new SolidBrush(Count > 0 ? lc : Theme.Faint))
                g.FillEllipse(dot, 14 * dpi, 14 * s, 8 * dpi, 8 * dpi);
            using (Font cap = new Font("Segoe UI", 9f))
                TextRenderer.DrawText(g, Caption, cap, new Point((int)(28 * dpi), (int)(8 * s)), Theme.Dim);
            using (Font num = new Font("Segoe UI Semibold", 19f * k))
                TextRenderer.DrawText(g, Count.ToString(), num, new Point((int)(11 * dpi), (int)(26 * s)), Count > 0 ? lc : Theme.Faint);
        }
    }

    /// <summary>Верхняя полоса: знак LP, название, версия и плашка прав.</summary>
    public class HeaderBar : Control
    {
        public bool IsAdmin;
        public string Version = "";

        public HeaderBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Surface);
            Theme.Smooth(g);
            float s = Height / 60f;

            // Знак: скруглённый квадрат в фирменном градиенте и «LP»
            RectangleF mark = new RectangleF(20 * s, 12 * s, 36 * s, 36 * s);
            using (GraphicsPath p = Theme.Round(mark, 9 * s))
            using (LinearGradientBrush b = new LinearGradientBrush(mark, Theme.Accent, Theme.Accent2, LinearGradientMode.ForwardDiagonal))
                g.FillPath(b, p);
            using (Font f = new Font("Segoe UI Black", 11f))
                TextRenderer.DrawText(g, "LP", f, Rectangle.Round(mark), Color.FromArgb(24, 12, 2),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            using (Font t = new Font("Segoe UI Semibold", 12f))
                TextRenderer.DrawText(g, "LastPick Checker", t, new Point((int)(68 * s), (int)(11 * s)), Theme.Fg);
            using (Font v = new Font("Segoe UI", 8.5f))
                TextRenderer.DrawText(g, "проверка ПК на читы · версия " + Version, v, new Point((int)(69 * s), (int)(33 * s)), Theme.Faint);

            // Плашка прав справа
            string chip = IsAdmin ? "Администратор" : "Без прав администратора";
            Color cc = IsAdmin ? Theme.Ok : Theme.Level(Sev.High);
            using (Font f = new Font("Segoe UI Semibold", 9f))
            {
                Size ts = TextRenderer.MeasureText(chip, f);
                RectangleF cr = new RectangleF(Width - ts.Width - 52 * s, 16 * s, ts.Width + 32 * s, 28 * s);
                using (GraphicsPath p = Theme.Round(cr, 14 * s))
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(28, cc))) g.FillPath(b, p);
                    using (Pen pen = new Pen(Color.FromArgb(110, cc))) g.DrawPath(pen, p);
                }
                using (SolidBrush d = new SolidBrush(cc)) g.FillEllipse(d, cr.X + 11 * s, cr.Y + cr.Height / 2 - 3.5f * s, 7 * s, 7 * s);
                TextRenderer.DrawText(g, chip, f, new Point((int)(cr.X + 24 * s), (int)(cr.Y + (cr.Height - ts.Height) / 2)), cc);
            }
            using (Pen line = new Pen(Theme.Line)) g.DrawLine(line, 0, Height - 1, Width, Height - 1);
        }
    }

    /// <summary>Тёмная галочка (стандартный CheckBox в тёмной теме выглядит чужеродно).</summary>
    public class DarkCheck : Control
    {
        private bool _checked, _hover;
        public event EventHandler CheckedChanged;
        public bool Checked
        {
            get { return _checked; }
            set { if (_checked == value) return; _checked = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); }
        }

        public DarkCheck()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            ForeColor = Theme.Fg;
        }

        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.BgOf(this));
            Theme.Smooth(g);
            float box = Math.Min(Height - 4, Font.Height + 2);
            RectangleF r = new RectangleF(1, 2, box, box);
            using (GraphicsPath p = Theme.Round(r, 4))
            {
                if (_checked)
                    using (LinearGradientBrush b = new LinearGradientBrush(r, Theme.Accent, Theme.Accent2, LinearGradientMode.ForwardDiagonal)) g.FillPath(b, p);
                else
                    using (SolidBrush b = new SolidBrush(_hover ? Theme.Hover : Theme.Surface2)) g.FillPath(b, p);
                using (Pen pen = new Pen(_checked ? Theme.Accent : (_hover ? Theme.Dim : Theme.Line), 1.2f)) g.DrawPath(pen, p);
            }
            if (_checked)
                using (Pen tick = new Pen(Color.FromArgb(24, 12, 2), Math.Max(2f, box / 8f)))
                {
                    tick.StartCap = LineCap.Round; tick.EndCap = LineCap.Round;
                    g.DrawLines(tick, new PointF[] {
                        new PointF(r.X + box * 0.24f, r.Y + box * 0.52f),
                        new PointF(r.X + box * 0.43f, r.Y + box * 0.70f),
                        new PointF(r.X + box * 0.77f, r.Y + box * 0.32f) });
                }
            Rectangle tr = new Rectangle((int)(box + 10), 0, Width - (int)box - 10, Height);
            TextRenderer.DrawText(g, Text, Font, tr, ForeColor, TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
        }
    }
}
