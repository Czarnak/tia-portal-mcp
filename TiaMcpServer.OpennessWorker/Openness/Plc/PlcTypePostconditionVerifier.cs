using Siemens.Engineering;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

/// <summary>
/// Observes what a PLC data type write left behind, producing the same
/// <see cref="BlockPostconditionEvidence"/> as a block import. It never decides success:
/// <see cref="BlockImportCoordinator"/> judges by the import boundary and the final read.
///
/// <para>
/// The whole-PLC compile is recorded, not required: an unrelated broken block must not fail a type
/// update that landed. The final read uses the import format, because only the XML export needs a
/// consistent type; a source export also succeeds on an inconsistent one.
/// </para>
/// </summary>
internal static class PlcTypePostconditionVerifier
{
    /// <summary>Compiles the owning PLC when allowed, then resolves and re-exports the type.</summary>
    public static BlockPostconditionEvidence Observe(
        ProjectBase project,
        PlcTypeAddress address,
        string format,
        bool compileAllowed,
        IReadOnlyList<string>? warnings
    )
    {
        if (project is null)
            throw new ArgumentNullException(nameof(project));
        if (address is null)
            throw new ArgumentNullException(nameof(address));

        var compile = compileAllowed
            ? BlockCompileObservation.Observe(
                CompileChecker.CompileObserved(
                    project,
                    address.PlcName,
                    blockPath: null,
                    owner: null
                )
            )
            : BlockCompileObservation.Unavailable(report: null);

        ResolvedTypeTarget target;
        try
        {
            target = PlcTypeTargetResolver.ResolveForImport(project, address);
        }
        catch (Exception exception) when (OpennessExceptions.IsRecoverable(exception))
        {
            return BlockPostconditionEvidence.Import(compile, "unavailable", null, warnings);
        }

        if (target.Type is null)
            return BlockPostconditionEvidence.Import(compile, "succeeded", false, warnings);

        try
        {
            // The export text is discarded: the host read-back remains the content authority.
            var exported = PlcTypeExporter.Export(project, address.ToDisplayPath(), format);
            return BlockPostconditionEvidence.Import(
                compile,
                string.IsNullOrWhiteSpace(exported) ? "unavailable" : "succeeded",
                targetPresent: true,
                warnings
            );
        }
        catch (Exception exception) when (OpennessExceptions.IsRecoverable(exception))
        {
            return BlockPostconditionEvidence.Import(compile, "unavailable", true, warnings);
        }
    }
}
