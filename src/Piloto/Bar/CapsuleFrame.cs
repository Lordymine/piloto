// The bar window's place, shape and shadow; a component of the capsule.
using Piloto.Actions;
using Piloto.App;
using Piloto.Ui;
namespace Piloto.Bar;

/// <summary>
/// The bar window as a shape: its place on screen (BarBounds keeps the centre and the top), its region (the capsule plus
/// the suggestion chips, with rounded corners) and the shadow layer that smooths those corners. The logo, the model
/// line and the capsule itself drag the window.
/// </summary>
internal sealed class CapsuleFrame
{
    readonly CapsuleBar bar;
    readonly BarBounds layout = new();
    bool placed;
    Rectangle[] chipBoxes = [];
    BarShadow? shadow;
    Point? drag;

    /// <summary>Creates the drag handles and makes the shadow follow the window.</summary>
    /// <param name="bar">The capsule.</param>
    /// <param name="logo">The capsule's logo (a drag handle; the right button opens the tray menu).</param>
    /// <param name="barTitle">The full panel's title (also a drag handle).</param>
    internal CapsuleFrame(CapsuleBar bar, Control logo, Control barTitle)
    {
        this.bar = bar;
        var owner = bar.Owner;
        foreach (var handle in new[] { logo, bar.Status.Identity, bar.Status.State, bar.ribbon, barTitle }) DragHandle(handle);
        logo.MouseClick += (_, e) => { if (e.Button == MouseButtons.Right) owner.Tray?.ContextMenuStrip?.Show(Cursor.Position); };
        owner.LocationChanged += (_, _) => FollowShadow();
        owner.VisibleChanged += (_, _) => { if (owner.Visible) { FollowShadow(); } else shadow?.Hide(); };
        owner.FormClosed += (_, _) => { shadow?.Dispose(); shadow = null; };
    }

    BarWindow Owner => bar.Owner;

    void DragHandle(Control handle)
    {
        handle.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) { drag = Cursor.Position - (Size)Owner.Location; handle.Capture = true; }
        };
        handle.MouseMove += (_, _) =>
        {
            if (drag is Point offset && handle.Capture)
            {
                var next = Cursor.Position - (Size)offset;
                var area = Screen.FromPoint(Cursor.Position).WorkingArea;
                Owner.Location = new(Math.Clamp(next.X, area.Left, Math.Max(area.Left, area.Right - Owner.Width)),
                    Math.Clamp(next.Y, area.Top, Math.Max(area.Top, area.Bottom - Owner.Height)));
            }
        };
        handle.MouseUp += (_, _) => { drag = null; handle.Capture = false; };
    }

    /// <summary>Positions the window for a size in 96-dpi units (480 wide: the full panel) and then gives it its
    /// shape.</summary>
    internal void Place(int width, int height)
    {
        var area = Screen.FromControl(Owner).WorkingArea;
        double scale = Owner.DeviceDpi / 96d;
        Rectangle Units(Rectangle r) => new((int)Math.Round(r.X / scale), (int)Math.Round(r.Y / scale), (int)Math.Round(r.Width / scale),
            (int)Math.Round(r.Height / scale));
        Rectangle? current = placed ? Units(new Rectangle(Owner.Location, Owner.ClientSize)) : null;
        var units = Units(area);
        // BarBounds keeps the centre and the top; the capsule is wider than the base 360 around that centre.
        var next = layout.Place(units, current, height, width == 480);
        if (height < 62) next.Height = Math.Min(units.Height, height);
        if (width != next.Width)
        {
            int w = Math.Min(units.Width, width);
            int left = Math.Clamp((int)Math.Round(next.X + next.Width / 2d - w / 2d), units.Left, Math.Max(units.Left, units.Right - w));
            next = new Rectangle(left, next.Y, w, next.Height);
        }
        Owner.Bounds = new Rectangle(bar.Px(next.X), bar.Px(next.Y), bar.Px(next.Width), bar.Px(next.Height));
        placed = true;
        Shape();
    }

    /// <summary>The window's region (capsule ∪ chips) and the shadow layer that smooths its corners.</summary>
    internal void Shape()
    {
        var old = Owner.Region;
        if (!bar.compact)
        {
            using var shape = LabelLayout.Rounded(Owner.ClientRectangle, bar.Px(20));
            Owner.Region = new Region(shape);
            old?.Dispose();
            shadow?.Hide();
            return;
        }
        var capsule = new Rectangle(0, 0, Owner.ClientSize.Width, Math.Min(Owner.ClientSize.Height, bar.Px(bar.capsuleHeight)));
        var region = new Region(LabelLayout.Rounded(capsule, bar.Px(Tokens.RadiusBar)));
        foreach (var chip in chipBoxes) region.Union(
            LabelLayout.Rounded(new Rectangle(bar.Px(chip.X), bar.Px(chip.Y), bar.Px(chip.Width), bar.Px(chip.Height)), bar.Px(16)));
        Owner.Region = region;
        old?.Dispose();
        FollowShadow();
    }

    /// <summary>The window's shapes in client pixels (the capsule and the chips), for the shadow and the test captures.</summary>
    internal List<BarShadow.Shape> Shapes()
    {
        float s = bar.Scale();
        var t = bar.Theme.T;
        bool listening = bar.barState == CapsuleBar.BarState.Listening;
        var shapes = new List<BarShadow.Shape>
        {
            new(new RectangleF(0, 0, Owner.ClientSize.Width, Math.Min(Owner.ClientSize.Height, bar.Px(bar.capsuleHeight))),
                Tokens.RadiusBar * s, t.Surface,
                listening ? t.ListenBorder : t.Border, true, listening ? t.ListenGlow : Color.Empty),
        };
        foreach (var chip in chipBoxes) shapes.Add(
            new(new RectangleF(bar.Px(chip.X), bar.Px(chip.Y), bar.Px(chip.Width), bar.Px(chip.Height)), 16 * s, t.Chip, t.Border, false,
            Color.Empty));
        return shapes;
    }

    /// <summary>The shadow layer follows the window (hidden with the full panel or with the bar hidden).</summary>
    internal void FollowShadow()
    {
        if (!bar.compact || !Owner.Visible || Owner.IsDisposed
            || !Owner.IsHandleCreated) { if (shadow is { IsDisposed: false, Visible: true }) shadow.Hide(); return; }
        shadow ??= new BarShadow();
        try
        {
            shadow.Follow(Owner, Owner.Bounds, Shapes(), bar.Theme, bar.Scale());
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    /// <summary>After a layout: the window takes the capsule's size (with the chips below) and its shape follows.</summary>
    /// <param name="boxes">The chips' boxes (96-dpi units).</param>
    /// <param name="stateChanged">The capsule changed state in this layout.</param>
    internal void Reshape(List<Rectangle> boxes, bool stateChanged)
    {
        int height = boxes.Count > 0 ? boxes.Max(b => b.Bottom) : bar.capsuleHeight;
        bool reshaped = !boxes.SequenceEqual(chipBoxes);
        chipBoxes = [.. boxes];
        if (Owner.ClientSize.Width != bar.Px(bar.DisplayWidth)
            || Owner.ClientSize.Height != bar.Px(height)) Place(bar.DisplayWidth, height);
        else if (reshaped || stateChanged || Owner.Region == null) Shape();
        else FollowShadow();
    }
}
