using System.Text.RegularExpressions;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Project;

/// <summary>
/// Source-contract tests for the production <c>TiaMcpServer.OpennessWorker.Openness.Project.ProjectMetadataReader</c>
/// and its wiring in <c>ProjectLifecycleService</c>. The worker cannot instantiate Siemens Openness
/// objects in an ordinary unit test (Openness uses .NET remoting that only works inside a real
/// TIA Portal-attached process), so these tests read the production source text and assert the
/// structural invariants the metadata contract depends on.
/// </summary>
public class ProjectMetadataWorkerContractTests
{
    private static string ReaderSource =>
        SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Project",
            "ProjectMetadataReader.cs"
        );

    private static string LifecycleServiceSource =>
        SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Project",
            "ProjectLifecycleService.cs"
        );

    [Fact]
    public void Reader_IsAReadOnlyServiceThatNeverMutatesProjectState()
    {
        var source = ReaderSource;

        SourcePins.DoesNotContain(".Save(", source);
        SourcePins.DoesNotContain("SetAttribute", source);
        SourcePins.DoesNotContain(".Delete(", source);
        SourcePins.DoesNotContain(".Close(", source);
        SourcePins.DoesNotContain(".Open(", source);
        SourcePins.DoesNotContain("ExclusiveAccess", source);
        SourcePins.DoesNotContain("project.Author =", source);
    }

    [Fact]
    public void Reader_OnlyCatchesEngineeringExceptionNeverBroadBareCatches()
    {
        // Raw text: the catch-type regex needs the space between type and variable name.
        var source = RepositoryFiles.ReadSource(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Project",
            "ProjectMetadataReader.cs"
        );

        SourcePins.DoesNotContain("catch (Exception", source);
        SourcePins.DoesNotContain("catch (SystemException", source);
        SourcePins.DoesNotContain("catch (ApplicationException", source);
        Assert.DoesNotMatch(new Regex(@"catch\s*\{"), source);

        var caughtTypes = Regex
            .Matches(source, @"catch\s*\(\s*([A-Za-z0-9_.]+)")
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(caughtTypes);
        Assert.All(caughtTypes, caughtType => Assert.Equal("EngineeringException", caughtType));
    }

    [Fact]
    public void Reader_EveryFailureDegradesToAWarningOnStderrNeverAFabricatedDefault()
    {
        var source = ReaderSource;

        // Every catch must surface a Console.Error warning so the degradation reaches the agent
        // through the captured-stderr warning channel instead of vanishing. Some sections issue a
        // warning for an unavailable-but-non-throwing value too, so writes must at least match
        // the number of approved, narrow catch blocks.
        Assert.True(
            SourcePins.Count(source, "Console.Error.WriteLine")
                >= SourcePins.Count(source, "catch (EngineeringException")
        );

        // And warnings must never be confused with hardcoded defaults: an unavailable V21
        // compilation setting must never be assigned a literal false.
        SourcePins.DoesNotContain("IsSimulationDuringBlockCompilationEnabled = false", source);
        SourcePins.DoesNotContain("IsVirtualPlcDuringBlockCompilationEnabled = false", source);
    }

    [Fact]
    public void Reader_PreservesAllMultilingualCommentTranslationsInSourceOrder()
    {
        var source = ReaderSource;
        SourcePins.Contains("item.Language?.Culture?.Name", source);
        SourcePins.Contains("Text = item.Text", source);
        SourcePins.Contains("translations.Add(", source);
    }

    [Fact]
    public void Reader_ExposesLanguageSettingsViaCultureNamesAndNullableEditingReference()
    {
        var source = ReaderSource;
        SourcePins.Contains("languageSettings.Languages", source);
        SourcePins.Contains("languageSettings.ActiveLanguages", source);
        SourcePins.Contains("EditingLanguage", source);
        SourcePins.Contains("ReferenceLanguage", source);
        SourcePins.Contains("language.Culture?.Name", source);
    }

    [Fact]
    public void Reader_CapsHistoryDeterministicallyAndFlagsTruncation()
    {
        var source = ReaderSource;

        SourcePins.Contains("public const int MaxHistoryEntries = 200;", source);
        SourcePins.Contains("entries.Count >= MaxHistoryEntries", source);
        SourcePins.Contains("truncated = true;", source);
        SourcePins.Contains("HistoryTruncated = truncated", source);

        // Once the first entry beyond the cap is detected, enumeration must STOP (break), never
        // keep walking the whole Openness history collection just to discard every remaining entry.
        var afterTruncated = source.Substring(SourcePins.IndexOf(source, "truncated = true;"));
        SourcePins.Contains("break;", afterTruncated);

        // The three-outcome contract: false (read, below cap), true (read, capped), null (failed).
        SourcePins.Contains("out bool? truncated", source);
        SourcePins.Contains("truncated = null;", source);
    }

    [Fact]
    public void Reader_ExposesUsedProductsWithoutDeduplicationOrInference()
    {
        var source = ReaderSource;
        SourcePins.Contains("foreach (var product in project.UsedProducts)", source);
        SourcePins.Contains("Name = product.Name", source);
        SourcePins.Contains("Version = product.Version", source);
        SourcePins.DoesNotContain("Distinct", source);
        SourcePins.DoesNotContain("GroupBy", source);
    }

    [Fact]
    public void Reader_ReadsV21CompilationSettingsThroughGetServiceTreatingUnavailableAsNull()
    {
        var source = ReaderSource;
        SourcePins.Contains("GetService<PlcSimulationSettingsProvider>()", source);
        SourcePins.Contains("GetService<VirtualPlcSettingsProvider>()", source);
        SourcePins.Contains("IsSimulationDuringBlockCompilationEnabled", source);
        SourcePins.Contains("IsVirtualPlcDuringBlockCompilationEnabled", source);

        // An unavailable provider is reported as a warning and returns null - never a hardcoded false.
        SourcePins.Contains("was unavailable", source);
    }

    [Fact]
    public void LifecycleService_AttachesMetadataOnlyToTheReadOnlyStatusRead()
    {
        var source = LifecycleServiceSource;

        // GetStatusReadOnly (the only get_project_status backing) attaches the full metadata.
        SourcePins.Contains("ReadStatusWithMetadata", source);
        SourcePins.Contains("status.Metadata = ProjectMetadataReader.Read(project);", source);

        // The write-side current-state probe (ProbeStatusForLifecycle) and the lifecycle
        // result/close payloads stay on plain ReadStatus, so lifecycle guards and verification
        // never enumerate extended metadata.
        SourcePins.Contains("ProbeStatusForLifecycle", source);
        SourcePins.Contains("private static ProjectStatusInfo ReadStatus(Project project)", source);
    }

    [Fact]
    public void LifecycleService_PostWriteVerificationRead_IsBasicStatusOnly()
    {
        var source = LifecycleServiceSource;

        // Lifecycle post-write verification uses GetBasicStatusReadOnly - the same binding-policy
        // gate as GetStatusReadOnly but returning plain ReadStatus, so a write never enumerates
        // history, queries the V21 settings providers, or surfaces metadata warnings.
        SourcePins.Contains("GetBasicStatusReadOnly", source);
        SourcePins.Contains(
            "public static ProjectStatusInfo GetBasicStatusReadOnly(TiaPortalSession session, string? requestedProjectPath,",
            source
        );

        // The metadata reader is invoked in exactly one place (ReadStatusWithMetadata, reachable
        // only from GetStatusReadOnly): the basic-status read and the lifecycle probe cannot
        // perform the extended metadata read.
        Assert.Equal(1, SourcePins.Count(source, "ProjectMetadataReader.Read"));

        // The basic-status read must return plain ReadStatus, never the metadata-bearing variant.
        var basicStatusBody = source.Substring(
            SourcePins.IndexOf(source, "public static ProjectStatusInfo GetBasicStatusReadOnly"),
            SourcePins.IndexOf(source, "private static ActiveProjectContext? ResolveProjectForRead")
                - SourcePins.IndexOf(
                    source,
                    "public static ProjectStatusInfo GetBasicStatusReadOnly"
                )
        );
        SourcePins.DoesNotContain("ProjectMetadataReader", basicStatusBody);
    }

    [Fact]
    public void LifecycleService_GuardProbeUsesTheReadOnlyBasicStatusRoute()
    {
        var source = LifecycleServiceSource;
        var start = SourcePins.IndexOf(
            source,
            "public static ProjectStatusInfo ProbeStatusForLifecycle"
        );
        Assert.True(start >= 0);
        var end = source.IndexOf('}', start);
        Assert.True(end > start);
        var probe = source.Substring(start, end - start);

        SourcePins.Contains("return GetBasicStatusReadOnly(session, projectPath);", probe);
        SourcePins.DoesNotContain("EnsureProject", probe);
        SourcePins.DoesNotContain("ProjectMetadataReader", probe);
    }

    [Fact]
    public void GuardedLifecycle_StatusReadsUseBasicStatusWithoutExtendedMetadata()
    {
        var domain = SourcePins.Read("TiaMcpServer", "ProjectLifecycle", "LifecycleWriteDomain.cs");
        var binding = SourcePins.Read(
            "TiaMcpServer",
            "ProjectLifecycle",
            "LifecycleBindingStrategy.cs"
        );
        var tools = SourcePins.Read("TiaMcpServer", "Tools", "ProjectWriteTools.cs");

        // Domain guard planning and verification use basic status. The strategy retains the
        // client's existing source-grounding boundary without adding another metadata reader.
        SourcePins.Contains("GetBasicProjectStatusAsync(", domain);
        SourcePins.DoesNotContain("GetProjectStatusAsync(", domain);
        SourcePins.DoesNotContain("GetProjectStatusAsync(", binding);
        SourcePins.DoesNotContain("ProjectMetadataReader", domain + binding + tools);
        SourcePins.DoesNotContain("GetProjectStatusAsync(", tools);
        SourcePins.DoesNotContain("SafetyRead", domain + binding + tools);
    }
}
