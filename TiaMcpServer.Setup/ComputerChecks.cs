using System.Text.RegularExpressions;

namespace TiaMcpServer.Setup;

/// <summary>One line of the window's first section.</summary>
internal sealed class CheckLine(bool isGood, string text, string? hint = null)
{
    public bool IsGood => isGood;
    public string Text => text;
    public string? Hint => hint;

    /// <summary>The account that <b>Add me</b> adds to the group, or null without that button.</summary>
    public string? SidToAdd { get; set; }
}

/// <summary>Turns the answer of <c>doctor</c> into a few lines for people who do not use a terminal.</summary>
internal static class ComputerChecks
{
    private const string InstallationId = "tia-portal-installation";
    private const string OpennessId = "openness-assemblies";
    private const string GroupId = "openness-user-group";
    private const string WorkerId = "openness-worker";
    private const string WorkerVersionId = "host-worker-version";

    private static readonly string[] CombinedIds =
    [
        InstallationId,
        OpennessId,
        GroupId,
        WorkerId,
        WorkerVersionId,
    ];

    public static List<CheckLine> Describe(DoctorReply reply)
    {
        var checks = (reply.Checks ?? [])
            .GroupBy(check => check.Id ?? "")
            .ToDictionary(group => group.Key, group => group.First());

        var lines = new List<CheckLine>
        {
            DescribeTiaPortal(Find(InstallationId), Find(OpennessId)),
            DescribeProgram(Find(WorkerId), Find(WorkerVersionId), reply.HostVersion),
            DescribeGroup(Find(GroupId)),
        };
        lines.AddRange(
            checks
                .Values.Where(check => check.Failed && !CombinedIds.Contains(check.Id))
                .Select(check => new CheckLine(false, check.Message ?? "", check.Remediation))
        );
        return lines;

        DoctorCheck Find(string id) =>
            checks.TryGetValue(id, out var check) ? check : new DoctorCheck { Id = id };
    }

    public static CheckLine DescribeNoAnswer(ServerAnswer answer) =>
        new(
            false,
            $"{ServerProgram.FileName} did not answer",
            string.IsNullOrWhiteSpace(answer.Error)
                ? $"It stopped with exit code {answer.ExitCode}."
                : answer.Error.Trim()
        );

    private static CheckLine DescribeTiaPortal(DoctorCheck installation, DoctorCheck openness)
    {
        if (!installation.Passed)
        {
            return new CheckLine(
                false,
                "TIA Portal V21 or V21.1 was not found",
                "Install TIA Portal together with its Openness option."
            );
        }

        if (!openness.Passed)
        {
            return new CheckLine(
                false,
                "TIA Openness is missing or incomplete",
                $"Run the TIA Portal setup again and add Openness. {openness.Message}"
            );
        }

        var version = FindTiaPortalVersion(installation) is { } found ? $" {found}" : "";
        return new CheckLine(true, $"TIA Portal{version} with Openness found");
    }

    public static string? FindTiaPortalVersion(DoctorReply? reply) =>
        reply?.Checks?.FirstOrDefault(check => check.Id == InstallationId) is { } installation
            ? FindTiaPortalVersion(installation)
            : null;

    /// <summary>Returns only the version, for example "V21.1", and null for a renamed folder.</summary>
    private static string? FindTiaPortalVersion(DoctorCheck installation)
    {
        var folder = installation.FindEvidence("selectedInstallationPath") ?? "";
        var match = Regex.Match(folder, @" (V\d+(\.\d+)?)$");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static CheckLine DescribeProgram(
        DoctorCheck worker,
        DoctorCheck workerVersion,
        string? hostVersion
    )
    {
        if (worker.Passed && !workerVersion.Failed)
        {
            // A build without release tags carries its commit after a plus sign.
            var version = (hostVersion ?? "").Split('+')[0];
            return new CheckLine(true, $"TIA Portal MCP {version} is complete");
        }

        return new CheckLine(
            false,
            "Some files of TIA Portal MCP are missing",
            "Install the program again. If you use the zip, extract all its files into one folder."
        );
    }

    private static CheckLine DescribeGroup(DoctorCheck group)
    {
        if (group.Passed)
        {
            return new CheckLine(true, $"Your account is in the {OpennessGroup.Name} group");
        }

        return group.FindEvidence("groupExists") switch
        {
            "true" => new CheckLine(
                false,
                $"Your account is not in the {OpennessGroup.Name} group",
                "TIA Portal refuses access without it. If you were added just now, sign out of Windows and sign in again."
            )
            {
                SidToAdd = group.FindEvidence("userSid") is { Length: > 0 } sid ? sid : null,
            },
            "false" => new CheckLine(
                false,
                $"The {OpennessGroup.Name} group does not exist",
                "The TIA Portal setup creates it together with the Openness option."
            ),
            _ => new CheckLine(
                false,
                $"The {OpennessGroup.Name} group could not be checked",
                group.Message
            ),
        };
    }
}
