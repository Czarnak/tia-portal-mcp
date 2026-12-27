using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Tags;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

public static class TagTableReader
{
    /// <summary>
    /// Reads every tag table of one already-selected <see cref="PlcSoftware"/>. The caller owns
    /// deterministic PLC selection. External-access flags are not read (they stay null). Every
    /// unreadable table, group, tag or constant adds one message to <paramref name="messages"/>
    /// (capped like <see cref="ReadInventory"/>).
    /// </summary>
    public static List<TagTableInfo> ReadAll(PlcSoftware plcSoftware, List<string> messages)
    {
        var tables = new List<TagTableInfo>();
        var readMessages = new List<string>();
        InventoryGroup(
            plcSoftware.TagTableGroup,
            "/",
            new TableFilter(null, null),
            readFlags: false,
            readComment: null,
            tables,
            readMessages
        );
        CapMessages(readMessages);
        messages.AddRange(readMessages);
        return tables;
    }

    public const int MaxInventoryMessages = 50;

    /// <summary>
    /// Reads the complete tag inventory of every PLC selected by <paramref name="plcName"/> (all
    /// PLCs when null), including PLCs in device groups. It never skips silently: every table,
    /// group, tag or constant that cannot be read yields one message and <c>IsComplete = false</c>.
    /// </summary>
    /// <param name="tableName">Only the table with this name (case-insensitive) when not null.</param>
    /// <param name="folderPath">Only tables directly in this folder, in the emitted folderPath syntax
    /// (case-insensitive), when not null.</param>
    /// <param name="includeComments">Read the multilingual comments of selected tags and user constants.</param>
    /// <param name="commentTargets">For preview, read comments only for these possible targets.</param>
    /// <remarks>A narrowing that matches no table fails <c>target_not_found</c>, unless part of the
    /// tree was unreadable: then the incomplete inventory is returned, since the target may be there.</remarks>
    public static PlcTagInventoryInfo ReadInventory(
        ProjectBase project,
        string? plcName,
        string? tableName = null,
        string? folderPath = null,
        bool includeComments = false,
        PlcCommentTarget[]? commentTargets = null
    )
    {
        var inventory = new PlcTagInventoryInfo();
        var filter = new TableFilter(tableName, folderPath);
        foreach (
            var discovered in PlcSoftwareLocator.FindEveryPlc(project, plcName, inventory.Messages)
        )
        {
            var plc = new PlcTagInventoryPlcInfo
            {
                PlcName = discovered.Software.Name,
                DeviceName = discovered.DeviceName,
            };
            try
            {
                InventoryGroup(
                    discovered.Software.TagTableGroup,
                    "/",
                    filter,
                    readFlags: true,
                    includeComments ? (_, _) => true
                        : commentTargets is null ? null
                        : (table, name) =>
                            commentTargets.Any(t =>
                                t.Matches(plc.PlcName, plc.DeviceName, table, name)
                            ),
                    plc.Tables,
                    inventory.Messages
                );
            }
            catch (EngineeringException ex)
            {
                // One unreadable PLC is reported; the other PLCs are still read.
                inventory.Messages.Add(
                    $"The tag tables of PLC '{plc.PlcName}' could not be read: {ex.Message}"
                );
            }

            inventory.Plcs.Add(plc);
        }

        // An unreadable device item may hide the PLC, so that case returns the incomplete inventory.
        if (inventory.Plcs.Count == 0 && inventory.Messages.Count == 0)
        {
            var detail = plcName is not null ? $" named '{plcName}'" : string.Empty;
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"No PLC software{detail} was found in the project."
            );
        }

