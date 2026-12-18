// The state of the bar that the services read and write, apart from the controls that show it.
namespace Piloto.App;

/// <summary>
/// The bar's state as the services see it: the request, the cloud transcriber switch, the chosen microphone, what the
/// microphone heard and its level, whether a proposal can be confirmed, the vision line and the status. Each value lives where the
/// window shows it (<see cref="BarControls"/>): the capsule follows the events of the same controls (the request mirrors the
/// capsule field, a new status brings the answer back), so the order of events does not change. No service touches a control.
/// Use only on the UI thread.
/// </summary>
internal sealed class BarModel
{
    readonly BarControls view;

    /// <summary>Creates the state over the bar's controls (called by PilotContext).</summary>
    internal BarModel(BarControls view) => this.view = view;

    /// <summary>The request (the panel field; the capsule field mirrors it).</summary>
    internal string Request { get => view.Input.Text; set => view.Input.Text = value; }

    /// <summary>Puts a request back in both fields (the panel's and the capsule's).</summary>
    internal void ShowRequest(string text)
    {
        view.Input.Text = text;
        view.Prompt.Text = text;
    }

    /// <summary>The bar's status line (the capsule shows it as the answer).</summary>
    internal string Status { get => view.Status.Text; set => view.Status.Text = value; }

    /// <summary>The cloud transcriber (Groq or Gemini) is on.</summary>
    internal bool CloudOn { get => view.Cloud.Checked; set => view.Cloud.Checked = value; }

    /// <summary>The cloud transcriber can be turned on (not while listening, nor on a connection that does not have it).</summary>
    internal bool CloudAvailable { get => view.Cloud.Enabled; set => view.Cloud.Enabled = value; }

    /// <summary>The text of the cloud switch (which provider transcribes).</summary>
    internal string CloudLabel { set => view.Cloud.Text = value; }

    /// <summary>The user turned the cloud transcriber on or off (or a service did).</summary>
    internal event EventHandler CloudChanged { add => view.Cloud.CheckedChanged += value; remove => view.Cloud.CheckedChanged -= value; }

    /// <summary>Lists the microphones: the Windows default first, then each device; the default is selected.</summary>
    internal void ListMicrophones(IEnumerable<string> devices)
    {
        view.Devices.Items.Add(PilotContext.Tr("Windows default microphone"));
        foreach (var device in devices) view.Devices.Items.Add(device);
        view.Devices.SelectedIndex = 0;
    }

    /// <summary>The chosen microphone as a WaveIn device number (-1 is the Windows default).</summary>
    internal int Microphone => view.Devices.SelectedIndex - 1;

    /// <summary>The microphone can be changed (not while one is open).</summary>
    internal bool MicrophoneChoosable { set => view.Devices.Enabled = value; }

    /// <summary>The microphone button shows the microphone open (teal, "Turn off") or closed.</summary>
    internal void ShowMicrophone(bool open)
    {
        view.Mic.Text = open ? PilotContext.Tr("●  Turn off microphone") : PilotContext.Tr("Turn on microphone");
        view.Mic.BackColor = open ? Color.Teal : Color.FromArgb(40, 56, 77);
    }

    /// <summary>What the transcribing microphone heard, and its hints.</summary>
    internal string Heard { get => view.Heard.Text; set => view.Heard.Text = value; }

    /// <summary>The microphone level (0–100).</summary>
    internal int Level { set => view.Meter.Value = value; }

    /// <summary>A proposal under review can be confirmed (the Run buttons).</summary>
    internal bool CanConfirm { get => view.Run.Enabled; set => view.Run.Enabled = value; }

    /// <summary>The text of the vision switch: what the connection does with the screen.</summary>
    internal string VisionLabel { set => view.Screen.Text = value; }
}
