using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

internal enum BlockImportRoute
{
    SimaticMl,
    SimaticSd,
}

/// <summary>
/// Chooses which Openness importer a parsed bundle belongs to.
///
/// This decision is deliberately isolated and directly tested. It previously lived inline in
/// BlockImporter (commit c53e6f4) and was removed by an unrelated refactor (dddf9d2) without
/// any test failing, which left update_block_logic broken for months.
/// </summary>
internal static class BlockImportRouting
{
    // Fixed texts without document names, so a failed import can report them verbatim.
    internal const string NoSimaticMlDocumentRefusal =
        "This bundle contains no Simatic ML (.xml) document. The block could not be "
        + "exported as Simatic ML, which usually means it is inconsistent — compile it "
        + "in TIA Portal and read it again before writing.";

    internal const string CompanionDocumentChangedRefusal =
        "A companion document (.s7dcl or .s7res) in the bundle differs from the block's current "
        + "export, but update_block_logic applies only the Simatic ML (.xml) document. Submit the "
        + ".xml document alone (for example when copying a block from another project), or "
        + "re-read the block and edit only its .xml document.";

    public static BlockImportRoute SelectRoute(ParsedBlockImportBundle bundle)
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));
        return FindSimaticMlDocument(bundle) is null
            ? BlockImportRoute.SimaticSd
            : BlockImportRoute.SimaticMl;
    }

    public static BlockImportDocument SelectAuthoritativeDocument(ParsedBlockImportBundle bundle)
    {
        return FindSimaticMlDocument(bundle) ?? throw ValidationFailure(NoSimaticMlDocumentRefusal);
    }

    public static string SimaticSdBaseName(ParsedBlockImportBundle bundle)
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));

        // ImportFromDocuments resolves the document set by file name WITHOUT extension.
        return WindowsPath.GetFileNameWithoutExtension(bundle.PrimaryDocumentName);
    }

    /// <summary>
    /// Only the authoritative document is applied. If the caller edited any other document we
    /// must refuse rather than silently discard their edit.
    /// </summary>
    public static void EnsureOnlyAuthoritativeDocumentChanged(
        ParsedBlockImportBundle submitted,
        ParsedBlockImportBundle current,
        string authoritativeName
    )
    {
        if (submitted is null)
            throw new ArgumentNullException(nameof(submitted));
        if (current is null)
            throw new ArgumentNullException(nameof(current));

        var currentByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in current.Documents)
        {
            currentByName[document.LogicalName] = document.Content;
        }

        foreach (var document in submitted.Documents)
        {
            if (
                string.Equals(
                    document.LogicalName,
                    authoritativeName,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                continue;
            }

            if (
                !currentByName.TryGetValue(document.LogicalName, out var currentContent)
                || !string.Equals(currentContent, document.Content, StringComparison.Ordinal)
            )
            {
                throw ValidationFailure(CompanionDocumentChangedRefusal);
            }
        }
    }

    /// <summary>
    /// The same check against the text of an export already taken in this request (the hash
    /// precondition's), so a write exports the block once instead of twice.
    /// </summary>
    public static void EnsureOnlyAuthoritativeDocumentChanged(
        ParsedBlockImportBundle submitted,
        string currentExport,
        string authoritativeName
    )
    {
        EnsureOnlyAuthoritativeDocumentChanged(
            submitted,
            BlockImportBundleParser.Parse(authoritativeName, currentExport),
            authoritativeName
        );
    }

    private static BlockImportDocument? FindSimaticMlDocument(ParsedBlockImportBundle bundle) =>
        BlockBundleText.FindSimaticMlDocument(bundle);

    private static WorkerOperationException ValidationFailure(string message)
    {
        return new WorkerOperationException(WorkerFailureCategories.ValidationError, message);
    }
}
