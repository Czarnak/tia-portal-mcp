using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Tags;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

public static class TagMutationService
{
    public static TagMutationResultInfo CreateTagTable(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath
    )
    {
        RequireName(tableName, "TableName");
        var location = ResolveGroup(project, plcName, folderPath);

        PlcWriteExecutionScope.MarkPossible();
        var table = location.Group.TagTables.Create(tableName);
        var actualName = table.Name;
        Capture(location, "TagTable", actualName, null);
        return Result(
            "create_tag_table",
            project,
            location.PlcName,
            actualName,
            location.FolderPath,
            null,
            null
        );
    }

    public static TagMutationResultInfo DeleteTagTable(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath
    )
    {
        var location = ResolveTable(project, plcName, tableName, folderPath);
        Capture(location, "TagTable", null);
        PlcWriteExecutionScope.MarkPossible();
        location.Table.Delete();
        return Result(
            "delete_tag_table",
            project,
            location.Owner.PlcName,
            location.TableName,
            location.Owner.FolderPath,
            null,
            null
        );
    }

    public static TagMutationResultInfo CreateTag(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string dataType,
        string? logicalAddress,
        PlcComment[]? comment = null
    )
    {
        RequireName(name, "Name");
        RequireName(dataType, "DataType");
        var location = ResolveTable(project, plcName, tableName, folderPath);
        PlcCommentWriter.ValidateCreate(project, comment);

        PlcWriteExecutionScope.MarkPossible();
        var tag = location.Table.Tags.Create(name, dataType, logicalAddress ?? string.Empty);
        var actualName = tag.Name;
        Capture(location, "Tag", actualName);
        PlcCommentWriter.Resolve(comment, () => tag.Comment)?.Apply();
        return Result(
            "create_tag",
            project,
            location.Owner.PlcName,
            location.TableName,
            location.Owner.FolderPath,
            actualName,
            null
        );
    }

    public static TagMutationResultInfo UpdateTag(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string? newName,
        string? dataType,
        string? logicalAddress,
        bool? externalAccessible,
        bool? externalVisible,
        bool? externalWritable,
        PlcComment[]? comment = null
    )
    {
        RequireName(name, "Name");
        var resolved = TagTargetResolver.Resolve(project, plcName, tableName, folderPath, name);
        var tag = resolved.Tag;
        var actualTableName = resolved.Table.Name;
        var actualName = tag.Name;
        Capture(
            resolved.DeviceName,
            resolved.PlcName,
            resolved.FolderPath,
            "Tag",
            actualTableName,
            actualName
        );
        var writer = PlcCommentWriter.Resolve(comment, () => tag.Comment);
        var (before, beforeError) = TryReadTagState();

        try
        {
            ApplyRequestedProperties();
            writer?.Apply();
        }
        catch (Exception ex) when (PlcWriteExecutionScope.IsRecoverable(ex))
        {
            // Earlier setters stay applied. Record what the tag looks like now; the failure is unchanged.
            var (afterFailure, _) = TryReadTagState();
            if (before is not null && afterFailure is not null)
                PlcWriteExecutionScope.SetFailedTagUpdate(before, afterFailure);
            throw;
        }

        var (observed, observedError) = TryReadTagState();
        var result = Result(
            "update_tag",
            project,
            resolved.PlcName,
            actualTableName,
            resolved.FolderPath,
            actualName,
            null
        );
        result.Before = before;
        result.Observed = observed;
        result.ReadBackError = beforeError ?? observedError;
        return result;

        void ApplyRequestedProperties()
        {
            // A colliding native rename can return without changing Name. Check it before other setters.
            if (!string.IsNullOrWhiteSpace(newName))
            {
                PlcWriteExecutionScope.MarkPossible();
                PlcWriteExecutionScope.ClearTarget();
                tag.Name = newName!;
                actualName = tag.Name;
                Capture(
                    resolved.DeviceName,
                    resolved.PlcName,
                    resolved.FolderPath,
                    "Tag",
                    actualTableName,
                    actualName
                );
                if (!string.Equals(actualName, newName, StringComparison.Ordinal))
                {
                    throw new WorkerOperationException(
                        WorkerFailureCategories.PostconditionFailed,
                        $"update_tag: Portal did not rename tag '{name}' to '{newName}'; the tag is still named '{actualName}'. "
                            + "Another object may already hold that name. No other property was changed."
                    );
                }
            }

            if (!string.IsNullOrWhiteSpace(dataType))
            {
                PlcWriteExecutionScope.MarkPossible();
                tag.DataTypeName = dataType!;
            }
            if (logicalAddress is not null)
            {
                PlcWriteExecutionScope.MarkPossible();
                tag.LogicalAddress = logicalAddress;
            }
            if (externalAccessible.HasValue)
            {
                PlcWriteExecutionScope.MarkPossible();
                tag.ExternalAccessible = externalAccessible.Value;
            }
            if (externalVisible.HasValue)
            {
                PlcWriteExecutionScope.MarkPossible();
                tag.ExternalVisible = externalVisible.Value;
            }
            if (externalWritable.HasValue)
            {
                PlcWriteExecutionScope.MarkPossible();
                tag.ExternalWritable = externalWritable.Value;
            }
        }

        (PlcTagStateInfo? State, string? Error) TryReadTagState()
        {
            try
            {
                var state = ReadTagState(tag);
                if (writer is not null)
                    state.Comment = TagTableReader.ReadComment(tag.Comment);
                return (state, null);
            }
            catch (Exception ex) when (PlcWriteExecutionScope.IsRecoverable(ex))
            {
                var error = $"{ex.GetType().Name}: {ex.Message}";
                return (
                    null,
                    error.Length <= EngineeringErrorInfo.MaxMessageChars
                        ? error
                        : error.Substring(0, EngineeringErrorInfo.MaxMessageChars)
                );
            }
        }
    }

