// The Piloto theme on every part of the settings window, and the layout of the visible section and of the action
// bar.
using Piloto.Ui;
namespace Piloto.Settings;

internal sealed partial class SettingsWindow
{
    // The Piloto theme on every part of the window (also when the theme changes while it is open).
    void Dress()
    {
        var t = theme.T;
        if (IsHandleCreated) theme.FrameNow(Handle);
        BackColor = t.Window; ForeColor = t.Text;
        nav.Width = Px(232);
        nav.BackColor = t.SurfaceLow;
        side.BackColor = content.BackColor = actions.BackColor = t.Window;
        theme.Scrollbars(content);
        foreach (Control c in nav.Controls)
        {
            c.BackColor = t.SurfaceLow;
            if (c.Name == "brand")
            {
                c.Controls[0].Font = Fonts.Title(Px(17));
                c.Controls[0].ForeColor = t.Text;
                c.Controls[1].Font = Fonts.Body(Px(12));
                c.Controls[1].ForeColor = t.Tertiary;
                foreach (Control l in c.Controls) l.BackColor = t.SurfaceLow;
            }
        }
        navStatus.Font = Fonts.Body(Px(12)); navStatus.BackColor = t.SurfaceLow; navStatus.ForeColor = dirty ? t.AmberText : t.Tertiary;
        if (navStatus.Text.Length == 0) navStatus.Text = Tr("Changes apply immediately");
        foreach (var section in Sections) section.Dress(theme);
        setupError.Font = Fonts.Body(Px(13)); setupError.ForeColor = t.Danger; setupError.BackColor = t.Window;
        ApplyTheme(this);
        foreach (var p in Sections) p.Retheme(theme);
        FitPage();
        LayoutActions();
        Invalidate(true);
    }

    void ApplyTheme(Control root)
    {
        foreach (Control c in root.Controls)
        {
            switch (c)
            {
                case ToggleSwitch s: s.Theme = theme; s.Invalidate(); break;
                case Dropdown d: d.Theme = theme; break;
                case PillButton b: b.Theme = theme; break;
                case OptionCard o: o.Theme = theme; break;
                case Segmented g: g.Theme = theme; break;
                case NavItem n: n.Theme = theme; break;
                case KeyCap k: k.Theme = theme; break;
                case Meter m: m.Theme = theme; break;
                case Slider sl: sl.Theme = theme; break;
            }
            if (c is IThemed themed) themed.Retheme(theme);
            ApplyTheme(c);
        }
    }

    // The visible section takes the content's width (36 px margins, 30 px on top).
    void FitPage()
    {
        var current = Sections.FirstOrDefault(p => p.Visible);
        if (current == null) return;
        int width = Math.Max(Px(420), content.ClientSize.Width - Px(72));
        current.Location = new Point(Px(36) + content.AutoScrollPosition.X, Px(30) + content.AutoScrollPosition.Y);
        current.Fit(width);
        content.AutoScrollMargin = new Size(0, Px(30));
    }

    void LayoutActions()
    {
        int pad = Px(36), h = Px(36), right = actions.Width - pad;
        foreach (var b in new Control[] { save, back, secondary })
        {
            if (!b.Visible) continue;
            int w = Math.Max(Px(b == save ? 140 : 96), ((PillButton)b).NaturalWidth());
            b.SetBounds(right - w, 0, w, h);
            right -= w + Px(8);
        }
        int errorWidth = Math.Max(Px(120), right - pad - Px(8));
        setupError.MaximumSize = new Size(errorWidth, 0);
        int errorHeight = setupError.Visible ? setupError.GetPreferredSize(new Size(errorWidth, 0)).Height : 0;
        int height = Math.Max(h, errorHeight) + Px(28);
        if (actions.Height != height) actions.Height = height;
        int top = (actions.Height - h) / 2;
        foreach (var b in new Control[] { save, back, secondary }) if (b.Visible) b.Top = top;
        setupError.Location = new Point(pad, (actions.Height - errorHeight) / 2);
    }
}
