// The items of the settings lists. Each shows its Text and carries
// the value that is saved.
using Piloto.Infrastructure;
namespace Piloto.Settings;

/// <summary>A model in the model list: its id and the text shown (with " · Voice" when it listens).</summary>
internal sealed record ModelOption(string Id, string Text)
{
    /// <inheritdoc/>
    public override string ToString() => Text;
}

/// <summary>A response language: its id ("auto" or a catalog code), the catalog entry and the text shown.</summary>
internal sealed record LanguageOption(string Id, Languages.Language? Entry, string Text)
{
    /// <inheritdoc/>
    public override string ToString() => Text;
}

/// <summary>A list choice whose value is an id (speed tier, pointer sensitivity).</summary>
internal sealed record SpeedOption(string Id, string Text)
{
    /// <inheritdoc/>
    public override string ToString() => Text;
}
