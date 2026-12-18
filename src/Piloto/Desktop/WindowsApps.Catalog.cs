using Microsoft.Win32;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Piloto.Compat;
namespace Piloto.Desktop;

// Reading the sources of the app catalog (part of WindowsApps): shell:AppsFolder, App Paths, shortcuts, processes and the
// portable list.
internal static partial class WindowsApps
{
    // A source probe that tells "missing" from "unreadable" (File.Exists/Directory.Exists answer false for both).
    enum Probe { Present, Missing, WrongType, Unreadable }
    static Probe Check(string path, bool directory)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            return attributes.HasFlag(FileAttributes.Directory) == directory ? Probe.Present : Probe.WrongType;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return Probe.Missing; }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException or ArgumentException
            or NotSupportedException) { return Probe.Unreadable; }
    }
    static WindowsApp[] Collect(ref bool incomplete)
    {
        // A target file that cannot be probed (AddFile reports through a callback).
        bool unreadable = false;
        var apps = Gather(ref incomplete, () => unreadable = true);
        incomplete |= unreadable;
        return apps;
    }
    // The sources in their fixed order; every source that fails marks the catalog incomplete.
    static WindowsApp[] Gather(ref bool incomplete, Action markUnreadable)
    {
        var gathering = new Gathering(markUnreadable);
        try
        {
            gathering.ReadAppsFolder();
            gathering.ReadAppPaths();
            gathering.ReadShortcuts();
            gathering.ReadRunning();
            gathering.ReadPortable();
            return gathering.Result();
        }
        finally { incomplete |= gathering.Incomplete; }
    }

    // One reading of the catalog: the apps found so far, the executables already listed and whether a source failed.
    sealed class Gathering(Action markUnreadable)
    {
        readonly List<WindowsApp> apps = [];
        readonly HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
        internal bool Incomplete { get; private set; }

        internal WindowsApp[] Result() =>
            apps.DistinctBy(a => a.Id, StringComparer.OrdinalIgnoreCase).OrderBy(a => a.Name).ToArray();

        internal void ReadAppsFolder()
        {
            object? shell = null, folder = null, items = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);
                folder = ((dynamic)shell!).NameSpace("shell:AppsFolder"); items = ((dynamic)folder).Items();
                int count = ((dynamic)items).Count;
                for (int i = 0; i < count; i++)
                {
                    object? obj = null;
                    try
                    {
                        obj = ((dynamic)items).Item(i);
                        dynamic app = obj;
                        string name = app.Name, id = app.Path;
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id) || id.Contains('"') || id.Contains('\n'))
                            continue;
                        string? target = app.ExtendedProperty("System.Link.TargetParsingPath") as string;
                        apps.Add(new(name, id, id.Contains('!') ? "Windows / Store" : "Iniciar", target));
                        if (!string.IsNullOrEmpty(target) && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) paths.Add(target);
                    }
                    catch (COMException) { Incomplete = true; }
                    finally { Release(obj); }
                }
            }
            // A failed AppsFolder is an unavailable catalog, never a conclusive "no such app" (one unreadable item is skipped).
            catch (COMException e) { throw new InvalidOperationException("Couldn't read the Windows app list.", e); }
            finally { Release(items); Release(folder); Release(shell); }
        }

        Probe AddFile(string path, string source, string? name = null, string? link = null)
        {
            if (!Path.IsPathFullyQualified(path)) return Probe.WrongType;
            var probe = Check(path, directory: false);
            if (probe == Probe.Unreadable) markUnreadable();
            if (probe != Probe.Present || !paths.Add(path)) return probe;
            string title = name ?? Path.GetFileNameWithoutExtension(path);
            string launched = link is string l ? l.Split('\0')[0] : path;
            // The same title launching the same executable is one app, whichever source came first.
            if (apps.Any(a => Key(a.Name) == Key(title) && Executable(a) is string exe
                && string.Equals(exe, launched, StringComparison.OrdinalIgnoreCase))) return probe;
            apps.Add(new(title, path, source, path, link));
            return probe;
        }

        internal void ReadAppPaths()
        {
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                try
                {
                    using var reg = RegistryKey.OpenBaseKey(hive, view);
                    using var root = reg.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
                    if (root == null) continue;
                    foreach (string name in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var key = root.OpenSubKey(name);
                            if (key?.GetValue("") is not string v) continue;
                            var path = Environment.ExpandEnvironmentVariables(Js.Trim(v).Trim('"'));
                            if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) AddFile(path, "Registro");
                        }
                        catch (UnauthorizedAccessException) { Incomplete = true; }
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    Incomplete = true;
                }
        }

        internal void ReadShortcuts()
        {
            foreach (var dir in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms,
                Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
            {
                var path = Environment.GetFolderPath(dir);
                var folderProbe = Check(path, directory: true);
                // A source that exists with the wrong type, or cannot be read, makes the catalog incomplete.
                if (folderProbe is Probe.Unreadable or Probe.WrongType) Incomplete = true;
                if (folderProbe != Probe.Present) continue;
                // An unreadable folder makes the catalog incomplete (it is never skipped silently).
                var opts = new EnumerationOptions { IgnoreInaccessible = false,
                    RecurseSubdirectories = dir is Environment.SpecialFolder.Programs or Environment.SpecialFolder.CommonPrograms,
                    AttributesToSkip = FileAttributes.ReparsePoint };
                try
                {
                    foreach (var shortcut in Directory.EnumerateFiles(path, "*.lnk", opts)) AddShortcut(shortcut);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    Incomplete = true;
                }
            }
        }

        void AddShortcut(string shortcut)
        {
            string name = Path.GetFileNameWithoutExtension(shortcut);
            var link = LinkTarget(shortcut);
            // A homonym is the same app only when the shortcut points at a target an earlier source already has;
            // a shortcut to a different target stays, so the picker can offer both.
            // The same title launching the same executable is the same app, whatever its arguments (Chrome's own
            // shortcuts carry --source-shortcut-location=…): otherwise "open Google Chrome" becomes a picker.
            // Another title (an alternative name) stays searchable.
            if (link is { } same && apps.Any(a => Key(a.Name) == Key(name) && Executable(a) is string exe
                && string.Equals(exe, same.target, StringComparison.OrdinalIgnoreCase))) return;
            AddFile(shortcut, "Atalho", null, link == null ? null : link.Value.target + "\0" + link.Value.args);
        }

        internal void ReadRunning()
        {
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    try
                    {
                        if (process.Id != Environment.ProcessId && process.MainWindowHandle != 0
                            && !Destination.IsBar(process.MainWindowHandle) && process.MainModule?.FileName is string exe)
                            AddFile(exe, "Em execução");
                    }
                    catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception
                        or NotSupportedException) { }
                }
            }
        }

        // Running processes are a supplementary source (system processes always deny access); the saved portable list is
        // a real source: failing to read it makes the catalog incomplete.
        internal void ReadPortable()
        {
            try
            {
                var store = Store;
                var storeProbe = store == null ? Probe.Unreadable : Check(store, directory: false);
                // A saved entry that is not an absolute path, or points at a folder, is a declared app that cannot be read: the
                // catalog is incomplete (never silently complete without it).
                if (storeProbe is Probe.Unreadable or Probe.WrongType) Incomplete = true;
                if (storeProbe == Probe.Present)
                    foreach (string path in File.ReadLines(store!))
                        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && AddFile(path, "Portátil") is Probe.WrongType)
                            Incomplete = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Incomplete = true;
            }
        }
    }
}
