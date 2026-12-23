using TiaMcpServer.OpennessWorker.Openness.Plc;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

public static partial class BlockExporter
{
    internal static BlockPostconditionEvidence VerifyPrimaryDocument(
        string resolvedTargetDocumentName,
        string primaryDocumentName,
        Func<DirectoryInfo, string, bool> exportDocuments,
        Func<DirectoryInfo, string, bool>? exportXml = null,
        Action<string>? cleanupDirectory = null
    )
    {
        string? verificationDirectory = null;
        var warnings = new List<string>();
        var reExportSucceeded = false;
        var diagnosticMessage = "Re-exported primary document was not verified.";

        try
        {
            if (string.IsNullOrWhiteSpace(resolvedTargetDocumentName))
            {
                throw new ArgumentException(
                    "A resolved target document name is required.",
                    nameof(resolvedTargetDocumentName)
                );
            }

            if (string.IsNullOrWhiteSpace(primaryDocumentName))
            {
                throw new ArgumentException(
                    "A primary document name is required.",
                    nameof(primaryDocumentName)
                );
            }

            if (exportDocuments is null)
                throw new ArgumentNullException(nameof(exportDocuments));

            verificationDirectory = Path.Combine(
                Path.GetTempPath(),
                "tia-mcp-verify-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(verificationDirectory);
            reExportSucceeded = ExportsAnyDocument(
                new DirectoryInfo(verificationDirectory),
                resolvedTargetDocumentName,
                exportDocuments,
                exportXml
            );
            diagnosticMessage = reExportSucceeded
                ? "Verified."
                : "Re-export did not produce a non-empty primary document.";
        }
        catch (Exception exception) when (PlcWriteExecutionScope.IsRecoverable(exception))
        {
            diagnosticMessage =
                "Re-export could not complete after block import: " + exception.Message;
        }
        finally
        {
            if (
                !string.IsNullOrEmpty(verificationDirectory)
                && Directory.Exists(verificationDirectory)
            )
            {
                try
                {
                    (cleanupDirectory ?? DeleteVerificationDirectory)(verificationDirectory!);
                }
                catch (Exception exception)
                {
                    var warning = "Block update verification cleanup failed: " + exception.Message;
                    warnings.Add(warning.Length <= 512 ? warning : warning.Substring(0, 512));
                }
            }
        }

        return new BlockPostconditionEvidence(
            compileSucceeded: true,
            reExportSucceeded: reExportSucceeded,
            diagnosticMessage: diagnosticMessage,
            warnings: warnings
        );
    }

    // Same rule as BlockDocumentPackagePolicy: either document proves the block can be read back.
    // GRAPH blocks and S7-300/S7-400 CPUs refuse the document package, and an inconsistent block
    // refuses the Simatic ML export, so neither route is enough on its own.
    private static bool ExportsAnyDocument(
        DirectoryInfo directory,
        string documentName,
        Func<DirectoryInfo, string, bool> exportDocuments,
        Func<DirectoryInfo, string, bool>? exportXml
    )
    {
        try
        {
            if (exportDocuments(directory, documentName))
                return true;
        }
        catch (Exception exception)
            when (exportXml is not null && PlcWriteExecutionScope.IsRecoverable(exception))
        {
            // The Simatic ML export below decides.
        }

        return exportXml is not null && exportXml(directory, documentName);
    }

    private static void DeleteVerificationDirectory(string path)
    {
        Directory.Delete(path, recursive: true);
    }
}
