# Final Linux run

Ubuntu 24.04 container, .NET SDK 10.0.404, Debug, `dotnet test TiaMcpServer.Tests --no-build --filter "Category!=Packaging"`.

Total 9315, passed 9282, failed 0, skipped 33.

## Skipped tests

| Test | Reason |
|---|---|
| `Cli.ExecutableResolverTests.ResolveClientExecutable_AbsolutePathNonexistent_ReturnsNotFound` | Windows-only: Windows client executable path |
| `Cli.ExecutableResolverTests.ResolveClientExecutable_KnownCommand_WhereExeFindsIt` | Windows-only: where.exe resolution |
| `Cli.ExecutableResolverTests.ResolveClientExecutable_WhereExeFindsExe_ReturnsNativeKind` | Windows-only: where.exe resolution |
| `Cli.NativeProcessRunnerTests.RunAsync_BatchScript_ExecutesThroughComspec` | Windows-only: cmd.exe and %ComSpec% |
| `Cli.NativeProcessRunnerTests.RunAsync_Cancellation_ReturnsCancelledResult` | Windows-only: cmd.exe and %ComSpec% |
| `Cli.NativeProcessRunnerTests.RunAsync_CapturesStdout` | Windows-only: cmd.exe and %ComSpec% |
| `Cli.NativeProcessRunnerTests.RunAsync_CmdScript_ExecutesThroughComspec` | Windows-only: cmd.exe and %ComSpec% |
| `Cli.NativeProcessRunnerTests.RunAsync_ExitCodeNonzero_ReturnsNonzero` | Windows-only: cmd.exe and %ComSpec% |
| `Cli.NativeProcessRunnerTests.RunAsync_ExitCodeZero_ReturnsZero` | Windows-only: cmd.exe and %ComSpec% |
| `Cli.NativeProcessRunnerTests.RunAsync_NonInteractive_CapturesOutput` | Windows-only: cmd.exe and %ComSpec% |
| `Contracts.WindowsPathParityTests.CombineMatchesTheBcl` | Windows-only: BCL parity |
| `Contracts.WindowsPathParityTests.DevicePathsAreReturnedUnchanged` | Windows-only: BCL parity |
| `Contracts.WindowsPathParityTests.GetFullPathMatchesTheBclForFullyQualifiedInputs` | Windows-only: BCL parity |
| `Contracts.WindowsPathParityTests.InvalidCharSetsMatchTheBcl` | Windows-only: BCL parity |
| `Contracts.WindowsPathParityTests.QueriesMatchTheBcl` | Windows-only: BCL parity |
| `Diagnostics.ApplicationInfoServiceTests.OsName_ServerProductNameAtBuild22000_IsPreserved` | Windows-only: Windows product name |
| `Diagnostics.ApplicationInfoServiceTests.OsName_Windows10ProductNameAtBuild22000_ReportsWindows11` | Windows-only: Windows product name |
| `Diagnostics.ApplicationInfoServiceTests.OsName_Windows10ProductNameBelowBuild22000_RemainsWindows10` | Windows-only: Windows product name |
| `Diagnostics.CoverageThresholdScriptTests.LineRate_UsesInclusiveMinimum` | Requires pwsh: coverage threshold script |
| `Diagnostics.CoverageThresholdScriptTests.MalformedXml_Fails` | Requires pwsh: coverage threshold script |
| `Diagnostics.CoverageThresholdScriptTests.MissingFile_Fails` | Requires pwsh: coverage threshold script |
| `Diagnostics.CoverageThresholdScriptTests.MissingLineRate_Fails` | Requires pwsh: coverage threshold script |
| `Diagnostics.OpennessAssembliesCheckTests.EarlyLocationRootAndLaterCompleteRegistry_UsesCompleteRegistryApi` | Windows-only: registry |
| `Diagnostics.OpennessAssembliesCheckTests.EarlyRegistryRootAndLaterCompleteRegistry_UsesCompleteRegistryApi` | Windows-only: registry |
| `Diagnostics.OpennessAssembliesCheckTests.RegistryRootWithoutApiDirectory_ReportsMissingApiDirectory` | Windows-only: registry |
| `Diagnostics.OpennessGroupCheckTests.FirstMappedSid_PropagatesOtherTranslationFailures` | Windows-only: SID translation |
| `Diagnostics.OpennessGroupCheckTests.FirstMappedSid_ReturnsNullOnlyWhenEveryFormIsUnmapped` | Windows-only: SID translation |
| `Diagnostics.TemporaryDirectoryCleanupTests.TryDeleteTempDirectory_LockedFilePreservesExportOutcome` | Windows-only: mandatory file locks |
| `Diagnostics.TiaPortalInstallationCheckTests.EarlyRegistryRootAndLaterCompleteRegistry_SelectsEarlyInstallation` | Windows-only: registry |
| `Diagnostics.TiaPortalInstallationCheckTests.FoundViaRegistry_ReturnsPassed` | Windows-only: registry |
| `Diagnostics.TiaPortalInstallationCheckTests.RegistryRootWithoutApiDirectory_ReturnsPassedWithRootEvidence` | Windows-only: registry |
| `TestSupport.TempAuditDirectoryTests.Dispose_RetriesUntilTransientFileLockIsReleased` | Windows-only: mandatory file locks |
| `TestSupport.TempAuditDirectoryTests.Dispose_WithPersistentFileLock_StillThrows` | Windows-only: mandatory file locks |
