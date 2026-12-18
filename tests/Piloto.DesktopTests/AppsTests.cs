// --apps and --chrome: the Windows app catalogue recognises every title without launching it; --chrome opens Chrome by
// voice and checks it in front.
namespace Piloto.DesktopTests;
/// <summary>The --apps and --chrome part: the Windows app catalog.</summary>
partial class TestPilot
{
    /// <summary>
    /// Checks that the catalog recognizes every title and nine open requests without running anything; with chrome true, asks by voice to
    /// open Chrome and checks that it ended up in the foreground with the bar visible. Throws on failure.
    /// </summary>
    public async Task TestApps(bool chrome)
    {
        var apps = await WindowsApps.List();
        Console.WriteLine($"Catalog: {apps.Length} entries");
        foreach (var app in apps)
        {
            if (!WindowsApps.ByTitle(apps, WindowsApps.Literal("Piloto, abra " + app.Name)).Contains(app))
                throw new InvalidOperationException("Title not recognized: " + app.Name);
        }
        Console.WriteLine("Every title found without running the apps.");
        foreach (var request in new[] { "Abra o Google Chrome.", "abrir o chrome", "Piloto, abre o Google Chrome pra mim",
            "Pode abrir o Google Chrome?", "open chrome", "abra o Microsoft Edge", "inicie o VS Code", "abra a Calculadora",
            "abra o Bloco de notas" })
        {
            var matches = WindowsApps.Find(apps, WindowsApps.Requested(request) ?? "");
            Console.WriteLine(request + " => " + string.Join(", ", matches.Select(a => a.Name)));
            if (matches.Length != 1) throw new InvalidOperationException("Catalog failure");
        }
        if (chrome)
        {
            OnSpeech("Piloto, abra o Google Chrome.");
            for (int i = 0; i < 100 && source != null; i++) await Task.Delay(100);
            Console.WriteLine(status.Text);
            if (!status.Text.StartsWith("Em primeiro plano • Google Chrome", StringComparison.Ordinal)) throw new TestFailureException(
                "Chrome not confirmed in the foreground.");
            // The bar stays available after opening an app (it never ends hidden).
            await Task.Delay(300);
            if (!Visible) throw new TestFailureException("The bar stayed hidden after opening Chrome.");
        }
    }
}
