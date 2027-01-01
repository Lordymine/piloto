using System.Drawing.Drawing2D;
using Piloto.Actions;

namespace Piloto.Desktop;

/// <summary>Local opponent. Search the remaining legal moves, preferring early wins and late losses.</summary>
internal sealed class TicTacToe
{
    static readonly int[][] Lines = [[0,1,2],[3,4,5],[6,7,8],[0,3,6],[1,4,7],[2,5,8],[0,4,8],[2,4,6]];
    static readonly int[] Order = [4,0,2,6,8,1,3,5,7];
    readonly char[] cells = new char[9];
    internal char this[int i] => cells[i];
    internal char Result
    {
        get
        {
            foreach (var line in Lines)
            {
                var c = cells[line[0]];
                if (c != 0 && c == cells[line[1]] && c == cells[line[2]]) return c;
            }
            return cells.Contains('\0') ? '\0' : '=';
        }
    }

    internal bool Thinking { get; private set; }
    internal int LastMove { get; private set; } = -1;

    internal bool Play(int index)
    {
        if (Thinking || index is < 0 or > 8 || cells[index] != 0 || Result != 0) return false;
        LastMove = index;
        cells[index] = 'X';
        Thinking = Result == 0;
        return true;
    }

    internal bool Reply()
    {
        if (!Thinking) return false;
        LastMove = Best(true, 0).Index;
        cells[LastMove] = 'O';
        Thinking = false;
        return true;
    }

    (int Score, int Index) Best(bool agent, int depth)
    {
        var result = Result;
        if (result != 0) return (result == '=' ? 0 : result == 'O' ? 10 - depth : depth - 10, -1);
        int best = agent ? -100 : 100, index = -1;
        foreach (var i in Order)
        {
            if (cells[i] != 0) continue;
            cells[i] = agent ? 'O' : 'X';
            var score = Best(!agent, depth + 1).Score;
            cells[i] = '\0';
            if (agent ? score > best : score < best) (best, index) = (score, i);
        }
        return (best, index);
    }
}

/// <summary>Per-pixel desktop ink. Only playable squares and the restart caption accept left clicks.</summary>
internal sealed class FloatingBoard : Annotation
{
    readonly Rectangle area;
    readonly Rectangle grid;
    readonly Rectangle caption;
    TicTacToe game = new();
    readonly System.Windows.Forms.Timer turn = new() { Interval = 1250 };
    List<InkMark> ink = [];
    bool painting;
    bool streaming;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Streaming
    {
        get => streaming;
        set { streaming = value; if (!value) { RefreshGroups(); InkChanged?.Invoke(); } }
    }
    readonly List<AnnotationClose> handles = [];
    readonly ToolTip editTip = new();
    string title = "Desenho";
    internal int Number;
    int revision;
    internal InkTarget Target => new(Number, revision);
    internal bool Busy => Streaming || painting || Editor != null || Dismiss?.Capture == true || handles.Any(h => h.Capture);
    internal string Describe() => Busy ? $"{Target} busy" :
        $"{Target} " + InkTarget.Describe(ink, area.Size, (Size)(Location - (Size)area.Location));
    internal event Action? InkChanged;
    internal void Changed() { revision++; if (!Streaming) InkChanged?.Invoke(); }
    internal InkArchive Snapshot() => Archive(title);
    internal InkArchive Archive(string name) => new(1, name, (Location.X - area.Left) / (float)area.Width,
        (Location.Y - area.Top) / (float)area.Height, [.. Editor?.Document.Marks ?? ink], area.Width, area.Height);

    internal void LoadArchive(InkArchive archive)
    {
        ink = archive.ForCanvas(area.Size);
        Changed();
        title = archive.Title;
        Scene = true;
        using var frame = InkMark.Render(area.Size, ink);
        if (AnnotationClose.Corner(frame) is not Point corner)
            throw new InvalidDataException("O quadro não contém desenho visível.");
        Present(frame);
        var delta = new Size((int)Math.Round(archive.OffsetX * area.Width), (int)Math.Round(archive.OffsetY * area.Height));
        var at = area.Location + delta;
        var anchor = at + (Size)corner;
        if (Screen.AllScreens.Any(s => s.Bounds.Contains(anchor)))
        {
            Location = at;
            Dismiss!.PositionAt(anchor);
        }
        EnableEditing();
    }

