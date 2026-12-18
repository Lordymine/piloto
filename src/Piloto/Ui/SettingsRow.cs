// A row of the settings window and the agent's labeled sliders, measured in 96-dpi units
// and scaled by the window's DPI (PerMonitorV2), so text never overlaps or gets cut at 100, 125 or 150 %.
// The other panels are in SettingsPage.cs and SettingsCards.cs; both derive from ThemedPanel.
using System.Drawing.Drawing2D;
using Piloto.Bar;
namespace Piloto.Ui;

/// <summary>
/// A label (and hints) on the left and its controls on the right, or below for wide fields. Text boxes get the design's
/// rounded frame, painted by the row (accent border when focused).
/// </summary>
internal sealed class SettingsRow : ThemedPanel
{
    /// <summary>The row's label.</summary>
    internal readonly Label Title = new TextBlock();
    /// <summary>The notes under the label.</summary>
    internal readonly List<Label> Hints = [];
    /// <summary>The lines of controls on the right (each line right-aligned).</summary>
    internal readonly List<Control[]> RightLines = [];
    /// <summary>The lines of wide controls under the label.</summary>
    internal readonly List<Control[]> Below = [];
    /// <summary>The width of the fields (text boxes and lists) on the right, in 96-dpi units.</summary>
    internal int FieldWidth = 260;
    /// <summary>Wide fields go below the label.</summary>
    internal bool Stacked;
    /// <summary>A row outside a card (on the window background).</summary>
    internal bool Flat;
    readonly List<(Rectangle Frame, TextBox Box)> frames = [];

