// The agent plan in the bar. One row per step with its status, drawn like the
// design's list: a filled accent circle with a tick (done), an accent ring with a dot (in progress) and an empty ring
// (pending). The titles are model text: drawn as plain text, never interpreted.
using System.Drawing.Drawing2D;
using Piloto.Agent;
using Piloto.Infrastructure;
using Piloto.Ui;
namespace Piloto.Bar;

/// <summary>
/// The agent's plan in the bar: one row per step with its status — a filled circle with a tick (done), a ring with
/// a dot (in progress) and an empty ring (pending). The titles are model text: drawn as plain text, never interpreted.
/// </summary>
internal sealed class PlanView : Control
{
    /// <summary>Row height and the gaps between rows (normal and compact), in 96-dpi units.</summary>
    internal const int RowHeight = 20, Gap = 10, CompactGap = 8;
    BarStyle theme;
    PlanItem[] items = [];
    /// <summary>The steps shown now.</summary>
    internal PlanItem[] Items => items;
    /// <summary>The Done state shows the finished plan tighter, between the header and the answer.</summary>
    bool compact;
    /// <summary>Shows the compact plan (Done state); changing it repaints.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Compact { get => compact; set { if (compact == value) return; compact = value; Invalidate(); } }
    /// <summary>Creates the empty list (read by screen readers as a list).</summary>
    internal PlanView(BarStyle style)
    {
        theme = style;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.List;
        AccessibleName = I18n.Tr("Agent plan");
        TabStop = false;
    }
    /// <summary>Changes the theme and repaints.</summary>
    internal void SetTheme(BarStyle style) { theme = style; Invalidate(); }
    /// <summary>Shows a plan (no effect if equal to the current one); the accessible description reads one line per step.</summary>
    internal void Set(PlanItem[] plan)
    {
        if (plan.SequenceEqual(items)) return;
        items = plan;
        // The plan is read by screen readers as one line per step.
        AccessibleDescription = string.Join("; ", items.Select(i => Label(i.Status) + ": " + i.Title));
        Invalidate();
    }
    /// <summary>The translated name of a step status (Done, In progress, Pending).</summary>
    internal static string Label(PlanStatus status) => status switch
    {
        PlanStatus.Done => I18n.Tr("Done"),
        PlanStatus.Active => I18n.Tr("In progress"),
        _ => I18n.Tr("Pending"),
    };
    static int TopPad(bool compact) => compact ? 2 : 14;
    static int BottomPad(bool compact) => compact ? 6 : 16;
    /// <summary>The height, in 96-dpi units, of a plan of count steps (0 when there are none).</summary>
    internal static int Units(int count, bool compact = false) => count == 0 ? 0
        : TopPad(compact) + count * RowHeight + (count - 1) * (compact ? CompactGap : Gap) + BottomPad(compact);
    int Px(float n) => (int)Math.Round(n * DeviceDpi / 96d);

    /// <summary>Draws each step: the status mark and the title (the active step in bold).</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = theme.T;
        g.Clear(Parent?.BackColor is { A: 255 } back ? back : t.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (items.Length == 0) return;
        float s = DeviceDpi / 96f;
        using var regular = Fonts.Body(14 * s);
        using var strong = Fonts.Body(14 * s, 600);
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            int top = Px(TopPad(compact) + i * (RowHeight + (compact ? CompactGap : Gap)));
            var mark = new RectangleF(18 * s, top + 2 * s, 16 * s, 16 * s);
            switch (item.Status)
            {
                case PlanStatus.Done:
                    using (var fill = new SolidBrush(t.Accent)) g.FillEllipse(fill, RectangleF.Inflate(mark, -1 * s, -1 * s));
                    using (var tick = new Pen(t.AccentInk, 1.8f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round,
                        LineJoin = LineJoin.Round })
                        g.DrawLines(tick, new[] { new PointF(mark.X + 5 * s, mark.Y + 8.2f * s),
                            new PointF(mark.X + 7 * s, mark.Y + 10.2f * s), new PointF(mark.X + 11 * s, mark.Y + 6 * s) });
                    break;
                case PlanStatus.Active:
                    using (var ring = new Pen(t.Accent, 1.6f * s)) g.DrawEllipse(ring, RectangleF.Inflate(mark, -1.5f * s, -1.5f * s));
                    using (var dot = new SolidBrush(t.Accent)) g.FillEllipse(dot, RectangleF.Inflate(mark, -5 * s, -5 * s));
                    break;
                default:
                    using (var ring = new Pen(t.Pending, 1.6f * s)) g.DrawEllipse(ring, RectangleF.Inflate(mark, -1.5f * s, -1.5f * s));
                    break;
            }
            var color = item.Status == PlanStatus.Active ? t.Text : t.Tertiary;
            TextRenderer.DrawText(g, item.Title, item.Status == PlanStatus.Active ? strong : regular,
                new Rectangle(Px(44), top, Width - Px(44 + 18), Px(RowHeight)), color,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                    | TextFormatFlags.NoPadding);
        }
    }
}