    internal void SaveArchive()
    {
        using var picker = new SaveFileDialog
        {
            FileName = title, Filter = InkArchive.Filter, AddExtension = true, DefaultExt = "pilotoquadro",
            Title = "Salvar quadro do Piloto", OverwritePrompt = true, RestoreDirectory = true
        };
        if (picker.ShowDialog(this) != DialogResult.OK || IsDisposed) return;
        try
        {
            if (!string.Equals(Path.GetExtension(picker.FileName), ".pilotoquadro", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Use a extensão .pilotoquadro.");
            var name = Path.GetFileNameWithoutExtension(picker.FileName);
            Archive(name).Write(picker.FileName);
            title = name;
            InkChanged?.Invoke();
            EnableEditing();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, e.Message, "Não foi possível salvar o quadro", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
    internal InkEditor? Editor { get; private set; }
    internal IReadOnlyList<InkMark> Marks => ink;

    void ToggleEditor()
    {
        if (!Scene || Streaming || painting || ink.Count == 0) return;
        if (Editor != null) { EndEditing(); return; }
        ClearGroups();
        Editor = new InkEditor(this, ink);
        Editor.RefreshScene();
        Dismiss?.BringToFront();
    }

    internal void ShowEdited(List<InkMark> marks)
    {
        using var frame = InkMark.Render(area.Size, marks);
        Present(frame);
        if (Editor != null && Dismiss != null && !Dismiss.Visible) Dismiss.PositionAt(Location + new Size(Editor!.Work.Right, Editor.Work.Top));
    }

    internal void EndEditing()
    {
        if (Editor is not { } editor) return;
        bool changed = !ink.SequenceEqual(editor.Document.Marks);
        ink = editor.Document.Marks;
        if (changed) ReportGesture(ink.Count == 0 ? "closed" : "edited");
        Editor = null;
        editor.Dispose();
        if (ink.Count == 0) { Dispose(); return; }
        ShowEdited(ink);
        RefreshGroups();
    }

    void EnableEditing()
    {
        if (Dismiss == null) return;
        ConfigureHandle(Dismiss);
        RefreshGroups();
    }

    void ClearGroups()
    {
        foreach (var handle in handles)
        {
            editTip.SetToolTip(handle, null);
            handle.Dispose();
        }
        handles.Clear();
    }

    void RefreshGroups()
    {
        if (IsDisposed || Streaming || painting || Editor != null || !Scene) return;
        ClearGroups();
        InkRegions.Resolve(area.Size, ink);
        var groups = Enumerable.Range(0, ink.Count).GroupBy(i => ink[i].group).ToArray();
        if (groups.Length < 2) return;
        Dismiss?.Hide();
        foreach (var group in groups)
        {
            var doc = new InkDocument(area.Size, ink);
            foreach (int i in group) doc.Select(i, true);
            var bounds = Rectangle.Ceiling(group.Select(doc.Bounds).Aggregate(RectangleF.Union));
            void Commit()
            {
                ReportGesture("edited");
                ShowEdited(ink);
                RefreshGroups();
            }
            void CloseGroup()
            {
                ink = ink.Where(m => m.group != group.Key).ToList();
                Commit();
            }
            bool MoveGroup(Size delta)
            {
                var moved = doc.Preview(delta);
                if (ReferenceEquals(moved, doc.Marks)) return false;
                using var frame = InkMark.Render(area.Size, moved);
                Present(frame, closable: false);
                ink = moved;
                return true;
            }
            var handle = new AnnotationClose(this, CloseGroup, MoveGroup, Commit);
            handles.Add(handle);
            ConfigureHandle(handle);
            handle.PositionAt(Location + new Size(bounds.Right, bounds.Top));
        }
    }

    void ConfigureHandle(AnnotationClose handle)
    {
        editTip.SetToolTip(handle, title + " · Clique para fechar, arraste para mover ou use o botão direito para editar.");
        handle.AccessibleDescription = "Botão direito para editar o desenho";
        handle.MouseUp -= EditClick;
        handle.MouseUp += EditClick;
    }

    void EditClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right) ToggleEditor();
    }
    internal bool Scene { get; private set; }
    internal bool Interactive { get; }
    internal object ReplyTurn { get; private set; } = new();
    internal Rectangle Grid => grid;
    internal char Cell(int i) => game[i];

    internal FloatingBoard(Rectangle area, bool gameMode) : base(area)
    {
        this.area = area;
        Interactive = gameMode;
        int side = (int)(Math.Min(area.Height * .48, area.Width * .28) / 3) * 3;
        grid = new Rectangle((int)Math.Min(area.Width * .672, area.Width * .96 - side), (int)(area.Height * .28), side, side);
        caption = new Rectangle(grid.X - side / 6, grid.Bottom + side / 13, side, side / 9);
        if (Interactive) Cursor = Cursors.Hand;
        turn.Tick += (_, _) =>
        {
            turn.Stop();
            if (game.Reply()) RefreshGame();
        };
        LocationChanged += (_, _) => { if (Editor != null) Editor.Location = Location; };
        Disposed += (_, _) => { turn.Dispose(); ClearGroups(); editTip.Dispose(); Editor?.Dispose(); };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            if (Interactive) cp.ExStyle &= ~0x20; // alpha zero still passes through
            return cp;
        }
    }

    List<InkMark> Compose(InkMark[] changes, bool addressed, bool replace)
    {
        return ButtonLabels.Compose(area.Size, replace ? [] : ink, changes, addressed);
    }

    internal async Task DrawAsync(InkMark[] changes, CancellationToken token, bool addressed = false, bool liveText = false, bool snapshot = false)
    {
        EndEditing();
        if (IsDisposed) throw new OperationCanceledException();
        Scene = true;
        var next = Compose(changes, addressed, snapshot);
        if (next.Count == 0) { Dispose(); return; }
        try
        {
            ClearGroups();
            painting = true;
            await AnimateInk(next, 0, token, previous: ink, maxSeconds: liveText ? 2.5 : snapshot ? 5 : 15, stream: snapshot || liveText);
            ink = next;
            Changed();
            EnableEditing();
        }
        catch
        {
            if (!IsDisposed && ink.Count > 0)
            {
                using var previous = InkMark.Render(area.Size, ink);
                Present(previous);
            }
            else Dispose();
            throw;
        }
        finally { painting = false; RefreshGroups(); }
    }

    internal void Display(string text)
    {
        if (Interactive) { Restart(); return; }
        if (InkMark.Parse(text) is { } marks)
        {
            Scene = true;
            var next = Compose(marks, InkTarget.Parse(text) != null, text.StartsWith("draw:", StringComparison.Ordinal));
            if (next.Count == 0) { Dispose(); return; }
            using var drawing = InkMark.Render(area.Size, next);
            Present(drawing);
            ink = next;
            Changed();
            EnableEditing();
            return;
        }
        ClearGroups();
        ink.Clear();
        if (string.IsNullOrWhiteSpace(text)) { Dispose(); return; }
        float size = Math.Clamp(grid.Width / 19f, 17, 32);
        InkMark note = new("text", text: text, x: 1000f * grid.Left / area.Width, y: 1000f / 6,
            size: size, color: "#FFFFFF");
        RevealTurn([note], 0, [], Math.Clamp(.35 + text.Length * .045, .75, 4));
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) PlayAt(e.Location);
        base.OnMouseClick(e);
    }

