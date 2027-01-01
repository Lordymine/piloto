// Dictation: the spoken punctuation becomes the mark, in Portuguese and English.
using Piloto.Voice;
using Xunit;
namespace Piloto.Tests;
/// <summary>The punctuation rules of Dictation.</summary>
public sealed class DictationTests
{
    /// <summary>Standalone names become marks attached to the previous word; other text is untouched.</summary>
    [Theory]
    [InlineData("olá vírgula mundo ponto final", "olá, mundo.")]
    [InlineData("isto é ótimo exclamação", "isto é ótimo!")]
    [InlineData("pergunta interrogação", "pergunta?")]
    [InlineData("primeira nova linha segunda", "primeira\nsegunda")]
    [InlineData("a ponto e vírgula b", "a; b")]
    [InlineData("hello comma world period", "hello, world.")]
    [InlineData("duas vírgulas", "duas vírgulas")]
    [InlineData("sem marcadores", "sem marcadores")]
    [InlineData("", "")]
    public void SpokenMarksBecomePunctuation(string text, string expected) => Assert.Equal(expected, Dictation.Punctuate(text));
}