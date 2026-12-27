using Siemens.Engineering;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

/// <summary>Resolve every requested translation before setting any of them.</summary>
internal sealed class PlcCommentWriter
{
    private readonly List<(MultilingualTextItem Item, string Text)> _writes = new();

    // A create has no object to inspect yet. Resolve the project languages before creating it.
    internal static void ValidateCreate(ProjectBase project, PlcComment[]? comment)
    {
        if (comment is null)
            return;
        Validate(comment);
        var active = new HashSet<string>(
            project.LanguageSettings.ActiveLanguages.Select(l => l.Culture.Name),
            StringComparer.OrdinalIgnoreCase
        );
        foreach (var entry in comment)
            if (!active.Contains(entry.Culture))
                throw Missing(entry.Culture);
    }

    internal static PlcCommentWriter? Resolve(PlcComment[]? comment, Func<MultilingualText> read) =>
        comment is null ? null : new PlcCommentWriter(comment, read);

    private PlcCommentWriter(PlcComment[] comment, Func<MultilingualText> read)
    {
        Validate(comment);
        var items = read()
            .Items.ToDictionary(i => i.Language.Culture.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var change in comment)
        {
            if (!items.TryGetValue(change.Culture, out var item))
                throw Missing(change.Culture);
            _writes.Add((item, change.Text));
        }
    }

    internal void Apply()
    {
        foreach (var (item, text) in _writes)
        {
            PlcWriteExecutionScope.MarkPossible();
            item.Text = text;
        }
    }

    private static void Validate(PlcComment[] comment)
    {
        if (PlcComment.Validate(comment) is { } error)
            throw new WorkerOperationException(WorkerFailureCategories.ValidationError, error);
    }

    private static WorkerOperationException Missing(string culture) =>
        new(
            WorkerFailureCategories.TargetNotFound,
            $"No comment item for '{culture}'. Use an active project language."
        );
}