        if (
            filter.IsActive
            && inventory.Messages.Count == 0
            && inventory.Plcs.All(p => p.Tables.Count == 0)
        )
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"No tag table matched {filter.Describe()}."
            );
        }

        inventory.IsComplete = inventory.Messages.Count == 0;
        CapMessages(inventory.Messages);
        return inventory;
    }

    // Keeps the first MaxInventoryMessages messages and summarizes the rest in one final message.
    private static void CapMessages(List<string> messages)
    {
        if (messages.Count <= MaxInventoryMessages)
        {
            return;
        }

        var omitted = messages.Count - MaxInventoryMessages;
        messages.RemoveRange(MaxInventoryMessages, omitted);
        messages.Add($"... and {omitted} more messages.");
    }

    private sealed record TableFilter(string? TableName, string? FolderPath)
    {
        public bool IsActive => TableName is not null || FolderPath is not null;

        public bool Includes(string folderPath, Func<string> name) =>
            (
                FolderPath is null
                || string.Equals(FolderPath, folderPath, StringComparison.OrdinalIgnoreCase)
            )
            && (
                TableName is null
                || string.Equals(TableName, name(), StringComparison.OrdinalIgnoreCase)
            );

        public string Describe() =>
            string.Join(
                " and ",
                new[]
                {
                    TableName is null ? null : $"tableName '{TableName}'",
                    FolderPath is null ? null : $"folderPath '{FolderPath}'",
                }.Where(part => part is not null)
            );
    }

    private static void InventoryGroup(
        PlcTagTableGroup group,
        string folderPath,
        TableFilter filter,
        bool readFlags,
        Func<string, string, bool>? readComment,
        List<TagTableInfo> tables,
        List<string> messages
    )
    {
        var where = $"tag table group '{folderPath}'";
        ReadEach(group.TagTables, $"a tag table in {where}", messages, table =>
        {
            if (!filter.Includes(folderPath, () => table.Name))
            {
                return;
            }

            var tableName = table.Name;
            bool Include(string name) => readComment?.Invoke(tableName, name) == true;
            tables.Add(
                new TagTableInfo
                {
                    Name = tableName,
                    FolderPath = folderPath,
                    IsDefault = table.IsDefault,
                    Tags = InventoryTags(table, readFlags, Include, messages),
                    UserConstants = InventoryConstants(table, Include, messages),
                }
            );
        });

        ReadEach(group.Groups, $"a nested group in {where}", messages, child =>
        {
            var childPath = folderPath == "/" ? $"/{child.Name}" : $"{folderPath}/{child.Name}";
            InventoryGroup(child, childPath, filter, readFlags, readComment, tables, messages);
        });
    }

    // readFlags=false skips three Openness calls per tag for callers that never use the flags.
    private static List<TagInfo> InventoryTags(
        PlcTagTable table,
        bool readFlags,
        Func<string, bool> includeComment,
        List<string> messages
    )
    {
        var tags = new List<TagInfo>();
        ReadEach(table.Tags, $"a tag in tag table '{table.Name}'", messages, tag =>
        {
            var name = tag.Name;
            var context = $"tag '{name}' in tag table '{table.Name}'";
            tags.Add(
                new TagInfo
                {
                    Name = name,
                    DataType = tag.DataTypeName,
                    LogicalAddress = tag.LogicalAddress,
                    ExternalAccessible = readFlags
                        ? ReadFlag(
                            () => tag.ExternalAccessible,
                            "ExternalAccessible",
                            context,
                            messages
                        )
                        : null,
                    ExternalVisible = readFlags
                        ? ReadFlag(() => tag.ExternalVisible, "ExternalVisible", context, messages)
                        : null,
                    ExternalWritable = readFlags
                        ? ReadFlag(
                            () => tag.ExternalWritable,
                            "ExternalWritable",
                            context,
                            messages
                        )
                        : null,
                    Comment = includeComment(name)
                        ? InventoryComment(() => tag.Comment, context, messages)
                        : null,
                }
            );
        });

        return tags;
    }

    private static List<UserConstantInfo> InventoryConstants(
        PlcTagTable table,
        Func<string, bool> includeComment,
        List<string> messages
    )
    {
        var constants = new List<UserConstantInfo>();
        ReadEach(
            table.UserConstants,
            $"a user constant in tag table '{table.Name}'",
            messages,
            constant =>
            {
                var info = new UserConstantInfo
                {
                    Name = constant.Name,
                    DataType = constant.DataTypeName,
                    Value = null,
                };
                try
                {
                    info.Value = constant.Value?.ToString();
                }
                catch (EngineeringException ex)
                {
                    messages.Add(
                        $"The value of user constant '{info.Name}' in tag table '{table.Name}' could not be read: {ex.Message}"
                    );
                }

                if (includeComment(info.Name))
                    info.Comment = InventoryComment(
                        () => constant.Comment,
                        $"user constant '{info.Name}' in tag table '{table.Name}'",
                        messages
                    );
                constants.Add(info);
            }
        );

        return constants;
    }

    // Keep the member but omit its entire comment when even one translation is unreadable.
    private static PlcComment[]? InventoryComment(
        Func<MultilingualText> read,
        string context,
        List<string> messages
    )
    {
        try
        {
            return ReadComment(read());
        }
        catch (EngineeringException ex)
        {
            messages.Add($"The comment of {context} could not be read: {ex.Message}");
            return null;
        }
    }

    internal static PlcComment[] ReadComment(MultilingualText comment) =>
        comment
            .Items.Select(item => new PlcComment(item.Language.Culture.Name, item.Text))
            .OrderBy(item => item.Culture, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    // "Not supported" means the attribute does not exist for this tag: null without a message.
    // Openness throws EngineeringNotSupportedException; System.NotSupportedException is kept as harmless.
    private static bool? ReadFlag(
        Func<bool> read,
        string flag,
        string context,
        List<string> messages
    )
    {
        try
        {
            return read();
        }
        catch (EngineeringNotSupportedException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
        catch (EngineeringException ex)
        {
            messages.Add($"{flag} of {context} could not be read: {ex.Message}");
            return null;
        }
    }

    // Reads every item; an item (or the enumeration itself) that throws is reported, never dropped silently.
    private static void ReadEach<T>(
        IEnumerable<T> items,
        string what,
        List<string> messages,
        Action<T> read
    )
    {
        try
        {
            foreach (var item in items)
            {
                try
                {
                    read(item);
                }
                catch (EngineeringException ex)
                {
                    messages.Add($"{what} could not be read: {ex.Message}");
                }
            }
        }
        catch (EngineeringException ex)
        {
            messages.Add($"{what} could not be enumerated: {ex.Message}");
        }
    }
}
