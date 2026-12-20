// What the capsule paints itself; a component of the capsule.
using System.Drawing.Drawing2D;
using Piloto.Ui;
namespace Piloto.Bar;

/// <summary>
/// The painted parts of each state: the hairline border (tinted with the highlight while listening), the divider, the five waves of the
/// microphone level, the live dot, the progress ring with the work's title and details, the progress bar and the Done
/// badge. Waves, pulse, ring and sliding segment move at 30 fps only in the moving states, never when Windows
/// asks for fewer animations.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001",
    Justification = "The motion timer is disposed on the bar window's FormClosed, like the capsule's other timers.")]
internal sealed class CapsuleCanvas
{
    const TextFormatFlags Line = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
    readonly CapsuleBar bar;
    readonly Panel ribbon;
    readonly System.Windows.Forms.Timer motion = new() { Interval = 33 };
    long motionStart = Environment.TickCount64;

    /// <summary>Paints on the capsule panel and runs the motion while the window lives.</summary>
    internal CapsuleCanvas(CapsuleBar bar)
    {
        this.bar = bar;
        ribbon = bar.ribbon;
        ribbon.Paint += (_, e) => Paint(e.Graphics);
        motion.Tick += (_, _) => Move();
        bar.Owner.FormClosed += (_, _) => motion.Dispose();
    }

    /// <summary>The Working title (the active step, "Confirm the action"…).</summary>
    internal string WorkTitle { get; private set; } = "";

    /// <summary>The Working details ("Step 2 of 5 · 12 s"…).</summary>
    internal string WorkDetail { get; private set; } = "";

    /// <summary>The plan's progress (0–1), or -1 without a plan (a sliding segment).</summary>
    internal double Progress { get; set; } = -1;

    /// <summary>Where the divider under the header is drawn (96-dpi units), or -1.</summary>
    internal int DividerY { get; set; } = -1;

    /// <summary>Where the progress bar is drawn (96-dpi units), or -1.</summary>
    internal int ProgressY { get; set; } = -1;

    /// <summary>Sets what the Working header says.</summary>
    internal void SetWork(string title, string detail) { WorkTitle = title; WorkDetail = detail; }

    /// <summary>No divider and no progress bar (each layout sets them again).</summary>
    internal void ClearLines() { DividerY = -1; ProgressY = -1; }

    /// <summary>Starts the motion in a moving state (unless it is already running or Windows asks for fewer animations).</summary>
    internal void Animate()
    {
        if (BarStyle.ReduceMotion || motion.Enabled) return;
        motionStart = Environment.TickCount64;
        motion.Start();
    }

    // 30 fps: only the parts that move are painted again; the timer stops outside the moving states.
    void Move()
    {
        var state = bar.barState;
        if (!bar.Owner.Visible || !bar.compact || BarStyle.ReduceMotion
            || state is not (CapsuleBar.BarState.Listening or CapsuleBar.BarState.Working)) { motion.Stop(); return; }
        if (state == CapsuleBar.BarState.Listening) ribbon.Invalidate(new Rectangle(0, 0, ribbon.Width, bar.Px(bar.capsuleHeight)), false);
        else ribbon.Invalidate(new Rectangle(0, 0, bar.Px(52), bar.Px(CapsuleBar.HeaderHeight)), false);
        if (state == CapsuleBar.BarState.Working
            && ProgressY > 0) ribbon.Invalidate(new Rectangle(0, bar.Px(ProgressY), ribbon.Width, bar.Px(3)), false);
    }

