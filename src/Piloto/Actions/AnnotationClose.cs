using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Piloto.Actions;

/// <summary>Separate hit target so that the drawing itself remains transparent to input.</summary>
internal sealed class AnnotationClose : Form
{
    internal AnnotationClose(Annotation drawing, Action? close = null, Func<Size, bool>? move = null, Action? finish = null)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(36, 39, 46);
        Cursor = Cursors.Hand;
        AccessibleName = "Fechar desenho";
        AccessibleRole = AccessibleRole.PushButton;
        MouseEnter += (_, _) => BackColor = Color.FromArgb(160, 47, 57);
        MouseLeave += (_, _) => BackColor = Color.FromArgb(36, 39, 46);
        Point? press = null;
        Point origin = default, handleOrigin = default;
        bool dragging = false;
        MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            press = PointToScreen(e.Location);
            origin = drawing.Location;
            handleOrigin = Location;
            dragging = false;
            Capture = true;
        };
        MouseMove += (_, e) =>
        {
            if (press is not Point start || !Capture) return;
            var delta = PointToScreen(e.Location) - (Size)start;
            if (!dragging && Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5) return;
            dragging = true;
            var area = Screen.FromPoint(start).WorkingArea;
            delta.X = Math.Clamp(delta.X, area.Left - handleOrigin.X, area.Right - Width - handleOrigin.X);
            delta.Y = Math.Clamp(delta.Y, area.Top - handleOrigin.Y, area.Bottom - Height - handleOrigin.Y);
            if (move == null) drawing.Location = origin + (Size)delta;
            else if (!move((Size)delta)) return;
            Location = handleOrigin + (Size)delta;
        };
        MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || press == null) return;
            press = null;
            Capture = false;
            if (dragging)
            {
                if (finish != null) finish();
                else if (drawing.Location != origin) drawing.ReportGesture("moved");
            }
            else if (ClientRectangle.Contains(e.Location))
            {
                if (close != null) { close(); return; }
                drawing.ReportGesture("closed");
                drawing.Dispose();
            }
        };
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000080; return cp; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var rim = new Pen(Color.FromArgb(160, 165, 175), 1.5f);
        g.DrawEllipse(rim, 1, 1, Width - 3, Height - 3);
        float a = Width * .34f, b = Width - a - 1;
        using var ink = new Pen(Color.White, Width * .073f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(ink, a, a, b, b);
        g.DrawLine(ink, b, a, a, b);
    }

    internal void PositionAt(Point corner, bool alignBelow = false)
    {
        var area = Screen.FromPoint(corner).WorkingArea;
        int size = Math.Max(26, 28 * DeviceDpi / 96);
        int x = Math.Clamp(corner.X + 5, area.Left, Math.Max(area.Left, area.Right - size));
        int y = Math.Clamp(alignBelow ? corner.Y + 4 : corner.Y - size, area.Top, Math.Max(area.Top, area.Bottom - size));
        var slot = new Rectangle(x, y, size, size);
        var others = Application.OpenForms.OfType<AnnotationClose>().Where(f => f != this && f.Visible).ToArray();
        for (int i = 0; i < others.Length && others.Any(f => f.Bounds.IntersectsWith(slot)); i++)
            slot.Y += (y < area.Top + area.Height / 2 ? 1 : -1) * (size + 3);
        if (Size != slot.Size)
        {
            using var path = new GraphicsPath();
            path.AddEllipse(0, 0, size, size);
            Region = new Region(path);
        }
        Bounds = slot;
        if (!Visible) Show();
    }

    // The first painted row and rightmost painted pixel bound the group, including text and paths.
    internal static Point? Corner(Bitmap image)
    {
        var data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            int top = data.Height, right = -1;
            int[] row = new int[data.Width];
            for (int y = 0; y < data.Height && right < row.Length - 1; y++)
            {
                int offset = right + 1;
                Marshal.Copy(data.Scan0 + y * data.Stride + offset * 4, row, offset, row.Length - offset);
                int last = row.AsSpan(offset).LastIndexOfAnyExcept(0);
                if (last < 0) continue;
                top = Math.Min(top, y);
                right = offset + last;
            }
            return right < 0 ? null : new Point(right, top);
        }
        finally { image.UnlockBits(data); }
    }
}
