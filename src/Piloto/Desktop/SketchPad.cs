using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Piloto.Actions;

namespace Piloto.Desktop;

/// <summary>An explicit drawing region, independent of desktop input outside it.</summary>
internal sealed class SketchPad : Annotation
{
    readonly Rectangle local;
    readonly Bitmap image;
    internal Sketch Ink { get; }
    bool sent;

    internal SketchPad(Point origin, Rectangle local)
        : base(new Rectangle(origin + (Size)local.Location, local.Size))
    {
        this.local = local;
        Ink = new Sketch(local.Size);
        image = new Bitmap(local.Width, local.Height, PixelFormat.Format32bppPArgb);
        Disposed += (_, _) => image.Dispose();
        Cursor = Cursors.Cross;
        AccessibleName = "Desenhe aqui. Botão direito desfaz o último traço.";
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle &= ~0x20; return cp; }
    }

    internal void Follow(Point origin) => Location = origin + (Size)local.Location;

    internal void RefreshInk(string? message = null)
    {
        using (var g = Graphics.FromImage(image))
        using (var edge = new Pen(Color.FromArgb(190, 95, 190, 255), 2))
        using (var shadow = new Pen(Color.FromArgb(195, 17, 26, 42), 7))
        using (var ink = new Pen(Color.FromArgb(108, 229, 255), 4))
        {
            g.Clear(Color.FromArgb(38, 37, 80, 122));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawRectangle(edge, 1, 1, Width - 2, Height - 2);
            ink.StartCap = ink.EndCap = shadow.StartCap = shadow.EndCap = LineCap.Round;
            ink.LineJoin = shadow.LineJoin = LineJoin.Round;
            foreach (var stroke in Ink.Strokes)
            {
                if (stroke.Count == 1)
                {
                    var p = stroke[0];
                    g.FillEllipse(Brushes.DeepSkyBlue, p.X - 3, p.Y - 3, 6, 6);
                    continue;
                }
                var points = stroke.ToArray();
                g.DrawLines(shadow, points);
                g.DrawLines(ink, points);
            }
            message ??= Ink.Strokes.Count == 0 ? "Desenhe aqui" :
                Ink.Strokes.Count == Sketch.Limit ? "Limite atingido · Desfaça ou envie" : null;
            if (message != null)
            {
                using var font = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
                var label = new RectangleF(6, 6, Width - 12, Math.Min(48, Height - 12));
                using var back = new SolidBrush(Color.FromArgb(210, 20, 30, 48));
                g.FillRectangle(back, label);
                g.DrawString(message, font, Brushes.White, label);
            }
        }
        Present(image, false);
    }

    internal string? Accept(string kind, Size board)
    {
        if (Ink.Drawing || sent) return null;
        if (kind is "clear" or "undo")
        {
            Ink.Undo(kind == "clear");
            RefreshInk();
            return null;
        }
        if (Ink.Strokes.Count == 0) { RefreshInk("Desenhe antes de enviar"); return null; }
        sent = true;
        Cursor = Cursors.AppStarting;
        return Ink.Export(local, board);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (sent || Ink.Drawing) return;
        if (e.Button == MouseButtons.Right) { Accept("undo", Size); return; }
        if (e.Button != MouseButtons.Left) return;
        Ink.Begin(e.Location);
        Capture = Ink.Drawing;
        RefreshInk();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Ink.Drawing) return;
        Ink.Move(e.Location);
        RefreshInk();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!Ink.Drawing || e.Button != MouseButtons.Left) return;
        Ink.Move(e.Location, true);
        Capture = false;
        RefreshInk();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!IsDisposed && !Disposing && !Capture && Ink.Drawing) { Ink.Undo(); RefreshInk(); }
    }
}
