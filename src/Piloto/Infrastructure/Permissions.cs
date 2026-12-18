// The access state each platform reports and the Windows screen and microphone checks.
using NAudio.Wave;
using System.Diagnostics;
using Piloto.Bar;
using Piloto.Connection;
namespace Piloto.Infrastructure;

/// <summary>
/// The access state of Piloto (what each platform reports and the checks on Windows) and the "Permissions" dialog that tests the screen
/// and the microphone.
/// </summary>
/// <remarks>The tests are local: the capture and the microphone sample are discarded; nothing is saved or sent.</remarks>
internal sealed class Permissions
{
    // The input tools each Linux session needs.
    static readonly string[] HyprlandTools = ["hyprctl", "wtype", "wlrctl"];
    static readonly string[] X11Tools = ["xdotool"];
    /// <summary>Windows never asks for input access: the state is always "ready".</summary>
    internal static string Input => "ready";
    /// <summary>Screen state: "test" until checked, then "ready".</summary>
    internal string Screen { get; private set; } = "test";
    /// <summary>Microphone state: "test", "ready" after a sample, or "settings" when it failed (check the privacy settings).</summary>
    internal string Mic { get; private set; } = "test";
    /// <summary>The Windows detail text, translated for the interface.</summary>
    internal static string Detail => I18n.Tr(Of("win32").Detail);
    /// <summary>The state a platform reports: input, screen, microphone, detail and screen detail (null when there is none).</summary>
    internal sealed record Status(string Input, string Screen, string Mic, string Detail, string? ScreenDetail = null);
    /// <summary>The macOS permission queries (used only by the "darwin" branch of Of, in the tests).</summary>
    internal interface ISystem
    {
        /// <summary>The app has the Accessibility permission on macOS (prompt: ask the user).</summary>
        bool IsTrustedAccessibilityClient(bool prompt);
        /// <summary>The access state of "microphone" or "screen" on macOS ("granted", "denied", "restricted"…).</summary>
        string GetMediaAccessStatus(string kind);
    }
    // available(file): an executable file on PATH (X_OK).
    static bool Available(string file) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Any(dir => dir.Length > 0 && File.Exists(Path.Combine(dir, file))
            && (OperatingSystem.IsWindows() || (File.GetUnixFileMode(Path.Combine(dir, file)) & (UnixFileMode.UserExecute
            | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0));
    /// <summary>The state each platform reports before the checks.</summary>
    internal static Status Of(string platform, ISystem? system = null, bool hypr = false, IReadOnlyDictionary<string, string?>? env = null,
        Func<string, bool>? has = null)
    {
        env ??= Providers.ProcessEnv();
        has ??= Available;
        if (platform == "darwin")
        {
            var mic = system!.GetMediaAccessStatus("microphone");
            return new(system.IsTrustedAccessibilityClient(false) ? "ready" : "allow",
                system.GetMediaAccessStatus("screen") == "granted" ? "ready" : "allow",
                mic switch { "granted" => "ready", "denied" => "settings", "restricted" => "restricted", _ => "allow" },
                "Allow Accessibility to click and type.");
        }
        if (platform == "win32") return new("ready", "test", "test", "Standard apps only. Windows protects elevated windows.");
        var missing = (hypr ? HyprlandTools : X11Tools).Where(bin => !has(bin)).ToArray();
        bool unsupported = !string.IsNullOrEmpty(env.GetValueOrDefault("WAYLAND_DISPLAY")) && !hypr;
        return new(unsupported || missing.Length > 0 ? "help" : "ready",
            hypr && !has("grim") ? "help" : "test",
            "test",
            unsupported ? "Use Hyprland or an X11 session." : missing.Length > 0 ? "Install " + string.Join(", ", missing) + " and recheck."
                : hypr ? "Hyprland tools found. Use one display." : "X11 input via xdotool.",
            hypr && !has("grim") ? "Install grim to capture your display." : null);
    }
    /// <summary>A check is in progress (another call to Check is ignored).</summary>
    internal bool Checking { get; private set; }
    /// <summary>
    /// Tests the microphone (one sample) or the screen (one capture) and updates Mic or Screen; the result is discarded. Throws the failure for the
    /// dialog to show.
    /// </summary>
    internal async Task Check(bool microphone, Func<Bitmap> capture, Func<CancellationToken, Task> sample, CancellationToken token)
    {
        if (Checking) return;
        Checking = true;
        try
        {
            token.ThrowIfCancellationRequested();
            if (microphone)
            {
                Mic = "test";
                await sample(token);
                token.ThrowIfCancellationRequested();
                Mic = "ready";
            }
            else
            {
                Screen = "test";
                using var frame = capture();
                if (frame.Width <= 0 || frame.Height <= 0) throw new InvalidDataException(I18n.Tr("Capture unavailable."));
                token.ThrowIfCancellationRequested();
                Screen = "ready";
            }
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            if (microphone) Mic = "settings";
            throw;
        }
        finally { Checking = false; }
    }
    /// <summary>Opens the microphone at the given index (16 kHz, mono) and waits up to 4 s for the first audio; the sample is discarded.</summary>
    internal static async Task Sample(int index, CancellationToken token)
    {
        using var input = new WaveInEvent { WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 40, DeviceNumber = index };
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        input.DataAvailable += (_, e) => { if (e.BytesRecorded > 0) ready.TrySetResult(); };
        input.RecordingStopped += (_, e) => ready.TrySetException(e.Exception ?? new InvalidOperationException(I18n.Tr("Microphone interrupted.")));
        input.StartRecording();
        try { await ready.Task.WaitAsync(TimeSpan.FromSeconds(4), token); }
        finally { input.StopRecording(); }
    }
    /// <summary>
    /// Creates the "Piloto • Permissões" dialog (Piloto theme) with the test buttons and the shortcut to the Windows microphone privacy settings;
    /// the caller shows it.
    /// </summary>
    internal static Form Dialog(int index, string device, Func<Bitmap> capture, Func<CancellationToken, Task>? sample = null)
    {
        var state = new Permissions();
        var dlg = new Form
        {
            Text = I18n.Tr("Piloto • Permissions"),
            ClientSize = new(484, 370),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            AutoScroll = true
        };
        var life = new CancellationTokenSource();
        var token = life.Token;
        void Cleanup(object? sender, EventArgs args) { dlg.Disposed -= Cleanup; life.Cancel(); life.Dispose(); }
        dlg.Disposed += Cleanup;
        Label Explain(string text, int y, int width = 445)
        {
            var label = new Label { Text = text, Left = 18, Top = y, Width = width, Height = 54, UseMnemonic = false };
            dlg.Controls.Add(label); return label;
        }
        Explain(I18n.Tr("Computer control   •   Available\r\n") + Detail, 16);
        Explain(I18n.Tr("Main screen\r\nChecks a capture and discards the image."), 88, 310);
        Explain(I18n.Tr("Microphone   •   ") + device + I18n.Tr("\r\nChecks access and discards the sample."), 157, 310);
        var notice = Explain(I18n.Tr("Local tests. No image or recording will be saved or sent."), 223);
        var screen = new Button { Name = "testScreen", Text = I18n.Tr("Test screen"), Left = 336, Top = 88, Width = 126, Height = 36 };
        var mic = new Button { Name = "testMic", Text = I18n.Tr("Test microphone"), Left = 336, Top = 157, Width = 126, Height = 36 };
        var settings = new Button { Text = I18n.Tr("Microphone privacy"), Left = 18, Top = 306, Width = 215, Height = 37 };
        var close = new Button { Text = I18n.Tr("Back"), Left = 335, Top = 306, Width = 127, Height = 37, DialogResult = DialogResult.Cancel };
        dlg.CancelButton = close;
        dlg.Controls.AddRange([screen, mic, settings, close]);
        settings.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { notice.Text = ex.Message; }
        };
        Func<CancellationToken, Task> Sampler() => sample ?? (ct => Sample(index, ct));
        screen.Click += async (_, _) => await state.Test(false, screen, mic, notice, capture, Sampler(), token);
        mic.Click += async (_, _) => await state.Test(true, screen, mic, notice, capture, Sampler(), token);
        // The Piloto theme.
        BarStyle.SystemTheme().Dress(dlg,close);
        return dlg;
    }
    // One test of the dialog: the buttons wait, the notice says the outcome, and a passed check keeps its button off.
    async Task Test(bool audio, Button screen, Button mic, Label notice, Func<Bitmap> capture, Func<CancellationToken, Task> sample,
        CancellationToken token)
    {
        screen.Enabled = mic.Enabled = false;
        notice.Text = I18n.Tr("Checking access…");
        try
        {
            await Check(audio, capture, sample, token);
            if (token.IsCancellationRequested) return;
            (audio ? mic : screen).Text = I18n.Tr("✓ Ready");
            notice.Text = audio ? I18n.Tr("The device provided a sample. Listening has stopped.")
                : I18n.Tr("Capture complete. The image was discarded.");
        }
        catch (Exception e)
        {
            if (!token.IsCancellationRequested) notice.Text =
                (audio ? I18n.Tr("Check the microphone privacy settings. ") : I18n.Tr("Capture failed. ")) + e.Message;
        }
        finally
        {
            if (!token.IsCancellationRequested) { screen.Enabled = Screen != "ready"; mic.Enabled = Mic != "ready"; }
        }
    }
}
