using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.ExternalSources;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

public static class BlockImporter
{
    internal static BlockImportResult Import(
        ProjectBase project,
        string blockPath,
        string yamlContent,
        string format,
        string? expectedContentHash = null,
        bool deferCompilation = false
    )
    {
        if (project is null)
            throw new ArgumentNullException(nameof(project));
        if (yamlContent is null)
            throw new ArgumentNullException(nameof(yamlContent));

        if (
            deferCompilation
            && !string.Equals(format, SourceFormatNames.Source, StringComparison.Ordinal)
        )
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                "Block compilation can only be deferred for source format."
            );
        }

        if (!string.Equals(format, SourceFormatNames.Xml, StringComparison.Ordinal))
            return ImportSource(
                project,
                blockPath,
                yamlContent,
                expectedContentHash,
                deferCompilation
            );

        var preflight = BlockImportCoordinator.ExecuteWithPreTargetOutcome(
            () =>
            {
                var fallbackDocumentName = WindowsPath.GetFileName(blockPath) + ".xml";
                var prepared = BlockWritePreflight.PrepareUpdate(
                    blockPath,
                    fallbackDocumentName,
                    yamlContent
                );

                // Update-only, and only against the document the write was planned on. Both refusals
                // come before any import, so the outcome reports the import as not started.
                var existing = BlockTargetResolver.ResolveForImport(project, prepared.Address);
                if (existing.Block is null)
                {
                    throw new WorkerOperationException(
                        WorkerFailureCategories.TargetNotFound,
                        $"No block exists at '{prepared.Address.ToDisplayPath()}'. update_block_logic only updates a "
                            + "block that is already in the project; it never creates one."
                    );
                }

                var targetName = existing.Block.Name;
                CaptureExecutionTarget(existing, targetName);

                // Kept for the companion check: one export serves both checks of this request.
                var currentExport = BlockExporter.Export(project, blockPath, SourceFormatNames.Xml);
                PlcWritePreconditions.RequireContentHash(
                    expectedContentHash,
                    SourceFormatNames.Xml,
                    currentExport
                );
                return new XmlImportPreflight(
                    fallbackDocumentName,
                    prepared,
                    existing,
                    targetName,
                    currentExport
                );
            },
            sourceApplicable: false
        );

        return BlockImportCoordinator.Execute(
            preflight.FallbackDocumentName,
            yamlContent,
            (directory, bundle, boundary) =>
                ImportDocuments(
                    project,
                    preflight.Prepared.Address,
                    preflight.CurrentExport,
                    preflight.Target,
                    preflight.TargetName,
                    directory,
                    bundle,
                    boundary
                ),
            compileAllowed =>
                ObservePostconditions(
                    project,
                    preflight.Prepared.Address,
                    blockPath,
                    SourceFormatNames.Xml,
                    preflight.Prepared.Bundle.PrimaryDocumentName,
                    compileAllowed,
                    deferCompilation: false,
                    warnings: null,
                    CompileOwner.ForBlock(preflight.Target, preflight.TargetName)
                )
        );
    }

    private static void ImportDocuments(
        ProjectBase project,
        BlockAddress address,
        string currentExport,
        ResolvedBlockTarget expectedTarget,
        string targetName,
        DirectoryInfo directory,
        ParsedBlockImportBundle bundle,
        BlockImportInvocationBoundary boundary
    )
    {
        ResolvedBlockTarget target;

        if (BlockImportRouting.SelectRoute(bundle) == BlockImportRoute.SimaticMl)
        {
            var authoritative = BlockImportRouting.SelectAuthoritativeDocument(bundle);
            if (bundle.Documents.Count > 1)
            {
                BlockImportRouting.EnsureOnlyAuthoritativeDocumentChanged(
                    bundle,
                    currentExport,
                    authoritative.LogicalName
                );
            }

            var xmlPath = WindowsPath.Combine(directory.FullName, authoritative.SafeFileName);
            target = RequireCurrentTarget(project, address, expectedTarget, targetName);
            boundary.BeforeSiemensCall();
            target.Group.Blocks.Import(new FileInfo(xmlPath), ImportOptions.Override);
            boundary.AfterSiemensCallReturned();
            boundary.RecordReturnedResult(BlockImportReturnedState.Success);
            return;
        }

        target = RequireCurrentTarget(project, address, expectedTarget, targetName);
        boundary.BeforeSiemensCall();
        var result = target.Group.Blocks.ImportFromDocuments(
            directory,
            BlockImportRouting.SimaticSdBaseName(bundle),
            ImportDocumentOptions.Override
        );
        boundary.AfterSiemensCallReturned();
        boundary.RecordReturnedResult(
            result.State == DocumentResultState.Success
                ? BlockImportReturnedState.Success
                : BlockImportReturnedState.NonSuccess
        );

        if (result.State != DocumentResultState.Success)
            throw new InvalidOperationException("SIMATIC SD import returned a non-success state.");
    }

    private static BlockImportResult ImportSource(
        ProjectBase project,
        string blockPath,
        string sourceContent,
        string? expectedContentHash,
        bool deferCompilation
    )
    {
        var preflight = BlockImportCoordinator.ExecuteWithPreTargetOutcome(
            () =>
            {
                var address = BlockWritePreflight.ParseAddress(blockPath);
                var target = BlockTargetResolver.ResolveForImport(project, address);
                if (target.Block is null)
                {
                    throw new WorkerOperationException(
                        WorkerFailureCategories.TargetNotFound,
                        $"No block exists at '{address.ToDisplayPath()}'. update_block_logic only updates a "
                            + "block that is already in the project; it never creates one."
                    );
                }

                var decision = BlockExporter.DecideSourceFormat(target.Block, address);
                var targetName = target.Block.Name;
                CaptureExecutionTarget(target, targetName);
                if (
                    !PlcTypeSourcePreflight.TryReadDeclaredName(
                        sourceContent,
                        SourceFormatNames.Source,
                        decision.ExpectedKind,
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
                            + $"resolves to '{targetName}'. update_block_logic never renames and never creates: "
                            + $"submit a document declaring '{targetName}', or address the block the document "
                            + "actually declares."
                    );
                }

                PlcWritePreconditions.RequireContentHash(
                    expectedContentHash,
                    SourceFormatNames.Source,
                    BlockExporter.Export(project, blockPath, SourceFormatNames.Source)
                );

                return new SourceImportPreflight(address, target, decision, targetName);
            },
            sourceApplicable: true
        );

        var warnings = new List<string>();
        return BlockImportCoordinator.ExecuteSource(
            (boundary, sourceTracker) =>
            {
                var target = RequireCurrentTarget(
                    project,
                    preflight.Address,
                    preflight.Target,
                    preflight.TargetName
                );
                var scope = ExternalSourceScope.Create(
                    target.ExternalSourceGroup,
                    preflight.TargetName + preflight.Decision.Extension,
                    sourceContent,
                    sourceTracker
                );
                IList<IEngineeringObject>? generated = null;

                try
                {
                    target = scope.RecheckAfterRegistration(() =>
                        RequireCurrentTarget(
                            project,
                            preflight.Address,
                            preflight.Target,
                            preflight.TargetName
                        )
                    );
                    boundary.BeforeSiemensCall();
                    if (target.UserGroup is not null)
                    {
                        generated = scope.Source.GenerateBlocksFromSource(
                            target.UserGroup,
                            GenerateBlockOption.None
                        );
                    }
                    else
                    {
                        generated = scope.Source.GenerateBlocksFromSource(GenerateBlockOption.None);
                    }
                    boundary.AfterSiemensCallReturned();
                    boundary.RecordReturnedResult(BlockImportReturnedState.Success);
                }
                catch (Exception exception) when (!PlcWriteExecutionScope.IsRecoverable(exception))
                {
                    scope.DisposeAfterPortalLoss();
                    throw;
                }
                finally
                {
                    scope.Dispose();
                    if (!scope.ProjectNodeRemoved)
                        warnings.Add(BlockImportDiagnosticSanitizer.SourceNodeCleanupWarning());
                    if (generated is not null && generated.Count != 1)
                        warnings.Add(
                            BlockImportDiagnosticSanitizer.GeneratedCountWarning(generated.Count)
                        );
                }
            },
            compileAllowed =>
                ObservePostconditions(
                    project,
                    preflight.Address,
                    blockPath,
                    SourceFormatNames.Source,
                    primaryDocumentName: null,
                    compileAllowed,
                    deferCompilation,
                    warnings,
                    CompileOwner.ForBlock(preflight.Target, preflight.TargetName)
                )
        );
    }

    private static ResolvedBlockTarget RequireCurrentTarget(
        ProjectBase project,
        BlockAddress address,
        ResolvedBlockTarget expectedTarget,
        string targetName
    )
    {
        var current = BlockTargetResolver.ResolveForImport(project, address);
        if (current.Block is null)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"No block exists at '{address.ToDisplayPath()}'. update_block_logic never creates one."
            );
        }

        if (
            !object.Equals(current.Block, expectedTarget.Block)
            || !object.Equals(current.Group, expectedTarget.Group)
            || !object.Equals(current.ExternalSourceGroup, expectedTarget.ExternalSourceGroup)
            || !string.Equals(current.Block.Name, targetName, StringComparison.Ordinal)
        )
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.StateChanged,
                BlockImportDiagnosticSanitizer.StaleTargetRefusal
            );
        }

        CaptureExecutionTarget(current, targetName);
        return current;
    }

    private static void CaptureExecutionTarget(ResolvedBlockTarget target, string targetName)
    {
        if (!PlcWriteExecutionScope.IsEnabled)
            return;
        PlcWriteExecutionScope.SetTarget(
            new PlcWriteExecutionTargetInfo
            {
                Kind = "Block",
                DeviceName = target.DeviceName ?? string.Empty,
                PlcName = target.PlcName ?? string.Empty,
                Name = targetName,
                BlockPath = target.CanonicalGroupPath is null
                    ? null
                    : target.CanonicalGroupPath + "/" + targetName,
            }
        );
    }

    private sealed class XmlImportPreflight
    {
        public XmlImportPreflight(
            string fallbackDocumentName,
            BlockUpdatePreflight prepared,
            ResolvedBlockTarget target,
            string targetName,
            string currentExport
        )
        {
            FallbackDocumentName = fallbackDocumentName;
            Prepared = prepared;
            Target = target;
            TargetName = targetName;
            CurrentExport = currentExport;
        }

        public string FallbackDocumentName { get; }
        public BlockUpdatePreflight Prepared { get; }
        public ResolvedBlockTarget Target { get; }
        public string TargetName { get; }

        /// <summary>The export the hash precondition checked; the companion check reuses it.</summary>
        public string CurrentExport { get; }
    }

    private sealed class SourceImportPreflight
    {
        public SourceImportPreflight(
            BlockAddress address,
            ResolvedBlockTarget target,
            SourceFormatDecision decision,
            string targetName
        )
        {
            Address = address;
            Target = target;
            Decision = decision;
            TargetName = targetName;
        }

        public BlockAddress Address { get; }
        public ResolvedBlockTarget Target { get; }
        public SourceFormatDecision Decision { get; }
        public string TargetName { get; }
    }

    private static BlockPostconditionEvidence ObservePostconditions(
        ProjectBase project,
        BlockAddress address,
        string blockPath,
        string format,
        string? primaryDocumentName,
        bool compileAllowed,
        bool deferCompilation,
        IReadOnlyList<string>? warnings,
        CompileOwner? owner
    )
    {
        var compile = compileAllowed
            ? deferCompilation
                ? BlockCompileObservation.Deferred()
                : BlockCompileObservation.Observe(
                    CompileChecker.CompileObserved(
                        project,
                        string.Equals(format, SourceFormatNames.Source, StringComparison.Ordinal)
                            ? address.PlcName
                            : null,
                        string.Equals(format, SourceFormatNames.Source, StringComparison.Ordinal)
                            ? null
                            : blockPath,
                        owner
                    )
                )
            : BlockCompileObservation.Unavailable(report: null);

        if (!compile.SessionAvailable)
            return BlockPostconditionEvidence.Import(
                compile,
                finalReadStage: "unavailable",
                targetPresent: null,
                warnings
            );

        return ObserveFinalState(
            project,
            address,
            blockPath,
            format,
            primaryDocumentName,
            compile,
            warnings
        );
    }

    private static BlockPostconditionEvidence ObserveFinalState(
        ProjectBase project,
        BlockAddress address,
        string blockPath,
        string format,
        string? primaryDocumentName,
        BlockCompileObservation compile,
        IReadOnlyList<string>? warnings
    )
    {
        ResolvedBlockTarget target;
        try
        {
            target = BlockTargetResolver.ResolveForImport(project, address);
        }
        catch (Exception exception) when (PlcWriteExecutionScope.IsRecoverable(exception))
        {
            return BlockPostconditionEvidence.Import(
                compile,
                finalReadStage: "unavailable",
                targetPresent: null,
                warnings
            );
        }

        if (target.Block is null)
        {
            return BlockPostconditionEvidence.Import(
                compile,
                finalReadStage: "succeeded",
                targetPresent: false,
                warnings
            );
        }

        try
        {
            bool exportSucceeded;
            if (string.Equals(format, SourceFormatNames.Xml, StringComparison.Ordinal))
            {
                var verification = BlockExporter.VerifyPrimaryDocument(
                    project,
                    blockPath,
                    primaryDocumentName
                        ?? throw new InvalidOperationException(
                            "Primary XML document is unavailable."
                        )
                );
                exportSucceeded = verification.ReExportSucceeded;
            }
            else
            {
                exportSucceeded = !string.IsNullOrWhiteSpace(
                    BlockExporter.Export(project, blockPath, SourceFormatNames.Source)
                );
            }

            return BlockPostconditionEvidence.Import(
                compile,
                exportSucceeded ? "succeeded" : "unavailable",
                targetPresent: true,
                warnings
            );
        }
        catch (Exception exception) when (PlcWriteExecutionScope.IsRecoverable(exception))
        {
            return BlockPostconditionEvidence.Import(
                compile,
                finalReadStage: "unavailable",
                targetPresent: true,
                warnings
            );
        }
    }
}
