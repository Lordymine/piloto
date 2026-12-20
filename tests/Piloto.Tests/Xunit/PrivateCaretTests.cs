using Piloto.Actions;
using Xunit;

namespace Piloto.Tests;

/// <summary>Navigation of the agent's private native Edit selection.</summary>
public sealed class PrivateCaretTests
{
    /// <summary>Edits operate on full graphemes in either direction.</summary>
    [Theory]
    [InlineData("e\u0301")]
    [InlineData("👨‍👩‍👧‍👦")]
    [InlineData("🚀")]
    [InlineData("\r\n")]
    public void WholeCharacter(string cluster)
    {
        string text = "x" + cluster + "y";
        var caret = new WindowPointer.Caret(1, default, 1, text.Length);
        var right = caret.Move(text, "right");
        Assert.Equal(1 + cluster.Length, right.Offset);
        Assert.Equal(caret, right.Move(text, "left"));
        var selection = right.Move(text, "backspace");
        Assert.Equal(1, selection.Start);
        Assert.Equal(right.Offset, selection.End);
        Assert.Equal(selection, selection.Move(text, "delete"));
        Assert.Equal(caret, selection.Move(text, "left"));
        Assert.Equal(right, selection.Move(text, "right"));
        Assert.Equal(selection, right.Move(text, "shift+left"));
        Assert.Equal(right, selection.Move(text, "shift+right"));
        Assert.Equal(caret.Move(text, "delete"), caret.Move(text, "shift+right"));
    }

    /// <summary>Navigation preserves the logical column across a short line.</summary>
    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    [InlineData("\r")]
    public void LogicalLines(string separator)
    {
        string text = string.Join(separator, "a🚀b", "", "e\u0301xyz");
        var start = new WindowPointer.Caret(1, default, 3, text.Length);
        var middle = start.Move(text, "down");
        Assert.Equal(4 + separator.Length, middle.Offset);
        var bottom = middle.Move(text, "down");
        Assert.Equal(text.Length - 2, bottom.Offset);
        Assert.Equal(start.Offset, bottom.Move(text, "up").Move(text, "up").Offset);
        Assert.Equal(4, start.Move(text, "end").Offset);
        Assert.Equal(text.Length - 5, bottom.Move(text, "home").Offset);
        Assert.Null(bottom.Move(text, "home").Column);
        var selected = bottom.Move(text, "shift+up").Move(text, "shift+up");
        Assert.Equal(start.Offset, selected.Start);
        Assert.Equal(bottom.Offset, selected.End);
        Assert.Equal("e\u0301x", text[bottom.Move(text, "shift+home").Start..bottom.Offset]);
        Assert.Equal(0, start.Move(text, "up").Offset);
        Assert.Equal(text.Length, bottom.Move(text, "shift+down").End);
    }

    /// <summary>Edges, invalid offsets, unsupported shortcuts and stale lengths.</summary>
    [Fact]
    public void Boundaries()
    {
        const string text = "🚀a";
        var caret = new WindowPointer.Caret(1, default, 0, text.Length);
        Assert.Equal(caret, caret.Move(text, "backspace"));
        var all = caret.Move(text, "shift+end");
        Assert.True(all.All);
        Assert.Equal(caret, all.Move(text, "shift+home"));
        Assert.False(all.Move(text, "right").Move(text, "delete").Selected);
        Assert.Throws<PausedException>(() => (caret with { Offset = 1 }).Move(text, "delete"));
        Assert.Throws<PausedException>(() => caret.Move("shorter", "left"));
        Assert.Throws<PausedException>(() => caret.Move(text, "primary+v"));
    }
}
