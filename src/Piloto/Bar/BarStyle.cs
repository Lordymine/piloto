// The bar's look in WinForms: colours, symbol and buttons follow the Piloto design; every colour comes from the token
// table in Theme.cs.
using System.Drawing.Drawing2D;
using Piloto.Compat;
using Piloto.Ui;
namespace Piloto.Bar;

/// <summary>
/// The bar's colours, symbol and buttons in the Piloto design:
/// dark picks the palette (Tokens.Dark or Tokens.Light). The other part (BarStyle.Theme.cs) follows the theme and dresses windows and
/// controls. Used by the bar, Settings and the dialogs.
/// </summary>
internal sealed partial class BarStyle(bool dark)
{
    /// <summary>Main text colour.</summary>
    internal Color Ink => T.Text;
    /// <summary>Muted (tertiary) text colour: hints and notes.</summary>
    internal Color Muted => T.Tertiary;
    /// <summary>Secondary text colour.</summary>
    internal Color Secondary => T.Secondary;
    /// <summary>Surface colour (background of the capsule and the windows).</summary>
    internal Color Surface => T.Surface;
    /// <summary>Colour of hairline borders and dividers.</summary>
    internal Color Line => T.Border;
    /// <summary>A style in the mode in effect now (Forced, preference or Windows; see EffectiveDark).</summary>
    internal static BarStyle SystemTheme() => new(EffectiveDark);
    /// <summary>Background of text fields and lists.</summary>
    internal Color Field => T.SurfaceLow;
    /// <summary>The background of the plan card and the code blocks (the active step uses Accent; the
    /// tick, Success).</summary>
    internal Color Card => T.SurfaceLow;
    /// <summary>The accent as text and strokes on a surface; AccentFill is the fill of buttons and switches (text on
    /// it: AccentInk).</summary>
    internal Color Accent => T.AccentText;
    /// <summary>The accent as a fill (primary buttons, switches, the dot of the model line).</summary>
    internal Color AccentFill => T.Accent;
    /// <summary>Colour of the done mark (the same as the accent as text).</summary>
    internal Color Success => T.AccentText;
    /// <summary>Danger colour (the Stop button, errors).</summary>
    internal Color Danger => T.Danger;
    /// <summary>Background of a button under the mouse.</summary>
    internal Color Hover => T.Raised;
    /// <summary>True for the dark palette.</summary>
    internal bool Dark => dark;
    /// <summary>The body text family (Inter when shipped, otherwise Segoe UI Variable or Segoe UI).</summary>
    internal static string Family => Fonts.BodyName;

