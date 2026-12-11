using System.Text;
using Siemens.Engineering;
using Siemens.Engineering.SW.ExternalSources;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

/// <summary>
/// Updates one existing PlcType from Siemens external-source text (.udt) or Simatic ML.
///
/// <para>
/// Strictly an update. Two refusals come before any project mutation: the type must already exist,
/// and the name the submitted document declares must match the type the path resolved to. Openness'
/// GenerateBlocksFromSource has no notion of a target object — it creates whatever the source
/// declares — so without those refusals a typo in the path would silently add a stray type instead
/// of failing.
/// </para>
/// </summary>
internal static class PlcTypeImporter
{
    public static (PlcTypeImportResultInfo Info, BlockImportResult Result) Import(
        ProjectBase project,
        string typePath,
        string sourceContent,
        string format,
        string? expectedContentHash = null
    )
    {
        if (project is null)
            throw new ArgumentNullException(nameof(project));
        if (sourceContent is null)
            throw new ArgumentNullException(nameof(sourceContent));

        var isXml = string.Equals(format, SourceFormatNames.Xml, StringComparison.Ordinal);
        // A refusal here changed nothing, so it carries a not-started outcome.
        var (address, target, targetName) = BlockImportCoordinator.ExecuteWithPreTargetOutcome(
            () => Preflight(project, typePath, sourceContent, format, expectedContentHash),
            sourceApplicable: !isXml
        );

        // 4/5. Apply the document, then observe it. Success is judged by the import boundary and
        // the final read; the whole-PLC compile is evidence only (#261).
        var warnings = new List<string>();
        var applied = new ImportOutcome(projectNodeRemoved: isXml, generatedObjectCount: 0);
        string? stagingDirectory = null;

        var result = BlockImportCoordinator.ExecuteDirect(
            sourceApplicable: !isXml,
            (boundary, sourceTracker) =>
                applied = isXml
                    ? ImportXml(
                        project,
                        address,
                        target,
                        targetName,
                        sourceContent,
                        boundary,
                        directory => stagingDirectory = directory
                    )
                    : ImportSource(
                        project,
                        address,
                        target,
                        targetName,
                        sourceContent,
                        boundary,
                        sourceTracker,
                        warnings
                    ),
            compileAllowed =>
                PlcTypePostconditionVerifier.Observe(
                    project,
                    address,
                    format,
                    compileAllowed,
                    warnings,
                    CompileOwner.ForType(target, targetName)
                ),
            () => TryDeleteDirectory(stagingDirectory)
        );

        var info = new PlcTypeImportResultInfo
        {
            Operation = "update_type_content",
            TypePath = address.ToDisplayPath(),
            TypeName = targetName,
            Format = format,
            ProjectNodeRemoved = applied.ProjectNodeRemoved,
            GeneratedObjectCount = applied.GeneratedObjectCount,
        };
        return (info, result);
    }

