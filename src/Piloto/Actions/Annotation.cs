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
internal sealed class Annotation : Form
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
    internal static Bitmap Render(Size screen, IEnumerable<Piloto.Actions.Step> steps)
    {
        var frame = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(frame);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        foreach (var p in steps)
        {
            var area = new Rectangle((int)Math.Floor(p.x!.Value * screen.Width / 1000), (int)Math.Floor(p.y!.Value * screen.Height / 1000),
                Math.Max(1, (int)Math.Floor((p.w ?? 0) * screen.Width / 1000)),
                    Math.Max(1, (int)Math.Floor((p.h ?? 0) * screen.Height / 1000)));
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
            if (!string.IsNullOrEmpty(p.text)) LabelLayout.Draw(g, screen, area.Location, p.text, p.action == "label");
        }
        return frame;
    }
    /// <summary>Adds a legacy mark (Plan), converted to Step.</summary>
    internal void Add(Plan step) => Add(Piloto.Actions.StepRules.FromPlan(step)!);
    /// <summary>
    /// Adds a mark, redraws all of them and updates the layered window (UpdateLayeredWindow); shows the window if it is still
    /// hidden. A Win32 error becomes an exception.
    /// </summary>
    internal void Add(Piloto.Actions.Step step)
    {
        marks.Add(step);
        using var frame = Render(screen.Size, marks);
        var origin = screen.Location;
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
        }
        finally
        {
            if (old != 0) SelectObject(dc, old);
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }
}