    /// <summary>
    /// The Piloto symbol: an artificial horizon — a ring, a tilted horizon line and the centre dot (viewBox 32),
    /// drawn in box with the ink colour; dot false leaves out the dot.
    /// </summary>
    internal static void DrawLogo(Graphics g, RectangleF box, Color ink, bool dot = true)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = box.Width / 32f;
        // Thin strokes vanish at tray sizes: never under 1.4 device pixels.
        float stroke = Math.Max(1.4f, (box.Width < 28 ? 2.6f : 2.2f) * s);
        using var pen = new Pen(ink, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawEllipse(pen, box.X + 2 * s, box.Y + 2 * s, 28 * s, 28 * s);
        g.DrawLine(pen, box.X + 4 * s, box.Y + 18 * s, box.X + 28 * s, box.Y + 14 * s);
        if (dot)
        {
            using var fill = new SolidBrush(ink);
            float r = Math.Max(1.2f, 2.5f * s);
            g.FillEllipse(fill, box.X + 16 * s - r, box.Y + 16 * s - r, 2 * r, 2 * r);
        }
        g.Restore(state);
    }
    /// <summary>Just the symbol on a transparent bitmap of side pixels (the caller disposes it).</summary>
    internal static Bitmap Logo(int pixels, Color? ink = null)
    {
        var bmp = new Bitmap(pixels, pixels);
        using var g = Graphics.FromImage(bmp);
        DrawLogo(g, new RectangleF(0, 0, pixels, pixels), ink ?? Tokens.Dark.Accent);
        return bmp;
    }
    /// <summary>The app and tray icon: the symbol on a graphite tile (readable on light and dark taskbars).</summary>
    internal static Bitmap Tile(int pixels)
    {
        var bmp = new Bitmap(pixels, pixels);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float r = pixels * .24f;
        using (var path = Rounded(new RectangleF(0, 0, pixels, pixels), r))
        using (var fill = new SolidBrush(Tokens.Dark.SurfaceLow)) g.FillPath(fill, path);
        float pad = pixels <= 20 ? pixels * .1f : pixels * .16f;
        DrawLogo(g, new RectangleF(pad, pad, pixels - 2 * pad, pixels - 2 * pad), Tokens.Dark.Accent);
        return bmp;
    }
    /// <summary>A rectangular path with rounded corners (radius in pixels; a plain rectangle when the diameter is below 1).
    /// The caller disposes it.</summary>
    internal static GraphicsPath Rounded(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (d < 1) { path.AddRectangle(rect); return path; }
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
    /// <summary>True if the font with the given name is installed (forwards to Fonts.Installed).</summary>
    internal static bool Installed(string name) => Fonts.Installed(name);
    /// <summary>Applies the theme to the bar window's expanded (classic) panel: pill buttons (primary in the accent), fields,
    /// lists, labels and links.</summary>
    internal void Apply(Control panel, Button? primary = null)
    {
        panel.BackColor = Surface; panel.ForeColor = Ink;
        foreach (Control c in panel.Controls)
        {
            if (c is Button b and not IconButton) Pill(b, b == primary);
            if (c is TextBox or ComboBox)
            {
                c.BackColor = Field; c.ForeColor = Ink;
                if (c is ComboBox list) List(list);
                if (c is TextBox field) field.BorderStyle = BorderStyle.FixedSingle;
            }
            if (c is Label or CheckBox) c.ForeColor = Ink;
            if (c is LinkLabel link) link.LinkColor = Accent;
        }
    }
    /// <summary>A check box that, when disabled, draws itself in a gray readable in both themes (the panel's cloud switch).</summary>
    internal sealed class Option : CheckBox
    {
        /// <summary>Enabled, default drawing; disabled, box and text in the tertiary colour (with a stroke when checked).</summary>
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled) { base.OnPaint(e); return; }
            var palette = BackColor.GetBrightness() < .5f ? Tokens.Dark.Tertiary : Tokens.Light.Tertiary;
            int side = (int)(13 * DeviceDpi / 96f);
            var rect = new Rectangle(1, (Height - side) / 2, side, side);
            using var pen = new Pen(palette);
            e.Graphics.DrawRectangle(pen, rect);
            if (Checked) e.Graphics.DrawLine(pen, rect.Left, rect.Top, rect.Right, rect.Bottom);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(side + 3, 0, Width - side - 3, Height), palette,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }
    /// <summary>The command field: borderless, with the hint (placeholder) painted even when focused (the caret sits before it).</summary>
    internal sealed class Entry : TextBox
    {
        /// <summary>Colour of the hint painted when the field is empty.</summary>
        internal Color HintColor;
        /// <summary>After the default painting (WM_PAINT, WM_PRINTCLIENT), paints the hint when the field is empty (respects RTL).</summary>
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg is not (15 or 792) || TextLength != 0 || !IsHandleCreated) return;
            using var graphics = m.Msg == 792 && m.WParam != 0 ? Graphics.FromHdc(m.WParam) : CreateGraphics();
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding
                | TextFormatFlags.EndEllipsis
                | (RightToLeft == RightToLeft.Yes ? TextFormatFlags.Right | TextFormatFlags.RightToLeft : 0);
            var area = ClientRectangle;
            if (Focused) area = Rectangle.FromLTRB(area.Left + 2, area.Top, area.Right, area.Bottom);
            TextRenderer.DrawText(graphics, PlaceholderText, Font, area, HintColor, BackColor, flags);
        }
    }
    /// <summary>The symbols of the bar's buttons: settings, stop, microphone, send, waves (stop listening) and close.</summary>
    internal enum Glyph
    {
        /// <summary>Settings: two lines with sliding knobs (opens Settings).</summary>
        Settings,
        /// <summary>Stop: the filled square of the work in progress.</summary>
        Stop,
        /// <summary>Microphone: start listening (empty field).</summary>
        Mic,
        /// <summary>Send: the up arrow (there is text in the field).</summary>
        Send,
        /// <summary>Waves: stop listening (drawn as a filled square, in the accent).</summary>
        Waves,
        /// <summary>Close: the X (close the answer, hide the bar).</summary>
        Dismiss
    }
    /// <summary>The main button's symbol: Send with text in the field, Waves while listening, otherwise Mic.</summary>
    internal static Glyph Action(string text, bool listening) => Js.Trim(text ?? "").Length > 0 ? Glyph.Send : listening ? Glyph.Waves
        : Glyph.Mic;
    /// <summary>
    /// The bar's buttons, drawn from the design: a quiet square for settings and close, the accent square
    /// for speak, send and stop listening, and a soft red pill with text for Stop during work.
    /// </summary>
    internal sealed class IconButton : Button
    {
        BarStyle style;
        bool hover, down;
        Glyph glyph;
        int level;
        /// <summary>The symbol shown now.</summary>
        internal Glyph Icon => glyph;
        /// <summary>Text shown instead of the symbol (the Stop pill: "Stop · Esc"); null shows the symbol.</summary>
        internal string? Caption;
        /// <summary>Corner radius in 96-dpi units (default 14).</summary>
        internal int Corner = 14;
        /// <summary>Creates the button with the initial theme and symbol (its own drawing, reachable with Tab).</summary>
        internal IconButton(BarStyle theme, Glyph initial)
        {
            style = theme;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; TabStop = true;
            BackColor = theme.Surface; Cursor = Cursors.Hand; DoubleBuffered = true;
            AccessibleRole = AccessibleRole.PushButton;
            Set(initial);
        }
        /// <summary>The button's theme; changing it repaints at once.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal BarStyle Theme { get => style; set { style = value; BackColor = value.Surface; Invalidate(); } }
        /// <summary>Changes the symbol (and the amplitude level) and the accessible name that goes with it; no effect if nothing changed.</summary>
        internal void Set(Glyph next, int amplitude = 0)
        {
            if (next == glyph && AccessibleName != null && level == amplitude) return;
            glyph = next; level = amplitude;
            AccessibleName = next switch
            {
                Glyph.Settings => Piloto.Infrastructure.I18n.Tr("Settings"),
                Glyph.Stop => Piloto.Infrastructure.I18n.Tr("Stop"),
                Glyph.Send => Piloto.Infrastructure.I18n.Tr("Send request"),
                Glyph.Waves => Piloto.Infrastructure.I18n.Tr("Stop listening"),
                Glyph.Mic => Piloto.Infrastructure.I18n.Tr("Speak"),
                _ => Piloto.Infrastructure.I18n.Tr("Close answer")
            };
            Invalidate();
        }
        /// <summary>True for the action symbols (speak, send, stop listening) without a caption: painted in the accent.</summary>
        internal bool Primary => glyph is Glyph.Mic or Glyph.Send or Glyph.Waves && Caption == null;
        /// <summary>The width, in pixels, the Stop pill needs for the caption in the given font.</summary>
        internal int PillWidth(Font font) =>
            TextRenderer.MeasureText(Caption ?? "", font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width
            + (int)Math.Round(28 * DeviceDpi / 96d);
        /// <summary>Marks the mouse as over the button and repaints.</summary>
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        /// <summary>Clears mouse-over and pressed, and repaints.</summary>
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; down = false; Invalidate(); }
        /// <summary>Marks the button as pressed and repaints.</summary>
        protected override void OnMouseDown(MouseEventArgs mevent) { base.OnMouseDown(mevent); down = true; Invalidate(); }
        /// <summary>Clears the pressed state and repaints.</summary>
        protected override void OnMouseUp(MouseEventArgs mevent) { base.OnMouseUp(mevent); down = false; Invalidate(); }
        /// <summary>Repaints to show the focus ring.</summary>
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        /// <summary>Repaints to remove the focus ring.</summary>
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        /// <summary>Repaints in the enabled or disabled state.</summary>
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        /// <summary>
        /// Draws the button: the red pill with a caption, the accent square (primary actions) or the quiet square, the focus
        /// ring and the symbol on a 24-unit grid (20 px in a 44 px button).
        /// </summary>
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var t = style.T;
            g.Clear(Parent?.BackColor is { A: 255 } back ? back : style.Surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float px = DeviceDpi / 96f;
            bool focus = Focused && ShowFocusCues;
            var box = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
            var body = focus ? RectangleF.Inflate(box, -3 * px, -3 * px) : box;
            float radius = Corner * px * (body.Height / Math.Max(1f, box.Height));
            Color ink;
            if (Caption != null) { PaintCaption(g, t, box, body, px, focus); return; }
            if (Primary && Enabled)
            {
                using var path = Rounded(body, radius);
                using var fill = new SolidBrush(down ? t.Accent : hover ? t.AccentHover : t.Accent);
                g.FillPath(fill, path);
                ink = t.AccentInk;
            }
            else
            {
                if (hover || down)
                {
                    using var path = Rounded(body, radius);
                    using var fill = new SolidBrush(down ? t.Border : t.Raised);
                    g.FillPath(fill, path);
                }
                ink = !Enabled ? t.Faint : hover ? t.Text : glyph == Glyph.Dismiss ? t.Tertiary : t.Secondary;
            }
            if (focus) FocusRing(g, box, px, t.AccentText, Corner);
            DrawGlyph(g, ink);
        }
        // Stop while working: soft red pill with the caption.
        void PaintCaption(Graphics g, Tokens t, RectangleF box, RectangleF body, float px, bool focus)
        {
            using (var path = Rounded(body, Math.Min(12 * px, body.Height / 2)))
            {
                using var fill = new SolidBrush(hover || down ? Tokens.Over(Color.FromArgb(28, t.Danger), t.DangerFill) : t.DangerFill);
                using var edge = new Pen(t.DangerBorder, 1);
                g.FillPath(fill, path); g.DrawPath(edge, path);
            }
            if (focus) FocusRing(g, box, px, t.AccentText, 12);
            using var font = Fonts.Body(13 * px, 600);
            TextRenderer.DrawText(g, Caption, font, Rectangle.Round(body), Enabled ? t.Danger : t.Tertiary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                    | TextFormatFlags.NoPrefix);
        }
        // The symbol in the ink color, centered.
        void DrawGlyph(Graphics g, Color ink)
        {
            // The symbols use a 24-unit grid drawn 20 px wide in a 44 px button, like the design's SVGs.
            float side = Math.Min(Width, Height);
            float scale = side * (20f / 44f) / 24f * (glyph == Glyph.Dismiss ? 1.15f : 1f);
            g.TranslateTransform(Width / 2f, Height / 2f); g.ScaleTransform(scale, scale); g.TranslateTransform(-12, -12);
            using var p = new Pen(ink, glyph == Glyph.Mic ? 2f : 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round,
                LineJoin = LineJoin.Round };
            switch (glyph)
            {
                case Glyph.Settings:
                    g.DrawLine(p, 4, 7, 14, 7); g.DrawLine(p, 18, 7, 20, 7); g.DrawEllipse(p, 14, 5, 4, 4);
                    g.DrawLine(p, 4, 17, 8, 17); g.DrawLine(p, 12, 17, 20, 17); g.DrawEllipse(p, 8, 15, 4, 4); break;
                case Glyph.Send:
                    g.DrawLine(p, 12, 19, 12, 5); g.DrawLines(p, new PointF[] { new(6, 11), new(12, 5), new(18, 11) }); break;
                case Glyph.Mic:
                    using (var shape = Rounded(new RectangleF(9, 3, 6, 11), 3)) g.DrawPath(p, shape);
                    g.DrawArc(p, 5, 4, 14, 14, 0, 180); g.DrawLine(p, 12, 18, 12, 21); break;
                case Glyph.Stop:
                case Glyph.Waves:
                    using (var shape = Rounded(new RectangleF(5.5f, 5.5f, 13, 13), 3.3f))
                    using (var fill = new SolidBrush(ink)) g.FillPath(fill, shape); break;
                case Glyph.Dismiss:
                    g.DrawLine(p, 7, 7, 17, 17); g.DrawLine(p, 17, 7, 7, 17); break;
            }
        }
        /// <summary>The visible focus: a 2 px accent ring with a 1 px gap (the button body is inset 3 px).</summary>
        internal static void FocusRing(Graphics g, RectangleF box, float px, Color color, float corner)
        {
            using var pen = new Pen(color, 2 * px);
            using var ring = Rounded(RectangleF.Inflate(box, -px, -px), corner * px);
            g.DrawPath(pen, ring);
        }
    }
}
