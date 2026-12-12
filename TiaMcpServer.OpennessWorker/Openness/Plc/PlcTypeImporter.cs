using System.Text;
using Siemens.Engineering;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.SW.Types;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

public enum PlcTypeImportMode
{
    Update,
    Create,
}

public sealed record PlcTypeImportRequest(
    string TypePath,
    string Content,
    string Format,
    string? ExpectedContentHash,
    PlcTypeImportMode Mode
);

/// <summary>Creates or updates one PLC data type from external-source text or Simatic ML.</summary>
internal static class PlcTypeImporter
{
    public static (PlcTypeImportResultInfo Info, BlockImportResult Result) Import(
        ProjectBase project,
        PlcTypeImportRequest request
    )
    {
        if (project is null)
            throw new ArgumentNullException(nameof(project));
        if (request is null)
            throw new ArgumentNullException(nameof(request));
        if (request.Content is null)
            throw new ArgumentNullException(nameof(request.Content));

        var isXml = string.Equals(request.Format, SourceFormatNames.Xml, StringComparison.Ordinal);
        var creating = request.Mode == PlcTypeImportMode.Create;
        // A refusal here changed nothing, so it carries a not-started outcome.
        var (address, target, targetName) = BlockImportCoordinator.ExecuteWithPreTargetOutcome(
            () => Preflight(project, request, isXml, creating),
            sourceApplicable: !isXml
        );

        // Apply the document, then observe it. Success is judged by the import boundary and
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
                        request,
                        boundary,
                        directory => stagingDirectory = directory
                    )
                    : ImportSource(
                        project,
                        address,
                        target,
                        targetName,
                        request,
                        boundary,
                        sourceTracker,
                        warnings
                    ),
            compileAllowed =>
                PlcTypePostconditionVerifier.Observe(
                    project,
                    address,
                    request.Format,
                    compileAllowed,
                    warnings,
                    CompileOwner.ForType(target, targetName)
                ),
            () => TryDeleteDirectory(stagingDirectory)
        );

        var info = new PlcTypeImportResultInfo
        {
            Operation = creating ? "create_type" : "update_type_content",
            TypePath = address.ToDisplayPath(),
            TypeName = targetName,
            Format = request.Format,
            ProjectNodeRemoved = applied.ProjectNodeRemoved,
            GeneratedObjectCount = applied.GeneratedObjectCount,
        };
        return (info, result);
    }

    private static (PlcTypeAddress Address, ResolvedTypeTarget Target, string TargetName) Preflight(
        ProjectBase project,
        PlcTypeImportRequest request,
        bool isXml,
        bool creating
    )
    {
        PlcTypeAddress address;
        try
        {
            address = PlcTypeAddress.Parse(request.TypePath);
        }
        catch (ArgumentException exception) when (creating)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                exception.Message
            );
        }
        if (creating && !address.IsDeterministic)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                "create_type requires a deterministic type path."
            );
        }

        var target = PlcTypeTargetResolver.ResolveForImport(
            project,
            address,
            resolveExisting: !creating
        );
        if (!creating && target.Type is null)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"No PLC data type exists at '{address.ToDisplayPath()}'. update_type_content only "
                    + "updates a type that is already in the project; it never creates one."
            );
        }

        var targetName = creating ? address.TypeName : target.Type!.Name;
        CaptureExecutionTarget(target, targetName);

        // 3. Refuse if the submitted document declares a different object.
        if (
            !PlcTypeSourcePreflight.TryReadDeclaredName(
                request.Content,
                request.Format,
                SourceObjectKind.Type,
                out var declaredName,
                out var preflightError,
                requireSingleXmlType: creating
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
                $"The submitted document declares '{declaredName}', but '{address.ToDisplayPath()}' "
                    + $"requires a document declaring '{targetName}'."
            );
        }

        if (!creating)
        {
            PlcWritePreconditions.RequireContentHash(
                request.ExpectedContentHash,
                request.Format,
                PlcTypeExporter.Export(project, request.TypePath, request.Format)
            );
        }
        else if (!isXml)
        {
            // Source generation can silently replace a matching type in another folder.
            if (FindInScope(target.ScopeTypeGroup, targetName) is { } existingPath)
            {
                var scopePath = address.UsesSoftwareUnit
                    ? $"{address.PlcName}/Units/{address.UnitName}/Types"
                    : $"{address.PlcName}/Types";
                throw new WorkerOperationException(
                    WorkerFailureCategories.ValidationError,
                    BlockImportDiagnosticSanitizer.TypeSourceCollision(
                        scopePath + "/" + existingPath
                    )
                );
            }
        }

        return (address, target, targetName);
    }

    private static string? FindInScope(PlcTypeGroup root, string name)
    {
        foreach (PlcType type in root.Types)
        {
            var actualName = type.Name;
            if (string.Equals(actualName, name, StringComparison.OrdinalIgnoreCase))
                return actualName;
        }
        foreach (PlcTypeUserGroup child in root.Groups)
        {
            if (FindInScope(child, name) is { } nestedPath)
                return child.Name + "/" + nestedPath;
        }
        return null;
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
        PlcTypeImportRequest request,
        BlockImportInvocationBoundary boundary,
        Action<string> stagingCreated
    )
    {
        var creating = request.Mode == PlcTypeImportMode.Create;
        var target = creating
            ? expectedTarget
            : RequireExistingTarget(project, address, expectedTarget, targetName);
        var stagingDirectory = Path.Combine(
            Path.GetTempPath(),
            "tia-mcp-type-import-" + Guid.NewGuid().ToString("N")
        );
        stagingCreated(stagingDirectory);
        Directory.CreateDirectory(stagingDirectory);

        var path = Path.Combine(
            stagingDirectory,
            creating ? "type.xml" : target.DocumentName + ".xml"
        );
        File.WriteAllText(path, request.Content, Encoding.UTF8);

        target = creating
            ? RequireCreateGroup(project, address, expectedTarget)
            : RequireExistingTarget(project, address, expectedTarget, targetName);
        boundary.BeforeSiemensCall();
        var imported = target.Group.Types.Import(
            new FileInfo(path),
            creating ? ImportOptions.None : ImportOptions.Override
        );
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
        PlcTypeImportRequest request,
        BlockImportInvocationBoundary boundary,
        BlockSourceArtifactTracker sourceTracker,
        List<string> warnings
    )
    {
        // target.ExternalSourceGroup, not one re-derived from the type: for a type inside a
        // software unit this is the unit's own group, and registering under the top-level PLC
        // instead would generate a stray type there and leave the real one untouched.
        var creating = request.Mode == PlcTypeImportMode.Create;
        var target = creating
            ? RequireCreateGroup(project, address, expectedTarget)
            : RequireExistingTarget(project, address, expectedTarget, targetName);
        var scope = ExternalSourceScope.Create(
            target.ExternalSourceGroup,
            creating ? "type.udt" : targetName + ".udt",
            request.Content,
            sourceTracker
        );

        IList<IEngineeringObject> generated;

        try
        {
            target = scope.RecheckAfterRegistration(() =>
                creating
                    ? RequireAbsentTarget(project, address, expectedTarget, targetName)
                    : RequireExistingTarget(project, address, expectedTarget, targetName)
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

    private static ResolvedTypeTarget RequireExistingTarget(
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

    private static ResolvedTypeTarget RequireAbsentTarget(
        ProjectBase project,
        PlcTypeAddress address,
        ResolvedTypeTarget expectedTarget,
        string targetName
    )
    {
        var current = RequireCreateGroup(project, address, expectedTarget);
        if (FindInScope(current.ScopeTypeGroup, targetName) is not null)
            throw CreateTargetChanged();
        return current;
    }

    private static ResolvedTypeTarget RequireCreateGroup(
        ProjectBase project,
        PlcTypeAddress address,
        ResolvedTypeTarget expectedTarget
    )
    {
        ResolvedTypeTarget current;
        try
        {
            current = PlcTypeTargetResolver.ResolveForImport(
                project,
                address,
                resolveExisting: false
            );
        }
        catch (WorkerOperationException exception)
            when (exception.FailureCategory
                    is WorkerFailureCategories.TargetNotFound
                        or WorkerFailureCategories.TargetAmbiguous
            )
        {
            throw CreateTargetChanged();
        }
        if (
            !object.Equals(current.Group, expectedTarget.Group)
            || !object.Equals(current.ScopeTypeGroup, expectedTarget.ScopeTypeGroup)
            || !object.Equals(current.ExternalSourceGroup, expectedTarget.ExternalSourceGroup)
        )
            throw CreateTargetChanged();
        return current;
    }

    private static WorkerOperationException CreateTargetChanged() =>
        new(
            WorkerFailureCategories.StateChanged,
            BlockImportDiagnosticSanitizer.TypeStaleTargetRefusal
        );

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