    /// <summary>Creates a row with the label and the controls on the right.</summary>
    internal SettingsRow(string title, params Control[] right)
    {
        Title.Text = title;
        Controls.Add(Title);
        Title.TextChanged += (_, _) => PerformLayout();
        if (right.Length > 0) AddRight(right);
        Margin = Padding.Empty;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.UserPaint, true);
    }

    /// <summary>Adds notes under the label (the row lays out again when their text changes).</summary>
    internal SettingsRow Hint(params Label[] hints)
    {
        foreach (var h in hints)
        {
            h.AutoSize = false;
            h.UseMnemonic = false;
            Hints.Add(h);
            Controls.Add(h);
            h.TextChanged += (_, _) => PerformLayout();
        }
        return this;
    }

    /// <summary>Adds a line of controls on the right.</summary>
    internal SettingsRow AddRight(params Control[] line) { RightLines.Add(line); foreach (var c in line) Hook(c); return this; }

    /// <summary>Adds a line of controls under the label.</summary>
    internal SettingsRow AddBelow(params Control[] line) { Below.Add(line); foreach (var c in line) Hook(c); return this; }

    void Hook(Control c)
    {
        Controls.Add(c);
        // A button whose text changes later (Test, Check…) changes width: lay the row out again so it stays right-aligned.
        if (c is PillButton) c.TextChanged += (_, _) => PerformLayout();
        if (c is TextBox box)
        {
            box.BorderStyle = BorderStyle.None;
            box.GotFocus += (_, _) => Invalidate(); box.LostFocus += (_, _) => Invalidate(); box.EnabledChanged += (_, _) => Invalidate();
        }
        // Accessible names for the row's controls default to the row's label.
        if (string.IsNullOrEmpty(c.AccessibleName) && c is not (Label or PillButton)) c.AccessibleName = Title.Text;
    }

    static readonly TextFormatFlags Wrap = TextBlock.Flags;

    Size Natural(Control c, int available)
    {
        switch (c)
        {
            case TextBox { Multiline: true } box: return new Size(available, Math.Max(Px(84), box.Height));
            case TextBox: return new Size(Math.Min(available, Px(FieldWidth)), Px(40));
            case ComboBox: return new Size(Math.Min(available, Px(FieldWidth)), c.Height);
            case PillButton pill: return new Size(Math.Min(available, pill.NaturalWidth()), Px(36));
            case CardGrid grid: return new Size(available, grid.Measure(available));
            case Label label when label is not KeyCap:
                var size = TextRenderer.MeasureText(label.Text, label.Font, new Size(available, int.MaxValue), Wrap);
                return new Size(Math.Min(available, size.Width), size.Height);
            default:
                var p = c.GetPreferredSize(Size.Empty);
                return new Size(Math.Min(available, p.Width), p.Height);
        }
    }

    /// <inheritdoc/>
    protected override bool LayoutWhenShown => true;

    /// <inheritdoc/>
    protected override void UpdateFonts()
    {
        Title.Font = Fonts.Body(Px(14), 500);
        foreach (var h in Hints) h.Font = Fonts.Body(Px(12));
        foreach (var line in RightLines.Concat(Below)) foreach (var c in line) if (c is TextBox box) box.Font = Fonts.Body(Px(14));
    }

    /// <inheritdoc/>
    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (!Visible || Width <= 0) return;
        ScaleFonts();
        frames.Clear();
        int pad = Px(14);
        int bottom = pad + LayoutTop(pad);
        foreach (var raw in Below) bottom = LayoutBelow(raw, bottom);
        int total = bottom + pad;
        if (Height != total) Height = total;
        Invalidate();
    }

    // The label and hints on the left, the right column's lines right-aligned; returns the block's height.
    int LayoutTop(int pad)
    {
        int gap = Px(16);
        // The right column: one line per entry, its controls side by side, right-aligned.
        var lines = RightLines.Select(l => l.Where(c => c.Visible).ToArray()).Where(l => l.Length > 0).ToList();
        int fieldMax = Stacked ? 0 : (int)(Width * .55);
        var sizes = lines.Select(l => l.Select(c => Natural(c, fieldMax)).ToArray()).ToList();
        int rightWidth = sizes.Count == 0 ? 0 : sizes.Max(s => s.Sum(x => x.Width) + Px(8) * (s.Length - 1));
        int rightHeight = sizes.Count == 0 ? 0 : sizes.Sum(s => s.Max(x => x.Height)) + Px(8) * (sizes.Count - 1);
        int textWidth = Math.Max(Px(120), Width - (rightWidth > 0 ? rightWidth + gap : 0));
        int titleHeight = Title.Text.Length == 0 ? 0
            : TextRenderer.MeasureText(Title.Text, Title.Font, new Size(textWidth, int.MaxValue), Wrap).Height;
        var hints = Hints.Where(h => h.Visible && h.Text.Length > 0).ToList();
        int textHeight = titleHeight + hints.Sum(h => TextRenderer.MeasureText(h.Text, h.Font, new Size(textWidth, int.MaxValue), Wrap)
            .Height + Px(2));
        int block = Math.Max(textHeight, rightHeight);
        int textTop = pad + (block - textHeight) / 2;
        Title.SetBounds(0, textTop, textWidth, titleHeight);
        int y = Title.Bottom;
        foreach (var h in Hints)
        {
            if (!h.Visible || h.Text.Length == 0) continue;
            int height = TextRenderer.MeasureText(h.Text, h.Font, new Size(textWidth, int.MaxValue), Wrap).Height;
            h.SetBounds(0, y + Px(2), textWidth, height);
            y = h.Bottom;
        }
        int ry = pad + (block - rightHeight) / 2;
        for (int i = 0; i < lines.Count; i++)
        {
            int lineHeight = sizes[i].Max(s => s.Height);
            int x = Width;
            for (int j = lines[i].Length - 1; j >= 0; j--)
            {
                var size = sizes[i][j];
                x -= size.Width;
                Place(lines[i][j], new Rectangle(x, ry + (lineHeight - size.Height) / 2, size.Width, size.Height));
                x -= Px(8);
            }
            ry += lineHeight + Px(8);
        }
        return block;
    }

    // One line of wide fields under the label, full width (the last control of a line stretches); returns its bottom.
    int LayoutBelow(Control[] raw, int bottom)
    {
        var line = raw.Where(c => c.Visible).ToArray();
        if (line.Length == 0) return bottom;
        bottom += Px(10);
        var naturals = line.Select(c => Natural(c, Width)).ToArray();
        // Equal columns (the agent's two limits), or one stretching field.
        if (line.All(c => c is LabeledSlider))
        {
            int column = (Width - Px(24) * (line.Length - 1)) / line.Length;
            for (int j = 0; j < line.Length; j++) Place(line[j], new Rectangle(j * (column + Px(24)), bottom, column, Px(56)));
            return bottom + Px(56);
        }
        int stretch = line.Length == 1 ? 0 : Array.FindIndex(line, c => c is TextBox or ComboBox or Meter or Slider);
        if (stretch >= 0)
        {
            int others = naturals.Where((_, i) => i != stretch).Sum(n => n.Width) + Px(8) * (line.Length - 1);
            naturals[stretch] = new Size(Math.Max(Px(60), Width - others), naturals[stretch].Height);
        }
        int lineHeight = naturals.Max(n => n.Height), x = 0;
        for (int j = 0; j < line.Length; j++)
        {
            Place(line[j], new Rectangle(x, bottom + (lineHeight - naturals[j].Height) / 2, naturals[j].Width, naturals[j].Height));
            x += naturals[j].Width + Px(8);
        }
        return bottom + lineHeight;
    }

    // Text boxes sit inside a 40 px rounded frame (12 px inside it); other controls take their slot.
    void Place(Control c, Rectangle slot)
    {
        if (c is TextBox box)
        {
            frames.Add((slot, box));
            int inset = Px(12), h = box.Multiline ? slot.Height - Px(20) : box.PreferredHeight;
            box.SetBounds(slot.X + inset, box.Multiline ? slot.Y + Px(10) : slot.Y + (slot.Height - h) / 2, slot.Width - inset * 2, h);
            return;
        }
        c.SetBounds(slot.X, slot.Y, slot.Width, slot.Height);
    }

    /// <summary>The frames of this row's text boxes (tests and UI audit).</summary>
    internal IReadOnlyList<(Rectangle Frame, TextBox Box)> Frames => frames;

    /// <inheritdoc/>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = Theme.T;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        foreach (var (frame, box) in frames)
        {
            if (!box.Visible) continue;
            using var path = BarStyle.Rounded(new RectangleF(frame.X + .5f, frame.Y + .5f, frame.Width - 1, frame.Height - 1),
                Tokens.RadiusField * s);
            using var fill = new SolidBrush(box.Enabled ? t.SurfaceLow : t.Window);
            bool focused = box.Focused;
            using var edge = new Pen(focused ? t.AccentText : t.BorderStrong, focused ? 1.6f * s : 1);
            g.FillPath(fill, path); g.DrawPath(edge, path);
        }
    }

    /// <inheritdoc/>
    protected override void OnRetheme(BarStyle theme)
    {
        var t = theme.T;
        var back = Flat ? t.Window : t.Surface;
        BackColor = Title.BackColor = back;
        Title.ForeColor = t.Text;
        foreach (var h in Hints) { h.BackColor = back; h.ForeColor = h.Tag as string == "danger" ? t.Danger : t.Tertiary; }
        foreach (var line in RightLines.Concat(Below))
            foreach (var c in line)
            {
                if (c is TextBox box) { box.BackColor = box.Enabled ? t.SurfaceLow : t.Window; box.ForeColor = t.Text; }
                else if (c is Label label and not KeyCap) { label.BackColor = back; label.ForeColor = t.Tertiary; }
            }
        Invalidate();
    }
}

