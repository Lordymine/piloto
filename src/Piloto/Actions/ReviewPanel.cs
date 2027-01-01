using static Piloto.Desktop.Win32;
namespace Piloto.Actions;

/// <summary>
/// The confirmation panel of a proposal: the amber card with the action, the image and the target app,
/// answered by the buttons or by Ctrl+Shift+Enter; it never covers the point where the step acts.
/// </summary>
internal sealed class ReviewPanel : Form
{
    static string Tr(string key) => Piloto.Infrastructure.I18n.Tr(key);
    const int Id = 106;
    readonly Piloto.Ui.PlainLabel binding;
    readonly Bitmap? image;
    bool registered, ready;
    /// <summary>
    /// The person's answer: true = "Allow once" (button or Ctrl+Shift+Enter), false = "Not now". Raised on the UI
    /// thread, only after the panel is ready.
    /// </summary>
    public event Action<bool>? Answer;
    // The screen point the proposal acts on: the panel never covers it.
    /// <summary>The screen point where the proposal acts, or null; the panel never covers it.</summary>
    internal Point? Avoid;
    Piloto.Bar.BarStyle theme = Piloto.Bar.BarStyle.SystemTheme();
    Piloto.Bar.BarShadow? shadow;
    readonly Action onTheme;
    int Px(float n) => (int)Math.Round(n * DeviceDpi / 96d);
    // The confirmation card of the design — amber border, the attention mark, the action as the title and
    // "Not now" next to the amber action button.
    /// <summary>
    /// Builds the card: title with the action and the target app, note, scrollable details, optional image (the panel becomes
    /// its owner and disposes it) and the buttons. Subscribes to the system theme change until Dispose. Create on the UI thread.
    /// </summary>
    public ReviewPanel(string action, string details, Bitmap? picture, string targetName)
    {
        image = picture;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.UserPaint, true);
        Text = Tr("Review this action");
        AccessibleName = Tr("Review this action");
        const int W = 460;
        int textLeft = 64, textWidth = W - textLeft - 16;
        var t = theme.T;
        Piloto.Ui.PlainLabel TextAt(string value, string name, int x, int y, int width, int height, Font font, Color color)
        {
            var label = new Piloto.Ui.PlainLabel { Name = name, Text = value, Font = font, ForeColor = color, BackColor = Color.Transparent,
                AutoEllipsis = true };
            label.SetBounds(Px(x), Px(y), Px(width), Px(height));
            Controls.Add(label); return label;
        }
        var title = TextAt(action + (targetName.Length > 0 ? "  ·  " + targetName : ""), "title", textLeft, 15, textWidth, 20,
            Piloto.Ui.Fonts.Body(Px(14), 600), t.Text);
        var note = TextAt(Tr("Check the active app before continuing. Esc cancels."), "note", textLeft, 36, textWidth, 17,
            Piloto.Ui.Fonts.Body(Px(12)), t.Tertiary);
        int y = 60;
        if (details.Length > 0) y = AddDetails(details, y, textLeft, textWidth);
        if (image != null)
        {
            var shot = new RoundedPicture(image, theme) { Name = "picture", AccessibleName = Tr("Review this action") };
            shot.SetBounds(Px(18), Px(y + 10), Px(W - 34), Px(120));
            Controls.Add(shot);
            y += 10 + 120;
        }
        y += 14;
        binding = TextAt("", "binding", 18, y, 170, 36, Piloto.Ui.Fonts.Mono(Px(12)), t.Tertiary);
        void AddButton(string text, bool allow)
        {
            var button = new Piloto.Ui.PillButton(allow ? Piloto.Ui.PillKind.Amber : Piloto.Ui.PillKind.Outline) { Name = allow ? "allow"
                : "cancel", Text = text, TabStop = false, Theme = theme };
            // The panel never takes the focus: a click answers only once the panel is ready (no accidental press).
            button.MouseClick += (_, e) => { if (ready && e.Button == MouseButtons.Left) Answer?.Invoke(allow); };
            Controls.Add(button);
        }
        AddButton(Tr("Not now"), false); AddButton(Tr("Allow once"), true);
        var buttons = Controls.OfType<Piloto.Ui.PillButton>().ToArray();
        int right = Px(W - 14);
        foreach (var b in buttons.Reverse())
        {
            int width = Math.Max(Px(b.Kind == Piloto.Ui.PillKind.Amber ? 120 : 96), b.NaturalWidth());
            b.SetBounds(right - width, Px(y), width, Px(36));
            right -= width + Px(8);
        }
        binding.Width = Math.Max(1, right - binding.Left);
        ClientSize = new Size(Px(W), Px(y + 36 + 14));
        using (var path = Piloto.Actions.LabelLayout.Rounded(new Rectangle(Point.Empty, ClientSize), Px(18))) Region = new Region(path);
        BackColor = t.Surface; ForeColor = t.Text;
        onTheme = () => { if (IsHandleCreated && !IsDisposed) BeginInvoke(Retheme); };
        Piloto.Bar.BarStyle.Changed += onTheme;
    }
    // The step's details under the note: up to 60 px, scrolling beyond that. Returns the next free y.
    int AddDetails(string details, int y, int textLeft, int textWidth)
    {
        var t = theme.T;
        var font = Piloto.Ui.Fonts.Body(Px(13));
        var size = TextRenderer.MeasureText(details, font, new Size(Px(textWidth), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        int height = Math.Min(Px(60), size.Height);
        var scroll = new Panel { Name = "details", AutoScroll = size.Height > height, BackColor = t.Surface };
        scroll.SetBounds(Px(textLeft), Px(y + 4), Px(textWidth), height);
        theme.Scrollbars(scroll);
        var content = new Piloto.Ui.TextBlock { Text = details, AutoSize = true,
            MaximumSize = new Size(Px(textWidth) - (size.Height > height ? SystemInformation.VerticalScrollBarWidth : 0), 0), Font = font,
            ForeColor = t.Soft, BackColor = t.Surface, Padding = Padding.Empty, Margin = Padding.Empty };
        scroll.Controls.Add(content); Controls.Add(scroll);
        return y + 4 + (int)Math.Ceiling(height * 96d / DeviceDpi) + 2;
    }
    void Retheme()
    {
        theme = Piloto.Bar.BarStyle.SystemTheme();
        var t = theme.T;
        BackColor = t.Surface;
        foreach (Control c in Controls)
        {
            if (c is Piloto.Ui.PillButton b) b.Theme = theme;
            if (c is RoundedPicture p) p.Theme = theme;
            if (c is Piloto.Ui.PlainLabel l) l.ForeColor = l.Name == "title" ? t.Text : t.Tertiary;
            if (c is Panel panel)
            {
                panel.BackColor = t.Surface;
                foreach (Control inner in panel.Controls) { inner.BackColor = t.Surface; inner.ForeColor = t.Soft; }
            }
        }
        Invalidate(true);
        FollowShadow();
    }
    /// <summary>Paints the background, the amber attention mark and the rounded border.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = theme.T;
        g.Clear(t.Surface);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        // The attention mark: a soft amber tile with "!" in a circle.
        var tile = new RectangleF(18 * s, 14 * s, 32 * s, 32 * s);
        using (var path = Piloto.Bar.BarStyle.Rounded(tile, 10 * s)) using (var fill =
            new SolidBrush(Piloto.Ui.Tokens.Over(t.AmberSoft, t.Surface))) g.FillPath(fill, path);
        using (var pen = new Pen(t.AmberText, 2 * s) { StartCap = System.Drawing.Drawing2D.LineCap.Round,
            EndCap = System.Drawing.Drawing2D.LineCap.Round })
        {
            float u = 16 * s / 24f, x = tile.X + 8 * s, y = tile.Y + 8 * s;
            g.DrawEllipse(pen, x + 3 * u, y + 3 * u, 18 * u, 18 * u);
            g.DrawLine(pen, x + 12 * u, y + 8 * u, x + 12 * u, y + 13 * u);
            g.DrawLine(pen, x + 12 * u, y + 17 * u, x + 12.01f * u, y + 17 * u);
        }
        using var edge = new Pen(t.AmberBorder, Math.Max(1, s));
        using var outline = Piloto.Bar.BarStyle.Rounded(new RectangleF(.5f, .5f, Width - 1, Height - 1), 18 * s);
        g.DrawPath(edge, outline);
    }
    void FollowShadow()
    {
        if (!Visible || IsDisposed) return;
        shadow ??= new Piloto.Bar.BarShadow();
        float s = DeviceDpi / 96f;
        var t = theme.T;
        try
        {
            shadow.Follow(this, Bounds, [new(new RectangleF(0, 0, Width, Height), 18 * s, t.Surface, t.AmberBorder, true, Color.Empty)],
                theme, s);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
    // The screen crop of the proposal: rounded corners (12) and a hairline border.
    sealed class RoundedPicture : Control
    {
        readonly Bitmap picture;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal Piloto.Bar.BarStyle Theme { get; set; }
        internal RoundedPicture(Bitmap image, Piloto.Bar.BarStyle theme)
        {
            picture = image; Theme = theme;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw, true);
            AccessibleRole = AccessibleRole.Graphic;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var t = Theme.T;
            g.Clear(t.Surface);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            float s = DeviceDpi / 96f;
            var box = new RectangleF(.5f, .5f, Width - 1, Height - 1);
            using var path = Piloto.Bar.BarStyle.Rounded(box, 12 * s);
            using (var back = new SolidBrush(t.SurfaceLow)) g.FillPath(back, path);
            // Zoom: the whole crop, centred.
            float k = Math.Min(box.Width / picture.Width, box.Height / picture.Height);
            var at = new RectangleF(box.X + (box.Width - picture.Width * k) / 2, box.Y + (box.Height - picture.Height * k) / 2,
                picture.Width * k, picture.Height * k);
            var state = g.Save();
            g.SetClip(path);
            g.DrawImage(picture, at);
            g.Restore(state);
            using var edge = new Pen(t.Border, Math.Max(1, s));
            g.DrawPath(edge, path);
        }
    }
    /// <summary>The panel appears without taking focus from the app that will receive the action.</summary>
    protected override bool ShowWithoutActivation => true;
    // Centred unless that covers the target; then the half opposite the target, then the
    // corners, checking each final rectangle with 80 px of margin around the target.
    /// <summary>
    /// Position of the panel in the work area: centered, unless that covers the target; then the
    /// half opposite the target and then the corners, each with an 80 px margin around the target.
    /// </summary>
    internal static Point Place(Rectangle area, Size size, Point? avoid)
    {
        var centre = new Point(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2);
        if (avoid is not Point target) return centre;
        bool Covers(Point at) => Rectangle.Inflate(new Rectangle(at, size), 80, 80).Contains(target);
        int left = centre.X, topY = area.Y + 16, bottomY = area.Bottom - size.Height - 16, leftX = area.X + 16,
            rightX = area.Right - size.Width - 16;
        bool upper = target.Y < area.Y + area.Height / 2, west = target.X < area.X + area.Width / 2;
        var candidates = new[]
        {
            centre,
            new Point(left, upper ? bottomY : topY),
            new Point(left, upper ? topY : bottomY),
            new Point(west ? rightX : leftX, upper ? bottomY : topY),
            new Point(west ? rightX : leftX, upper ? topY : bottomY),
        };
        return candidates.FirstOrDefault(c => !Covers(c), candidates[^1]);
    }
    /// <summary>Adds WS_EX_NOACTIVATE: clicking the panel does not activate the window.</summary>
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000; return cp; } }
    /// <summary>
    /// Positions the panel (Place) and protects it from screen capture (SetWindowDisplayAffinity); throws if it can't protect it.
    /// </summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // On the monitor of the target (multi-monitor), not always the primary one.
        var area = Screen.FromPoint(Avoid ?? Point.Empty).WorkingArea;
        // Answering a panel over the target leaves the pointer on it; the hover highlight then changes the compared
        // patch and the approved click stops with "The target changed".
        Location = Place(area, Size, Avoid);
        if (!SetWindowDisplayAffinity(Handle, 17)) throw new InvalidOperationException(Tr("Couldn't protect the review from screen capture."));
    }
    /// <summary>
    /// Shows the shadow, registers the global Ctrl+Shift+Enter shortcut (shown in the footer when available) and enables the answers.
    /// </summary>
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Refresh();
        FollowShadow();
        registered = RegisterHotKey(Handle, Id, 0x4006, 13);
        if (registered) binding.Text = "Ctrl + Shift + Enter";
        ready = true;
    }
    /// <summary>Answers WM_MOUSEACTIVATE without activating and treats the global shortcut as "Allow once".</summary>
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = 3; return; }
        if (m.Msg == 0x312 && m.WParam == Id && registered && ready) { Answer?.Invoke(true); return; }
        base.WndProc(ref m);
    }
    /// <summary>Unregisters the shortcut, stops following the theme and disposes the image and the shadow.</summary>
    protected override void Dispose(bool disposing)
    {
        ready = false;
        if (registered && IsHandleCreated) UnregisterHotKey(Handle, Id);
        registered = false;
        Piloto.Bar.BarStyle.Changed -= onTheme;
        if (disposing) { image?.Dispose(); shadow?.Dispose(); }
        base.Dispose(disposing);
    }
}
