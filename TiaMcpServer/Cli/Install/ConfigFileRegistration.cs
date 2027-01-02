using System.Text.Json;

namespace TiaMcpServer.Cli.Install;

/// <summary>Registers the server with an app, or removes it, by editing the app's configuration.</summary>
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
        var entry = client.BuildEntry(spec);
        var files = client.FindConfigFiles(folders);
        var (exitCode, results) = ChangeFiles(
            client,
            options,
            client.MergesFiles ? [.. files.Take(1)] : files,
            path => McpConfigFile.PlanSet(path, client.Format, spec.ServerName, entry),
            output,
            error
        );
        if (exitCode != 0)
        {
            return exitCode;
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
            WriteDryRun(output, client, results);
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

    public static int Uninstall(
        ConfigFileClient client,
        InstallOptions options,
        UserFolders folders,
        TextWriter output,
        TextWriter error
    )
    {
        var (exitCode, results) = ChangeFiles(
            client,
            options,
            client.FindConfigFiles(folders),
            path => McpConfigFile.PlanRemove(path, client.Format, options.ServerName),
            output,
            error
        );
        if (exitCode != 0)
        {
            return exitCode;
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
                        serverName = options.ServerName,
                        configFiles = results,
                    }
                    : new
                    {
                        success = true,
                        client = options.Client.ToString(),
                        serverName = options.ServerName,
                        configFiles = results,
                        nextStep = client.NextStep,
                    }
            );
        }
        else if (options.DryRun)
        {
            WriteDryRun(output, client, results);
        }
        else if (results.Any(result => result.Changed))
        {
            output.WriteLine($"Removed '{options.ServerName}' from {client.Name}.");
            WriteFiles(output, results);
            output.WriteLine();
            output.WriteLine(client.NextStep);
        }
        else
        {
            output.WriteLine(
                $"'{options.ServerName}' is not registered with {client.Name}. Nothing was changed."
            );
        }

        return 0;
    }

    /// <summary>Applies one planned edit per file, and reports a failure itself.</summary>
    private static (int ExitCode, IReadOnlyList<FileResult> Results) ChangeFiles(
        ConfigFileClient client,
        InstallOptions options,
        IReadOnlyList<string> paths,
        Func<string, McpConfigEdit> plan,
        TextWriter output,
        TextWriter error
    )
    {
        var results = new List<FileResult>();
        if (paths.Count == 0)
        {
            var message =
                $"{client.Name} was not found for the current Windows user.\nIf it is installed, start it once, then run this command again.";
            return (
                Fail(options, ClientNotFound, "client_not_found", message, results, output, error),
                results
            );
        }

        try
        {
            // ToList reads and checks every file before the first one is written.
            foreach (var edit in paths.Select(plan).ToList())
            {
                var backup = options.DryRun ? null : edit.Apply();
                results.Add(new FileResult(edit.Path, edit.Changed, backup));
            }

            return (0, results);
        }
        catch (McpConfigFileException ex)
        {
            return (
                Fail(
                    options,
                    ConfigFileNotChanged,
                    "config_file_not_changed",
                    ex.Message,
                    results,
                    output,
                    error
                ),
                results
            );
        }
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

    private static void WriteDryRun(
        TextWriter output,
        ConfigFileClient client,
        IEnumerable<FileResult> results
    )
    {
        output.WriteLine("Dry run: no changes will be made.");
        output.WriteLine();
        output.WriteLine($"Client: {client.Name}");
        WriteFiles(output, results);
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
