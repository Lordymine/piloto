using Piloto.Bar;
using Piloto.Desktop;

namespace Piloto.App;

/// <summary>Local previews are captured only on explicit opening and released with this dialog.</summary>
internal sealed class DisplayPicker : Form
{
    readonly List<Bitmap> previews = [];
    internal string? Selection { get; private set; }
    static string Tr(string key) => PilotContext.Tr(key);

    internal DisplayPicker(string? preferred)
    {
        var style = BarStyle.SystemTheme();
        var layout = BoardDisplays.Current();
        Text = Tr("Choose a display for new drawings");
        BackColor = style.Surface;
        ForeColor = style.Ink;
        ShowInTaskbar = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = MinimizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(390, 116 + Math.Min(layout.Length, 4) * 90);

        Button Choice(string label, string? name, int height)
        {
            var selected = preferred == name;
            var button = new Button
            {
                Name = name ?? "auto", Text = label, AccessibleName = label,
                Height = height, Width = 338, BackColor = style.Card,
                ForeColor = style.Ink, FlatStyle = FlatStyle.Flat,
                Padding = new Padding(8, 2, 8, 2), Margin = new Padding(0, 0, 0, 8),
                TextImageRelation = TextImageRelation.ImageBeforeText, UseMnemonic = false
            };
            button.FlatAppearance.BorderColor = selected ? style.Accent : style.Line;
            button.FlatAppearance.BorderSize = selected ? 2 : 1;
            button.FlatAppearance.MouseOverBackColor = style.Hover;
            button.Click += (_, _) =>
            {
                Selection = name;
                DialogResult = DialogResult.OK;
            };
            return button;
        }

        var choices = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            Padding = new Padding(16, 14, 0, 0), AutoScroll = true
        };
        choices.Controls.Add(Choice(Tr("Follow Piloto’s pointer"), null, 42));
        for (int i = 0; i < layout.Length; i++)
        {
            var screen = layout[i];
            var r = screen.Bounds;
            var label = $"{Tr("Display")} {i + 1}" + (screen.Primary ? " · " + Tr("Primary") : "") +
                $"\n{r.Width} × {r.Height}";
            var button = Choice(label, screen.Name, 82);
            if (Preview(r) is { } image)
            {
                previews.Add(image);
                button.Image = image;
            }
            choices.Controls.Add(button);
        }
        var cancel = new Button
        {
            Text = Tr("Cancel"), Dock = DockStyle.Bottom, FlatStyle = FlatStyle.Flat,
            Height = 42, DialogResult = DialogResult.Cancel
        };
        cancel.FlatAppearance.BorderSize = 0;
        CancelButton = cancel;
        Controls.Add(choices);
        Controls.Add(cancel);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (Win32.SetWindowDisplayAffinity(Handle, 0x11)) return;
        // If this desktop cannot exclude the picker, offer the display names alone.
        foreach (var button in Controls.OfType<FlowLayoutPanel>().SelectMany(p => p.Controls.OfType<Button>()))
            button.Image = null;
    }

    static Bitmap? Preview(Rectangle area)
    {
        if (SecureDesktop.Active()) return null;
        try
        {
            using var full = new Bitmap(area.Width, area.Height);
            using (var g = Graphics.FromImage(full))
                g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            double factor = Math.Min(128d / area.Width, 64d / area.Height);
            return new Bitmap(full, Math.Max(1, (int)(area.Width * factor)), Math.Max(1, (int)(area.Height * factor)));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ArgumentException
            or System.Runtime.InteropServices.ExternalException or OutOfMemoryException) { return null; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var image in previews) image.Dispose();
            previews.Clear();
        }
        base.Dispose(disposing);
    }
}
