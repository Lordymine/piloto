// The UI Automation adapter: start the UIA helper, validate every reply,
// check for takeover before invoking, and kill the helper on cancellation or after 1850 ms.
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Piloto.Actions;
using Piloto.Models;
namespace Piloto.Desktop;

/// <summary>How to start the helper process: file, arguments, environment, hidden window and shell use.</summary>
internal sealed record HelperCommand(string File, string[] Args, IReadOnlyDictionary<string, string?> Env, bool WindowsHide, bool Shell);

/// <summary>The helper process as the adapter sees it; the tests drive both sides without UI Automation.</summary>
internal interface IHelperChild
{
    /// <summary>Bytes arrived from the helper's stdout (on a background thread).</summary>
    event Action<byte[]>? Data;
    /// <summary>The helper exited (exit code), after all its output was read.</summary>
    event Action<int>? Closed;
    /// <summary>Writes to the helper's stdin.</summary>
    void Write(string text);
    /// <summary>Writes to the helper's stdin and closes it.</summary>
    void End(string text);
    /// <summary>Kills the helper.</summary>
    void Kill();
}

/// <summary>
/// Reads the controls of the active window and invokes buttons through the "Piloto --uia" helper (UiaWorker).
/// </summary>
/// <remarks>
/// Starts the helper on each query, validates each reply, checks for a takeover before invoking and kills the helper on cancellation or
/// after 1850 ms.
/// </remarks>
internal sealed class WindowsControls(Func<HelperCommand, IHelperChild>? start = null) : IControlAdapter
{
    /// <summary>The deadline of each helper query, in ms.</summary>
    internal const int Timeout = 1850;
    static readonly HashSet<string> Roles = ["button", "link", "tab", "checkbox", "radio", "menuitem", "switch"];
    // The agent's extra roles, accepted only in a reply to an extended snapshot.
    static readonly HashSet<string> AgentRoles = [.. Roles, "textbox", "combobox", "listitem", "treeitem", "menu"];
    static bool Token(string? value) => value != null && Regex.IsMatch(value, @"^[a-f0-9]{64}\z");
    readonly Func<HelperCommand, IHelperChild>? start = start ?? (OperatingSystem.IsWindows() ? ProcessChild.Start : null);

    /// <summary>Validates a control coming from the helper (basic roles); null when invalid.</summary>
    internal static Map.Entry? Item(JsonNode? value) => Item(value, false);
    /// <summary>Validates a control coming from the helper; extended accepts the agent's extra roles. null when invalid.</summary>
    internal static Map.Entry? Item(JsonNode? value, bool extended)
    {
        if (value is not JsonObject o) return null;
        string? id = LocalServices.Text(o["id"]), name = LocalServices.Text(o["name"]), role = LocalServices.Text(o["role"]);
        double? N(string key) => o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<double>(out var d)
            ? d : null;
        double?[] box = [N("x"), N("y"), N("width"), N("height")];
        if (!Token(id) || role == null || !(extended ? AgentRoles : Roles).Contains(role) || Map.Clean(name) == "" ||
            box.Any(n => n is not double d || !double.IsFinite(d) || Math.Abs(d) > 1_000_000) || box[2] < 1 || box[3] < 1) return null;
        bool loose = extended && o["loose"] is JsonValue l && l.TryGetValue<bool>(out var flag) && flag;
        return new Map.Entry(id!, name!, role, new Map.Box(box[0]!.Value, box[1]!.Value, box[2]!.Value, box[3]!.Value), loose);
    }
    /// <summary>Validates the helper's snapshot reply (basic roles); null when invalid.</summary>
    internal static Snapshot? SnapshotData(JsonNode? value) => SnapshotData(value, false);
    /// <summary>Validates the snapshot reply (window token, at most 96 controls, unique ids); null when invalid.</summary>
    internal static Snapshot? SnapshotData(JsonNode? value, bool extended)
    {
        if (value is not JsonObject o || !Token(LocalServices.Text(o["window"])) || o["controls"] is not JsonArray list
            || list.Count > 96) return null;
        var controls = list.Select(c => Item(c, extended)).OfType<Map.Entry>().ToArray();
        if (controls.Select(c => c.Id).Distinct().Count() != controls.Length) return null;
        return new Snapshot(LocalServices.Text(o["window"])!, controls);
    }
    static bool SameTarget(JsonNode? reply, string window, Map.Entry expected) =>
        reply is JsonObject o && LocalServices.Text(o["window"]) == window && o["controls"] is JsonArray { Count: 1 } list
            && Item(list[0]) == expected;

