// Small display and input controls of the Piloto design.
//  • KeyCap: a shortcut drawn as keys (JetBrains Mono, raised bottom edge), e.g. "Ctrl + Space" → [Ctrl] [Space].
//  • Meter: the microphone level as a row of bars (accent up to the level, the track after it).
//  • Slider: a value on a track with the accent thumb; arrows, Page Up/Down, Home and End move it.
using System.Drawing.Drawing2D;
using Piloto.Bar;
namespace Piloto.Ui;

/// <summary>
/// A shortcut drawn as keys (JetBrains Mono, raised bottom edge), e.g. "Ctrl + Space" → [Ctrl] [Space]; the keys are
/// right-aligned.
/// </summary>
internal sealed class KeyCap : Label
{
    BarStyle theme = BarStyle.SystemTheme();
    /// <summary>Creates the key label, without auto size (the layout uses <c>GetPreferredSize</c>).</summary>
    internal KeyCap()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        UseMnemonic = false;
        AccessibleRole = AccessibleRole.StaticText;
    }
    /// <summary>The theme used for painting (light or dark); assigning repaints. Hidden from the designer.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal BarStyle Theme { get => theme; set { theme = value; Invalidate(); } }
    int Px(float n) => (int)Math.Round(n * DeviceDpi / 96d);
    /// <summary>The keys of a shortcut label split on '+', in the UI language ("Space" → "Espaço" in Portuguese).</summary>
    internal static string[] Keys(string text) =>
        (text ?? "").Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(k => k switch { "Space" => Piloto.Infrastructure.I18n.Tr("Space"), "Enter" => "Enter", "Shift" => "Shift", _ => k })
        .ToArray();
    string[] Caps => Keys(Text).Length > 1 || Text.Contains('+') ? Keys(Text) : [Text];
    /// <summary>
    /// The width of all the keys (text + 20 px each) with 6 px between them; 32 px tall. Scaled 96-dpi units.
    /// </summary>
    public override Size GetPreferredSize(Size proposedSize)
    {
        using var font = Fonts.Mono(Px(13));
        var caps = Caps;
        int w = caps.Sum(c => TextRenderer.MeasureText(c, font, Size.Empty, TextFormatFlags.NoPadding).Width + Px(20))
            + Math.Max(0, caps.Length - 1) * Px(6);
        return new Size(w + Px(2), Px(32));
    }
    /// <summary>The text becomes the accessible name; repaints.</summary>
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); AccessibleName = Text; Invalidate(); }
    /// <summary>Paints each key (low background, outline and thick bottom edge) with the text centred.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = theme.T;
        g.Clear(Parent?.BackColor is { A: 255 } back ? back : t.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        using var font = Fonts.Mono(Px(13));
        var caps = Caps;
        int total = GetPreferredSize(Size.Empty).Width - Px(2);
        float x = Width - total - 1;
        foreach (var cap in caps)
        {
            int w = TextRenderer.MeasureText(cap, font, Size.Empty, TextFormatFlags.NoPadding).Width + Px(20);
            var key = new RectangleF(x + .5f, (Height - 30 * s) / 2 + .5f, w - 1, 30 * s - 1);
            using (var path = BarStyle.Rounded(key, 8 * s))
            {
                using var fill = new SolidBrush(t.SurfaceLow);
                using var edge = new Pen(t.BorderStrong, 1);
                g.FillPath(fill, path); g.DrawPath(edge, path);
                // The raised bottom edge (border-bottom: 3px).
                var clip = g.Save();
                g.SetClip(new RectangleF(key.X - 1, key.Bottom - 3 * s, key.Width + 2, 3 * s + 1));
                using var thick = new Pen(t.BorderStrong, 2.5f * s);
                using var inner = BarStyle.Rounded(RectangleF.Inflate(key, -1 * s, -1 * s), 7 * s);
                g.DrawPath(thick, inner);
                g.Restore(clip);
            }
            TextRenderer.DrawText(g, cap, font, Rectangle.Round(new RectangleF(key.X, key.Y - 1 * s, key.Width, key.Height)), t.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            x += w + 6 * s;
        }
    }
}

