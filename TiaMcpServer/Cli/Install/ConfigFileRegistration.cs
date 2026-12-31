using System.Text.Json;

namespace TiaMcpServer.Cli.Install;

/// <summary>Registers the server with an app by editing the app's configuration file.</summary>
internal static class ConfigFileRegistration
{
    private const int ClientNotFound = 4;
    private const int ConfigFileNotChanged = 9;

    private sealed record FileResult(string Path, bool Changed, string? Backup);

    public static int Install(
        ConfigFileClient client,
        InstallOptions options,
        McpLaunchSpec spec,
        UserFolders folders,
        TextWriter output,
        TextWriter error
    )
    {
        var paths = client.FindConfigFiles(folders);
        if (paths.Count == 0)
        {
            return Fail(
                options,
                ClientNotFound,
                "client_not_found",
                $"{client.Name} was not found for the current Windows user.\nInstall it and start it once, then run this command again.",
                [],
                output,
                error
            );
        }

        var entry = client.BuildEntry(spec);
        var results = new List<FileResult>();
        try
        {
            // ToList reads and checks every file before the first one is written.
            var edits = paths
                .Select(path => McpConfigFile.PlanSet(path, spec.ServerName, entry))
                .ToList();
            foreach (var edit in edits)
            {
                var backup = options.DryRun ? null : edit.Apply();
                results.Add(new FileResult(edit.Path, edit.Changed, backup));
            }
        }
        catch (Exception ex)
            when (ex is McpConfigFileException or IOException or UnauthorizedAccessException)
        {
            return Fail(
                options,
                ConfigFileNotChanged,
                "config_file_not_changed",
                ex.Message,
                results,
                output,
                error
            );
        }

        if (options.Json)
        {
            WriteJson(
                output,
                options.DryRun
                    ? new
                    {
                        dryRun = true,
                        client = options.Client.ToString(),
                        serverName = spec.ServerName,
                        serverPath = spec.ExecutablePath,
                        configFiles = results,
                        entry,
                    }
                    : new
                    {
                        success = true,
                        client = options.Client.ToString(),
                        serverName = spec.ServerName,
                        accessMode = options.AccessMode,
                        serverPath = spec.ExecutablePath,
                        configFiles = results,
                        nextStep = client.NextStep,
                    }
            );
            return 0;
        }

        if (options.DryRun)
        {
            output.WriteLine("Dry run: no changes will be made.");
            output.WriteLine();
            output.WriteLine($"Client: {client.Name}");
            WriteFiles(output, results);
            output.WriteLine();
            output.WriteLine($"Entry \"{spec.ServerName}\":");
            output.WriteLine(entry.ToJsonString(McpConfigFile.WriteOptions));
            return 0;
        }

        output.WriteLine($"Successfully registered '{spec.ServerName}' with {client.Name}.");
        output.WriteLine($"  Server path: {spec.ExecutablePath}");
        output.WriteLine($"  Access mode: {options.AccessMode}");
        if (!string.IsNullOrWhiteSpace(options.TiaProject))
        {
            output.WriteLine($"  TIA project: {options.TiaProject}");
        }

        WriteFiles(output, results);
        output.WriteLine();
        output.WriteLine(client.NextStep);
        return 0;
    }

    private static int Fail(
        InstallOptions options,
        int exitCode,
        string errorCode,
        string message,
        IReadOnlyList<FileResult> results,
        TextWriter output,
        TextWriter error
    )
    {
        if (options.Json)
        {
            WriteJson(
                output,
                new
                {
                    success = false,
                    client = options.Client.ToString(),
                    errorCode,
                    message,
                    configFiles = results,
                }
            );
            return exitCode;
        }

        error.WriteLine($"error: {message}");
        if (results.Count > 0)
        {
            error.WriteLine("These files were already done:");
            WriteFiles(error, results);
        }

        return exitCode;
    }

    private static void WriteFiles(TextWriter writer, IEnumerable<FileResult> results)
    {
        foreach (var result in results)
        {
            writer.WriteLine(
                $"  Configuration file: {result.Path}{(result.Changed ? "" : " (no change needed)")}"
            );
            if (result.Backup is not null)
            {
                writer.WriteLine($"  Backup: {result.Backup}");
            }
        }
    }

    private static void WriteJson(TextWriter output, object value) =>
        output.WriteLine(JsonSerializer.Serialize(value, JsonSerializerOptions.Web));
}
