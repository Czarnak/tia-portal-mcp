using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.ProjectLifecycle;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Tools;

/// <summary>Writable-mode single-call lifecycle writes through the guarded pipeline.</summary>
[McpServerToolType]
public class ProjectWriteTools
{
    private const string Flow =
        " Set dryRun=true to inspect effects and guards without changing the project. "
        + "Read-write asks the user to confirm each call; full runs it directly. "
        + "Block guards stop the call in every mode.";

    [McpServerTool(
        Name = "open_project",
        ReadOnly = false,
        Destructive = true,
        OpenWorld = true,
        UseStructuredContent = true,
        OutputSchemaType = typeof(LifecycleWriteResponse)
    )]
    [Description("Open a TIA Portal project and bind this MCP session to it." + Flow)]
    public static Task<CallToolResult> OpenProject(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description(
            "Absolute path to an existing .ap21 or .ap21_1 project file, or .als21 or .als21_1 local-session file."
        )]
            string projectPath,
        [Description("Allow rebinding from the currently bound project.")] bool forceRebind = false,
        [Description("Inspect effects and guards without mutation or confirmation.")]
            bool dryRun = false,
        McpServer? server = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteAsync(
            workerClient,
            execution,
            new("open_project") { ProjectPath = projectPath, ForceRebind = forceRebind },
            Confirmation(server),
            dryRun,
            cancellationToken
        );

    [McpServerTool(
        Name = "create_project",
        ReadOnly = false,
        Destructive = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(LifecycleWriteResponse)
    )]
    [Description("Create a new TIA Portal project and bind this MCP session to it." + Flow)]
    public static Task<CallToolResult> CreateProject(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Existing absolute parent directory for the new project.")]
            string projectDirectory,
        [Description("Name of the new project directory.")] string projectName,
        [Description("Optional author metadata.")] string? author = null,
        [Description("Optional comment metadata.")] string? comment = null,
        [Description("Inspect effects and guards without mutation or confirmation.")]
            bool dryRun = false,
        McpServer? server = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteAsync(
            workerClient,
            execution,
            new("create_project")
            {
                ProjectDirectory = projectDirectory,
                ProjectName = projectName,
                Author = author,
                Comment = comment,
            },
            Confirmation(server),
            dryRun,
            cancellationToken
        );

    [McpServerTool(
        Name = "save_project",
        ReadOnly = false,
        Destructive = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(LifecycleWriteResponse)
    )]
    [Description("Save the active verified TIA Portal project." + Flow)]
    public static Task<CallToolResult> SaveProject(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Inspect effects and guards without mutation or confirmation.")]
            bool dryRun = false,
        McpServer? server = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteAsync(
            workerClient,
            execution,
            new("save_project"),
            Confirmation(server),
            dryRun,
            cancellationToken
        );

    [McpServerTool(
        Name = "save_project_as",
        ReadOnly = false,
        Destructive = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(LifecycleWriteResponse)
    )]
    [Description(
        "Save the active TIA Portal project to a copy directory and bind this session to the copy."
            + Flow
    )]
    public static Task<CallToolResult> SaveProjectAs(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Existing absolute parent directory for the copied project.")]
            string targetDirectory,
        [Description("Name of the copied project directory.")] string targetName,
        [Description("Must be true; rebind=false is unsupported.")] bool rebind = true,
        [Description("Inspect effects and guards without mutation or confirmation.")]
            bool dryRun = false,
        McpServer? server = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteAsync(
            workerClient,
            execution,
            new("save_project_as")
            {
                TargetDirectory = targetDirectory,
                TargetName = targetName,
                Rebind = rebind,
            },
            Confirmation(server),
            dryRun,
            cancellationToken
        );

    [McpServerTool(
        Name = "archive_project",
        ReadOnly = false,
        Destructive = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(LifecycleWriteResponse)
    )]
    [Description("Archive the active verified TIA Portal project." + Flow)]
    public static Task<CallToolResult> ArchiveProject(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Existing absolute archive directory outside the project folder.")]
            string archiveDirectory,
        [Description(
            "Archive name; compressed modes end in .zap21 for a V21 project and .zap21_1 for a V21.1 project; the suffix is added or corrected."
        )]
            string archiveName,
        [Description(
            "None, DiscardRestorableData, Compressed, or DiscardRestorableDataAndCompressed."
        )]
            string? mode = null,
        [Description("Save before archiving.")] bool saveBeforeArchive = true,
        [Description("Inspect effects and guards without mutation or confirmation.")]
            bool dryRun = false,
        McpServer? server = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteAsync(
            workerClient,
            execution,
            new("archive_project")
            {
                ArchiveDirectory = archiveDirectory,
                ArchiveName = archiveName,
                Mode = mode,
                SaveBeforeArchive = saveBeforeArchive,
            },
            Confirmation(server),
            dryRun,
            cancellationToken
        );

    [McpServerTool(
        Name = "close_project",
        ReadOnly = false,
        Destructive = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(LifecycleWriteResponse)
    )]
    [Description(
        "Close the active verified TIA Portal project and clear this session binding." + Flow
    )]
    public static Task<CallToolResult> CloseProject(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Save before closing. Unsaved discarding fires an acknowledge guard.")]
            bool saveBeforeClose = true,
        [Description("Inspect effects and guards without mutation or confirmation.")]
            bool dryRun = false,
        McpServer? server = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteAsync(
            workerClient,
            execution,
            new("close_project") { SaveBeforeClose = saveBeforeClose },
            Confirmation(server),
            dryRun,
            cancellationToken
        );

    internal static Task<CallToolResult> ExecuteAsync(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        LifecycleWriteItem item,
        WriteConfirmationContext confirmation,
        bool dryRun = false,
        CancellationToken cancellationToken = default
    ) =>
        execution.RunAsync(
            new LifecycleWriteDomain(workerClient, item),
            new WriteCall<LifecycleWriteItem>(new[] { item }, dryRun),
            confirmation,
            new LifecycleBindingStrategy(workerClient),
            cancellationToken
        );

    private static WriteConfirmationContext Confirmation(McpServer? server) =>
        new(server is null ? null : UserConfirmation.For(server, TimeSpan.FromMinutes(2)));
}
