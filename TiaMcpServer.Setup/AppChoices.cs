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

    public bool CanDisconnect => state.Registered == true;

    public string Status =>
        state switch
        {
            { Found: false } => "not found on this computer",
            { Registered: false } => "not connected",
            { Registered: null, Error: null } => "connection unknown",
            { Registered: null } => $"its settings cannot be read. {state.Error}",
            _ when !StartsThisCopy =>
                "connected to another copy of this program. Select Connect to use this one.",
            _ => DescribeConnection(),
        };

    private bool StartsThisCopy =>
        string.Equals(state.ServerPath, ownServerPath, StringComparison.OrdinalIgnoreCase);

    private string DescribeConnection()
    {
        var access = AccessChoice.All.FirstOrDefault(choice => choice.Mode == state.AccessMode);
        return access is null ? "connected" : $"connected: {access.ShortText}";
    }

    // Connecting replaces the arguments of the entry, so a project that was set there is repeated.
    public string[] ConnectArguments(string accessMode) =>
        state.TiaProject is { } project
            ? ["install", state.Id, "--access-mode", accessMode, "--tia-project", project, "--json"]
            : ["install", state.Id, "--access-mode", accessMode, "--json"];

    public string[] DisconnectArguments() => ["uninstall", state.Id, "--json"];
}

internal static class AppChoices
{
    // MiMoCode asks its own questions in a terminal, and OpenCode has no command to disconnect.
    private static readonly string[] AppsWithoutTerminal =
    [
        "claude-desktop",
        "copilot",
        "antigravity",
        "codex",
        "claude-code",
    ];

    public static List<AppChoice> From(ClientsReply reply, string ownServerPath) =>
        [
            .. (reply.Clients ?? [])
                .Where(client => AppsWithoutTerminal.Contains(client.Id))
                .Select(client => new AppChoice(client, ownServerPath)),
        ];

    public static bool IsTickedAtStart(AppChoice app, IReadOnlyList<AppChoice> all) =>
        all.Any(other => other.CanDisconnect) ? app.CanDisconnect : app.CanConnect;

    public static string AccessModeAtStart(IReadOnlyList<AppChoice> all)
    {
        var modes = all.Where(app => app.CanDisconnect)
            .Select(app => app.State.AccessMode)
            .Distinct()
            .ToList();
        return modes.Count == 1 && modes[0] is { } mode ? mode : AccessChoice.All[0].Mode;
    }
}
