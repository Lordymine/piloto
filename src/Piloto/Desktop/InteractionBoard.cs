using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Piloto.Actions;
using Piloto.Local;

namespace Piloto.Desktop;

/// <summary>Ink stays click-through. Only the visible, declared targets get an input window.</summary>
internal sealed class InteractionBoard : Annotation
{
    Interaction[] states;
    InkMark[]? displayed, beforePreview;
    CancellationToken lifetime;
    TaskCompletionSource<string> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    InteractionProgress progress = new();
    readonly Decks decks = new();
    readonly HitLayer hits;
    readonly Point origin;
    Rectangle[] previousTargets = [];
    internal readonly PreviewGuard Guard;
    int state;
    bool result;
    internal string? Chosen { get; private set; }
    internal long Score => progress.Score;
    string ScoreResult => progress.Scored ? $" Final score: {Score}." : "";
    readonly System.Windows.Forms.Timer clock = new() { Interval = 40 };
    long due;
    int? seconds;
    int? RemainingMs => Current.after is { } timer ? (int)Math.Clamp(due - Environment.TickCount64, 0, timer.ms) : null;
    bool Expired => clock.Enabled && Environment.TickCount64 >= due;
    MotionLayer? motion;
    readonly List<BoardTextInput> fields = [];
    internal IReadOnlyList<BoardTextInput> Fields => fields;
    internal BoardTextInput? Field => fields.FirstOrDefault();
    internal SketchPad? Pad { get; private set; }
    internal int Frames => motion?.Frames ?? 0;
    Interaction Current => states[state];
    object turn = new();
    bool saving;
    internal object? ReplyTurn => !saving && !Expired && hits.Visible && !answer.Task.IsCompleted && !hits.Pressed && motion?.Holding != true && Pad?.Ink.Drawing != true ? turn : null;
    internal Task<string> Answer => answer.Task;
    internal Annotation Input => hits;
    internal Annotation? MovingPiece => hits.Piece;
    internal IReadOnlyList<InkMark> Artwork => displayed ?? [];


    internal InteractionBoard(Rectangle area, Interaction[] states) : base(area)
    {
        origin = area.Location;
        this.states = states;
        progress.Observe(states);
        hits = new HitLayer(area, this);
        Guard = new PreviewGuard(area);
        LocationChanged += (_, _) => { hits.Location = Location; Guard.Location = Location; Pad?.Follow(Location); foreach (var field in fields) field.Follow(Location); };
        clock.Tick += (_, _) => TickClock();
        Disposed += (_, _) => { clock.Dispose(); saveTip.Dispose(); ClearFields(); Pad?.Dispose(); motion?.Dispose(); Guard.Dispose(); hits.Dispose(); answer.TrySetCanceled(); };
    }

    internal Rectangle Canvas => new(origin, Size);
    internal string? OriginalRequest;
    readonly ToolTip saveTip = new();
    internal bool ShowingResult => result;
    internal bool DynamicTurn => motion != null || Pad != null || clock.Enabled;
    internal bool CanSaveTurn => !IsDisposed && !result && !Previewing && ReplyTurn != null;
    internal InteractionArchive SaveTurn()
    {
        if (!CanSaveTurn) throw new InvalidOperationException("Aguarde sua vez.");
        return new(1, states, state, progress.Turn, Score, progress.Scored, progress.History, OriginalRequest,
            (Left - origin.X) / (float)Width, (Top - origin.Y) / (float)Height,
            Pad?.Ink.Strokes.Select(path => path.ToArray()).ToArray(), Pad?.Size ?? Size.Empty, motion?.Save(), RemainingMs, decks.Save());
    }

