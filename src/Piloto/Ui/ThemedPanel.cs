// What the panels of the settings window share — the theme they were last given, the 96-dpi units scaled by the
// window's DPI (PerMonitorV2), the fonts picked once per DPI and the rounded surface they paint.
using System.Drawing.Drawing2D;
using Piloto.Bar;
namespace Piloto.Ui;

/// <summary>A control that follows the Piloto theme: the settings window (<c>SettingsWindow</c>) hands it every new theme.</summary>
internal interface IThemed
{
    /// <summary>Applies a theme (light or dark colours) to the control and its parts; called on the UI thread.</summary>
    void Retheme(BarStyle theme);
}

/// <summary>
/// Base of the settings window's layout panels (<see cref="SectionHeader"/>, <see cref="CardGrid"/>,
/// <see cref="StatusCard"/>, <see cref="SettingsRow"/>, <see cref="LabeledSlider"/>): the theme, the DPI scale and the
/// rounded surface. A derived class implements <see cref="OnRetheme"/> (its colours); it may override
/// <see cref="UpdateFonts"/> (fonts at the current DPI, called by <see cref="ScaleFonts"/> from its layout) and
/// <see cref="LayoutWhenShown"/> (redo the layout every time it becomes visible).
/// </summary>
/// <remarks>
/// The two flowing panels (<see cref="SettingsPage"/> and <see cref="SettingsCard"/>) are <see cref="FlowLayoutPanel"/>s,
/// which a <see cref="Panel"/> base cannot be: they implement <see cref="IThemed"/> and use the static helpers here.
/// </remarks>
internal abstract class ThemedPanel : Panel, IThemed
{
    int fontDpi;

    /// <summary>The last theme applied (the system theme until the window applies one).</summary>
    protected BarStyle Theme { get; private set; } = BarStyle.SystemTheme();

    /// <summary>True when the panel redoes its own layout every time it becomes visible (WinForms does not lay out
    /// a hidden panel, so the size would be stale).</summary>
    protected virtual bool LayoutWhenShown => false;

    /// <summary>A length in 96-dpi units converted to this panel's device pixels.</summary>
    protected int Px(float n) => Px(n, DeviceDpi);

    /// <summary>A length in 96-dpi units converted to device pixels at <paramref name="dpi"/>.</summary>
    internal static int Px(float n, int dpi) => (int)Math.Round(n * dpi / 96d);

    /// <summary>Calls <see cref="UpdateFonts"/> when the DPI changed since the last call (and the first time).</summary>
    protected void ScaleFonts()
    {
        if (fontDpi == DeviceDpi) return;
        fontDpi = DeviceDpi;
        UpdateFonts();
    }

    /// <summary>Sets the fonts of the panel's parts at the current DPI (the base does nothing).</summary>
    protected virtual void UpdateFonts() { }

    /// <summary>Applies the panel's colours for <paramref name="theme"/> (already stored in <see cref="Theme"/>).</summary>
    protected abstract void OnRetheme(BarStyle theme);

    /// <inheritdoc/>
    public void Retheme(BarStyle theme)
    {
        Theme = theme;
        OnRetheme(theme);
    }

    /// <inheritdoc/>
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (LayoutWhenShown && Visible) PerformLayout();
    }

    /// <summary>Paints a card's surface: the parent's colour around it, then the rounded fill and the thin outline.</summary>
    /// <param name="g">Where to paint (turns on anti-aliasing).</param>
    /// <param name="control">The card (size, DPI and parent).</param>
    /// <param name="theme">The colours.</param>
    /// <param name="radius">The corner radius in 96-dpi units.</param>
    internal static void PaintSurface(Graphics g, Control control, BarStyle theme, float radius)
    {
        var t = theme.T;
        g.Clear(control.Parent?.BackColor ?? t.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = control.DeviceDpi / 96f;
        using var path = BarStyle.Rounded(new RectangleF(.5f, .5f, control.Width - 1, control.Height - 1), radius * s);
        using var fill = new SolidBrush(t.Surface);
        using var edge = new Pen(t.Border);
        g.FillPath(fill, path); g.DrawPath(edge, path);
    }
}