    void Paint(Graphics g)
    {
        if (!bar.compact) return;
        var t = bar.Theme.T;
        float s = bar.Scale();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        int capsule = Math.Min(ribbon.Height, bar.Px(bar.capsuleHeight));
        float seconds = (Environment.TickCount64 - motionStart) / 1000f;
        bool still = BarStyle.ReduceMotion;
        if (DividerY > 0)
        {
            using var line = new Pen(t.Divider);
            g.DrawLine(line, bar.Px(18), bar.Px(DividerY), ribbon.Width - bar.Px(18), bar.Px(DividerY));
        }
        if (bar.Slim && bar.barState != CapsuleBar.BarState.Ready)
        {
            using var ring = new Pen(t.Accent, 2.5f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(ring, 12 * s, 12 * s, 14 * s, 14 * s, still ? -45 : seconds * 360 % 360, 260);
            if (bar.barState == CapsuleBar.BarState.Working)
                TextRenderer.DrawText(g, Piloto.App.PilotContext.Tr("Working"), Fonts.Body(bar.Px(14), 600),
                    new Rectangle(bar.Px(34), 0, bar.Px(bar.DisplayWidth - 69), capsule), t.Text,
                    Line | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
        else switch (bar.barState)
        {
            case CapsuleBar.BarState.Listening when bar.Conversation.Conversing: PaintLive(g, s, seconds, still); break;
            case CapsuleBar.BarState.Listening: PaintWaves(g, s, seconds, still, capsule); break;
            case CapsuleBar.BarState.Working: PaintWork(g, s, seconds, still); break;
            case CapsuleBar.BarState.Done: PaintDone(g, s); break;
        }
        // The capsule's hairline: the accent-tinted border while listening.
        using var edge = new Pen(bar.barState == CapsuleBar.BarState.Listening ? t.ListenBorder : t.Border, Math.Max(1, s));
        using var outline = BarStyle.Rounded(new RectangleF(.5f, .5f, ribbon.Width - 1, capsule - 1), Tokens.RadiusBar * s);
        g.DrawPath(edge, outline);
    }

    // "Live": a teal dot pulsing (still when Windows asks for fewer animations), centred on the header row
    // (64 px), whatever is shown below it.
    void PaintLive(Graphics g, float s, float seconds, bool still)
    {
        var t = bar.Theme.T;
        var center = new PointF(30 * s, 32 * s);
        float p = still ? 0 : seconds % 1.6f / 1.6f;
        if (!still)
        {
            float r = (6 + p * 9) * s;
            using var pulse = new SolidBrush(Color.FromArgb((int)(110 * (1 - p)), t.Accent));
            g.FillEllipse(pulse, center.X - r, center.Y - r, r * 2, r * 2);
        }
        using var core = new SolidBrush(t.Accent);
        g.FillEllipse(core, center.X - 6 * s, center.Y - 6 * s, 12 * s, 12 * s);
    }

    // Five bars from the microphone level, moving only while listening, and the pulse around the
    // stop-listening button (1.4 s, fading out over 10 px).
    void PaintWaves(Graphics g, float s, float seconds, bool still, int capsule)
    {
        var t = bar.Theme.T;
        int[] heights = [14, 24, 18, 28, 12];
        float[] delays = [0, .1f, .2f, .3f, .15f];
        float level = Math.Clamp(bar.Owner.Widgets.Meter.Value / 45f, .25f, 1f);
        using (var barFill = new SolidBrush(t.Accent))
            for (int i = 0; i < 5; i++)
            {
                float k = still ? .8f : .35f + .65f * (.5f + .5f * MathF.Sin((seconds / .5f + delays[i] * 2) * MathF.PI));
                float h = Math.Max(3, heights[i] * (still ? k : .3f + .7f * k * level)) * s;
                var r = new RectangleF((18 + i * 6) * s, capsule / 2f - h / 2, 3 * s, h);
                using var path = BarStyle.Rounded(r, 1.5f * s);
                g.FillPath(barFill, path);
            }
        var go = bar.Mic.Button;
        if (still || !go.Visible) return;
        float p = seconds % 1.4f / 1.4f;
        var ring = RectangleF.Inflate(go.Bounds, p * 10 * s, p * 10 * s);
        using var pulse = new SolidBrush(Color.FromArgb((int)(115 * (1 - p)), t.Accent));
        using var ringPath = BarStyle.Rounded(ring, (14 + p * 10) * s);
        g.FillPath(pulse, ringPath);
    }

    // The progress ring (a turning quarter arc), the work's title and details, and the progress bar or the segment
    // sliding along it when there is no plan yet.
    void PaintWork(Graphics g, float s, float seconds, bool still)
    {
        var t = bar.Theme.T;
        const int header = CapsuleBar.HeaderHeight;
        var ring = new RectangleF(20 * s, (header / 2f - 9) * s, 18 * s, 18 * s);
        using (var track = new Pen(t.Border, 2.4f * s)) g.DrawEllipse(track, ring);
        using (var arc = new Pen(t.Accent, 2.4f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(arc, ring, still ? -90 : -90 + seconds * 300 % 360, 90);
        int right = (bar.Approve.Visible ? bar.Approve.Left : bar.StopButton.Left) - bar.Px(12);
        using (var titleFont = Fonts.Body(15 * s, 500))
        using (var small = Fonts.Body(12 * s))
        {
            TextRenderer.DrawText(g, WorkTitle, titleFont,
                new Rectangle(bar.Px(52), bar.Px(header / 2 - 20), Math.Max(1, right - bar.Px(52)), bar.Px(22)), t.Text,
                Line | TextFormatFlags.EndEllipsis | TextFormatFlags.Bottom);
            TextRenderer.DrawText(g, WorkDetail, small,
                new Rectangle(bar.Px(52), bar.Px(header / 2 + 3), Math.Max(1, right - bar.Px(52)), bar.Px(17)), t.Tertiary,
                Line | TextFormatFlags.EndEllipsis | TextFormatFlags.Top);
        }
        if (ProgressY <= 0) return;
        using var trackFill = new SolidBrush(t.Divider);
        g.FillRectangle(trackFill, 0, bar.Px(ProgressY), ribbon.Width, bar.Px(3));
        using var fill = new SolidBrush(t.Accent);
        if (Progress >= 0)
        {
            g.FillRectangle(fill, 0, bar.Px(ProgressY), (int)(ribbon.Width * Math.Clamp(Progress, 0, 1)), bar.Px(3));
            return;
        }
        // No plan yet: a segment sliding along the track.
        float w = ribbon.Width * .28f, x = still ? 0 : (seconds * .6f % 1.28f - .28f) * ribbon.Width;
        g.FillRectangle(fill, x, bar.Px(ProgressY), w, bar.Px(3));
    }

    // The Done badge (a tick on the accent tint), "Completed" and the steps and time on the right.
    void PaintDone(Graphics g, float s)
    {
        var t = bar.Theme.T;
        var badge = new RectangleF(18 * s, 18 * s, 26 * s, 26 * s);
        using (var path = BarStyle.Rounded(badge, 9 * s)) using (var fill =
            new SolidBrush(Tokens.Over(Color.FromArgb(31, t.Accent), t.Surface))) g.FillPath(fill, path);
        using (var tick = new Pen(t.AccentText, 2 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            float x = badge.X + 6 * s, y = badge.Y + 6 * s, u = 14 * s / 16f;
            g.DrawLines(tick, new[] { new PointF(x + 3.5f * u, y + 8.5f * u), new PointF(x + 6.5f * u, y + 11.5f * u),
                new PointF(x + 12.5f * u, y + 4.5f * u) });
        }
        using var heading = Fonts.Title(17 * s);
        using var small = Fonts.Body(12 * s);
        var meta = bar.DoneMeta();
        int metaWidth = meta.Length == 0 ? 0 : TextRenderer.MeasureText(g, meta, small, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, Piloto.Infrastructure.I18n.Tr("Completed"), heading,
            new Rectangle(bar.Px(54), bar.Px(18), Math.Max(1, ribbon.Width - bar.Px(54 + 18 + 12) - metaWidth), bar.Px(26)), t.Text,
            Line | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (meta.Length > 0)
            TextRenderer.DrawText(g, meta, small, new Rectangle(ribbon.Width - bar.Px(18) - metaWidth, bar.Px(18), metaWidth, bar.Px(26)),
                t.Tertiary,
                Line | TextFormatFlags.VerticalCenter);
    }
}
