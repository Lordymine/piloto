using System.Drawing.Drawing2D;

namespace Piloto.Desktop;

/// <summary>A local, visibly attributed answer field. No global keys or focus on reveal.</summary>
internal sealed class BoardTextInput : Form
{
    readonly Rectangle local;
    readonly Font heading = new("Segoe UI", 12, FontStyle.Bold, GraphicsUnit.Pixel);
    readonly Font body = new("Segoe UI", 17, FontStyle.Regular, GraphicsUnit.Pixel);
    internal readonly TextBox Editor = new();
    internal readonly Button Send = new();
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; }
    }

    internal readonly string Id;
    internal bool Ready => !Editor.ReadOnly && Editor.Text.Length is > 0 and <= 240 &&
        !string.IsNullOrWhiteSpace(Editor.Text) && !Editor.Text.Any(char.IsControl);
    internal Action<bool>? Traverse;

    internal BoardTextInput(Rectangle slot, string id, int index, int total)
    {
        Id = id;
        if (slot.Width < 255 || slot.Height < 58)
            throw new InvalidDataException("Aumente o campo de resposta para pelo menos 255 por 58 pixels.");
        var size = new Size(Math.Min(640, slot.Width), Math.Min(84, slot.Height));
        local = new Rectangle(slot.X + (slot.Width - size.Width) / 2, slot.Y + (slot.Height - size.Height) / 2, size.Width, size.Height);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(24, 30, 42);
        ForeColor = Color.White;
        DoubleBuffered = true;
        Text = total == 1 ? "Piloto · Resposta ao modelo" : $"Piloto · Resposta {index + 1}/{total} ao modelo";
        ClientSize = size;
        Editor.AccessibleName = Text + " · " + id;
        Editor.PlaceholderText = "Sua resposta";
        Editor.MaxLength = 240;
        Editor.Font = body;
        Editor.BackColor = BackColor;
        Editor.ForeColor = ForeColor;
        Editor.BorderStyle = BorderStyle.None;
        Editor.SetBounds(13, (Height + 19 - Editor.PreferredHeight) / 2, Width - (index == total - 1 ? 116 : 26), Editor.PreferredHeight);
        Send.Visible = index == total - 1;
        Send.Text = total == 1 ? "Enviar" : $"Enviar {total}";
        Send.AccessibleName = total == 1 ? "Enviar resposta ao modelo" : $"Enviar {total} respostas ao modelo";
        Send.Font = heading;
        Send.FlatStyle = FlatStyle.Flat;
        Send.FlatAppearance.BorderSize = 0;
        Send.SetBounds(Width - 89, (Height + 18 - 32) / 2, 78, 32);
        Send.ForeColor = Color.FromArgb(12, 29, 44);
        Editor.GotFocus += (_, _) => Invalidate();
        Editor.LostFocus += (_, _) => Invalidate();
        Controls.AddRange([Editor, Send]);
    }

    internal void AllowSubmit(bool enabled)
    {
        Send.Enabled = enabled;
        Send.BackColor = enabled ? Color.FromArgb(112, 221, 255) : Color.FromArgb(90, 108, 127);
    }

    internal void Submitted()
    {
        Editor.Clear();
        Editor.ReadOnly = true;
        Editor.PlaceholderText = "Resposta enviada";
        Send.Text = "Enviado";
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (Traverse != null && (keyData == Keys.Tab || keyData == (Keys.Tab | Keys.Shift)) &&
            !(Editor.Focused && Send.Visible && Send.Enabled && keyData == Keys.Tab) &&
            !(Send.Focused && keyData.HasFlag(Keys.Shift)))
        {
            Traverse(keyData.HasFlag(Keys.Shift));
            return true;
        }
        return base.ProcessDialogKey(keyData);
    }

    internal void Follow(Point origin) => Location = origin + (Size)local.Location;
    internal void Reveal(Point origin)
    {
        Follow(origin);
        if (!Win32.SetWindowDisplayAffinity(Handle, 0x11))
            throw new InvalidOperationException("Não foi possível proteger o campo de resposta da captura.");
        Show();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(ContainsFocus ? Color.DeepSkyBlue : Color.FromArgb(82, 106, 138));
        g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        TextRenderer.DrawText(g, Text, heading, new Point(10, 5), Color.FromArgb(138, 215, 250));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { heading.Dispose(); body.Dispose(); }
        base.Dispose(disposing);
    }
}
