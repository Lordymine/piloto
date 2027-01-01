using System.Security.Cryptography;
using System.Text;
using Piloto.Agent;
using Xunit;

namespace Piloto.Tests;

/// <summary>Encrypted progress snapshots.</summary>
public sealed class PausedTasksTests : IDisposable
{
    readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    /// <inheritdoc/>
    public void Dispose() => folder.Delete(true);
    static PausedTask Example() => new(Guid.NewGuid(), "relatorio", "custom", "conferir pedido privado",
        [new PlanItem("Verificar", PlanStatus.Active)]);

    /// <summary>Only the current version can retire a saved task.</summary>
    [Fact]
    public void RestartAndReplacementPreserveTheLatestVersion()
    {
        var store = new PausedTasks(folder.FullName);
        var first = Example();
        store.Save(first, null);
        var copy = Assert.Single(new PausedTasks(folder.FullName).Read());
        Assert.Equal(first.Request, copy.Request);
        Assert.Equal(first.Plan, copy.Plan);
        Assert.DoesNotContain(first.Request, Encoding.UTF8.GetString(File.ReadAllBytes(folder.GetFiles().Single().FullName)));
        var second = Example();
        Assert.Throws<InvalidOperationException>(() => store.Save(second, null));
        store.Save(second, first.Id);
        store.Remove(first.Id);
        Assert.Equal(second.Id, Assert.Single(store.Read()).Id);
        store.Remove(second.Id);
        Assert.Empty(folder.GetFiles());
    }

    /// <summary>Corrupt data cannot be silently overwritten.</summary>
    [Fact]
    public void DamagedArchiveStaysIntact()
    {
        var store = new PausedTasks(folder.FullName);
        store.Save(Example(), null);
        var path = folder.GetFiles().Single().FullName;
        File.WriteAllBytes(path, [1, 2, 3]);
        Assert.Throws<CryptographicException>(() => store.Save(Example(), null));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
    }
}