    private static PlcTagStateInfo ReadTagState(PlcTag tag)
    {
        return new PlcTagStateInfo
        {
            Name = tag.Name,
            DataTypeName = tag.DataTypeName,
            LogicalAddress = tag.LogicalAddress ?? string.Empty,
            ExternalAccessible = ReadFlag(() => tag.ExternalAccessible),
            ExternalVisible = ReadFlag(() => tag.ExternalVisible),
            ExternalWritable = ReadFlag(() => tag.ExternalWritable),
        };

        static bool? ReadFlag(Func<bool> read)
        {
            try
            {
                return read();
            }
            catch (Exception ex)
                when (OpennessExceptions.IsRecoverablePropertyFailure(ex)
                    && PlcWriteExecutionScope.IsRecoverable(ex)
                )
            {
                return null;
            }
        }
    }

    public static TagMutationResultInfo DeleteTag(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string name
    )
    {
        RequireName(name, "Name");
        var location = ResolveTable(project, plcName, tableName, folderPath);
        var tag = location.Table.Tags.Find(name)
            ?? throw NotFound($"Tag '{name}' was not found in tag table '{tableName}'.");
        var actualName = tag.Name;

        Capture(location, "Tag", actualName);
        PlcWriteExecutionScope.MarkPossible();
        tag.Delete();
        return Result(
            "delete_tag",
            project,
            location.Owner.PlcName,
            location.TableName,
            location.Owner.FolderPath,
            actualName,
            null
        );
    }

    public static TagMutationResultInfo CreateUserConstant(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string dataType,
        string value,
        PlcComment[]? comment = null
    )
    {
        RequireName(name, "Name");
        RequireName(dataType, "DataType");
        var location = ResolveTable(project, plcName, tableName, folderPath);
        PlcCommentWriter.ValidateCreate(project, comment);

        PlcWriteExecutionScope.MarkPossible();
        var constant = location.Table.UserConstants.Create(name);
        var actualName = constant.Name;
        Capture(location, "UserConstant", actualName);
        constant.DataTypeName = dataType;
        constant.Value = value;
        PlcCommentWriter.Resolve(comment, () => constant.Comment)?.Apply();
        return Result(
            "create_user_constant",
            project,
            location.Owner.PlcName,
            location.TableName,
            location.Owner.FolderPath,
            null,
            actualName
        );
    }