    /// <summary>
    /// The bar stays on screen during captures, so every UI Automation query first makes it transparent to hit testing
    /// (WindowFromPoint and FromPoint reach the control beneath it, as if the bar were hidden).
    /// </summary>
    internal static Func<IDisposable?>? Shield;
    static async Task<T> Shielded<T>(Func<Task<T>> query)
    {
        using var shield = Shield?.Invoke();
        return await query();
    }
    /// <inheritdoc/>
    public Task<Snapshot?> Snapshot(CancellationToken ct) => Shielded(() => Run<Snapshot?>("snapshot", null, null, ct));
    /// <inheritdoc/>
    public Task<Snapshot?> Snapshot(bool extended, CancellationToken ct) =>
        Shielded(() => Run<Snapshot?>("snapshot", null, null, ct, extended));
    /// <inheritdoc/>
    public Task<bool> Matches(Map.Item target, CancellationToken ct) => Shielded(() => Run<bool>("matches", target, null, ct));
    /// <inheritdoc/>
    public Task<bool> Press(Map.Item target, Func<Task> check, CancellationToken ct) =>
        Shielded(() => Run<bool>("press", target, check, ct));

    Task<T> Run<T>(string method, Map.Item? target, Func<Task>? check, CancellationToken signal, bool extended = false)
    {
        bool reading = method == "snapshot", press = method == "press";
        T failure = default!;
        if (reading) failure = (T)(object?)null!; else failure = (T)(object)false;
        if (start == null || signal.IsCancellationRequested) return Task.FromResult(failure);
        var request = new JsonObject { ["self"] = Environment.ProcessId };
        if (reading && extended) request["extended"] = true;
        Map.Entry? expected = null;
        if (!reading)
        {
            expected = target?.Target;
            if (target == null || !Token(target.Window) || expected == null || Item(EntryJson(expected)) != expected
                || (press && expected.Role != "button"))
                return Task.FromResult(failure);
            request["window"] = target.Window;
            request["x"] = (int)Math.Floor(expected.Area.X + expected.Area.Width / 2d);
            request["y"] = (int)Math.Floor(expected.Area.Y + expected.Area.Height / 2d);
            request["press"] = press;
        }
        return new Exchange<T>(failure, reading, press, extended, target, expected, check, signal).Begin(start, request);
    }

