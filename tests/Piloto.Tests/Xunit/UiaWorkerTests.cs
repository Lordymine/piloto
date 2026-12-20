using Xunit;
namespace Piloto.Tests;

/// <summary>The UI Automation helper's policy: password-manager windows are never read.</summary>
public sealed class UiaWorkerTests
{
    /// <summary>Known managers are sensitive whatever the case; ordinary apps and an empty name are not.</summary>
    [Fact]
    public void PasswordManagersAreSensitive()
    {
        Assert.True(Piloto.Desktop.UiaWorker.Sensitive("1Password"));
        Assert.True(Piloto.Desktop.UiaWorker.Sensitive("KeePass"));
        Assert.True(Piloto.Desktop.UiaWorker.Sensitive(" bitwarden "));
        Assert.False(Piloto.Desktop.UiaWorker.Sensitive("chrome"));
        Assert.False(Piloto.Desktop.UiaWorker.Sensitive(""));
    }
}
