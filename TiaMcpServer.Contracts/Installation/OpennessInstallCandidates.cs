using System.Security;
using TiaMcpServer.Contracts.Paths;

namespace TiaMcpServer.Contracts.Installation;

/// <summary>One folder that may hold the Openness assemblies, and where it came from.</summary>
public sealed class OpennessInstallCandidate
{
    internal OpennessInstallCandidate(
        string apiPath,
        string installationPath,
        string source,
        bool isExplicit
    )
    {
        ApiPath = apiPath;
        InstallationPath = installationPath;
        Source = source;
        IsExplicit = isExplicit;
    }

    public string ApiPath { get; }

    public string InstallationPath { get; }

    public string Source { get; }

    /// <summary>True for an environment override, false for a discovered location.</summary>
    public bool IsExplicit { get; }
}

/// <summary>
/// The ordered Openness folders of TIA Portal V21 and V21.1, shared by the host locator and the
/// worker resolver so both select the same one. The worker is compiled against Openness 21.0.0.0,
/// which both versions ship in <c>PublicAPI\V21\net48</c>; <c>PublicAPI\V21.1</c> holds 21.1.0.0
/// and is never a candidate.
/// </summary>
public static class OpennessInstallCandidates
{
    public const string TiaPortalV21DirVariable = "TiaPortalV21Dir";
    public const string TiaPortalLocationVariable = "TiaPortalLocation";
    public const string PublicApiSuffix = @"PublicAPI\V21\net48";
    public const string BaseAssemblyFileName = "Siemens.Engineering.Base.dll";

    public static readonly Version RequiredAssemblyVersion = new(21, 0, 0, 0);

    public static IReadOnlyList<string> RequiredAssemblies { get; } =
        new[] { BaseAssemblyFileName, "Siemens.Engineering.Step7.dll" };

    private const string InstalledAppsV21Key =
        @"SOFTWARE\Siemens\Automation\InstalledApps\Totally Integrated Automation Portal V21";
    private const string DefaultV21Root = @"C:\Program Files\Siemens\Automation\Portal V21";
    private const string DefaultV211Root = @"C:\Program Files\Siemens\Automation\Portal V21.1";

    /// <summary>
    /// Environment overrides first, then every V21 source, then every V21.1 source. An installation
    /// that several sources name is kept once, under the first source. A source that cannot be read
    /// or is not a path is skipped, so it never hides a usable one.
    /// </summary>
    /// <param name="tiaPortalV21Dir">Value of <see cref="TiaPortalV21DirVariable"/>, an API folder.</param>
    /// <param name="tiaPortalLocation">Value of <see cref="TiaPortalLocationVariable"/>, a Portal root.</param>
    /// <param name="readLocalMachineString">
    /// Reads an HKLM string from (sub key, value name, true for the 64-bit view); null when absent.
    /// </param>
    public static IReadOnlyList<OpennessInstallCandidate> Build(
        string? tiaPortalV21Dir,
        string? tiaPortalLocation,
        Func<string, string, bool, string?> readLocalMachineString
    )
    {
        var candidates = new List<OpennessInstallCandidate>();

        if (Clean(tiaPortalV21Dir) is { } apiPath)
        {
            Add(apiPath, apiPath, $"env:{TiaPortalV21DirVariable}", isExplicit: true);
        }

        AddRoot(tiaPortalLocation, $"env:{TiaPortalLocationVariable}", isExplicit: true);

        // "21.0" follows the documented xx.xx key pattern but was not observed on a V21 machine.
        AddOpennessRegistration("21.0");
        AddRoot(
            Attempt(() => readLocalMachineString(InstalledAppsV21Key, "INSTALLPATH", true)),
            "registry:Registry64"
        );
        AddRoot(
            Attempt(() => readLocalMachineString(InstalledAppsV21Key, "INSTALLPATH", false)),
            "registry:Registry32"
        );
        AddRoot(DefaultV21Root, "default");

        AddOpennessRegistration("21.1");
        AddRoot(DefaultV211Root, "default:V21.1");

        return candidates;

        void AddOpennessRegistration(string portalVersion)
        {
            var folder = Attempt(() =>
                WindowsPath.GetDirectoryName(
                    Clean(
                        readLocalMachineString(
                            $@"SOFTWARE\Siemens\Automation\Openness\{portalVersion}\PublicAPI\21.0.0.0\net48",
                            "Siemens.Engineering.Base",
                            true
                        )
                    )
                )
            );
            if (folder is not null)
            {
                Add(folder, InstallationRootOf(folder), $@"registry:Openness\{portalVersion}");
            }
        }

        void AddRoot(string? value, string source, bool isExplicit = false)
        {
            if (
                Clean(value) is { } root
                && Attempt(() => WindowsPath.Combine(root, PublicApiSuffix)) is { } path
            )
            {
                Add(path, root, source, isExplicit);
            }
        }

        void Add(string path, string installationPath, string source, bool isExplicit = false)
        {
            if (
                !candidates.Any(candidate =>
                    SamePath(candidate.ApiPath, path)
                    && SamePath(candidate.InstallationPath, installationPath)
                )
            )
            {
                candidates.Add(
                    new OpennessInstallCandidate(path, installationPath, source, isExplicit)
                );
            }
        }
    }

    private static string? Clean(string? value)
    {
        var cleaned = value?.Trim().Trim('"').Trim();
        return string.IsNullOrEmpty(cleaned) ? null : cleaned;
    }

    // System.IO.Path rejects malformed values on .NET Framework (the worker) but not on .NET (the
    // host), and a registry key may be unreadable.
    private static string? Attempt(Func<string?> read)
    {
        try
        {
            return read();
        }
        catch (Exception exception)
            when (exception
                    is ArgumentException
                        or NotSupportedException
                        or IOException
                        or SecurityException
                        or UnauthorizedAccessException
            )
        {
            return null;
        }
    }

    private static string InstallationRootOf(string folder) =>
        folder.EndsWith(@"\" + PublicApiSuffix, StringComparison.OrdinalIgnoreCase)
            ? folder.Substring(0, folder.Length - PublicApiSuffix.Length - 1)
            : folder;

    private static bool SamePath(string left, string right)
    {
        try
        {
            return WindowsPath.PathsEqual(left, right);
        }
        catch (Exception exception)
            when (exception is ArgumentException or NotSupportedException or IOException)
        {
            // A malformed override has no full path; it must not stop the search.
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }
}