    private static (PlcTypeAddress Address, ResolvedTypeTarget Target, string TargetName) Preflight(
        ProjectBase project,
        string typePath,
        string sourceContent,
        string format,
        string? expectedContentHash
    )
    {
        // 1. Parse the path and resolve the target.
        var address = PlcTypeAddress.Parse(typePath);
        var target = PlcTypeTargetResolver.ResolveForImport(project, address);

        // 2. Refuse if the type does not exist. This is an update, never an upsert.
        if (target.Type is null)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"No PLC data type exists at '{address.ToDisplayPath()}'. update_type_content only "
                    + "updates a type that is already in the project; it never creates one."
            );
        }

        var targetName = target.Type.Name;
        CaptureExecutionTarget(target, targetName);

        // 3. Refuse if the submitted document declares a different object.
        if (
            !PlcTypeSourcePreflight.TryReadDeclaredName(
                sourceContent,
                format,
                SourceObjectKind.Type,
                out var declaredName,
                out var preflightError
            )
        )
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                preflightError ?? "The submitted document declares no object name."
            );
        }

        if (!string.Equals(declaredName, targetName, StringComparison.Ordinal))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                $"The submitted document declares '{declaredName}' but '{address.ToDisplayPath()}' "
                    + $"resolves to the PLC data type '{targetName}'. update_type_content never renames "
                    + $"and never creates: submit a document declaring '{targetName}', or address the "
                    + "type the document actually declares."
            );
        }

        // 3b. The document the write was planned against must still be the current one. Checked
        // before anything is imported, in the write's own format.
        PlcWritePreconditions.RequireContentHash(
            expectedContentHash,
            format,
            PlcTypeExporter.Export(project, typePath, format)
        );

        return (address, target, targetName);
    }

    /// <summary>
    /// Simatic ML goes straight into the resolved group's own composition — no external source node
    /// is created, so there is nothing that could survive in the project.
    /// </summary>
    private static ImportOutcome ImportXml(
        ProjectBase project,
        PlcTypeAddress address,
        ResolvedTypeTarget expectedTarget,
        string targetName,
        string sourceContent,
        BlockImportInvocationBoundary boundary,
        Action<string> stagingCreated
    )
    {
        var target = RequireCurrentTarget(project, address, expectedTarget, targetName);
        var stagingDirectory = Path.Combine(
            Path.GetTempPath(),
            "tia-mcp-type-import-" + Guid.NewGuid().ToString("N")
        );
        stagingCreated(stagingDirectory);
        Directory.CreateDirectory(stagingDirectory);

        var path = Path.Combine(stagingDirectory, target.DocumentName + ".xml");
        File.WriteAllText(path, sourceContent, Encoding.UTF8);

        target = RequireCurrentTarget(project, address, expectedTarget, targetName);
        boundary.BeforeSiemensCall();
        var imported = target.Group.Types.Import(new FileInfo(path), ImportOptions.Override);
        boundary.AfterSiemensCallReturned();
        boundary.RecordReturnedResult(BlockImportReturnedState.Success);
        return new ImportOutcome(projectNodeRemoved: true, imported?.Count ?? 0);
    }

    /// <summary>
    /// External-source text goes through the Siemens pipeline: register the file as a
    /// PlcExternalSource under the owning software scope's group, generate from it, then remove the
    /// node again. The scope owns both halves of that cleanup and is disposed on every path,
    /// including a throwing GenerateBlocksFromSource.
    /// </summary>
    private static ImportOutcome ImportSource(
        ProjectBase project,
        PlcTypeAddress address,
        ResolvedTypeTarget expectedTarget,
        string targetName,
        string sourceContent,
        BlockImportInvocationBoundary boundary,
        BlockSourceArtifactTracker sourceTracker,
        List<string> warnings
    )
    {
        // target.ExternalSourceGroup, not one re-derived from the type: for a type inside a
        // software unit this is the unit's own group, and registering under the top-level PLC
        // instead would generate a stray type there and leave the real one untouched.
        var target = RequireCurrentTarget(project, address, expectedTarget, targetName);
        var scope = ExternalSourceScope.Create(
            target.ExternalSourceGroup,
            targetName + ".udt",
            sourceContent,
            sourceTracker
        );

        IList<IEngineeringObject> generated;

        try
        {
            target = scope.RecheckAfterRegistration(() =>
                RequireCurrentTarget(project, address, expectedTarget, targetName)
            );
            boundary.BeforeSiemensCall();
            generated = target.UserGroup is not null
                ? scope.Source.GenerateBlocksFromSource(target.UserGroup, GenerateBlockOption.None)
                // The Types root is a PlcTypeSystemGroup, not a user group, so there is no group to
                // pass. GenerateBlockOption.None is still passed explicitly: the truly parameterless
                // overload leaves the on-error behaviour implicit, and both branches must refuse to
                // keep partially generated objects.
                : scope.Source.GenerateBlocksFromSource(GenerateBlockOption.None);
            boundary.AfterSiemensCallReturned();
            boundary.RecordReturnedResult(BlockImportReturnedState.Success);
        }
        finally
        {
            scope.Dispose();
            if (!scope.ProjectNodeRemoved)
                warnings.Add(BlockImportDiagnosticSanitizer.SourceNodeCleanupWarning());
        }

        return new ImportOutcome(scope.ProjectNodeRemoved, generated?.Count ?? 0);
    }

    private static ResolvedTypeTarget RequireCurrentTarget(
        ProjectBase project,
        PlcTypeAddress address,
        ResolvedTypeTarget expectedTarget,
        string targetName
    )
    {
        var current = PlcTypeTargetResolver.ResolveForImport(project, address);
        if (current.Type is null)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"No PLC data type exists at '{address.ToDisplayPath()}'. update_type_content never creates one."
            );
        }

        if (
            !object.Equals(current.Type, expectedTarget.Type)
            || !object.Equals(current.Group, expectedTarget.Group)
            || !object.Equals(current.ExternalSourceGroup, expectedTarget.ExternalSourceGroup)
            || !string.Equals(current.Type.Name, targetName, StringComparison.Ordinal)
        )
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.StateChanged,
                BlockImportDiagnosticSanitizer.TypeStaleTargetRefusal
            );
        }

        CaptureExecutionTarget(current, targetName);
        return current;
    }

    private static void CaptureExecutionTarget(ResolvedTypeTarget target, string targetName)
    {
        if (!PlcWriteExecutionScope.IsEnabled)
            return;
        PlcWriteExecutionScope.SetTarget(
            new PlcWriteExecutionTargetInfo
            {
                Kind = "Type",
                DeviceName = target.DeviceName ?? string.Empty,
                PlcName = target.PlcName ?? string.Empty,
                Name = targetName,
                TypePath = target.CanonicalGroupPath is null
                    ? null
                    : target.CanonicalGroupPath + "/" + targetName,
            }
        );
    }

    /// <summary>
    /// Removes the XML staging directory, if one was created. Cleanup never replaces the import's
    /// outcome; a failure becomes the fixed staging warning, never the exception text.
    /// </summary>
    private static string? TryDeleteDirectory(string? directory)
    {
        if (directory is null)
            return null;
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
            return null;
        }
        catch (Exception)
        {
            return BlockImportDiagnosticSanitizer.StagingCleanupWarning();
        }
    }

    /// <summary>What one applied document did, before postcondition verification runs.</summary>
    private readonly struct ImportOutcome
    {
        public ImportOutcome(bool projectNodeRemoved, int generatedObjectCount)
        {
            ProjectNodeRemoved = projectNodeRemoved;
            GeneratedObjectCount = generatedObjectCount;
        }

        public bool ProjectNodeRemoved { get; }

        public int GeneratedObjectCount { get; }
    }
}