    internal void PlayAt(Point p)
    {
        if (caption.Contains(p) && game.Result != 0) { Restart(); return; }
        if (!grid.Contains(p)) return;
        int cell = grid.Width / 3;
        Play((p.Y - grid.Y) / cell * 3 + (p.X - grid.X) / cell);
    }

    internal bool Command(string command)
    {
        if (!Interactive) return false;
        if (command is "jogar de novo" or "reiniciar jogo" or "nova partida") { Restart(); return true; }
        int cell = Piloto.Local.BoardReply.Cell(command);
        if (cell < 0) return false;
        Play(cell);
        return true;
    }

    void Restart() { turn.Stop(); game = new(); RefreshGame(); }
    void Play(int index)
    {
        if ((game.LastMove >= 0 && Revealing) || !game.Play(index)) return;
        RefreshGame();
        if (game.Thinking) turn.Start();
    }

    Rectangle[] GameTargets => game.Result == 0 ? [grid] : [grid, caption];

    void RefreshGame()
    {
        ReplyTurn = new object();
        var marks = GameMarks(out int keep);
        RevealTurn(marks, keep, GameTargets, TurnDuration(game));
    }

    internal static double TurnDuration(TicTacToe position) =>
        position.LastMove < 0 ? 2.45 : position.Thinking ? .42 : .68;