    // One helper run: starts the child, sends the request, reads its one-line reply and, for "press", confirms through
    // check() before sending "invoke". Any failure, timeout or cancellation ends it with the failure value, once.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification =
        "The timer is disposed in Finish, which always runs once: reply, helper exit, timeout or cancellation.")]
    sealed class Exchange<T>(T failure, bool reading, bool press, bool extended, Map.Item? target, Map.Entry? expected,
        Func<Task>? check, CancellationToken signal)
    {
        readonly TaskCompletionSource<T> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly StringBuilder buffer = new();
        readonly Decoder utf8 = new UTF8Encoding(false).GetDecoder();
        readonly Stopwatch deadline = Stopwatch.StartNew();
        readonly object gate = new();
        IHelperChild? child;
        bool checking, confirmed, finished;
        object? result; bool hasResult;
        System.Threading.Timer? timer;
        CancellationTokenRegistration registration;

        void Finish(T value)
        {
            lock (gate) { if (finished) return; finished = true; }
            timer?.Dispose();
            registration.Dispose();
            try { child?.Kill(); } catch (Exception) { }
            done.TrySetResult(value);
        }
        void Cancel() => Finish(failure);

        internal Task<T> Begin(Func<HelperCommand, IHelperChild> start, JsonObject request)
        {
            timer = new System.Threading.Timer(_ => Cancel(), null, Timeout, System.Threading.Timeout.Infinite);
            try
            {
                child = start(new HelperCommand(Environment.ProcessPath ?? "", ProcessChild.Arguments(), ProcessChild.HelperEnvironment(),
                    WindowsHide: true, Shell: false));
                // A timeout or cancellation during start() must not leave the helper running.
                lock (gate) if (finished) { try { child.Kill(); } catch (Exception) { } return done.Task; }
                registration = signal.Register(Cancel);
                child.Closed += code => Finish(code == 0 && hasResult && buffer.Length == 0 && !signal.IsCancellationRequested ? (T)result!
                    : failure);
                child.Data += OnData;
                var line = request.ToJsonString() + "\n";
                if (press) child.Write(line); else child.End(line);
            }
            catch (Exception) { Cancel(); }
            return done.Task;
        }

        async void OnData(byte[] bytes)
        {
            if (finished) return;
            var chars = new char[utf8.GetCharCount(bytes, 0, bytes.Length, false)];
            utf8.GetChars(bytes, 0, bytes.Length, chars, 0, false);
            buffer.Append(chars);
            if (checking || buffer.Length > 96 * 1024 || hasResult) { Cancel(); return; }
            if (!buffer.ToString().Contains('\n')) return;
            try
            {
                var reply = JsonNode.Parse(buffer.ToString());
                buffer.Clear();
                if (reading) { result = SnapshotData(reply, extended); hasResult = true; return; }
                if (confirmed) { result = reply is JsonValue v && v.TryGetValue<bool>(out var b) && b; hasResult = true; return; }
                if (signal.IsCancellationRequested || !SameTarget(reply, target!.Window, expected!)) { Cancel(); return; }
                if (!press) { result = true; hasResult = true; return; }
                // A user may take over while the helper or a provider starts. Like `await check()`,
                // never invoke in the same turn that read the reply.
                checking = true;
                await Task.Yield();
                if (check != null)
                {
                    try { await check(); } catch (Exception) { Cancel(); return; }
                    checking = false;
                }
                if (finished || signal.IsCancellationRequested || deadline.ElapsedMilliseconds >= Timeout) { Cancel(); return; }
                confirmed = true;
                child!.End("invoke\n");
            }
            catch (Exception) { Cancel(); }
        }
    }
    static JsonObject EntryJson(Map.Entry e) => new()
    {
        ["id"] = e.Id, ["name"] = e.Name, ["role"] = e.Role, ["x"] = e.Area.X, ["y"] = e.Area.Y, ["width"] = e.Area.Width,
            ["height"] = e.Area.Height,
    };

    /// <summary>The real helper: this executable in --uia mode, with no provider keys in the environment.</summary>
    internal sealed class ProcessChild : IHelperChild
    {
        readonly Process process;
        /// <inheritdoc/>
        public event Action<byte[]>? Data;
        /// <inheritdoc/>
        public event Action<int>? Closed;
        /// <summary>The helper's arguments ("--uia", with the assembly path when it runs through dotnet).</summary>
        internal static string[] Arguments()
        {
            var path = Environment.ProcessPath ?? "";
            return Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                ? [typeof(WindowsControls).Assembly.Location, "--uia"] : ["--uia"];
        }
        /// <summary>
        /// The helper's minimal environment: only system and user folders and a restricted PATH (no API key gets through).
        /// </summary>
        internal static IReadOnlyDictionary<string, string?> HelperEnvironment()
        {
            var root = System.Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
            var keep = new[] { "TEMP", "TMP", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "ProgramData", "ProgramFiles", "DOTNET_ROOT" };
            var env = keep.ToDictionary(k => k, k => System.Environment.GetEnvironmentVariable(k));
            env["SystemRoot"] = env["WINDIR"] = root;
            env["PATH"] = string.Join(";", Path.Combine(root, "System32"), root,
                Path.GetDirectoryName(System.Environment.ProcessPath) ?? "");
            return env;
        }
        ProcessChild(Process process) => this.process = process;
        /// <summary>Starts the helper and forwards its output in a background task.</summary>
        internal static IHelperChild Start(HelperCommand command)
        {
            var info = new ProcessStartInfo(command.File) { UseShellExecute = command.Shell, CreateNoWindow = command.WindowsHide,
                RedirectStandardInput = true, RedirectStandardOutput = true,
                StandardInputEncoding = new UTF8Encoding(false), WorkingDirectory = AppContext.BaseDirectory };
            foreach (var arg in command.Args) info.ArgumentList.Add(arg);
            info.Environment.Clear();
            foreach (var (key, value) in command.Env) if (value != null) info.Environment[key] = value;
            var child = new ProcessChild(new Process { StartInfo = info });
            child.process.Start();
            // Like Node's "close": report the exit only after the whole output has been read.
            _ = Task.Run(async () =>
            {
                var chunk = new byte[4096];
                var stdout = child.process.StandardOutput.BaseStream;
                try { int n; while ((n = await stdout.ReadAsync(chunk)) > 0) child.Data?.Invoke(chunk[..n]); }
                catch (Exception) { }
                await child.process.WaitForExitAsync();
                child.Closed?.Invoke(child.process.ExitCode);
            });
            return child;
        }
        /// <inheritdoc/>
        public void Write(string text) { process.StandardInput.Write(text); process.StandardInput.Flush(); }
        /// <inheritdoc/>
        public void End(string text) { Write(text); process.StandardInput.Close(); }
        /// <inheritdoc/>
        public void Kill() { if (!process.HasExited) process.Kill(); }
    }
}
