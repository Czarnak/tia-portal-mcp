using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using TiaMcpServer.Contracts.Installation;
using TiaMcpServer.Contracts.Paths;

namespace TiaMcpServer.OpennessWorker.Openness.Infrastructure;

public static class AssemblyResolver
{
    // Chosen once: assemblies from two installations must never mix in one process.
    private static readonly Lazy<string> InstallPath = new(() =>
        SelectInstallPath(
            OpennessInstallCandidates.Build(
                Environment.GetEnvironmentVariable(
                    OpennessInstallCandidates.TiaPortalV21DirVariable
                ),
                Environment.GetEnvironmentVariable(
                    OpennessInstallCandidates.TiaPortalLocationVariable
                ),
                ReadLocalMachineString
            ),
            ContainsRequiredAssemblies
        )
    );

    public static void Register()
    {
        AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
        AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
    }

    internal static string SelectInstallPath(
        IReadOnlyList<OpennessInstallCandidate> candidates,
        Func<string, bool> isComplete
    )
    {
        var selected = candidates.FirstOrDefault(candidate => isComplete(candidate.ApiPath));
        if (selected is not null)
        {
            return selected.ApiPath;
        }

        throw new FileNotFoundException(
            "TIA Portal V21 or V21.1 Openness assemblies were not found. Checked locations: "
                + string.Join(
                    "; ",
                    candidates.Select(candidate => $"{candidate.ApiPath} ({candidate.Source})")
                )
                + $". Set {OpennessInstallCandidates.TiaPortalV21DirVariable} to the "
                + $"{OpennessInstallCandidates.PublicApiSuffix} folder of a V21 or V21.1 installation."
        );
    }

    internal static void EnsureRequestedAssembly(
        AssemblyName requested,
        AssemblyName found,
        string folder
    )
    {
        if (string.Equals(requested.FullName, found.FullName, StringComparison.Ordinal))
        {
            return;
        }

        throw new FileNotFoundException(
            $"The TIA Portal Openness assembly in '{folder}' does not match the requested one: "
                + $"found version {found.Version} ({found.FullName}), "
                + $"required version {requested.Version} ({requested.FullName}). "
                + $"Use the {OpennessInstallCandidates.PublicApiSuffix} folder, "
                + "which is also present in a V21.1 installation.",
            WindowsPath.Combine(folder, $"{requested.Name}.dll")
        );
    }

    private static Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        var requestedName = new AssemblyName(args.Name);

        if (
            requestedName.Name is null
            || !requestedName.Name.StartsWith("Siemens.Engineering.", StringComparison.Ordinal)
        )
        {
            return null;
        }

        var assemblyPath = WindowsPath.Combine(InstallPath.Value, $"{requestedName.Name}.dll");

        if (!File.Exists(assemblyPath))
        {
            return null;
        }

        var loadedAssembly = Assembly.LoadFrom(assemblyPath);
        EnsureRequestedAssembly(requestedName, loadedAssembly.GetName(), InstallPath.Value);
        return loadedAssembly;
    }

    private static string? ReadLocalMachineString(string subKey, string valueName, bool view64)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return null;
        }

        using var baseKey = RegistryKey.OpenBaseKey(
            RegistryHive.LocalMachine,
            view64 ? RegistryView.Registry64 : RegistryView.Registry32
        );
        using var key = baseKey.OpenSubKey(subKey);
        return key?.GetValue(valueName) as string;
    }

    private static bool ContainsRequiredAssemblies(string directoryPath)
    {
        return Directory.Exists(directoryPath)
            && OpennessInstallCandidates.RequiredAssemblies.All(assemblyName =>
                File.Exists(WindowsPath.Combine(directoryPath, assemblyName))
            );
    }
}
