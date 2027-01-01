using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Piloto.Actions;

namespace Piloto.Desktop;

/// <summary>Opt-in input layer bounded to the drawing. The rest of the desktop remains transparent.</summary>
internal sealed class InkEditor : Annotation
{
    readonly FloatingBoard board;
    readonly InkDocument document;
    readonly ContextMenuStrip menu = new();
    readonly List<Point> samples = [];
    readonly List<float> weights = [];
    readonly Rectangle work;
    Rectangle done;
    Point? press;
    bool marquee;
    long sampled;
    int tool = -1; // -1 selects, 0 erases, 1–7 draw
    string color = "#59D5FF";
    internal InkDocument Document => document;
    internal Rectangle Work => work;

    internal InkEditor(FloatingBoard board, List<InkMark> marks) : base(board.Bounds)
    {
        this.board = board;
        document = new InkDocument(board.Size, marks);
        var rect = Rectangle.Ceiling(document.Bounds(0));
        for (int i = 1; i < marks.Count; i++) rect = Rectangle.Union(rect, Rectangle.Ceiling(document.Bounds(i)));
        rect.Inflate(Math.Max(60, (390 - rect.Width) / 2), Math.Max(60, (220 - rect.Height) / 2));
        work = Rectangle.Intersect(ClientRectangle, rect);
        Cursor = Cursors.Cross;
        menu.Opening += (_, e) => { Populate(); e.Cancel = false; };
        ContextMenuStrip = menu;
        Disposed += (_, _) => menu.Dispose();
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle &= ~0x20; return cp; }
    }

    void Populate()
    {
        while (menu.Items.Count != 0) menu.Items[0].Dispose();
        void Item(string label, Action action, bool enabled = true)
        {
            var item = menu.Items.Add(label, null, (_, _) => { action(); if (!IsDisposed) RefreshScene(); });
            item.Enabled = enabled;
        }
        Item("Selecionar e mover", () => SetTool(-1));
        Item("Borracha de objetos", () => SetTool(0));
        var pens = new ToolStripMenuItem("Canetas");
        for (int i = 0; i < InkBrush.Names.Length; i++)
        {
            int number = i + 1;
            pens.DropDownItems.Add(InkBrush.Names[i], null, (_, _) => SetTool(number));
        }
        menu.Items.Add(pens);
        var palette = new ToolStripMenuItem("Cor");
        foreach (string shade in new[] { "#59D5FF", "#FFAC4B", "#78EDB7", "#FF6379", "#B89BFF", "#FFFFFF", "#232632" })
            palette.DropDownItems.Add(new ToolStripMenuItem(shade, null, (_, _) => { color = shade; RefreshScene(); })
                { BackColor = ColorTranslator.FromHtml(shade), ForeColor = shade == "#232632" ? Color.White : Color.Black });
        menu.Items.Add(palette);
        var backing = new ToolStripMenuItem(document.Selected.Count == 0 ? "Fundo de todos os textos" : "Fundo do texto selecionado")
            { Enabled = document.HasLabels };
        void Backing(string name, string value) => backing.DropDownItems.Add(name, null, (_, _) =>
        {
            document.SetBacking(value);
            RefreshScene();
        });
        Backing("Transparente", "off");
        Backing("Tema do Piloto", "system");
        Backing("Escuro", "#151A21");
        Backing("Claro", "#F4F7FA");
        Backing("Cor da caneta", color);
        menu.Items.Add(backing);
        menu.Items.Add(new ToolStripSeparator());
        bool selected = document.Selected.Count > 0;
        Item("Um X para a seleção", () => document.GroupSelection(false), selected);
        Item("Um X por objeto selecionado", () => document.GroupSelection(true), document.Selected.Count > 1);
        Item("Copiar", document.Copy, selected);
        Item("Recortar", () => { document.Copy(); document.Delete(); }, selected);
        Item("Colar", document.Paste, document.CanPaste);
        Item("Excluir seleção", document.Delete, selected);
        Item("Ampliar 10%", () => ScaleInk(1.1f), document.Marks.Count > 0);
        Item("Reduzir 10%", () => ScaleInk(.9f), document.Marks.Count > 0);
        Item("Desfazer", () => document.Restore(false), document.CanUndo);
        Item("Refazer", () => document.Restore(true), document.CanRedo);
        menu.Items.Add(new ToolStripSeparator());
        Item("Salvar quadro…", () => BeginInvoke(board.SaveArchive), document.Marks.Count > 0);
        Item("Concluir edição", () => BeginInvoke(board.EndEditing));
    }

    void ScaleInk(float factor)
    {
        if (!document.Scale(factor)) System.Media.SystemSounds.Beep.Play();
    }

    internal void SetTool(int number)
    {
        tool = number;
        document.Select(-1, false);
        RefreshScene();
    }

    internal void RefreshScene(Rectangle? selecting = null)
    {
        using var image = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(image))
        using (var wash = new SolidBrush(Color.FromArgb(12, 70, 152, 221)))
        using (var line = new Pen(Color.FromArgb(190, 80, 188, 255), 1.5f) { DashStyle = DashStyle.Dash })
        using (var plate = new SolidBrush(Color.FromArgb(245, 29, 34, 44)))
        using (var font = new Font("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var swatch = new SolidBrush(ColorTranslator.FromHtml(color)))
        {
            g.FillRectangle(wash, work);
            g.DrawRectangle(line, Rectangle.Inflate(work, -1, -1));
            foreach (int i in document.Selected)
                g.DrawRectangle(line, Rectangle.Inflate(Rectangle.Ceiling(document.Bounds(i)), 5, 5));
            if (selecting.HasValue) g.DrawRectangle(line, selecting.Value);
            var bar = new Rectangle(work.Left, work.Top >= 38 ? work.Top - 38 : work.Bottom + 38 <= Height ? work.Bottom : work.Top,
                Math.Min(395, work.Width), 36);
            done = new Rectangle(bar.Right - 86, bar.Top, 86, 36);
            using var rounded = LabelLayout.Rounded(bar, 9);
            g.FillPath(plate, rounded);
            g.FillEllipse(swatch, bar.X + 10, bar.Y + 12, 12, 12);
            string mode = tool < 0 ? "Selecionar" : tool == 0 ? "Borracha" : InkBrush.Names[tool - 1];
            g.DrawString(mode + "   ·   Botão direito para opções", font, Brushes.White,
                new RectangleF(bar.X + 30, bar.Y + 9, Math.Max(1, bar.Width - 118), 21));
            using var centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("Concluir", font, Brushes.Aquamarine, done, centered);
        }
        Present(image, false);
        board.ShowEdited(document.Marks);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (done.Contains(e.Location)) { board.EndEditing(); return; }
        if (!work.Contains(e.Location)) return;
        press = e.Location;
        Capture = true;
        if (tool > 0)
        {
            samples.Clear();
            weights.Clear();
            Sample(e.Location);
            return;
        }
        int hit = document.Hit(e.Location);
        marquee = hit < 0;
        document.Select(hit, tool < 0 && (ModifierKeys & Keys.Control) != 0);
        if (tool == 0) document.Delete();
        RefreshScene();
    }

    void Sample(Point p)
    {
        if (samples.Count == 256) return;
        long now = Environment.TickCount64;
        if (samples.Count > 0)
        {
            var d = p - (Size)samples[^1];
            float distance = MathF.Sqrt(d.X * d.X + d.Y * d.Y);
            if (distance < 2) return;
            float speed = distance / Math.Max(1, now - sampled);
            weights.Add(Math.Clamp(1.1f - speed * .23f, .26f, 1));
        }
        else weights.Add(.38f);
        samples.Add(p);
        sampled = now;
    }

    InkMark Stroke() => new("polyline", color: color, width: tool == 2 ? 8 : 5, tool: tool == 1 ? "pen" : "pen" + tool,
        points: samples.Select(p => new[] { p.X * 1000f / Width, p.Y * 1000f / Height }).ToArray(),
        pressure: weights.ToArray());

    Point Clamp(Point p) => new(Math.Clamp(p.X, work.Left, work.Right - 1), Math.Clamp(p.Y, work.Top, work.Bottom - 1));
    static Rectangle Area(Point a, Point b) => Rectangle.FromLTRB(Math.Min(a.X,b.X), Math.Min(a.Y,b.Y), Math.Max(a.X,b.X), Math.Max(a.Y,b.Y));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (press is not Point start || !Capture) return;
        var p = Clamp(e.Location);
        if (tool > 0)
        {
            Sample(p);
            if (samples.Count > 1) board.ShowEdited([.. document.Marks, Stroke()]);
        }
        else if (tool == 0)
        {
            int i = document.Hit(p);
            if (i < 0) return;
            document.Select(i, false);
            document.Delete();
            RefreshScene();
        }
        else if (marquee) RefreshScene(Area(start, p));
        else board.ShowEdited(document.Preview(new Size(p.X - start.X, p.Y - start.Y)));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || press is not Point start) return;
        press = null;
        Capture = false;
        var p = Clamp(e.Location);
        if (tool > 0)
        {
            Sample(p);
            if (samples.Count > 1)
            {
                weights[^1] = .2f;
                document.Append(Stroke());
            }
        }
        else if (tool < 0 && marquee) document.SelectArea(Area(start, p));
        else if (tool < 0) document.Move(new Size(p.X - start.X, p.Y - start.Y));
        RefreshScene();
    }
}
