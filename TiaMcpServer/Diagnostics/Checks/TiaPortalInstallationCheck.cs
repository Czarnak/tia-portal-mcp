using TiaMcpServer.Contracts.Installation;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Diagnostics.Checks;

public sealed class TiaPortalInstallationCheck : IDiagnosticCheck
{
    private readonly IEnvironmentVariableService _env;
    private readonly IRegistryService _registry;
    private readonly IFileSystemService _fileSystem;

    public TiaPortalInstallationCheck(
        IEnvironmentVariableService env,
        IRegistryService registry,
        IFileSystemService fileSystem
    )
    {
        _env = env;
        _registry = registry;
        _fileSystem = fileSystem;
    }

    public string Id => "tia-portal-installation";
    public string Name => "TIA Portal installation";

    public DiagnosticCheckResult Run()
    {
        var result = TiaPortalInstallationLocator.Locate(_env, _registry, _fileSystem);
        var evidence = Evidence.Empty();

        for (int i = 0; i < result.Candidates.Count; i++)
        {
            var candidate = result.Candidates[i];
            evidence[$"candidate[{i}].path"] = candidate.Path;
            evidence[$"candidate[{i}].apiPath"] = candidate.Path;
            evidence[$"candidate[{i}].installationPath"] = candidate.InstallationPath;
            evidence[$"candidate[{i}].source"] = candidate.Source;
            evidence[$"candidate[{i}].installationPresent"] = candidate
                .InstallationPresent.ToString()
                .ToLowerInvariant();
            evidence[$"candidate[{i}].directoryPresent"] = candidate
                .DirectoryPresent.ToString()
                .ToLowerInvariant();
            evidence[$"candidate[{i}].apiDirectoryPresent"] = candidate
                .DirectoryPresent.ToString()
                .ToLowerInvariant();
            evidence[$"candidate[{i}].assembliesPresent"] = candidate
                .AssembliesPresent.ToString()
                .ToLowerInvariant();
        }

        if (result.Found)
        {
            evidence["selectedPath"] = result.SelectedPath;
            evidence["selectedInstallationPath"] = result.SelectedInstallationPath;
            evidence["selectedSource"] = result.Source;
            return new DiagnosticCheckResult(
                Id,
                Name,
                DiagnosticStatus.Passed,
                $"TIA Portal detected at {result.SelectedInstallationPath} via {result.Source}."
                    + OtherInstallationNote(result),
                null,
                evidence
            );
        }

        return new DiagnosticCheckResult(
            Id,
            Name,
            DiagnosticStatus.Failed,
            "TIA Portal V21 or V21.1 installation was not found in any inspected location.",
            "Install TIA Portal V21 or V21.1, set TiaPortalLocation to its installation root, or set TiaPortalV21Dir to its PublicAPI\\V21\\net48 folder, which exists in both versions.",
            evidence
        );
    }

    /// <summary>
    /// Names a second usable installation: the worker only sees the Portal processes of the
    /// installation it loaded from.
    /// </summary>
    private static string OtherInstallationNote(TiaPortalInstallationResult result)
    {
        if (result.SelectedPath != result.SelectedOpennessPath)
        {
            return "";
        }

        var other = result.Candidates.FirstOrDefault(candidate =>
            candidate.AssembliesPresent
            && candidate.Path != result.SelectedPath
            && !result.SelectedPath!.StartsWith(
                candidate.InstallationPath + @"\",
                StringComparison.OrdinalIgnoreCase
            )
        );
        if (other is null)
        {
            return "";
        }

        // TiaPortalV21Dir has priority over TiaPortalLocation.
        var clear =
            result.Source == $"env:{OpennessInstallCandidates.TiaPortalV21DirVariable}"
                ? $"clear {OpennessInstallCandidates.TiaPortalV21DirVariable} and "
                : "";
        return $" {other.InstallationPath} is also complete, but only Portal processes of the selected installation are visible; to use it, {clear}set {OpennessInstallCandidates.TiaPortalLocationVariable} to it.";
    }
}
