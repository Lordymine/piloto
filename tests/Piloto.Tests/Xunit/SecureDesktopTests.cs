using Xunit;
namespace Piloto.Tests;

/// <summary>The secure desktop is the one that is not the interactive "Default" desktop.</summary>
public sealed class SecureDesktopTests
{
    /// <summary>Only the interactive desktop is unlocked; the UAC prompt's Winlogon one is secure.</summary>
    [Fact]
    public void OnlyTheInteractiveDesktopIsUnlocked()
    {
        Assert.True(Piloto.Desktop.SecureDesktop.IsDefault("Default"));
        Assert.True(Piloto.Desktop.SecureDesktop.IsDefault("default"));
        Assert.False(Piloto.Desktop.SecureDesktop.IsDefault("Winlogon"));
        Assert.False(Piloto.Desktop.SecureDesktop.IsDefault(""));
    }
}