/// <summary>
/// The microphone level as a row of bars (accent up to the level, the track after it), in the voice shape of the design's sample.
/// </summary>
internal sealed class Meter : Control
{
    BarStyle theme = BarStyle.SystemTheme();
    int level;
    /// <summary>How many bars to draw (default 24).</summary>
    internal int Bars = 24;
    /// <summary>Creates the meter outside the Tab order, with the accessible role of a progress bar.</summary>
    internal Meter()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        AccessibleRole = AccessibleRole.ProgressBar;
        AccessibleName = Piloto.Infrastructure.I18n.Tr("Microphone level");
    }
    /// <summary>The theme used for painting (light or dark); assigning repaints. Hidden from the designer.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal BarStyle Theme { get => theme; set { theme = value; Invalidate(); } }
    /// <summary>180×24 in 96-dpi units, scaled by the control's DPI.</summary>
    public override Size GetPreferredSize(Size proposedSize) =>
        new((int)Math.Round(180 * DeviceDpi / 96d), (int)Math.Round(24 * DeviceDpi / 96d));
    /// <summary>The level from 0 to 100 (values outside are clamped); changing it updates the accessible description ("N%") and repaints.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int Level
    {
        get => level;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (value == level) return;
            level = value;
            AccessibleDescription = value + "%";
            Invalidate();
        }
    }
    // The bar heights of the design's sample (a soft voice shape), scaled to the control's height.
    static readonly int[] Shape = [3, 5, 4, 8, 12, 9, 14, 18, 11, 7, 10, 16, 20, 13, 8, 6, 9, 5, 4, 6, 3, 4, 3, 2];
    /// <summary>Paints the bars with the sample heights, lit up to the level.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = theme.T;
        g.Clear(Parent?.BackColor is { A: 255 } back ? back : t.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        float gap = 3 * s, w = (Width - gap * (Bars - 1)) / Bars;
        int lit = (int)Math.Round(Bars * level / 100d);
        for (int i = 0; i < Bars; i++)
        {
            float h = Math.Max(2 * s, Shape[i % Shape.Length] / 20f * (Height - 2));
            var r = new RectangleF(i * (w + gap), (Height - h) / 2, w, h);
            using var path = BarStyle.Rounded(r, Math.Min(2 * s, w / 2));
            using var fill = new SolidBrush(i < lit ? t.Accent : t.BorderStrong);
            g.FillPath(fill, path);
        }
    }
}

