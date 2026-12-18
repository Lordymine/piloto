// The page of one settings section and its header, measured in 96-dpi units and scaled by the window's DPI
// (PerMonitorV2). The header derives from ThemedPanel.
using Piloto.Bar;
namespace Piloto.Ui;

/// <summary>
/// A settings section: a header and its cards stacked from top to bottom. It is a <see cref="FlowLayoutPanel"/>
/// (the tests find the pages that way), so it implements <see cref="IThemed"/> on its own instead of deriving from
/// <see cref="ThemedPanel"/>. The settings sections (<c>Piloto.Settings.SettingsSection</c>) derive from it.
/// </summary>
internal class SettingsPage : FlowLayoutPanel, IThemed
{
    /// <summary>Creates an empty page.</summary>
    /// <param name="name">The control name the tests find the page by (e.g. "connectionPage").</param>
    internal SettingsPage(string name)
    {
        Name = name;
        FlowDirection = FlowDirection.TopDown; WrapContents = false;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = Padding.Empty; Padding = Padding.Empty;
    }

    int Px(float n) => ThemedPanel.Px(n, DeviceDpi);

    /// <summary>Adds parts to the page, each with 22 px (96 dpi) of space below.</summary>
    internal void Add(params Control[] parts) { foreach (var p in parts) { p.Margin = new Padding(0, 0, 0, Px(22)); Controls.Add(p); } }

    /// <summary>Makes each part take the page width (notes wrap inside it).</summary>
    /// <param name="width">The width in device pixels.</param>
    internal void Fit(int width)
    {
        SuspendLayout();
        foreach (Control c in Controls)
        {
            c.Margin = new Padding(0, 0, 0, Px(c is Label ? 14 : 22));
            if (c is Label label) { label.AutoSize = true; label.MaximumSize = new Size(width, 0); label.MinimumSize = new Size(0, 0); }
            else c.Width = width;
        }
        ResumeLayout(true);
    }

    /// <inheritdoc/>
    public void Retheme(BarStyle theme) { BackColor = theme.T.Window; }
}

/// <summary>The section title (Space Grotesk 26), the description and an optional action on the right; derived from <c>ThemedPanel</c>.</summary>
internal sealed class SectionHeader : ThemedPanel
{
    /// <summary>The title label.</summary>
    internal readonly Label Title = new TextBlock();

    /// <summary>The description under the title.</summary>
    internal readonly Label Description = new TextBlock();

    /// <summary>The action on the right (e.g. "Check all"); null when there is none.</summary>
    internal Control? Action;

    /// <summary>Creates a header with a title, a description and, if given, the action on the right.</summary>
    internal SectionHeader(string title, string description, Control? action = null)
    {
        Title.Text = title; Description.Text = description; Action = action;
        Controls.Add(Title); Controls.Add(Description);
        if (action != null) Controls.Add(action);
        Margin = Padding.Empty;
    }

    /// <inheritdoc/>
    protected override bool LayoutWhenShown => true;

    /// <inheritdoc/>
    protected override void UpdateFonts() { Title.Font = Fonts.Title(Px(26)); Description.Font = Fonts.Body(Px(14)); }

    /// <inheritdoc/>
    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        ScaleFonts();
        int right = Width;
        if (Action is { Visible: true })
        {
            var size = Action is PillButton pill ? new Size(pill.NaturalWidth(), Px(36)) : Action.GetPreferredSize(Size.Empty);
            Action.SetBounds(Width - size.Width, Px(4), size.Width, size.Height);
            right = Action.Left - Px(16);
        }
        int titleHeight = TextBlock.Measure(Title.Text, Title.Font, right).Height;
        Title.SetBounds(0, 0, Math.Max(1, right), titleHeight);
        int descHeight = TextBlock.Measure(Description.Text, Description.Font, right).Height;
        Description.SetBounds(0, Title.Bottom + Px(6), Math.Max(1, right), descHeight);
        int height = Math.Max(Description.Bottom, Action is { Visible: true } ? Action.Bottom : 0);
        if (Height != height) Height = height;
    }

    /// <inheritdoc/>
    protected override void OnRetheme(BarStyle theme)
    {
        BackColor = Title.BackColor = Description.BackColor = theme.T.Window;
        Title.ForeColor = theme.T.Text; Description.ForeColor = theme.T.Secondary;
    }
}

/// <summary>Helpers for building labels inline.</summary>
internal static class LabelText
{
    /// <summary>Sets the label's text and returns the label itself (for chaining).</summary>
    internal static Label With(this Label label, string text) { label.Text = text; return label; }
}
