// User skills: markdown files read into one capped prompt block.
using Piloto.Infrastructure;
using Xunit;
namespace Piloto.Tests;
/// <summary>Reading, ordering and limits of Skills.</summary>
public sealed class SkillsTests
{
    /// <summary>Only .md files are read, in name order, each capped; the block has a header.</summary>
    [Fact]
    public void ReadsMarkdownInNameOrderAndCaps()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-skills-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(System.IO.Path.Combine(dir, "b.md"), "segunda");
        File.WriteAllText(System.IO.Path.Combine(dir, "a.md"), new string('a', Skills.MaxEach + 10));
        File.WriteAllText(System.IO.Path.Combine(dir, "c.txt"), "ignorada");
        var prompt = new Skills(dir).Prompt();
        Assert.StartsWith("User skills", prompt);
        Assert.True(prompt.IndexOf("### a", StringComparison.Ordinal) < prompt.IndexOf("### b", StringComparison.Ordinal));
        Assert.Contains("### b\nsegunda", prompt);
        Assert.DoesNotContain("ignorada", prompt);
        Assert.Contains(new string('a', Skills.MaxEach), prompt);
    }

    /// <summary>A folder that does not exist is simply no skills.</summary>
    [Fact]
    public void AMissingFolderIsNoSkills() =>
        Assert.Equal("", new Skills(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"))).Prompt());
}