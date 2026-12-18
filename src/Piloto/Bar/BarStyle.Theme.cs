// The theme switch of BarStyle. It follows
// the "theme" preference (light, dark or system) and Windows' AppsUseLightTheme, and announces a change through Changed
// so every open window repaints at once; the colours themselves come from Tokens (Ui/Theme.cs).
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Microsoft.Win32;
using Piloto.Actions;
using Piloto.Ui;
namespace Piloto.Bar;

/// <summary>
/// The theme part of BarStyle: follows the "theme" preference and the Windows mode, announces changes through
/// Changed and dresses windows, dialogs and controls (frame, scroll bars, pills, fields, lists). The colours come from Tokens.
/// </summary>
internal sealed partial class BarStyle
{
    /// <summary>The tests force a mode (null follows the preference and then Windows: AppsUseLightTheme).</summary>
    internal static bool? Forced;
    // The "theme" preference: light, dark or system.
    static string preference = "system";
    /// <summary>The current "theme" preference: "light", "dark" or "system".</summary>
    internal static string Preference => preference;
    /// <summary>Raised on the UI thread whenever the effective mode may have changed (preference, Windows mode, a
    /// test); the open windows repaint.</summary>
    internal static event Action? Changed;
    static bool? announced;
    static bool watching;
    /// <summary>Normalizes a theme value: "light" and "dark" stay, anything else becomes "system".</summary>
    internal static string NormalizePreference(string? value) => value is "light" or "dark" ? value : "system";
    /// <summary>Changes the theme preference (BarWindow.ApplyTheme, config loading) and announces whether the effective mode changed.</summary>
    internal static void SetPreference(string? value)
    {
        preference = NormalizePreference(value);
        Announce();
    }
    /// <summary>Announces a change of the effective mode (also after a test changes Forced); always announces even without a change.
    /// The first call starts watching the Windows mode.</summary>
    internal static void Announce(bool always = false)
    {
        Watch();
        bool dark = EffectiveDark;
        if (!always && announced == dark) return;
        announced = dark;
        Changed?.Invoke();
    }
    static void Watch()
    {
        if (watching) return;
        watching = true;
        announced = EffectiveDark;
        // Windows' light/dark switch arrives as a General preference change on the UI thread.
        try
        {
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color
                    or UserPreferenceCategory.VisualStyle) Announce();
            };
        }
        catch (Exception) { }
    }
    static bool WindowsDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 0) is not 1;
        }
        catch { return true; }
    }
    /// <summary>The effective mode is dark: Forced, otherwise the preference, otherwise Windows (dark if the registry cannot be read).</summary>
    internal static bool EffectiveDark => Forced ?? preference switch { "dark" => true, "light" => false, _ => WindowsDark() };
    // Windows asks for fewer animations ("Animation effects" off): waves, pulses and transitions stay still.
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref bool value, uint ini);
    /// <summary>True when Windows asks for fewer animations ("Animation effects" off): waves, pulses and transitions
    /// stay still.</summary>
    internal static bool ReduceMotion
    {
        get
        {
            bool on = true;
            try { if (!SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, ref on, 0)) return false; }
            catch (Exception) { return false; }
            return !on;
        }
    }

    /// <summary>The colour table (Tokens) of this style's palette.</summary>
    internal Tokens T => dark ? Tokens.Dark : Tokens.Light;
    /// <summary>Corner radii and spacing (96-dpi units): card, control and the space between items.</summary>
    internal const int Radius = Tokens.RadiusCard, ControlRadius = Tokens.RadiusButton, Gap = 8;
    static readonly Color NoteGray = Color.FromArgb(100, 113, 134);


    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(nint window, string? app, string? list);
    static void OnHandle(Control control, Action<nint> action)
    {
        if (control.IsHandleCreated) action(control.Handle);
        control.HandleCreated += (_, _) => action(control.Handle);
    }
    /// <summary>
    /// The title bar follows the mode (immersive dark mode, caption and border colours) and Windows 11 rounds the window's
    /// corners (all ignored on older Windows). Applies when the handle exists and on every recreation.
    /// </summary>
    internal void Frame(Form form) => OnHandle(form, handle => FrameNow(handle));
    /// <summary>Applies the frame (DWM) attributes to the handle now; those Windows 10 rejects are ignored.</summary>
    internal void FrameNow(nint handle)
    {
        int on = dark ? 1 : 0, round = 2;
        int caption = ColorRef(T.SurfaceLow), text = ColorRef(T.Text), border = ColorRef(T.Border);
        // Each attribute is cosmetic and independent: Windows 10 rejects the caption, text and border colors and the
        // round corners (an HRESULT below 0), and the frame then keeps the system look. Nothing to retry or undo.
        try
        {
            _ = DwmSetWindowAttribute(handle, 20, ref on, sizeof(int));
            _ = DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
            _ = DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
            _ = DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));
            _ = DwmSetWindowAttribute(handle, 34, ref border, sizeof(int));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }
    static int ColorRef(Color c) => c.R | c.G << 8 | c.B << 16;
    /// <summary>Dark scroll bars (Explorer's dark theme) in dark mode, applied when the handle exists.</summary>
    internal void Scrollbars(Control control) => OnHandle(control, handle =>
    {
        // A failed theme (an HRESULT below 0) keeps the default scroll bars: cosmetic, nothing to recover.
        try { _ = SetWindowTheme(handle, dark ? "DarkMode_Explorer" : "Explorer", null); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    });

    /// <summary>
    /// Dresses the whole tree of a simple dialog: surfaces, text, buttons (the main one in the accent), fields with a rounded
    /// frame, lists, check boxes and links. Can be called again (repaints with the same rules).
    /// </summary>
    internal void Dress(Control root, params Button[] primary)
    {
        root.BackColor = Surface; root.ForeColor = Ink;
        if (root is Form form)
        {
            if (form.Font.FontFamily.Name != Fonts.BodyName) form.Font =
                new Font(Fonts.BodyName, form.Font.Size, form.Font.Style, form.Font.Unit);
            Frame(form);
            if (form.IsHandleCreated) FrameNow(form.Handle);
            Scrollbars(form);
        }
        foreach (Control c in root.Controls) Element(c, primary);
    }
    void Element(Control c, Button[] primary)
    {
        if (c.Font.FontFamily.Name is "Segoe UI" or "Microsoft Sans Serif" or "Segoe UI Variable Text"
            && Fonts.BodyName != c.Font.FontFamily.Name)
            c.Font = new Font(Fonts.BodyName, c.Font.Size, c.Font.Style, c.Font.Unit);
        switch (c)
        {
            case IconButton: return;
            case Button button: Pill(button, primary.Contains(button)); return;
            case TextBoxBase or NumericUpDown: Framed(c); return;
            case ComboBox list: List(list); return;
            case CheckBox box:
                box.FlatStyle = FlatStyle.Flat; box.FlatAppearance.BorderColor = T.BorderStrong;
                    box.FlatAppearance.CheckedBackColor = AccentFill;
                box.BackColor = Surface; box.ForeColor = Ink; return;
            case LinkLabel link: link.LinkColor = link.ActiveLinkColor = link.VisitedLinkColor = Accent; link.ForeColor = Ink;
                link.BackColor = Surface; return;
            case Label label:
                label.BackColor = Surface;
                var was = label.ForeColor.ToArgb();
                label.ForeColor = was == NoteGray.ToArgb() || was == Tokens.Dark.Tertiary.ToArgb()
                    || was == Tokens.Light.Tertiary.ToArgb() ? Muted
                    : was == Color.Firebrick.ToArgb() || was == Tokens.Dark.Danger.ToArgb() || was == Tokens.Light.Danger.ToArgb()
                        ? Danger : Ink;
                return;
            case PictureBox: return;
        }
        c.BackColor = Surface; c.ForeColor = Ink;
        foreach (Control child in c.Controls) Element(child, primary);
    }

    /// <summary>A flat, rounded button: the accent for the main action, a quiet outline for the others.</summary>
    internal void Pill(Button b, bool main = false)
    {
        b.Cursor = Cursors.Hand;
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = main ? 0 : 1;
        b.FlatAppearance.BorderColor = T.BorderStrong;
        b.BackColor = main ? AccentFill : Surface;
        b.ForeColor = main ? T.AccentInk : T.Soft;
        b.FlatAppearance.MouseOverBackColor = main ? T.AccentHover : T.Raised;
        b.FlatAppearance.MouseDownBackColor = main ? AccentFill : T.Border;
        b.UseVisualStyleBackColor = false;
        if (b.AutoSize)
        {
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.Padding = new Padding(10, 2, 10, 2);
            b.MinimumSize = new Size(0, 34);
        }
        Round(b, ControlRadius);
    }
    static readonly ConditionalWeakTable<Control, object> rounded = new();
    /// <summary>Clips a control with rounded corners (radius in 96-dpi units) and redoes the clip on every
    /// resize.</summary>
    internal static void Round(Control c, int radius)
    {
        void Apply()
        {
            if (c.Width <= 0 || c.Height <= 0) return;
            int r = (int)Math.Round(radius * c.DeviceDpi / 96d);
            using var path = LabelLayout.Rounded(new Rectangle(0, 0, c.Width, c.Height), r);
            var old = c.Region;
            c.Region = new Region(path);
            old?.Dispose();
        }
        if (!rounded.TryGetValue(c, out _)) { rounded.Add(c, true); c.Resize += (_, _) => Apply(); }
        Apply();
    }

    // Text fields lose the 3-D border and get a rounded frame painted by their parent (accent border while focused).
    static readonly ConditionalWeakTable<Control, BarStyle> framed = new();
    void Framed(Control c)
    {
        c.BackColor = Field; c.ForeColor = Ink;
        if (c is TextBox box) box.BorderStyle = BorderStyle.None;
        if (c is NumericUpDown number) number.BorderStyle = BorderStyle.None;
        if (c is TextBoxBase { Multiline: true }) Scrollbars(c);
        c.Margin = new Padding(Math.Max(c.Margin.Left, 9), Math.Max(c.Margin.Top, 9), Math.Max(c.Margin.Right, 9),
            Math.Max(c.Margin.Bottom, 9));
        if (framed.TryGetValue(c, out _)) { framed.AddOrUpdate(c, this); c.Parent?.Invalidate(); return; }
        framed.Add(c, this);
        void Repaint(object? s, EventArgs e) => c.Parent?.Invalidate();
        c.GotFocus += Repaint; c.LostFocus += Repaint; c.VisibleChanged += Repaint; c.LocationChanged += Repaint; c.SizeChanged += Repaint;
        Control? hooked = null;
        void Hook()
        {
            if (c.Parent == hooked) return;
            hooked = c.Parent;
            if (hooked != null && !painters.TryGetValue(hooked, out _)) { painters.Add(hooked, true); hooked.Paint += PaintFrames; }
        }
        c.ParentChanged += (_, _) => Hook();
        Hook();
    }
    static readonly ConditionalWeakTable<Control, object> painters = new();
    static void PaintFrames(object? sender, PaintEventArgs e)
    {
        if (sender is not Control parent) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (Control c in parent.Controls)
        {
            if (!c.Visible || !framed.TryGetValue(c, out var theme)) continue;
            int pad = (int)Math.Round(8 * c.DeviceDpi / 96d), r = (int)Math.Round(Tokens.RadiusField * c.DeviceDpi / 96d);
            var box = Rectangle.Inflate(c.Bounds, pad, pad - 1);
            using var path = LabelLayout.Rounded(box, r);
            using var fill = new SolidBrush(theme.Field);
            bool focused = c.ContainsFocus;
            using var edge = new Pen(focused ? theme.Accent : theme.T.BorderStrong, focused ? 1.6f : 1f);
            e.Graphics.FillPath(fill, path);
            e.Graphics.DrawPath(edge, path);
        }
    }

    /// <summary>Drop-down lists drawn in the theme (the closed box and the open list).</summary>
    internal void List(ComboBox list)
    {
        list.BackColor = Field; list.ForeColor = Ink;
        list.FlatStyle = FlatStyle.Flat;
        if (list.DropDownStyle != ComboBoxStyle.DropDownList) return;
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = Math.Max(list.ItemHeight, list.Font.Height + 8);
        if (listed.TryGetValue(list, out _)) { listed.AddOrUpdate(list, this); list.Invalidate(); return; }
        listed.Add(list, this);
        list.DrawItem += (_, e) =>
        {
            if (!listed.TryGetValue(list, out var theme) || e.Index < 0 || e.Index >= list.Items.Count) return;
            bool selected = e.State.HasFlag(DrawItemState.Selected) && !e.State.HasFlag(DrawItemState.ComboBoxEdit);
            using var bg = new SolidBrush(selected ? theme.T.Raised : theme.Field);
            e.Graphics.FillRectangle(bg, e.Bounds);
            var text = Rectangle.FromLTRB(e.Bounds.Left + 6, e.Bounds.Top, e.Bounds.Right - 2, e.Bounds.Bottom);
            TextRenderer.DrawText(e.Graphics, list.GetItemText(list.Items[e.Index]), list.Font, text,
                !list.Enabled ? theme.Muted : theme.Ink,
                    TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        };
    }
    static readonly ConditionalWeakTable<ComboBox, BarStyle> listed = new();

    /// <summary>The review card and other borderless forms: rounded corners and a thin border.</summary>
    internal void Panel(Form form)
    {
        form.BackColor = Surface; form.ForeColor = Ink;
        Frame(form);
        form.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int r = (int)Math.Round(Radius * form.DeviceDpi / 96d);
            using var path = LabelLayout.Rounded(new Rectangle(0, 0, form.ClientSize.Width - 1, form.ClientSize.Height - 1), r);
            using var edge = new Pen(Line);
            e.Graphics.DrawPath(edge, path);
        };
    }
}
