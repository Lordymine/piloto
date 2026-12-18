// open: the known programs and folders, plus the installed apps of Windows.
using Piloto.Desktop;
using Piloto.Infrastructure;
using Piloto.Compat;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>open</c>: opens one of the known programs or folders (<see cref="StepRules.AppNames"/>) or, on Windows, an installed
/// app accepted by the catalog. Not reviewed; the screen is compared after the app appears.
/// </summary>
internal sealed class OpenHandler : StepHandler
{
    const string CatalogUnreadable = "Couldn't read every installed app. Try again.";

    /// <inheritdoc/>
    internal override string Action => "open";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <inheritdoc/>
    internal override bool ChecksControlFirst => false;
    /// <inheritdoc/>
    internal override bool Mutates => true;

    /// <summary>
    /// The name resolves to a known program or folder, or to an installed app: the installed app must be in the
    /// loaded catalog (the executor checks again before opening) and the entries found stay pinned to the step.
    /// </summary>
    protected override void ValidateBefore(StepInput input)
    {
        var name = StepRules.AppName(input.Text!);
        if (!StepRules.AppNames.Contains(name))
        {
            var text = Js.Trim(input.Text!);
            if (!StepRules.InstalledAppName(text)) throw new InvalidDataException("Unsupported app");
            var catalog = input.Catalog;
            if (catalog.Live) input.Accepted = FromCatalog(catalog, text);
            else if (catalog.Installed?.Invoke(text) != true) throw new InvalidDataException("Unsupported app");
            name = text;
        }
        input.Text = name;
    }

    // An absence is "Unsupported app" only when the batch's view is fresh and complete; otherwise the catalog is
    // unavailable (not a model mistake to correct).
    static WindowsApp[] FromCatalog(OpenCatalog catalog, string text)
    {
        bool literal = false;
        var view = catalog.View;
        var found = view == null ? [] : WindowsApps.Find(view.Apps, text, out literal);
        bool conclusive = view is { Complete: true } && catalog.Trusted;
        if (found.Length == 0)
            throw conclusive ? new InvalidDataException("Unsupported app") : new InvalidOperationException(I18n.Tr(CatalogUnreadable));
        // A fallback match (alias, name without ".exe", executable name) relies on a higher-priority title being
        // absent: an incomplete catalog cannot confirm that.
        if (!literal && !conclusive) throw new InvalidOperationException(I18n.Tr(CatalogUnreadable));
        return found;
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var open = context.Open;
        int index = context.Index;
        // In an agent goal, the wait for a slow app to come to the front also watches for a takeover.
        if (open?.Agent == true) await context.Watched(async token =>
            { await context.Desktop.OpenProgram(step.text!, open, index, token); return ""; });
        else await context.Desktop.OpenProgram(step.text!, open, index, context.Token);
        if (!context.LocalOnly) await context.Delay(220);
        return await context.Verify(step);
    }
}
