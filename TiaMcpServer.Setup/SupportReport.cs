using System.Text;
using System.Text.RegularExpressions;

namespace TiaMcpServer.Setup;

/// <summary>The text of <b>Copy report</b>. Users paste it into a public GitHub issue.</summary>
internal static class SupportReport
{
    private const string ProjectCheckId = "project-binding";

    public static string Build(
        DoctorReply? doctor,
        IReadOnlyList<AppChoice> apps,
        string lastResult,
        string windowsVersion
    )
    {
        var report = new StringBuilder();
        report.AppendLine("TIA Portal MCP report");
        report.AppendLine($"Version: {doctor?.HostVersion ?? "no answer from the program"}");
        report.AppendLine($"Windows: {windowsVersion}");
        report.AppendLine();
        report.AppendLine("Checks");
        foreach (var check in doctor?.Checks ?? [])
        {
            // This message contains the path of the project, so only the result is reported.
            var message = check.Id == ProjectCheckId ? "" : $": {check.Message}";
            report.AppendLine($"  {check.Status, -7} {check.Id}{message}");
        }

        report.AppendLine();
        report.AppendLine("AI apps");
        foreach (var app in apps)
        {
            report.AppendLine($"  {app.State.Name}: {app.Status}");
        }

        if (lastResult.Length > 0)
        {
            report.AppendLine();
            report.AppendLine("Last result");
            report.AppendLine(lastResult);
        }

        return HidePersonalNames(
            report.ToString(),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.UserName,
            Environment.MachineName
        );
    }

    internal static string HidePersonalNames(
        string text,
        string profileFolder,
        string userName,
        string computerName
    )
    {
        // The folder comes first, because it contains the user name.
        text = Replace(text, profileFolder, "%USERPROFILE%");
        text = Replace(text, userName, "<user>");
        return Replace(text, computerName, "<computer>");
    }

    // Only whole words: the user name can be a part of an ordinary word.
    private static string Replace(string text, string name, string placeholder) =>
        name.Length == 0
            ? text
            : Regex.Replace(
                text,
                $@"(?<!\w){Regex.Escape(name)}(?!\w)",
                placeholder,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
            );
}