    internal Bitmap GameFrame()
    {
        var marks = GameMarks(out _);
        var frame = InkMark.Render(area.Size, marks);
        using var g = Graphics.FromImage(frame);
        using var hit = new SolidBrush(Color.FromArgb(1, Color.Black));
        g.FillRectangles(hit, GameTargets);
        return frame;
    }

    internal List<InkMark> GameMarks(out int keep, TicTacToe? position = null)
    {
        position ??= game;
        bool started = position.LastMove >= 0;
        List<InkMark> marks = [];
        float cell = grid.Width / 3f;
        float X(float x) => x * 1000 / area.Width;
        float Y(float y) => y * 1000 / area.Height;
        const string blue = "#21B4ED";
        void Text(string text, float cx, float cy, float size, string color, float maxWidth)
        {
            using var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
            using var path = new GraphicsPath();
            using var format = StringFormat.GenericTypographic;
            path.AddString(text, font.FontFamily, (int)font.Style, size, PointF.Empty, format);
            var box = path.GetBounds();
            float scale = Math.Min(1, maxWidth / Math.Max(1, box.Width));
            marks.Add(new("text", text: text, x: X(cx - (box.Left + box.Width / 2) * scale),
                y: Y(cy - (box.Top + box.Height / 2) * scale), size: size * scale, color: color));
        }
        for (int i = 1; i <= 2; i++)
        {
            float bend = i == 1 ? 3 : -3;
            float x = grid.X + i * cell, y = grid.Y + i * cell;
            marks.Add(new("polyline", width: 2, points: [[X(x),Y(grid.Top)], [X(x-bend),Y(grid.Top+cell)],
                [X(x),Y(grid.Bottom-cell)], [X(x-bend),Y(grid.Bottom)]]));
            marks.Add(new("polyline", width: 2, points: [[X(grid.Left),Y(y)], [X(grid.Left+cell),Y(y+bend)],
                [X(grid.Right-cell),Y(y)], [X(grid.Right),Y(y+bend)]]));
        }
        for (int i = 0; i < 3; i++)
        {
            float size = Math.Max(16, cell * .15f);
            Text("ABC"[i].ToString(), grid.X + cell * (i + .5f), grid.Top - cell * .18f, size, blue, cell);
            Text("123"[i].ToString(), grid.Left - cell * .225f, grid.Y + cell * (i + .5f), size, blue, cell);
        }
        void Piece(int i)
        {
            float x = grid.X + (i%3 + .5f)*cell, y = grid.Y + (i/3 + .5f)*cell, r = cell*.29f;
            if (position[i] == 'X')
            {
                marks.Add(new("line", x: X(x-r), y: Y(y-r), x2: X(x+r), y2: Y(y+r), width: 5, color: blue));
                marks.Add(new("line", x: X(x+r), y: Y(y-r), x2: X(x-r), y2: Y(y+r), width: 5, color: blue));
            }
            if (position[i] == 'O')
                marks.Add(new("ellipse", x: X(x-r), y: Y(y-r), w: X(2*r), h: Y(2*r), color: "#FFB568", width: 5));
        }
        for (int i = 0; i < 9; i++)
            if (i != position.LastMove) Piece(i);
        keep = started ? marks.Count : 0;
        if (started) Piece(position.LastMove);
        string status = position.Result switch { '=' => "Empate · jogar de novo", 'X' => "Você ganhou · jogar de novo",
            'O' => "Piloto ganhou · jogar de novo", _ => position.Thinking ? "Minha vez · pensando…" : started ? "Sua vez · você é X" : "Você é X · comece!" };
        Text(status, caption.Left + caption.Width / 2f, caption.Top + caption.Height / 2f,
            Math.Max(15, cell * .135f), "#FFFFFF", Math.Min(caption.Width, 2 * (area.Width - caption.Left - caption.Width / 2f - 8)));
        return marks;
    }
}
