using Piloto.Actions;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using static Piloto.Desktop.Win32;

namespace Piloto.Desktop;

/// <summary>Follow a verified label while its window translates, without recapturing the desktop.</summary>
internal static class LabelAnchor
{
    internal static void Track(Annotation label, Step step, Rectangle desktop, Map.Item? item, PixelLabel? pixels = null)
    {
        var point = pixels?.Center ?? new Point(desktop.Left + (int)Math.Floor(step.x!.Value * desktop.Width / 1000),
            desktop.Top + (int)Math.Floor(step.y!.Value * desktop.Height / 1000));
        var child = WindowFromPoint(point);
        var window = GetAncestor(child, 2);
        if (window == 0 || DesktopWindows.OwnWindow(window) || !GetWindowRect(window, out var original)) return;
        var process = ProcessOf(window);
        var timer = new System.Windows.Forms.Timer { Interval = 50 };
        var previous = Size.Empty;
        var offset = Size.Empty;
        var stop = new CancellationTokenSource();
        label.Disposed += (_, _) => { timer.Dispose(); stop.Cancel(); stop.Dispose(); };
        label.UserGesture += _ => { timer.Stop(); stop.Cancel(); };
        timer.Tick += (_, _) =>
        {
            if (label.IsDisposed || label.Dismiss?.Capture == true) return;
            if (!IsWindowVisible(window) || IsIconic(window) || ProcessOf(window) != process ||
                !GetWindowRect(window, out var rect) || rect.right - rect.x != original.right - original.x ||
                rect.bottom - rect.y != original.bottom - original.y)
            {
                label.Dispose();
                return;
            }
            var delta = new Size(rect.x - original.x, rect.y - original.y) + offset;
            var at = point + delta;
            if (!desktop.Contains(at) || WindowFromPoint(at) != child || GetAncestor(child, 2) != window)
            {
                label.Dispose();
                return;
            }
            // After a move the old arrow may still cover the new crop until the next desktop frame.
            if (delta == previous)
            {
                if (pixels != null && !pixels.Unchanged(delta)) label.Dispose();
                return;
            }
            label.Location = desktop.Location + delta;
            if (label.Dismiss is { } button) button.Location += delta - previous;
            previous = delta;
        };
        timer.Start();
        if (item?.Target.Role is "listitem" or "treeitem")
        {
            var box = item.Target.Area;
            int x = (int)Math.Floor(box.X + box.Width / 2) - original.x;
            int y = (int)Math.Floor(box.Y + box.Height / 2) - original.y;
            _ = FollowRow(label, item, window, x, y, value => { offset = value; label.RowTracked = true; }, stop.Token);
        }
    }

    static async Task FollowRow(Annotation label, Map.Item item, nint window, int x, int y,
        Action<Size> update, CancellationToken token)
    {
        var command = new HelperCommand(Environment.ProcessPath ?? "", WindowsControls.ProcessChild.Arguments(),
            WindowsControls.ProcessChild.HelperEnvironment(), WindowsHide: true, Shell: false);
        try
        {
            using var helper = Process.Start(WindowsControls.ProcessChild.StartInfo(command));
            if (helper == null) return;
            try
            {
                string request = JsonSerializer.Serialize(new { self = Environment.ProcessId, root = (long)window,
                    follow = item.Target.Id, name = item.Target.Name, window = item.Window, x, y });
                await helper.StandardInput.WriteLineAsync(request.AsMemory(), token);
                helper.StandardInput.Close();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                while (!token.IsCancellationRequested)
                {
                    timeout.CancelAfter(WindowsControls.Timeout);
                    var line = await helper.StandardOutput.ReadLineAsync(timeout.Token);
                    if (line?.Split(',') is not [var sx, var sy] ||
                        !int.TryParse(sx, CultureInfo.InvariantCulture, out int dx) ||
                        !int.TryParse(sy, CultureInfo.InvariantCulture, out int dy)) break;
                    update(new Size(dx - x, dy - y));
                }
            }
            finally { if (!helper.HasExited) helper.Kill(); }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or
            InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally
        {
            if (!token.IsCancellationRequested && !label.IsDisposed) label.Dispose();
        }
    }
}
