// An on/off switch of the Piloto design (46×28 track, 20 px knob). It is a CheckBox, so
// Checked, CheckedChanged, Name and the CheckBox accessibility stay exactly as the settings code and tests use them.
// Space and Enter toggle it; the focus ring is 2 px in the accent with a 1 px gap; the label lives in the settings row.
using System.Drawing.Drawing2D;
using Piloto.Bar;
namespace Piloto.Ui;

/// <summary>
/// The design's on/off switch (46×28 track, 20 px knob, animated). It is a <c>CheckBox</c>, so Checked, CheckedChanged,
/// Name and accessibility stay as the settings code and the tests use them; Space and Enter toggle it.
/// </summary>
internal sealed class ToggleSwitch : CheckBox
{
    /// <summary>The theme used for painting; it is a field, so assigning does not repaint by itself.</summary>
    internal BarStyle Theme = BarStyle.SystemTheme();
    float knob;          // 0 = off, 1 = on (animated between them)
    readonly System.Windows.Forms.Timer motion = new() { Interval = 15 };
    /// <summary>Creates the switch; a 15 ms timer (on the UI thread) animates the knob to the new state.</summary>
    internal ToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.CheckButton;
        motion.Tick += (_, _) =>
        {
            float target = Checked ? 1 : 0;
            knob += Math.Sign(target - knob) * .2f;
            if (Math.Abs(target - knob) < .2f) { knob = target; motion.Stop(); }
            Invalidate();
        };
    }
    int Px(float n) => (int)Math.Round(n * DeviceDpi / 96d);
    /// <summary>The track plus 3 px around it for the focus ring: 52×34 in 96-dpi units.</summary>
    public override Size GetPreferredSize(Size proposedSize) => new(Px(52), Px(34));
    /// <summary>Puts the knob in the current state without animating and sets the preferred size.</summary>
    protected override void OnCreateControl() { base.OnCreateControl(); knob = Checked ? 1 : 0; Size = GetPreferredSize(Size.Empty); }
    /// <summary>Reapplies the preferred size at the new DPI.</summary>
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Size = GetPreferredSize(Size.Empty); }
    /// <summary>
    /// Notifies accessibility (state and value) and animates the knob; switches directly if there is no handle, the control is hidden or the
    /// system asks for reduced motion.
    /// </summary>
    protected override void OnCheckedChanged(EventArgs e)
    {
        base.OnCheckedChanged(e);
        AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
        AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        if (!IsHandleCreated || !Visible || BarStyle.ReduceMotion) { knob = Checked ? 1 : 0; Invalidate(); return; }
        motion.Start();
    }
    /// <summary>Repaints with the enabled or disabled colours.</summary>
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    /// <summary>Repaints to show the focus ring.</summary>
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    /// <summary>Repaints to remove the focus ring.</summary>
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    /// <summary>Enter is an input key (toggles like Space).</summary>
    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Enter || base.IsInputKey(keyData);
    /// <summary>Enter toggles like a click (raises Click, so settings that apply at once see it).</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Enter toggles like a click (Click is raised, so settings that apply at once see it).
        if (e.KeyCode == Keys.Enter && Enabled) { OnClick(EventArgs.Empty); e.Handled = true; return; }
        base.OnKeyDown(e);
    }
    /// <summary>Paints the track (a blend between border and accent following the animation), the knob and the focus ring.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = Theme.T;
        g.Clear(Parent?.BackColor is { A: 255 } back ? back : t.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float px = DeviceDpi / 96f;
        var track = new RectangleF((Width - 46 * px) / 2, (Height - 28 * px) / 2, 46 * px, 28 * px);
        Color fill = !Enabled ? t.Divider : Blend(t.BorderStrong, t.Accent, knob);
        using (var path = BarStyle.Rounded(track, track.Height / 2))
        using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
        float d = 20 * px, x = track.X + 4 * px + (18 * px) * knob;
        var dot = new RectangleF(x, track.Y + 4 * px, d, d);
        Color ink = !Enabled ? t.Pending : Blend(t.Secondary, t.AccentInk, knob);
        using (var brush = new SolidBrush(ink)) g.FillEllipse(brush, dot);
        if (Focused && ShowFocusCues)
        {
            using var ring = new Pen(t.AccentText, 2 * px);
            using var outline = BarStyle.Rounded(RectangleF.Inflate(track, 2.5f * px, 2.5f * px), track.Height / 2 + 2.5f * px);
            g.DrawPath(ring, outline);
        }
    }
    static Color Blend(Color a, Color b, float k) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
    /// <summary>The screen reader hears the row's name and "On"/"Off" besides the checked state.</summary>
    protected override AccessibleObject CreateAccessibilityInstance() => new SwitchAccessible(this);
    // Screen readers hear the row's name and "On"/"Off" besides the checked state.
    sealed class SwitchAccessible(ToggleSwitch owner) : CheckBoxAccessibleObject(owner)
    {
        public override string? Value => owner.Checked ? Piloto.Infrastructure.I18n.Tr("On") : Piloto.Infrastructure.I18n.Tr("Off");
        public override string? Name => owner.AccessibleName ?? owner.Text;
    }
    /// <summary>Disposes the animation timer.</summary>
    protected override void Dispose(bool disposing) { if (disposing) motion.Dispose(); base.Dispose(disposing); }
}
