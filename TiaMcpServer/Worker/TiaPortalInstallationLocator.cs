using Microsoft.Win32;
using TiaMcpServer.Contracts.Installation;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Diagnostics;

namespace TiaMcpServer.Worker;

public sealed record TiaPortalCandidate(
    string Path,
    string InstallationPath,
    string Source,
    bool IsExplicit,
    bool InstallationPresent,
    bool DirectoryPresent,
    bool AssembliesPresent,
    IReadOnlyList<string> MissingAssemblies
);

public sealed record TiaPortalInstallationResult(
    bool Found,
    string? SelectedPath,
    string? SelectedInstallationPath,
    string? Source,
    bool OpennessFound,
    string? SelectedOpennessPath,
    string? OpennessSource,
    IReadOnlyList<TiaPortalCandidate> Candidates
);

/// <summary>
/// Locates the TIA Portal V21 or V21.1 installation from the host (.NET 10) process, over the same
/// <see cref="OpennessInstallCandidates"/> as the worker's <c>AssemblyResolver</c>.
/// An override that exists is selected as the installation even without assemblies. Otherwise the
/// first complete candidate is, so a leftover folder does not hide a usable installation; only when
/// none is complete does the first existing root count. The Openness selection is the worker's:
/// the first complete candidate.
/// </summary>
public static class TiaPortalInstallationLocator
{
    public static TiaPortalInstallationResult Locate(
        IEnvironmentVariableService env,
        IRegistryService registry,
        IFileSystemService fileSystem
    )
    {
        var candidates = OpennessInstallCandidates
            .Build(
                env.Get(OpennessInstallCandidates.TiaPortalV21DirVariable),
                env.Get(OpennessInstallCandidates.TiaPortalLocationVariable),
                (subKey, valueName, view64) =>
                    OperatingSystem.IsWindows()
                        ? registry.GetStringValue(
                            RegistryHive.LocalMachine,
                            view64 ? RegistryView.Registry64 : RegistryView.Registry32,
                            subKey,
                            valueName
                        )
                        : null
            )
            .Select(candidate => Inspect(candidate, fileSystem))
            .ToList();

        var selectedOpenness = candidates.FirstOrDefault(c => c.AssembliesPresent);
        var selected = candidates.FirstOrDefault(c => c.IsExplicit && c.InstallationPresent)
            ?? selectedOpenness
            ?? candidates.FirstOrDefault(c => c.InstallationPresent);
        return new TiaPortalInstallationResult(
            selected is not null,
            selected?.Path,
            selected?.InstallationPath,
            selected?.Source,
            selectedOpenness is not null,
            selectedOpenness?.Path,
            selectedOpenness?.Source,
            candidates
        );
    }

    private static TiaPortalCandidate Inspect(
        OpennessInstallCandidate candidate,
        IFileSystemService fileSystem
    )
    {
        var directoryPresent = fileSystem.DirectoryExists(candidate.ApiPath);
        var missing = OpennessInstallCandidates
            .RequiredAssemblies.Where(assembly =>
                !directoryPresent
                || !fileSystem.FileExists(WindowsPath.Combine(candidate.ApiPath, assembly))
            )
            .ToList();

        return new TiaPortalCandidate(
            candidate.ApiPath,
            candidate.InstallationPath,
            candidate.Source,
            candidate.IsExplicit,
            fileSystem.DirectoryExists(candidate.InstallationPath),
            directoryPresent,
            missing.Count == 0,
            missing
        );
    }
}
