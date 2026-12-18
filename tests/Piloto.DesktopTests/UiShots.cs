// Captures of the interface for comparison with the design. The bar is drawn the way the
// desktop shows it: its window clipped by the Region, over the shadow layer (soft shadow and smooth corners), on the
// design's page background. Settings, guide and review windows are captured whole.
using Piloto.Actions;
using Piloto.Agent;
using Piloto.Conversation;
using Piloto.Tests;
namespace Piloto.DesktopTests;
/// <summary>The part with the interface captures to compare with the design, used by --theme-test and --ui-audit.</summary>
partial class TestPilot
{
    /// <summary>The captures folder (obj/ui-004); --ui-audit switches it to obj/ui-005 and obj/ui-006 and then restores it.</summary>
    internal static string ShotFolder = Path.Combine("obj", "ui-004");
    /// <summary>
    /// Saves the bar to ShotFolder as the desktop shows it: the window clipped by the Region, over the shadow layer, on the design's page
    /// background.
    /// </summary>
    internal void SnapBar(string name)
    {
        Directory.CreateDirectory(ShotFolder);
        var theme = BarStyle.SystemTheme();
        float s = DeviceDpi / 96f;
        int margin = BarShadow.MarginFor(s);
        var shapes = barShapes();
        var size = new Size(ClientSize.Width + margin * 2, ClientSize.Height + margin * 2);
        using var layer = BarShadow.Render(size, margin, shapes, theme, s);
        using var window = new Bitmap(ClientSize.Width, ClientSize.Height);
        DrawToBitmap(window, ClientRectangle);
        using var canvas = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(theme.T.Background);
            g.DrawImage(layer, 0, 0);
            using var clip = new Region();
            clip.MakeEmpty();
            foreach (var shape in shapes)
            {
                var r = Rectangle.Round(shape.Rect); r.Offset(margin, margin);
                using var path = LabelLayout.Rounded(r, (int)Math.Round(shape.Radius));
                clip.Union(path);
            }
            g.Clip = clip;
            g.DrawImage(window, margin, margin);
        }
        canvas.Save(Path.Combine(ShotFolder, name + ".png"));
    }
    /// <summary>
    /// Saves the client area of a window or control to ShotFolder (DrawToBitmap paints the frame in the classic style; Windows draws it
    /// themed).
    /// </summary>
    internal static void SnapWindow(Control control, string name)
    {
        Directory.CreateDirectory(ShotFolder);
        using var bmp = new Bitmap(Math.Max(1, control.Width), Math.Max(1, control.Height));
        control.DrawToBitmap(bmp, new Rectangle(Point.Empty, control.Size));
        var client = control is Form form ? new Rectangle(form.PointToScreen(Point.Empty) - (Size)form.Location, form.ClientSize)
            : new Rectangle(Point.Empty, control.Size);
        client.Intersect(new Rectangle(Point.Empty, bmp.Size));
        using var crop = bmp.Clone(client, bmp.PixelFormat);
        crop.Save(Path.Combine(ShotFolder, name + ".png"));
    }
    /// <summary>
    /// Puts the bar in one of the four states without running anything (no model, no microphone, no input) and waits for the state to
    /// appear. The sample texts are Portuguese on purpose: the captures show the Portuguese interface.
    /// </summary>
    internal async Task ShowBarState(BarState wanted)
    {
        StopAll();
        ShowPlan([]);
        connecting = false; chatBusy = false; requestText = null; doneText = null;
        status.Text = "";
        prompt.Text = "";
        switch (wanted)
        {
            case BarState.Ready:
                Context.Config["recent"] = Recent.ToJson(["Abrir o Paint e desenhar", "Ler meu último e-mail", "Organizar as janelas"]);
                showSuggestions();
                break;
            case BarState.Listening:
                connecting = true;
                meter.Value = 40;
                break;
            case BarState.Working:
                chatBusy = true;
                requestText = "Abra o Paint e desenhe uma casa";
                ShowPlan([new PlanItem("Abrir o Paint", PlanStatus.Done), new PlanItem("Desenhar paredes e telhado", PlanStatus.Done),
                    new PlanItem("Porta e duas janelas", PlanStatus.Active),
                    new PlanItem("Chão e sol com raios", PlanStatus.Pending), new PlanItem("Conferir o desenho", PlanStatus.Pending)]);
                break;
            case BarState.Done:
                ShowPlan([new PlanItem("Abrir o Paint", PlanStatus.Done), new PlanItem("Desenhar a casa", PlanStatus.Done),
                    new PlanItem("Conferir o desenho", PlanStatus.Done)]);
                status.Text =
                    "Fiz no Paint uma casa com **telhado vermelho**, porta, duas janelas, chão verde e um sol com raios.\n\nPara salvar, " +
                    "use `Ctrl + S`. Eu não salvo sem você pedir.";
                workStarted = Environment.TickCount64 - 72_000;
                markDone();
                break;
        }
        for (int i = 0; i < 20 && barState != wanted; i++) await Task.Delay(30);
        await Task.Delay(120);
    }
    /// <summary>
    /// Puts the bar in the live conversation state, listening or with the agent working, without connecting (a client that never opens the
    /// socket).
    /// </summary>
    internal async Task ShowLiveBar(bool working)
    {
        await ResetBarState();
        // Settings hide the bar while open (and hiding ends a conversation): the bar is shown first.
        if (!Visible) { Reveal(); await Task.Delay(200); }
        voiceActiveAt = Environment.TickCount64;
        voiceClient ??= new LiveConversation("google-test", "gemini-4-live", new ConversationCallbacks(),
            (url, headers) => new Scenarios.FakeGeminiSocket(url, headers));
        if (working)
        {
            chatBusy = true;
            requestText = "Desenhe uma casa com telhado e um sol no Paint";
            ShowPlan([new PlanItem("Abrir o Paint", PlanStatus.Done), new PlanItem("Desenhar a casa e o telhado", PlanStatus.Active),
                new PlanItem("Desenhar o sol", PlanStatus.Pending)]);
        }
        else status.Text = "Claro! Vou pedir ao agente para desenhar a casa no Paint. Enquanto isso, pode me perguntar o que quiser.";
        var wanted = working ? BarState.Working : BarState.Listening;
        for (int i = 0; i < 80 && barState != wanted; i++) await Task.Delay(30);
        await Task.Delay(150);
    }
    /// <summary>Leaves the live conversation state shown by ShowLiveBar and clears the bar.</summary>
    internal async Task EndLiveBar()
    {
        chatBusy = false; requestText = null;
        ShowPlan([]);
        EndConversation();
        await ResetBarState();
    }
    /// <summary>Clears the bar: no connection, request, plan, suggestions or status.</summary>
    internal async Task ResetBarState()
    {
        connecting = false; chatBusy = false; requestText = null; meter.Value = 0;
        Context.Config.Remove("recent");
        StopAll();
        ShowPlan([]);
        status.Text = "";
        await Task.Delay(80);
    }
}
