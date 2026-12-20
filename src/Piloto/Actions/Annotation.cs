// Per-pixel alpha without taking focus.
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Piloto.Ui;
namespace Piloto.Actions;

/// <summary>
/// Transparent full-screen window, always on top, that draws the annotations
/// (<c>label</c>, <c>box</c>, <c>line</c>) with per-pixel alpha, without taking focus and without receiving clicks.
/// </summary>
/// <remarks>Created on demand by <c>Desktop/DesktopDriver</c> (Mark); runs on the UI thread.</remarks>
internal class Annotation : Form
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(nint handle, nint dest, ref Point origin, ref Size size, nint source, ref Point start, uint key,
        ref uint blend, uint flags);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    readonly Rectangle screen;
    readonly List<Piloto.Actions.Step> marks = [];
    /// <summary>Creates the window covering the monitor's rectangle (physical pixels); it only appears on the first Add.</summary>
    public Annotation(Rectangle screen)
    {
        this.screen = screen;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = screen;
    }
    /// <inheritdoc/>
    protected override bool ShowWithoutActivation => true;
    /// <inheritdoc/>
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08080020; return cp; }
    }
    /// <summary>Draws legacy steps (Plan) by converting them to Step; see the other overload.</summary>
    internal static Bitmap Render(Size screen, IEnumerable<Plan> steps) =>
        Render(screen, steps.Select(p => Piloto.Actions.StepRules.FromPlan(p)!));
    /// <summary>
    /// Draws the marks on a transparent PARGB bitmap the size of the screen; positions 0–1000 converted to pixels (the
    /// marks are placed in percentages of the screen, so the coordinates are fractional). The caller
    /// disposes the bitmap.
    /// </summary>
    internal static Bitmap Render(Size screen, IEnumerable<Piloto.Actions.Step> steps, bool? below = null)
    {
        var frame = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppPArgb);
        PaintSteps(frame, steps, below);
        return frame;
    }

    internal static void PaintSteps(Bitmap frame, IEnumerable<Step> steps, bool? below, Step? active = null, float progress = 1)
    {
        var screen = frame.Size;
        using var g = Graphics.FromImage(frame);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        foreach (var p in steps)
        {
            var area = new Rectangle((int)Math.Floor(p.x!.Value * screen.Width / 1000), (int)Math.Floor(p.y!.Value * screen.Height / 1000),
                Math.Max(1, (int)Math.Floor((p.w ?? 0) * screen.Width / 1000)),
                    Math.Max(1, (int)Math.Floor((p.h ?? 0) * screen.Height / 1000)));
            float phase = ReferenceEquals(p, active) ? progress : 1;
            bool caption = !string.IsNullOrEmpty(p.text);
            float shapeProgress = caption && p.action != "label" ? Math.Min(1, phase / .6f) : phase;
            if (shapeProgress < 1 && p.action is "box" or "line")
            {
                using var outline = p.action == "box" ? LabelLayout.Rounded(area, 12) : new GraphicsPath();
                if (p.action == "line") outline.AddLine(area.Location, new Point(area.Right, area.Bottom));
                TraceHighlight(g, outline, shapeProgress, p.action == "box");
                continue;
            }
            if (p.action == "line")
            {
                // The accent of the Piloto design, over a dark rim so it reads on light and dark apps alike.
                using var rim = new Pen(Color.FromArgb(150, Tokens.Dark.AccentInk), 8) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                using var pen = new Pen(Tokens.Dark.Accent, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(rim, area.Location, new Point(area.Right, area.Bottom));
                g.DrawLine(pen, area.Location, new Point(area.Right, area.Bottom));
            }
            if (p.action == "box")
            {
                using var shape = LabelLayout.Rounded(area, 12);
                using var edge = new Pen(Color.FromArgb(120, Tokens.Dark.AccentInk), 6);
                using var outline = new Pen(Tokens.Dark.Accent, 3);
                using var fill = new SolidBrush(Color.FromArgb(24, Tokens.Dark.Accent));
                g.FillPath(fill, shape); g.DrawPath(edge, shape); g.DrawPath(outline, shape);
            }
            if (caption) LabelLayout.Draw(g, screen, area.Location, p.text!, p.action == "label", below,
                p.action == "label" || phase >= 1 ? phase : Math.Clamp((phase - .6f) / .4f, 0, 1));
        }
    }

    static void TraceHighlight(Graphics g, GraphicsPath path, float fraction, bool box)
    {
        path.Flatten(null, .35f);
        var points = path.PathPoints;
        if (box) points = [.. points, points[0]];
        static float Length(PointF a, PointF b) => float.Hypot(a.X - b.X, a.Y - b.Y);
        float total = 0;
        for (int i = 1; i < points.Length; i++) total += Length(points[i - 1], points[i]);
        float left = total * fraction;
        int end = 1;
        for (; end < points.Length; end++)
        {
            float segment = Length(points[end - 1], points[end]);
            if (left < segment)
            {
                points[end] = InkStroke.Between(points[end - 1], points[end], left / segment);
                break;
            }
            left -= segment;
        }
        var visible = points[..Math.Min(end + 1, points.Length)];
        using var rim = new Pen(Color.FromArgb(box ? 120 : 150, Tokens.Dark.AccentInk), box ? 6 : 8)
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var pen = new Pen(Tokens.Dark.Accent, box ? 3 : 5) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLines(rim, visible);
        g.DrawLines(pen, visible);
        InkPlayback.PenTip(g, visible[^1], Tokens.Dark.Accent, Math.Min(1, (1 - fraction) * 10));
    }
    /// <summary>Adds a legacy mark (Plan), converted to Step.</summary>
    internal void Add(Plan step) => Add(Piloto.Actions.StepRules.FromPlan(step)!);
    /// <summary>
    /// Adds a mark, redraws all of them and updates the layered window (UpdateLayeredWindow); shows the window if it is still
    /// hidden. A Win32 error becomes an exception.
    /// </summary>
    internal void Add(Piloto.Actions.Step step, bool? below = null)
    {
        StopTurn();
        marks.Add(step);
        markFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var frame = turnBuffer = Render(screen.Size, marks, below);
        var corner = AnnotationClose.Corner(frame);
        double seconds = step.action == "label" ? Math.Clamp(.52 + .017 * (step.text?.Length ?? 0), .65, 1.2)
            : string.IsNullOrEmpty(step.text) ? .62 : 1.05;
        StartTurn(seconds, progress =>
        {
            PaintSteps(frame, marks, below, step, (float)progress);
            Present(frame, true, corner, closeBelow: below == true);
        });
    }

    internal event Action<string>? UserGesture;
    internal void ReportGesture(string gesture) => UserGesture?.Invoke(gesture);

    internal AnnotationClose? Dismiss { get; private set; }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { StopLinger(); StopTurn(); Dismiss?.Dispose(); }
        base.Dispose(disposing);
    }

    System.Windows.Forms.Timer? turnClock;
    InkPlayback? turnInk;
    Bitmap? turnBuffer;
    TaskCompletionSource? markFinished;
    internal Task MarkFinished => markFinished?.Task ?? Task.CompletedTask;
    internal bool Revealing => turnClock != null;
    internal int InkFrames { get; private set; }

    void StopTurn()
    {
        turnClock?.Dispose();
        turnClock = null;
        turnInk?.Dispose();
        turnInk = null;
        turnBuffer?.Dispose();
        turnBuffer = null;
        markFinished?.TrySetResult();
        markFinished = null;
    }

    // A new command can interrupt an introduction without waiting on a sleeping task.
    protected void RevealTurn(IReadOnlyList<InkMark> marks, int keep, Rectangle[] targets, double seconds)
    {
        StopTurn();
        using var final = InkMark.Render(screen.Size, marks);
        var corner = AnnotationClose.Corner(final);
        var playback = turnInk = new InkPlayback(screen.Size, marks, keep, targets);
        StartTurn(seconds, progress => Present(playback.At(progress * playback.Duration), true, corner));
    }

    void StartTurn(double seconds, Action<double> paint)
    {
        InkFrames = 0;
        var clock = turnClock = new System.Windows.Forms.Timer { Interval = 16 };
        var started = System.Diagnostics.Stopwatch.StartNew();
        void PaintNext()
        {
            if (IsDisposed || turnClock != clock) return;
            double elapsed = started.Elapsed.TotalSeconds;
            paint(Math.Min(1, elapsed / seconds));
            InkFrames++;
            if (elapsed >= seconds && turnClock == clock) StopTurn();
        }
        clock.Tick += (_, _) =>
        {
            try { PaintNext(); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
            {
                Dispose();
            }
        };
        clock.Start();
        PaintNext();
    }
    internal bool RowTracked;

    InkPlayback? lingering;
    System.Windows.Forms.Timer? fade;
    internal InkPlayback.Cursor? WaitingPen => lingering?.Tail;

    void StopLinger()
    {
        fade?.Dispose();
        fade = null;
        lingering?.Dispose();
        lingering = null;
    }

    void Linger(InkPlayback playback)
    {
        lingering = playback;
        var clock = fade = new System.Windows.Forms.Timer { Interval = InkPlayback.HoldMs };
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        clock.Tick += (_, _) =>
        {
            if (fade != clock || IsDisposed) return;
            clock.Interval = 16;
            double age = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            float alpha = InkPlayback.FadeAfter(age);
            try
            {
                Present(playback.Rest(alpha), keepClose: true);
                if (alpha == 0) StopLinger();
            }
            catch (System.ComponentModel.Win32Exception) { StopLinger(); }
        };
        clock.Start();
    }

    protected async Task AnimateInk(IReadOnlyList<InkMark> marks, int keep, CancellationToken token, MotionWorld? world = null,
        IReadOnlyList<InkMark>? previous = null, double maxSeconds = 15, bool stream = false)
    {
        token.ThrowIfCancellationRequested();
        var incoming = stream ? WaitingPen : null;
        StopLinger();
        Point? corner;
        using (var final = InkMark.Render(screen.Size, marks))
        {
            corner = AnnotationClose.Corner(final);
            if (keep == marks.Count && world == null) { Present(final); return; }
        }
        var playback = new InkPlayback(screen.Size, marks, keep, world: world, previous: previous,
            stream: stream, incoming: incoming);
        try
        {
            double pace = Math.Max(1, playback.Duration / maxSeconds);
            InkFrames = 0;
            long last = System.Diagnostics.Stopwatch.GetTimestamp();
            double seconds = 0;
            while (!IsDisposed)
            {
                token.ThrowIfCancellationRequested();
                var image = playback.At(seconds * pace);
                Present(image, true, corner);
                InkFrames++;
                if (playback.Finished)
                {
                    if (playback.Tail != null && !IsDisposed) Linger(playback);
                    return;
                }
                await Task.Delay(15, token);
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                seconds += Math.Min(.09, System.Diagnostics.Stopwatch.GetElapsedTime(last, now).TotalSeconds);
                last = now;
            }
            throw new OperationCanceledException("Desenho fechado.");
        }
        finally { if (lingering != playback) playback.Dispose(); }
    }

    protected void Present(Bitmap frame, bool closable = true, Point? fixedCorner = null, bool keepClose = false, bool closeBelow = false, Point? destination = null)
    {
        if (!keepClose) StopLinger();
        var origin = destination ?? (Visible ? Location : screen.Location);
        var size = screen.Size;
        var start = Point.Empty;
        uint blend = 0x01FF0000;
        nint dc = CreateCompatibleDC(0);
        if (dc == 0) throw new InvalidOperationException(Piloto.Infrastructure.I18n.Tr("Couldn't prepare the annotation."));
        nint bitmap = 0, old = 0;
        try
        {
            bitmap = frame.GetHbitmap(Color.FromArgb(0));
            old = SelectObject(dc, bitmap);
            if (!UpdateLayeredWindow(Handle, 0, ref origin, ref size, dc, ref start, 0, ref blend, 2))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            if (!Visible) Show();
            if (keepClose) return;
            if (closable && (fixedCorner ?? AnnotationClose.Corner(frame)) is Point corner)
            {
                Dismiss ??= new AnnotationClose(this);
                Dismiss.PositionAt(origin + (Size)corner, closeBelow);
            }
            else Dismiss?.Hide();
        }
        finally
        {
            if (old != 0) SelectObject(dc, old);
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }
}