/// <summary>One of the agent's limits: a name, the value in JetBrains Mono (accent) and the slider under them.</summary>
internal sealed class LabeledSlider : ThemedPanel
{
    readonly Label name = new TextBlock(), value = new PlainLabel { TextAlign = ContentAlignment.MiddleRight };
    readonly Slider slider;
    readonly Func<int, string> format;

    /// <summary>Creates a slider block.</summary>
    /// <param name="title">The limit's name.</param>
    /// <param name="control">The slider (owned by the section).</param>
    /// <param name="text">How the value is shown (e.g. "5 min").</param>
    internal LabeledSlider(string title, Slider control, Func<int, string> text)
    {
        slider = control; format = text; name.Text = title;
        Controls.AddRange([name, value, slider]);
        Margin = Padding.Empty;
    }

    /// <summary>Shows the slider's current value and repaints.</summary>
    public override void Refresh() { value.Text = format(slider.Value); base.Refresh(); }

    /// <inheritdoc/>
    protected override void UpdateFonts() { name.Font = Fonts.Body(Px(14), 500); value.Font = Fonts.Mono(Px(14)); }

    /// <inheritdoc/>
    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        ScaleFonts();
        value.Text = format(slider.Value);
        int vw = TextRenderer.MeasureText(value.Text + "0", value.Font).Width;
        name.SetBounds(0, 0, Width - vw, Px(22));
        value.SetBounds(Width - vw, 0, vw, Px(22));
        slider.SetBounds(-Px(10), Px(26), Width + Px(20), Px(28));
    }

    /// <inheritdoc/>
    protected override void OnRetheme(BarStyle theme)
    {
        var t = theme.T;
        BackColor = name.BackColor = value.BackColor = t.Surface;
        name.ForeColor = t.Text; value.ForeColor = t.AccentText;
        slider.Theme = theme;
    }
}
