// The English status texts of the clients and the guard are shown in Portuguese on the bar (StatusText), while
// what the scenarios and the model read stays in English.
using Piloto.Infrastructure;
using Xunit;
namespace Piloto.Tests;
/// <summary>
/// The English status texts of the clients and the guard appear in Portuguese on the bar; scenarios and the model stay in English.
/// </summary>
public sealed class StatusTextTests
{
    /// <summary>Every known status key, as theory data.</summary>
    public static TheoryData<string> Keys() => [.. StatusText.Keys];

    /// <summary>Every known key has a different Portuguese text and stays the same in English.</summary>
    [Theory]
    [MemberData(nameof(Keys))]
    public void EveryKnownStatusHasAPortugueseText(string key)
    {
        var pt = I18n.Translate("pt", key);
        Assert.NotEqual(key, pt);
        Assert.Equal(key, I18n.Translate("en", key));
    }

    /// <summary>Status examples, including ones with a suffix (steps, target), shown in Portuguese.</summary>
    [Theory]
    [InlineData("Thinking…", "Pensando…")]
    [InlineData("Listening…", "Ouvindo…")]
    [InlineData("Transcribing locally…", "Transcrevendo localmente…")]
    [InlineData("Paused · You took control", "Pausado · Você assumiu o controle")]
    [InlineData("Paused · The target changed. Ask again.", "Pausado · O alvo mudou. Peça de novo.")]
    [InlineData("Paused after 20 steps. Ask to continue.", "Pausado após 20 passos. Peça para continuar.")]
    [InlineData("Paused after 7 steps.", "Pausado após 7 passos.")]
    [InlineData("Done · abra o paint", "Pronto · abra o paint")]
    [InlineData("Marked · Salvar", "Marcado · Salvar")]
    public void TheBarShowsPortuguese(string english, string shown) => Assert.Equal(shown, StatusText.Localize(english, "pt"));

    /// <summary>Texts that aren't known statuses pass unchanged.</summary>
    [Theory]
    [InlineData("Thinking… about the plan")]
    [InlineData("**Pronto.** Tudo conferido.")]
    [InlineData("Pensando…")]
    [InlineData("second done")]
    [InlineData("")]
    public void AnythingElsePassesUnchanged(string text) => Assert.Equal(text, StatusText.Localize(text, "pt"));

    /// <summary>In English the bar keeps the source texts.</summary>
    [Fact]
    public void EnglishKeepsTheSourceTexts() =>
        Assert.Equal("Paused · The target changed. Ask again.", StatusText.Localize("Paused · The target changed. Ask again.", "en"));
}