    internal async Task RestoreTurn(InteractionArchive saved, CancellationToken token)
    {
        state = saved.Index;
        decks.Restore(saved.Draws);
        progress = InteractionProgress.Restore(saved);
        OriginalRequest = saved.Request;
        Location += new Size((int)(Width * saved.OffsetX), (int)(Height * saved.OffsetY));
        await Reveal(token, saved.Physics, saved.RemainingMs);
        if (Pad != null && saved.Sketch != null)
        {
            foreach (var path in saved.Sketch)
            {
                Point ScalePoint(Point p) => new((int)((long)p.X * Pad.Width / saved.PadSize.Width),
                    (int)((long)p.Y * Pad.Height / saved.PadSize.Height));
                Pad.Ink.Begin(ScalePoint(path[0]));
                for (int i = 1; i < path.Length; i++) Pad.Ink.Move(ScalePoint(path[i]));
                Pad.Ink.Move(ScalePoint(path[^1]), true);
            }
            Pad.RefreshInk();
        }
    }

    void SaveClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right) PromptSave();
    }

    internal bool PromptSave() => WithPausedTurn(saved =>
    {
        using var picker = new SaveFileDialog
        {
            Filter = InteractionArchive.Filter, DefaultExt = "pilotopartida", FileName = "Partida",
            Title = "Salvar partida, pedido e histórico localmente", RestoreDirectory = true
        };
        if (picker.ShowDialog(Dismiss) != DialogResult.OK) return;
        try { saved.Write(picker.FileName); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { MessageBox.Show("Não foi possível salvar a partida. " + ex.Message, "Piloto"); }
    });

    // A modal file picker runs a nested Windows message loop. Freeze the turn until it closes.
    internal bool WithPausedTurn(Action<InteractionArchive> save)
    {
        if (ReplyTurn == null || result || motion?.Holding == true) return false;
        var snapshot = SaveTurn();
        var paused = motion;
        saving = true;
        clock.Stop();
        paused?.Pause();
        try { save(snapshot); }
        finally
        {
            saving = false;
            if (!IsDisposed && !Answer.IsCompleted && paused == motion)
            {
                paused?.Unpause();
                StartClock(snapshot.RemainingMs);
            }
        }
        return true;
    }

    internal bool Previewing => states.Length == 0;

    internal void BeginPreview()
    {
        beforePreview = displayed;
        if (!result && displayed != null && states.Length > 0)
        {
            // Retain score and turn templates while their replacements are in flight.
            beforePreview = displayed.Select((mark, index) => Current.marks[index].text is string label &&
                (label.Contains("{score}", StringComparison.Ordinal) || label.Contains("{turn}", StringComparison.Ordinal))
                ? mark with { text = label } : mark).ToArray();
        }
        ContinueWith([]);
        hits.SuspendInput();
    }

    internal async Task Preview(InkMark[] marks)
    {
        if (!Previewing || IsDisposed) throw new OperationCanceledException();
        var preview = ButtonLabels.Layout(Size, progress.Format(PreviewArtwork(marks, beforePreview))
            .Select(m => m.text?.Contains("{seconds}", StringComparison.Ordinal) == true
                ? m with { text = m.text.Replace("{seconds}", "…") } : m).ToArray());
        Guard.Protect(Location, preview, previousTargets);
        await AnimateInk(preview, 0, CancellationToken.None, previous: displayed, maxSeconds: 4, stream: true);
        displayed = preview;
    }

    // A partial replacement is not a request to erase the rest of the board.
    // Keep pending outlines during the update, but never stale captions or fills.
    // Reveal reconciles the full validated scene before enabling the next gesture.
    internal static InkMark[] PreviewArtwork(InkMark[] incoming, InkMark[]? prior)
    {
        if (prior == null || prior.Length <= incoming.Length) return incoming;
        var pending = prior.Skip(incoming.Length).Where(old =>
            (old.action is "box" or "rect" or "ellipse" or "line" or "arc" or "polyline" ||
                old.text is string label && (label.Contains("{score}", StringComparison.Ordinal) ||
                    label.Contains("{turn}", StringComparison.Ordinal))) &&
            old.fill == null && !incoming.Any(m => old.id != null && old.id == m.id || InkPlayback.SameArtwork(old, m)));
        return [.. incoming, .. pending];
    }

    internal void ActivatePreview(Interaction[] next)
    {
        if (!Previewing || IsDisposed) throw new OperationCanceledException();
        beforePreview = null;
        states = next;
        progress.Observe(next);
    }

    internal void ContinueWith(Interaction[] next)
    {
        if (!answer.Task.IsCompletedSuccessfully) throw new InvalidOperationException("Unfinished turn.");
        ClearFields();
        answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (result) progress = new();
        result = false;
        Chosen = null;
        state = 0;
        decks.Clear();
        states = next;
        progress.Observe(next);
    }

    internal async Task<bool> Result(string text, CancellationToken token)
    {
        if (IsDisposed || !Answer.IsCompletedSuccessfully) throw new OperationCanceledException();
        var bounds = previousTargets.Aggregate(Rectangle.Union);
        var center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        var work = Screen.FromPoint(PointToScreen(center)).WorkingArea;
        work.Offset(-Left, -Top);
        work.Intersect(ClientRectangle);
        if (progress.Scored) text = $"Pontos {Score} · {text}";
        ContinueWith([InteractionResult.Layout(text, Size, work, center)]);
        result = true;
        await Reveal(token);
        await Answer.WaitAsync(token);
        return Chosen == InteractionResult.Again;
    }

    internal async Task Reveal(CancellationToken token, MotionWorld.Snapshot? savedMotion = null, int? remaining = null)
    {
        lifetime = token;
        turn = new object();
        clock.Stop();
        remaining ??= Current.after?.ms;
        seconds = (remaining + 999) / 1000;
        var marks = result ? Current.marks : ButtonLabels.Layout(Size, progress.Format(Current.marks, seconds), Current.targets);
        var world = Current.motion == null ? null : savedMotion == null
            ? new MotionWorld(Current.motion, Size) : MotionWorld.Restore(Current.motion, Size, savedMotion);
        var targets = Current.targets.Select(t => t.Bounds(Size)).ToArray();
        // Include the old buttons until the new ones are ready, including the second press of a double click.
        var reserved = targets.Concat(previousTargets);
        if (world != null)
            reserved = reserved.Concat(world.Discs.Select(d =>
                new Rectangle(Point.Empty + d.FrameOffset, d.FrameSize)));
        Guard.Protect(Location, marks, reserved);
        previousTargets = targets;
        hits.SuspendInput();
        ClearFields();
        Pad?.Dispose();
        Pad = null;
        if (Current.motion?.resume == true && motion?.Resume(world!) == true)
        {
            // Existing sprite windows continue moving while the changed background is drawn.
            world = null;
        }
        else
        {
            motion?.Dispose();
            motion = null;
        }
        await AnimateInk(marks, 0, token, world, displayed, displayed == null ? 15 : 2.5);
        token.ThrowIfCancellationRequested();
        if (world != null)
        {
            // Transfer painted bodies to their own windows before clearing the preview.
            using var stage = InkMark.Render(Size, marks);
            motion = new MotionLayer(this, world);
            Present(stage);
        }
        displayed = marks;
        hits.ShowTargets(Current);
        if (Dismiss != null)
        {
            Dismiss.MouseUp -= SaveClick;
            if (!result) Dismiss.MouseUp += SaveClick;
            saveTip.SetToolTip(Dismiss, result ? "Fechar" : "Fechar · Botão direito para salvar partida");
            Dismiss.BringToFront();
        }
        if (Current.targets.FirstOrDefault(t => t.kind == "sketch") is { } target)
        {
            Pad = new SketchPad(Location, target.Bounds(Size));
            Pad.RefreshInk();
        }
        if (Current.targets[0].kind == "input") ShowFields();
        Guard.Hide();
        StartClock(remaining);
    }

    void ClearFields()
    {
        foreach (var field in fields) field.Dispose();
        fields.Clear();
    }

    void ShowFields()
    {
        // Tab order follows the screen even when the model emitted targets in another order.
        var targets = Current.targets.OrderBy(t => t.y).ThenBy(t => t.x).ToArray();
        foreach (var target in targets)
        {
            int index = fields.Count;
            var field = new BoardTextInput(target.Bounds(Size), target.id, index, targets.Length);
            fields.Add(field);
            field.FormClosed += (_, _) => { if (!IsDisposed && !Disposing && !answer.Task.IsCompleted) Dispose(); };
            if (targets.Length > 1)
                field.Traverse = reverse =>
                {
                    if (answer.Task.IsCompleted || fields.Count != targets.Length) return;
                    var next = fields[(index + (reverse ? -1 : 1) + fields.Count) % fields.Count];
                    next.Activate();
                    next.Editor.Focus();
                };
        }
        var last = fields[^1];
        void RefreshButton() => last.AllowSubmit(fields.All(f => f.Ready));
        foreach (var field in fields)
        {
            field.Editor.TextChanged += (_, _) => RefreshButton();
            field.Reveal(Location);
        }
        RefreshButton();
        last.Send.Click += (_, _) =>
        {
            if (IsDisposed || saving || lifetime.IsCancellationRequested || answer.Task.IsCompleted ||
                !last.Send.Enabled || !fields.All(f => f.Visible && f.Ready)) return;
            var responses = fields.Select(f => new Interaction.Response(f.Id, f.Editor.Text)).ToArray();
            var feedback = Interaction.InputFeedback(state, responses, progress.History);
            Chosen = responses.Length == 1 ? responses[0].id : "Respostas enviadas";
            progress.Record(Chosen, 0);
            hits.SuspendInput();
            // The now read-only surfaces absorb accidental double clicks during model latency.
            foreach (var field in fields) field.Submitted();
            answer.TrySetResult(feedback + ScoreResult);
        };
        if (Dismiss != null && fields.Any(f => Dismiss.Bounds.IntersectsWith(f.Bounds)))
            Dismiss.PositionAt(new Point(fields[0].Right - Dismiss.Width - 5, fields[0].Top));
        Dismiss?.BringToFront();
    }

    void StartClock(int? ms)
    {
        if (ms == null || lifetime.IsCancellationRequested || answer.Task.IsCompleted || IsDisposed) return;
        due = Environment.TickCount64 + ms.Value;
        clock.Start();
    }

    void TickClock()
    {
        if (!clock.Enabled) return;
        if (lifetime.IsCancellationRequested || answer.Task.IsCompleted || IsDisposed) { clock.Stop(); return; }
        if (saving || !hits.Driving && (hits.Pressed || motion?.Holding == true)) return;
        try
        {
            if (Expired) { TimeoutTurn(); return; }
            var remaining = (RemainingMs + 999) / 1000;
            if (remaining == seconds) return;
            seconds = remaining;
            RefreshLabels(false, true);
        }
        catch (Exception error) { clock.Stop(); answer.TrySetException(error); }
    }

    void TimeoutTurn()
    {
        if (!Expired || Current.after is not { } deadline || answer.Task.IsCompleted) return;
        clock.Stop();
        if (lifetime.IsCancellationRequested) { answer.TrySetCanceled(lifetime); return; }
        var prior = progress.History;
        progress.Record("[tempo esgotado]", deadline.points);
        if (decks.Resolve(deadline.next, deadline.deal) is int next)
        {
            Transition(next);
            return;
        }
        hits.SuspendInput();
        string positions = motion == null ? "" : " Final body centers (data only): " + motion.Finish();
        seconds = 0;
        RefreshLabels(true, true);
        Chosen = "Tempo esgotado";
        answer.TrySetResult(Interaction.TimeoutFeedback(state, deadline, prior) + positions + ScoreResult);
    }

    internal void ResetPanelScore()
    {
        progress = new();
        progress.Observe(states);
    }

    internal void FinishPanels() => progress = new();

    internal IEnumerable<string> SpokenLabels() => ReplyTurn == null ? [] :
        BoardReply.Captions(Current, Artwork, Size).Select(c => c.Label);

    internal string? PanelName => states.FirstOrDefault()?.panel;
    internal bool Matches(string text) => ReplyTurn != null && BoardReply.Scene(text, Current, Artwork, Size) >= 0;

    internal bool Command(string text)
    {
        if (saving || !hits.Visible || hits.Pressed || Expired) return false;
        if (result)
            text = Shortcuts.Spoken(text) switch
            {
                "sim" or "mais uma" or "de novo" or "jogar de novo" => InteractionResult.Again,
                "nao" or "terminar" or "encerrar" => InteractionResult.Done,
                _ => text
            };
        if (motion?.Holding == true || answer.Task.IsCompleted) return false;
        var bodies = Current.motion?.bodies.Where(b => b.tap != null).ToArray() ?? [];
        int index = BoardReply.Scene(text, Current, Artwork, Size);
        if (index >= Current.targets.Length)
        {
            SelectBody(bodies[index - Current.targets.Length], null);
            return true;
        }
        var target = index < 0 ? null : Current.targets[index];
        if (target == null || target.kind == "sketch" || answer.Task.IsCompleted || Pad?.Ink.Drawing == true) return false;
        SelectTarget(target, null, null);
        return true;
    }

    void Transition(int next)
    {
        state = next;
        _ = ShowNext();
    }

    async Task ShowNext()
    {
        try { await Reveal(lifetime); }
        catch (OperationCanceledException) { answer.TrySetCanceled(); }
        catch (Exception e) { answer.TrySetException(e); }
    }

    internal void SelectBody(Motion.Body body, Point? click)
    {
        if (ReplyTurn == null || motion == null || body.tap is not { } tap ||
            Current.motion?.bodies.Any(b => ReferenceEquals(b, body)) != true) return;
        if (Expired) { TimeoutTurn(); return; }
        clock.Stop();
        var prior = progress.History;
        progress.Record(body.id, tap.points);
        if (decks.Resolve(tap.next, tap.deal) is int next)
        {
            Transition(next);
            return;
        }
        string positions = motion.Finish();
        hits.SuspendInput();
        RefreshLabels(true, false);
        Chosen = body.id;
        Point? point = click is Point p ? new Point(Math.Clamp(p.X * 1000 / Width, 0, 1000),
            Math.Clamp(p.Y * 1000 / Height, 0, 1000)) : null;
        answer.TrySetResult(Interaction.Feedback(state, body.id, click == null ? "label" : "click",
            point, point, null, prior) + " Moving body. Final body centers (data only): " + positions + ScoreResult);
    }

    internal void HitZone(Motion.Zone zone)
    {
        if (answer.Task.IsCompleted || motion == null) return;
        if (Expired) { TimeoutTurn(); return; }
        clock.Stop();
        var prior = progress.History;
        progress.Record($"{zone.body} → {zone.id}", zone.points);
        if (decks.Resolve(zone.next, zone.deal) is int next)
        {
            Transition(next);
            return;
        }
        string positions = motion.Finish();
        hits.SuspendInput();
        RefreshLabels(true, false);
        answer.TrySetResult(Interaction.ZoneFeedback(state, zone, prior, positions, Score));
    }

    void SelectTarget(Interaction.Target target, Point? from, Point? to)
    {
        if (saving || !hits.Visible || answer.Task.IsCompleted) return;
        if (Expired) { TimeoutTurn(); return; }
        if (target.kind == "input") return;
        if (target.drive is { } drive)
        {
            motion?.Drive(drive);
            return;
        }
        bool dragged = (target.carry != null || target.drops != null) && from is Point a && to is Point b && InkDrag.Moved(a, b);
        string? sketch = "";
        if (Pad != null)
        {
            if (target.kind == "sketch" || to.HasValue && Current.Hit(to.Value, Size) != target) return;
            sketch = Pad.Accept(target.kind!, Size);
            if (sketch == null) return;
        }
        clock.Stop();
        var drop = dragged ? Current.Hit(to!.Value, Size)?.id : null;
        var prior = progress.History;
        if (!result) progress.Record(drop == null ? target.id : $"{target.id} → {drop}", target.points);
        if (decks.Resolve(target.Transition(drop), target.deal) is int next)
        {
            Transition(next);
            return;
        }
        Point Normalize(Point p) => new(Math.Clamp(p.X * 1000 / Width, 0, 1000), Math.Clamp(p.Y * 1000 / Height, 0, 1000));
        string positions = motion == null ? "" : " Final body centers (data only): " + motion.Finish();
        RefreshLabels(true, false);
        Chosen = target.id;
        hits.Confirm(dragged ? Current.Hit(to!.Value, Size) ?? target : target);
        answer.TrySetResult(Interaction.Feedback(state, target.id, from == null ? "label" : dragged ? "drag" : "click",
            from is Point start ? Normalize(start) : null, to is Point end ? Normalize(end) : null,
            drop, prior) + positions + sketch + ScoreResult);
    }

    // Refresh the countdown once per second, without restarting pen playback or moving the close button.
    void RefreshLabels(bool played, bool time)
    {
        if (displayed == null) return;
        bool NeedsUpdate(string? label) => label != null &&
            (played && label.Contains("{score}", StringComparison.Ordinal) ||
                time && label.Contains("{seconds}", StringComparison.Ordinal));
        if (!Current.marks.Any(m => NeedsUpdate(m.text))) return;
        for (int i = 0; i < Current.marks.Length; i++)
        {
            var label = Current.marks[i].text;
            if (!NeedsUpdate(label)) continue;
            var text = progress.Format(label!, justPlayed: played);
            if (seconds is int n) text = text.Replace("{seconds}", n.ToString(System.Globalization.CultureInfo.InvariantCulture));
            displayed[i] = displayed[i] with { text = text };
        }
        var updated = ButtonLabels.Layout(Size, displayed, Current.targets);
        for (int i = 0; i < displayed.Length; i++)
            if (NeedsUpdate(Current.marks[i].text)) displayed[i] = updated[i];
        UpdateArtwork(displayed);
    }

    void UpdateArtwork(IEnumerable<InkMark> marks)
    {
        using var frame = InkMark.Render(Size, marks);
        Present(frame, keepClose: true);
    }

    sealed class PieceWindow(Rectangle bounds) : Annotation(bounds)
    {
        internal void PaintOnce(InkDrag drag)
        {
            using var frame = drag.PaintPiece();
            Present(frame, false);
        }
    }

    sealed class HitLayer : Annotation
    {
        readonly InteractionBoard board;
        Point? press;
        InkDrag? drag;
        bool checkedDrag;
        internal bool Pressed => press.HasValue;
        internal bool Driving { get; private set; }
        void StopDrive()
        {
            if (!Driving) return;
            board.motion?.Drive(null);
            Driving = false;
        }
        internal Annotation? Piece { get; private set; }
        Interaction.Target? hover, selected;

        internal HitLayer(Rectangle area, InteractionBoard board) : base(area)
        {
            this.board = board;
            Cursor = Cursors.Hand;
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle &= ~0x20; return cp; }
        }

        internal void Confirm(Interaction.Target target)
        {
            selected = target;
            Cursor = Cursors.AppStarting;
            PaintTargets(board.Current);
        }

        internal void SuspendInput()
        {
            StopDrive();
            press = null;
            ClearDrag();
            Capture = false;
            hover = selected = null;
            Hide();
        }

        internal void ShowTargets(Interaction scene)
        {
            Cursor = Cursors.Hand;
            PaintTargets(scene);
            Location = board.Location;
        }

        void PaintTargets(Interaction scene)
        {
            using var image = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(image))
            using (var clear = new SolidBrush(Color.FromArgb(1, Color.Black)))
            using (var fill = new SolidBrush(Color.FromArgb(18, 70, 170, 255)))
            using (var edge = new Pen(Color.FromArgb(160, 95, 190, 255), 1))
            using (var hot = new SolidBrush(Color.FromArgb(52, 77, 196, 255)))
            using (var chosen = new SolidBrush(Color.FromArgb(75, 71, 221, 143)))
            {
                foreach (var target in scene.targets)
                {
                    if (target.kind is "sketch" or "input") continue;
                    var box = target.Bounds(Size);
                    using var face = scene.Face(target, Size);
                    if (face == null)
                    {
                        g.FillRectangle(target == selected ? chosen : target == hover ? hot : fill, box);
                        g.DrawRectangle(edge, box.X, box.Y, box.Width - 1, box.Height - 1);
                        continue;
                    }
                    var saved = g.Save();
                    g.SetClip(box);
                    g.SetClip(face, CombineMode.Intersect);
                    g.FillRectangle(target == selected ? chosen : target == hover ? hot : clear, box);
                    if (target == hover || target == selected)
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.DrawPath(edge, face);
                    }
                    g.Restore(saved);
                }
            }
            Present(image, false);
        }

        void Highlight(Interaction.Target? target)
        {
            if (!Visible || selected != null || hover == target) return;
            hover = target;
            PaintTargets(board.Current);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var under = board.Current.Hit(e.Location, Size);
            Highlight(under);
            if (Driving)
            {
                if (press is Point origin && board.Current.Hit(origin, Size) != under)
                {
                    StopDrive();
                    press = null;
                    Capture = false;
                }
                return;
            }
            if (press is not Point start || !Capture || !InkDrag.Moved(start, e.Location)) return;
            try
            {
                if (!checkedDrag && board.Current.Hit(start, Size) is { } target)
                {
                    checkedDrag = true;
                    drag = InkDrag.Pick(Size, board.displayed!, target);
                    if (drag == null) return;
                    var piece = new PieceWindow(new Rectangle(Location + (Size)drag.Clip.Location, drag.Clip.Size));
                    Piece = piece;
                    piece.PaintOnce(drag);
                    board.UpdateArtwork(drag.Stationary);
                    board.Dismiss?.BringToFront();
                }
                if (drag != null && Piece != null)
                    Piece.Location = Location + (Size)drag.Clip.Location + (Size)(e.Location - (Size)start);
            }
            catch (Exception ex) { board.answer.TrySetException(ex); }

        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Highlight(null);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!board.saving && !board.Expired && selected == null && e.Button == MouseButtons.Left && board.Current.Hit(e.Location, Size) is { } target)
            {
                checkedDrag = false;
                press = e.Location;
                Cursor = target.drops != null || target.carry != null ? Cursors.SizeAll : Cursors.Hand;
                Capture = true;
                if (Capture && target.drive is { } force)
                {
                    Driving = true;
                    board.motion?.Drive(force, held: true);
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || press is not Point start) return;
            bool drove = Driving;
            StopDrive();
            press = null;
            Capture = false;
            Cursor = Cursors.Hand;
            if (drove) return;
            try
            {
                if (board.Current.Hit(start, Size) is not { } target) return;
                if (target.drops == null && target.carry == null && board.Current.Hit(e.Location, Size) != target)
                {
                    Highlight(null);
                    return;
                }
                if (InkDrag.Moved(start, e.Location))
                {
                    if (!checkedDrag) drag = InkDrag.Pick(Size, board.displayed!, target);
                    if (drag != null) board.displayed = drag.At((Size)(e.Location - (Size)start));
                }
                if (drag != null) board.UpdateArtwork(board.displayed!);
                ClearDrag();
                board.SelectTarget(target, start, e.Location);
            }
            catch (Exception ex) { board.answer.TrySetException(ex); }
        }

        void ClearDrag()
        {
            drag = null;
            Piece?.Dispose();
            Piece = null;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (press == null || Capture) return;
            StopDrive();
            press = null;
            Cursor = Cursors.Hand;
            try
            {
                if (drag != null && !board.IsDisposed && !board.Disposing)
                    board.UpdateArtwork(board.displayed!);
            }
            catch (Exception ex) { board.answer.TrySetException(ex); }
            finally { ClearDrag(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                press = null;
                ClearDrag();
            }
            base.Dispose(disposing);
        }
    }
}
