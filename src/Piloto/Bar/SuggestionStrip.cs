// The quick suggestions under the capsule; a component of the capsule.
using System.Text.Json.Nodes;
using Piloto.Ui;
namespace Piloto.Bar;

/// <summary>
/// The quick suggestions: up to <see cref="Recent.Limit"/> chips with the last requests that finished, under the capsule in the
/// Ready state, in one or two rows. They appear when the bar is opened, until something is typed or sent; a chip
/// fills the field (sending stays the user's choice).
/// </summary>
internal sealed class SuggestionStrip
{
    readonly CapsuleBar bar;
    readonly PillButton[] chips;
    string[] recent = [];
    JsonNodeRef? recentSource;

    /// <summary>Creates the chips (hidden until there are suggestions).</summary>
    internal SuggestionStrip(CapsuleBar bar)
    {
        this.bar = bar;
        chips = Enumerable.Range(0, Recent.Limit)
            .Select(i => new PillButton(PillKind.Chip) { Name = "suggestion" + i, Theme = bar.Theme, Visible = false, TabStop = true })
            .ToArray();
    }

    /// <summary>The chips (children of the capsule panel).</summary>
    internal PillButton[] Chips => chips;

    /// <summary>Suggestions are wanted (the bar has just opened and nothing has been typed or sent since).</summary>
    internal bool Wanted { get; set; } = true;
    internal bool Available => Wanted && recent.Length > 0;

    /// <summary>The chips' colours.</summary>
    internal void Dress(BarStyle theme) { foreach (var chip in chips) chip.Theme = theme; }

    /// <summary>A chip fills the field and gives it focus.</summary>
    internal void Wire()
    {
        var prompt = bar.prompt;
        foreach (var chip in chips)
            // A suggestion fills the field; sending stays the user's choice.
            chip.Click += (_, _) =>
            {
                Wanted = false;
                prompt.Text = chip.Text;
                prompt.Focus();
                prompt.SelectionStart = prompt.TextLength;
                bar.UpdateBar();
            };
    }

    /// <summary>Re-reads the recent requests when the preference object changed.</summary>
    internal void Read(JsonNode? node)
    {
        if (ReferenceEquals(recentSource?.Node, node)) return;
        recentSource = new JsonNodeRef(node);
        recent = Recent.Read(node);
    }

    /// <summary>Positions the chips under the capsule (96-dpi units); returns their boxes (none when hidden).</summary>
    /// <param name="shown">The state allows suggestions (Ready, nothing typed or shown).</param>
    /// <param name="capsuleHeight">The capsule's height: the chips start 12 px below it.</param>
    /// <param name="dpi">The window's DPI (the natural widths are measured in device pixels).</param>
    internal List<Rectangle> Layout(bool shown, int capsuleHeight, int dpi)
    {
        bool chipsShown = shown && recent.Length > 0;
        var boxes = new List<Rectangle>();
        int chipX = 0, chipY = capsuleHeight + 12;
        for (int i = 0; i < chips.Length; i++)
        {
            var chip = chips[i];
            bool use = chipsShown && i < recent.Length;
            if (use)
            {
                if (chip.Text != recent[i])
                {
                    chip.Text = recent[i];
                    chip.AccessibleName = Piloto.Infrastructure.I18n.Tr("Suggestion: ") + recent[i];
                    bar.Tips.SetToolTip(chip, recent[i]);
                }
                int natural = (int)Math.Ceiling(chip.NaturalWidth() * 96d / dpi);
                int width = Math.Min(natural, CapsuleBar.CapsuleWidth - chipX);
                // A chip that does not fit whole starts a second row (two rows at most).
                if (width < natural && chipX > 0)
                {
                    if (chipY > capsuleHeight + 12) use = false;
                    else { chipX = 0; chipY += 32 + 8; width = Math.Min(natural, CapsuleBar.CapsuleWidth); }
                }
                if (use)
                {
                    var r = new Rectangle(chipX, chipY, width, 32);
                    boxes.Add(r);
                    bar.Position(chip, r.X, r.Y, r.Width, r.Height);
                    chipX += width + 8;
                }
            }
            chip.Visible = use;
        }
        return boxes;
    }

    // A reference holder: the recent list is re-read only when the preference object changes.
    sealed record JsonNodeRef(JsonNode? Node);
}