    public static TagMutationResultInfo UpdateUserConstant(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string? dataType,
        string? value,
        PlcComment[]? comment = null
    )
    {
        RequireName(name, "Name");
        var location = ResolveTable(project, plcName, tableName, folderPath);
        var constant = location.Table.UserConstants.Find(name)
            ?? throw NotFound($"User constant '{name}' was not found in tag table '{tableName}'.");
        var actualName = constant.Name;
        Capture(location, "UserConstant", actualName);
        var writer = PlcCommentWriter.Resolve(comment, () => constant.Comment);

        if (!string.IsNullOrWhiteSpace(dataType))
        {
            PlcWriteExecutionScope.MarkPossible();
            constant.DataTypeName = dataType!;
        }
        if (value is not null)
        {
            PlcWriteExecutionScope.MarkPossible();
            constant.Value = value;
        }

        writer?.Apply();
        return Result(
            "update_user_constant",
            project,
            location.Owner.PlcName,
            location.TableName,
            location.Owner.FolderPath,
            null,
            actualName
        );
    }

    public static TagMutationResultInfo DeleteUserConstant(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string name
    )
    {
        RequireName(name, "Name");
        var location = ResolveTable(project, plcName, tableName, folderPath);
        var constant = location.Table.UserConstants.Find(name)
            ?? throw NotFound($"User constant '{name}' was not found in tag table '{tableName}'.");
        var actualName = constant.Name;

        Capture(location, "UserConstant", actualName);
        PlcWriteExecutionScope.MarkPossible();
        constant.Delete();
        return Result(
            "delete_user_constant",
            project,
            location.Owner.PlcName,
            location.TableName,
            location.Owner.FolderPath,
            null,
            actualName
        );
    }

    private static TableLocation ResolveTable(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath
    )
    {
        RequireName(tableName, "TableName");
        var owner = ResolveGroup(project, plcName, folderPath);
        var table = owner.Group.TagTables.Find(tableName)
            ?? throw NotFound(
                $"Tag table '{tableName}' was not found in '{NormalizeFolderPath(folderPath)}'."
            );
        return new TableLocation(owner, table, table.Name);
    }

    private static GroupLocation ResolveGroup(
        ProjectBase project,
        string? plcName,
        string? folderPath
    )
    {
        var found = PlcSoftwareLocator.FindUnique(project, plcName);
        var resolved = TagTargetResolver.ResolveFolder(found.Software.TagTableGroup, folderPath);
        return new GroupLocation(
            found.DeviceName,
            found.Software.Name,
            resolved.Group,
            resolved.FolderPath
        );
    }

    internal static PlcTagTableGroup FindGroup(
        PlcTagTableGroup rootGroup,
        IReadOnlyList<string> folderPath
    )
    {
        PlcTagTableGroup group = rootGroup;
        foreach (var segment in folderPath)
        {
            group = group.Groups.Find(segment)
                ?? throw NotFound(
                    $"Tag table folder '/{string.Join("/", folderPath)}' was not found."
                );
        }
        return group;
    }

    private static void Capture(TableLocation location, string kind, string? name) =>
        Capture(location.Owner, kind, location.TableName, name);

    private static void Capture(GroupLocation owner, string kind, string tableName, string? name) =>
        Capture(owner.DeviceName, owner.PlcName, owner.FolderPath, kind, tableName, name);

    private static void Capture(
        string deviceName,
        string plcName,
        string folderPath,
        string kind,
        string tableName,
        string? name
    )
    {
        if (!PlcWriteExecutionScope.IsEnabled)
            return;
        PlcWriteExecutionScope.SetTarget(
            new PlcWriteExecutionTargetInfo
            {
                Kind = kind,
                DeviceName = deviceName,
                PlcName = plcName,
                FolderPath = folderPath,
                TableName = tableName,
                Name = name,
            }
        );
    }

    private static WorkerOperationException NotFound(string message) =>
        new(WorkerFailureCategories.TargetNotFound, message);

    private static string NormalizeFolderPath(string? folderPath) =>
        TagTargetResolver.NormalizeFolderPath(folderPath);

    private static void RequireName(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"{fieldName} is required.");
    }

    private static TagMutationResultInfo Result(
        string operation,
        ProjectBase project,
        string plcName,
        string tableName,
        string folderPath,
        string? tagName,
        string? userConstantName
    ) =>
        new()
        {
            Operation = operation,
            ProjectPath = WindowsPath.FullNameOf(project.Path),
            PlcName = plcName,
            TableName = tableName,
            FolderPath = folderPath,
            TagName = tagName,
            UserConstantName = userConstantName,
        };

    private sealed record GroupLocation(
        string DeviceName,
        string PlcName,
        PlcTagTableGroup Group,
        string FolderPath
    );

    private sealed record TableLocation(GroupLocation Owner, PlcTagTable Table, string TableName);
}
