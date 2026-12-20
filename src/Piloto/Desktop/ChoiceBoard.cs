using System.Drawing.Drawing2D;
using Piloto.Actions;
using Piloto.Local;

namespace Piloto.Desktop;

/// <summary>Only option rows accept answers. Model choices and local rounds use the same input surface.</summary>
internal sealed class ChoiceBoard : Annotation
{
    readonly ChoicePrompt prompt;
    readonly Rectangle[] rows;
    readonly System.Windows.Forms.Timer reveal = new() { Interval = 1050 };
    readonly TaskCompletionSource<int> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    HandRound? round;
    int wins, losses;
    bool result;
    internal Task<int> Answer => answer.Task;
    internal bool IsGame => round != null;
    internal bool ShowingResult => result;
    internal object ReplyTurn { get; private set; } = new();
    internal int? Picked => round?.Player;
    internal Rectangle Row(int index) => rows[index];

    internal ChoiceBoard(Rectangle screen, ChoicePrompt? question) : base(BoardArea(screen))
    {
        prompt = question ?? new ChoicePrompt("Já escolhi! Sua vez", HandRound.Names);
        if (question == null) round = new HandRound();
        rows = new Rectangle[prompt.options.Length];
        Cursor = Cursors.Hand;
        reveal.Tick += (_, _) =>
        {
            reveal.Stop();
            if (round == null) return;
            if (round.Outcome > 0) wins++;
            if (round.Outcome < 0) losses++;
            result = true;
            PaintTurn();
        };
        Disposed += (_, _) => { reveal.Dispose(); answer.TrySetCanceled(); };
    }

    static Rectangle BoardArea(Rectangle area)
    {
        int w = Math.Min(area.Width, Math.Clamp(area.Width / 4, 390, 570));
        int h = Math.Min(area.Height, Math.Clamp(area.Height * 2 / 3, 430, 680));
        return new Rectangle(area.X + Math.Min(area.Width * 2 / 3, area.Width - w), area.Y + (area.Height - h) / 2, w, h);
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle &= ~0x20; return cp; }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            int index = Array.FindIndex(rows, r => r.Contains(e.Location));
            if (index >= 0) SelectOption(index);
        }
        base.OnMouseClick(e);
    }

    internal bool Command(string text)
    {
        var key = Shortcuts.Spoken(text);
        if (result)
        {
            if (key is not ("outra rodada" or "mais uma" or "jogar de novo" or "nova rodada" or "sim")) return false;
            SelectOption(0);
            return true;
        }
        int index = BoardReply.Match(key, prompt.options, ordered: true);
        if (index < 0) return false;
        SelectOption(index);
        return true;
    }

    void SelectOption(int index)
    {
        if (round == null) { answer.TrySetResult(index); return; }
        if (result)
        {
            round = new HandRound();
            result = false;
            PaintTurn();
            return;
        }
        if (!round.Pick(index)) return;
        PaintTurn();
        reveal.Start();
    }

    internal void PaintTurn()
    {
        ReplyTurn = new object();
        var marks = TurnMarks();
        // The first line already shows the player's choice when the result arrives.
        RevealTurn(marks, result ? 1 : 0, HitRegions(), TurnDuration);
    }

    internal double TurnDuration => result ? 1.18 : round?.Player != null ? .52 : 1.55;

    Rectangle[] HitRegions()
    {
        if (round?.Player != null && !result)
        {
            int step = Math.Min(Height / (prompt.options.Length + 3), Width / 7);
            return [new Rectangle(10, 2 * step, Width - 20, 3 * step)];
        }
        return rows.Where(r => !r.IsEmpty).ToArray();
    }

    internal Bitmap RenderTurn()
    {
        var frame = InkMark.Render(Size, TurnMarks());
        using var g = Graphics.FromImage(frame);
        using var hit = new SolidBrush(Color.FromArgb(1, Color.Black));
        foreach (var target in HitRegions()) g.FillRectangle(hit, target);
        return frame;
    }

    internal List<InkMark> TurnMarks()
    {
        List<InkMark> marks = [];
        using var format = StringFormat.GenericTypographic;
        int step = Math.Min(Height / (prompt.options.Length + 3), Width / 7);
        int start = step * 2;
        Array.Clear(rows);

        void Line(string text, int y, Color color, int height, float scale = 1, int option = -1)
        {
            float size = Math.Min(36, step * .47f) * scale;
            var rect = new Rectangle(10, y, Width - 20, height);
            using var family = new FontFamily("Segoe UI");
            using var path = new GraphicsPath();
            RectangleF bounds;
            for (;;)
            {
                path.Reset();
                path.AddString(text, family, (int)FontStyle.Bold, size,
                    new RectangleF(0, 0, rect.Width, 4096), format);
                bounds = path.GetBounds();
                if (bounds.Height <= height - 4 || size <= 11) break;
                size -= 1;
            }
            if (option >= 0)
            {
                rect.Width = Math.Min(rect.Width, (int)Math.Ceiling(bounds.Width) + 32);
                rows[option] = rect;
            }
            var label = new InkMark("text", text: text, color: $"#{color.R:X2}{color.G:X2}{color.B:X2}",
                x: 10000f / Width, y: 1000 * Math.Max(0, y + (height - bounds.Height) / 2 - bounds.Top) / Height, size: size);
            marks.Add(option < 0 ? label : ButtonLabels.Center(label, Size, rect));
        }

        if (round?.Player is int user)
        {
            Line("Você · " + HandRound.Names[user], step, Color.White, step);
            if (result)
            {
                Line("Piloto · " + HandRound.Names[round.Agent], start, Color.White, step);
                var (message, color) = round.Outcome switch
                {
                    1 => ("Você venceu!", Color.SpringGreen),
                    -1 => ("Piloto venceu!", Color.Salmon),
                    _ => ("Empate!", Color.Gold)
                };
                Line(message, step * 3, color, step, 1.1f);
                Line($"Você {wins}   ·   Piloto {losses}", step * 4, Color.WhiteSmoke, step, .68f);
                Line("Outra rodada?", step * 5, Color.DeepSkyBlue, step, .84f, 0);
            }
            else Line("Revelando minha escolha…", start, Color.LightGray, step, .72f);
        }
        else
        {
            Line(prompt.question, 0, Color.White, start, .94f);
            Color[] colors = [Color.DeepSkyBlue, Color.Gold, Color.FromArgb(255, 55, 95), Color.SpringGreen, Color.Plum, Color.Orange];
            for (int i = 0; i < rows.Length; i++)
                Line(IsGame ? prompt.options[i].ToUpperInvariant() : prompt.options[i], start + step*i, colors[i], step, 1, i);
            Line("Clique ou diga sua escolha", start + step*rows.Length, Color.LightGray, step, .68f);
        }
        return marks;
    }
}
