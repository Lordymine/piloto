// The controls of the bar that also hold state. The services do not touch them; they read and write the bar's state through PilotContext.Bar (BarModel), which keeps the values
// in these controls.
using Piloto.Bar;
namespace Piloto.App;

/// <summary>
/// The bar controls whose values are part of its state: the full panel from the first previews (shown when
/// the bar is not compact) and the capsule's request field. The services see these values as <see cref="BarModel"/>:
/// <see cref="Cloud"/>.Checked turns on the cloud transcriber, <see cref="Devices"/>.SelectedIndex picks the microphone,
/// <see cref="Input"/>.Text is the request, <see cref="Status"/>.Text is the status line, <see cref="Run"/>.Enabled says that a
/// proposal can be confirmed. The window and the capsule position them.
/// </summary>
internal sealed class BarControls
{
    /// <summary>Creates a full-panel button with its style (width w in pixels).</summary>
    internal static Button Btn(string name, int w) =>
        new() { Text = name, Width = w, Height = 39, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(40, 56, 77),
        ForeColor = Color.White };

    /// <summary>The request (typed in the panel, or copied from the capsule field).</summary>
    internal TextBox Input { get; } = new() { PlaceholderText = PilotContext.Tr("E.g. What’s on the screen?"), Width = 440 };

    /// <summary>Vision: sends the screen before and after actions; the text says what the connection does with it.</summary>
    internal CheckBox Screen { get; } =
        new() { Text = PilotContext.Tr("Vision • send the screen to GPT before and after actions"), AutoSize = true };

    /// <summary>Sends the request.</summary>
    internal Button Ask { get; } = Btn(PilotContext.Tr("Send request"), 148);

    /// <summary>Confirms the open proposal (enabled only while there is one).</summary>
    internal Button Run { get; } = Btn(PilotContext.Tr("Run"), 140);

    /// <summary>Stops everything.</summary>
    internal Button Cancel { get; } = Btn(PilotContext.Tr("Cancel"), 140);

    /// <summary>Turns the microphone on or off.</summary>
    internal Button Mic { get; } = Btn(PilotContext.Tr("Turn on microphone"), 210);

    /// <summary>What the transcribing microphone heard, and its hints.</summary>
    internal Label Heard { get; } = new() { Width = 440, Height = 50, AutoEllipsis = true,
        Text = PilotContext.Tr("Turn on the microphone and say “Piloto”. The bar shows the captured volume.") };

    /// <summary>The vision screen preview.</summary>
    internal PictureBox Preview { get; } =
        new() { Width = 440, Height = 174, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(13, 20, 30) };

    /// <summary>The status line (the capsule shows it as the answer).</summary>
    internal TextBox Status { get; } = new() { Multiline = true, ReadOnly = true, Width = 440, Height = 108,
        ScrollBars = ScrollBars.Vertical, Text =
        PilotContext.Tr("Microphone and vision off. Select the target window before speaking. Hold Esc to stop.") };

    /// <summary>The microphone level.</summary>
    internal ProgressBar Meter { get; } = new() { Width = 440, Height = 12, Style = ProgressBarStyle.Continuous };

    /// <summary>The cloud transcriber (Groq or Gemini): checked means on.</summary>
    internal CheckBox Cloud { get; } = new BarStyle.Option() { Text = PilotContext.Tr("Use Groq • Whisper Large V3 (cloud audio)"),
        AutoSize = true, ForeColor = Color.PeachPuff };

    /// <summary>The microphones (index 0 is the Windows default).</summary>
    internal ComboBox Devices { get; } = new() { Width = 440, DropDownStyle = ComboBoxStyle.DropDownList };

    /// <summary>Switches the panel to the compact bar.</summary>
    internal Button Toggle { get; } = Btn(PilotContext.Tr("Settings"), 103);

    /// <summary>The panel's model, voice and destination line.</summary>
    internal Label FocusInfo { get; } = new() { Width = 440, Height = 24, AutoEllipsis = true, ForeColor = Color.MediumAquamarine };

    /// <summary>The capsule's request field.</summary>
    internal BarStyle.Entry Prompt { get; } =
        new() { BorderStyle = BorderStyle.None, PlaceholderText = PilotContext.Tr("What should we do?"), Font = new Font("Segoe UI", 11) };
}