/// <summary>
/// A value on a track with the accent thumb; dragging, arrows, Page Up/Down, Home and End move it; the screen reader reads and sets the value.
/// </summary>
internal sealed class Slider : Control
{
    BarStyle theme = BarStyle.SystemTheme();
    int minimum, maximum = 100, value, step = 1, large = 5;
    bool dragging, hover;
    /// <summary>Raised when <c>Value</c> changes (drag, keyboard or code); <c>Display</c> does not raise it.</summary>
    internal event Action? ValueChanged;
    /// <summary>Creates the control with range 0–100, step 1 and page 5.</summary>
    internal Slider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.Slider;
    }
    /// <summary>The theme used for painting (light or dark); assigning repaints. Hidden from the designer.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal BarStyle Theme { get => theme; set { theme = value; Invalidate(); } }
    /// <summary>Sets the minimum, maximum, arrow step and page step; the current value is clamped to the new range.</summary>
    internal void Range(int min, int max, int small = 1, int page = 5)
    {
        minimum = min;
        maximum = Math.Max(min, max);
        step = small;
        large = page;
        Value = value;
    }
    /// <summary>The value, clamped to the range; changing it notifies accessibility, repaints and raises <c>ValueChanged</c>.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int Value
    {
        get => value;
        set
        {
            value = Math.Clamp(value, minimum, maximum);
            if (value == this.value) return;
            this.value = value;
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            Invalidate();
            ValueChanged?.Invoke();
        }
    }
    /// <summary>Sets the value without raising <c>ValueChanged</c> (hydration from the saved settings).</summary>
    internal void Display(int v) { value = Math.Clamp(v, minimum, maximum); Invalidate(); }
    float Px(float n) => n * DeviceDpi / 96f;
    RectangleF Track => new(Px(10), Height / 2f - Px(2), Width - Px(20), Px(4));
    float Fraction => maximum == minimum ? 0 : (value - minimum) / (float)(maximum - minimum);
    void SetFrom(int x)
    {
        var track = Track;
        float f = Math.Clamp((x - track.X) / Math.Max(1, track.Width), 0, 1);
        Value = (int)Math.Round(minimum + f * (maximum - minimum));
    }
    /// <summary>Focuses, captures the mouse and moves the value to the clicked point (if enabled).</summary>
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled) return;
        Focus();
        dragging = true;
        Capture = true;
        SetFrom(e.X);
    }
    /// <summary>While dragging, the value follows the mouse.</summary>
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (dragging) SetFrom(e.X); }
    /// <summary>Ends the drag and releases the mouse capture.</summary>
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragging = false; Capture = false; }
    /// <summary>Turns on hover (bigger thumb) and repaints.</summary>
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    /// <summary>Turns off hover and repaints.</summary>
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
    /// <summary>Arrows, Home, End, Page Up and Page Down are input keys.</summary>
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End
        or Keys.PageUp or Keys.PageDown || base.IsInputKey(keyData);
    /// <summary>Arrows change one step, Page Up/Down one page, Home and End go to the ends.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Enabled) { base.OnKeyDown(e); return; }
        int? next = e.KeyCode switch
        {
            Keys.Left or Keys.Down => value - step, Keys.Right or Keys.Up => value + step,
            Keys.PageDown => value - large, Keys.PageUp => value + large, Keys.Home => minimum, Keys.End => maximum, _ => null,
        };
        if (next is int n) { Value = n; e.Handled = true; return; }
        base.OnKeyDown(e);
    }
    /// <summary>Repaints to show the focus ring.</summary>
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    /// <summary>Repaints to remove the focus ring.</summary>
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    /// <summary>Repaints with the enabled or disabled colours.</summary>
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    /// <summary>Paints the track, the part filled up to the value, the focus ring and the thumb.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = theme.T;
        g.Clear(Parent?.BackColor is { A: 255 } back ? back : t.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var track = Track;
        using (var path = BarStyle.Rounded(track, track.Height / 2)) using (var fill =
            new SolidBrush(t.BorderStrong)) g.FillPath(fill, path);
        var done = new RectangleF(track.X, track.Y, track.Width * Fraction, track.Height);
        if (done.Width > 0) using (var path = BarStyle.Rounded(done, track.Height / 2)) using (var fill =
            new SolidBrush(Enabled ? t.Accent : t.Pending)) g.FillPath(fill, path);
        float cx = track.X + track.Width * Fraction, r = Px(hover || dragging ? 9 : 8);
        if (Focused && ShowFocusCues)
        {
            using var ring = new Pen(t.AccentText, Px(2));
            g.DrawEllipse(ring, cx - r - Px(3), Height / 2f - r - Px(3), (r + Px(3)) * 2, (r + Px(3)) * 2);
        }
        using (var knob = new SolidBrush(Enabled ? t.Accent : t.Pending)) g.FillEllipse(knob, cx - r, Height / 2f - r, r * 2, r * 2);
        using (var inner = new SolidBrush(t.AccentInk)) g.FillEllipse(inner, cx - Px(3), Height / 2f - Px(3), Px(6), Px(6));
    }
    /// <summary>Exposes the value as text, which the screen reader can also set.</summary>
    protected override AccessibleObject CreateAccessibilityInstance() => new SliderAccessible(this);
    sealed class SliderAccessible(Slider owner) : ControlAccessibleObject(owner)
    {
        public override string? Value
        {
            get => owner.Value.ToString(System.Globalization.CultureInfo.CurrentCulture);
            set { if (int.TryParse(value, out var v)) owner.Value = v; }
        }
    }
}
