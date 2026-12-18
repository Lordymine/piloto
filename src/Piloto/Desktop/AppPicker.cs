// The app picker dialog (AppLauncher.ChooseApp): the options a resolution found, widened to the whole catalog when the
// person types.
using Piloto.Infrastructure;
namespace Piloto.Desktop;

/// <summary>
/// The modal app picker dialog: lists the options the resolution found (or the whole catalog filtered by the search) and the
/// "Add .exe…" button, which saves the path in %LOCALAPPDATA%\SkydiveWindows\apps.txt (WindowsApps.Remember).
/// </summary>
/// <remarks>Created and shown by <see cref="AppLauncher.ChooseApp"/>, on the UI thread; disposing closes the dialog.</remarks>
internal sealed class AppPicker : IDisposable
{
    readonly Form dlg;
    readonly TextBox search;
    readonly Label count, info;
    readonly ListBox list;
    readonly Button add, ok;
    readonly WindowsApp[]? resolved;
    readonly WindowsApps.Budget budget;
    readonly CancellationToken ct;
    WindowsApp[] apps;
    bool useResolved;

    /// <summary>Builds the dialog with the search box filled with <c>term</c> and already filtered.</summary>
    internal AppPicker(Font font, string term, WindowsApp[]? resolved, WindowsApp[] apps, WindowsApps.Budget budget,
        CancellationToken ct)
    {
        this.resolved = resolved; this.apps = apps; this.budget = budget; this.ct = ct;
        dlg = new Form { Text = I18n.Tr("Windows apps"), StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(540, 480), MinimizeBox = false, MaximizeBox = false, Font = font,
            FormBorderStyle = FormBorderStyle.FixedDialog };
        search = new TextBox { Left = 16, Top = 42, Width = 508, Text = term, PlaceholderText = I18n.Tr("App name") };
        count = new Label { Left = 16, Top = 12, Width = 508, Height = 25 };
        list = new ListBox { Left = 16, Top = 80, Width = 508, Height = 262, IntegralHeight = false };
        info = new Label { Left = 16, Top = 350, Width = 508, Height = 60, AutoEllipsis = true };
        add = new Button { Left = 16, Width = 170, Top = 423, Height = 38, Text = I18n.Tr("Add .exe…") };
        var back = new Button { Left = 270, Width = 120, Top = 423, Height = 38, Text = I18n.Tr("Cancel"),
            DialogResult = DialogResult.Cancel };
        ok = new Button { Left = 400, Width = 124, Top = 423, Height = 38, Text = I18n.Tr("Open"), DialogResult = DialogResult.OK };
        useResolved = resolved is { Length: > 0 };
        list.SelectedIndexChanged += (_, _) =>
            { ok.Enabled = list.SelectedItem != null; if (list.SelectedItem is WindowsApp a) info.Text = a.Target ?? a.Id; };
        list.DoubleClick += (_, _) => { if (ok.Enabled) dlg.DialogResult = DialogResult.OK; };
        search.TextChanged += (_, _) => { useResolved = false; Filter(); };
        add.Click += async (_, _) => await AddExecutable();
        dlg.Controls.AddRange([search, count, list, info, add, back, ok]); dlg.AcceptButton = ok; dlg.CancelButton = back; Filter();
    }

    /// <summary>Shows the dialog and returns the chosen app, or null if cancelled.</summary>
    internal WindowsApp? Show(IWin32Window owner) => dlg.ShowDialog(owner) == DialogResult.OK ? list.SelectedItem as WindowsApp : null;

    /// <summary>Closes the dialog from any thread (the request was cancelled), if it already has a window.</summary>
    internal void Close() { if (dlg.IsHandleCreated) dlg.BeginInvoke(() => dlg.Close()); }

    /// <summary>Disposes the dialog and its controls.</summary>
    public void Dispose() => dlg.Dispose();

    void Filter()
    {
        string q = WindowsApps.Key(search.Text);
        list.BeginUpdate(); list.Items.Clear();
        foreach (var app in useResolved ? resolved!
            : apps.Where(a => WindowsApps.Key(a.Name).Contains(q) || WindowsApps.Key(a.Id) == q)) list.Items.Add(app);
        list.EndUpdate();
        count.Text = I18n.Tr("{count} of {total} entries • select the app",
            new Dictionary<string, string> { ["count"] = $"{list.Items.Count}", ["total"] = $"{apps.Length}" });
        list.SelectedIndex = list.Items.Count == 1 ? 0 : -1; ok.Enabled = list.SelectedIndex >= 0;
        if (!ok.Enabled) info.Text = I18n.Tr("If a program is missing, add its executable with the button below.");
    }

    async Task AddExecutable()
    {
        using var file = new OpenFileDialog { Filter = I18n.Tr("App (*.exe)|*.exe"), CheckFileExists = true };
        if (file.ShowDialog(dlg) != DialogResult.OK) return;
        // A request stopped while the file dialog was open persists nothing.
        if (ct.IsCancellationRequested || dlg.IsDisposed || !dlg.Visible) return;
        // One addition at a time: a later one never races an earlier refresh.
        add.Enabled = false;
        try
        {
            // A person chose the file: the refresh that depends on it gets a new budget first.
            budget.Renew();
            WindowsApps.Remember(file.FileName); apps = (await WindowsApps.Within(budget, ct)).Apps;
            if (dlg.IsDisposed) return;
            // The whole refreshed catalog (the same text would not raise TextChanged), with the new entry selected.
            useResolved = false; search.Text = Path.GetFileNameWithoutExtension(file.FileName); Filter();
            SelectAdded(Path.GetFullPath(file.FileName));
        }
        catch (Exception e) { if (!dlg.IsDisposed) info.Text = e.Message; }
        finally { if (!dlg.IsDisposed) add.Enabled = true; }
    }

    // The entry for that executable: its own, or the one an earlier source already gave it (by target).
    void SelectAdded(string full)
    {
        var added = apps.FirstOrDefault(a => string.Equals(a.Id, full, StringComparison.OrdinalIgnoreCase))
            ?? apps.FirstOrDefault(a => string.Equals(Physical(a.Target), full, StringComparison.OrdinalIgnoreCase));
        if (added != null)
        {
            if (!list.Items.Contains(added)) { search.Text = added.Name; Filter(); }
            if (!list.Items.Contains(added)) list.Items.Insert(0, added);
            list.SelectedItem = added;
        }
    }

    static string? Physical(string? target)
    {
        // Only a fully qualified path is a physical target; anything else is skipped on its own.
        if (string.IsNullOrEmpty(target) || !Path.IsPathFullyQualified(target)) return null;
        try
        {
            return Path.GetFullPath(target);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
