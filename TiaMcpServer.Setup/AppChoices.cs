namespace TiaMcpServer.Setup;

/// <summary>An access mode of the server, in the words of the window's third section.</summary>
internal sealed class AccessChoice(string mode, string text, string shortText)
{
    /// <summary>From the fewest to the most permissions. The first one is the default.</summary>
    public static readonly AccessChoice[] All =
    [
        new("read-only", "Only read", "only read"),
        new(
            "read-write",
            "Read and edit, and ask me before it opens, saves or closes a project",
            "read and edit, asks first"
        ),
        new(
            "full",
            "Read and edit, and open, save or close projects without asking",
            "read and edit, without asking"
        ),
    ];

    public string Mode => mode;
    public string Text => text;
    public string ShortText => shortText;
}

/// <summary>One AI app in the window's second section.</summary>
internal sealed class AppChoice(ClientState state, string ownServerPath)
{
    public ClientState State => state;

    public bool CanConnect => state.Found;

    // The app's own command removes an entry of one folder only in that folder.
    public bool CanDisconnect => state.Found && IsConnected && !IsForOneFolder;

    /// <summary>
    /// The public report shows this too, so it consists of fixed words: no path, no name of the entry
    /// and no error message.
    /// </summary>
    public string Status =>
        state switch
        {
            { Registered: true } => DescribeConnection(),
            { Found: false } => "not found on this computer",
            { Registered: false } => "not connected",
            _ => "its settings cannot be read",
        };

    /// <summary>What the window shows: the status and, if the settings are wrong, the reason.</summary>
    public string Message =>
        state is { Registered: null, Found: true } ? $"{Status}. {state.Error}" : Status;

    public bool StartsAnotherCopy => CanDisconnect && !StartsThisCopy;

    private bool IsConnected => state.Registered == true;

    private bool IsForOneFolder => state.Limit == "one-folder";

    private bool StartsThisCopy =>
        string.Equals(state.ServerPath, ownServerPath, StringComparison.OrdinalIgnoreCase);

    private bool StartsDotNetTool =>
        state.ServerPath?.Split('\\', '/').Last().ToLowerInvariant() is "tia-mcp" or "tia-mcp.exe";

    private string DescribeConnection()
    {
        if (IsForOneFolder)
        {
            return "connected only in single folders. Select Connect to use it everywhere.";
        }

        var access = AccessChoice.All.FirstOrDefault(choice => choice.Mode == state.AccessMode);
        var connection =
            StartsThisCopy ? "connected"
            : StartsDotNetTool ? "connected through the .NET tool"
            : "connected to another copy";
        if (access is not null)
        {
            connection += $": {access.ShortText}";
        }

        return state switch
        {
            { Found: false } =>
                $"{connection}. It cannot be changed here, because its own program was not found.",
            { Limit: "some-files" } =>
                $"{connection}. Not in all its settings files, select Connect to repair it.",
            _ => connection,
        };
    }

    // Connecting replaces the arguments of the entry, so a project that was set there is repeated.
    public string[] ConnectArguments(string accessMode) =>
        [
            "install",
            state.Id,
            "--access-mode",
            accessMode,
            .. state.TiaProject is { } project ? new[] { "--tia-project", project } : [],
            .. NameArguments,
            "--json",
        ];

    public string[] DisconnectArguments() => ["uninstall", state.Id, .. NameArguments, "--json"];

    private string[] NameArguments =>
        state.ServerName is { } name && !IsForOneFolder ? [$"--name={name}"] : [];
}

internal static class AppChoices
{
    public static List<AppChoice> From(ClientsReply reply, string ownServerPath) =>
        [.. (reply.Clients ?? []).Select(client => new AppChoice(client, ownServerPath))];

    public static bool IsTickedAtStart(AppChoice app, IReadOnlyList<AppChoice> all) =>
        all.Any(other => other.CanDisconnect) ? app.CanDisconnect : app.CanConnect;

    public static string DescribeFirstStep(IReadOnlyList<AppChoice> all)
    {
        const string text =
            "Tick the AI apps that you use, choose what the AI may do, and select Connect.\n\nTo change something later, open this window again.";
        return all.Any(app => app.StartsAnotherCopy)
            ? $"{text}\n\nSome AI apps start another copy of this program. Connect changes them to this one."
            : text;
    }

    public static string AccessModeAtStart(IReadOnlyList<AppChoice> all)
    {
        var modes = all.Where(app => app.CanDisconnect)
            .Select(app => app.State.AccessMode)
            .Distinct()
            .ToList();
        return modes.Count == 1 && modes[0] is { } mode ? mode : AccessChoice.All[0].Mode;
    }
}
