using System.Text;

namespace TiaMcpServer.Setup;

/// <summary>The text of <b>Copy report</b>. Users paste it into a public GitHub issue.</summary>
internal static class SupportReport
{
    /// <summary>
    /// Every line consists of a name from the code and a fixed word or a number. A message does not
    /// belong here, whatever it is about: it can contain a path, and a path can name a customer.
    /// </summary>
    public static string Build(
        DoctorReply? doctor,
        IReadOnlyList<AppChoice> apps,
        IReadOnlyList<ActionResult> lastResults,
        string windowsVersion
    )
    {
        var report = new StringBuilder();
        report.AppendLine("TIA Portal MCP report");
        report.AppendLine($"Version: {doctor?.HostVersion ?? "no answer from the program"}");
        report.AppendLine($"Windows: {windowsVersion}");
        report.AppendLine(
            $"TIA Portal: {ComputerChecks.FindTiaPortalVersion(doctor) ?? "version not known"}"
        );
        report.AppendLine();
        report.AppendLine("Checks");
        foreach (var check in doctor?.Checks ?? [])
        {
            report.AppendLine($"  {check.Status, -7} {check.Id}");
        }

        report.AppendLine();
        report.AppendLine("AI apps");
        foreach (var app in apps)
        {
            report.AppendLine($"  {app.State.Name}: {app.Status}");
        }

        if (lastResults.Count > 0)
        {
            report.AppendLine();
            report.AppendLine("Last action");
            foreach (var result in lastResults)
            {
                report.AppendLine($"  {result.Status}");
            }
        }

        return report.ToString();
    }

    /// <summary>
    /// What the window says after the report was copied. It repeats the messages that are not in the
    /// report, so that the user can still read them and pass on a harmless one.
    /// </summary>
    public static string DescribeCopy(DoctorReply? doctor, IReadOnlyList<ActionResult> lastResults)
    {
        const string copied =
            "The report is copied. Paste it into your message or GitHub issue.\n\nIt contains only versions and results, no messages, file paths or project names.";
        var messages = (doctor?.Checks ?? [])
            .Where(check => check.Failed)
            .Select(check => check.Message)
            .Concat(lastResults.Select(result => result.Message))
            .Where(message => !string.IsNullOrWhiteSpace(message))
            .ToList();
        return messages.Count == 0
            ? copied
            : $"{copied} If you also send one of the messages below, remove file paths and names from it first.\n\n{string.Join("\n\n", messages)}";
    }
}
