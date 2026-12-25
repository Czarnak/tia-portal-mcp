using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OperationBatches;

namespace TiaMcpServer.Plc;

/// <summary>
/// Whitelists the dedicated PLC read and write operations and validates a batch before any worker
/// call. Pure and Siemens-free.
/// </summary>
public static class PlcOperationCatalog
{
    private sealed record Spec(
        IReadOnlyList<string> Required,
        IReadOnlyList<string> Optional,
        bool IsWrite
    );

    private static readonly IReadOnlyList<string> None = Array.Empty<string>();

    private static Spec Read(string[] required, string[] optional) =>
        new(required, optional, false);

    private static Spec Write(string[] required, string[] optional) =>
        new(required, optional, true);

    private static readonly IReadOnlyDictionary<string, Spec> Specs = new Dictionary<string, Spec>(
        StringComparer.Ordinal
    )
    {
        ["get_block_content"] = Read(new[] { "blockPath" }, new[] { "format", "withDependencies" }),
        ["get_type_content"] = Read(new[] { "typePath" }, new[] { "format", "withDependencies" }),
        ["list_tag_tables"] = Read(
            Array.Empty<string>(),
            new[] { "plcName", "tableName", "folderPath" }
        ),
        ["list_opcua_server_interfaces"] = Read(new[] { "exportDirectory" }, new[] { "plcName" }),

        // Public patch requests carry edits; normalized execution uses the full-replacement operation.
        ["update_block_logic"] = Write(
            new[] { "blockPath", "content", "expectedContentHash" },
            new[] { "format" }
        ),
        ["patch_block_logic"] = Write(
            new[] { "blockPath", "expectedContentHash", "edits" },
            new[] { "format" }
        ),
        ["update_type_content"] = Write(
            new[] { "typePath", "content", "expectedContentHash" },
            new[] { "format" }
        ),
        ["create_type"] = Write(new[] { "typePath", "content" }, new[] { "format" }),
        ["delete_type"] = Write(new[] { "typePath" }, Array.Empty<string>()),
        ["create_tag_table"] = Write(new[] { "tableName" }, new[] { "plcName", "folderPath" }),
        ["delete_tag_table"] = Write(new[] { "tableName" }, new[] { "plcName", "folderPath" }),
        ["create_tag"] = Write(
            new[] { "tableName", "name", "dataType" },
            new[] { "plcName", "folderPath", "logicalAddress" }
        ),
        ["update_tag"] = Write(
            new[] { "tableName", "name" },
            new[]
            {
                "plcName",
                "folderPath",
                "newName",
                "dataType",
                "logicalAddress",
                "externalAccessible",
                "externalVisible",
                "externalWritable",
            }
        ),
        ["delete_tag"] = Write(new[] { "tableName", "name" }, new[] { "plcName", "folderPath" }),
        ["create_user_constant"] = Write(
            new[] { "tableName", "name", "dataType", "value" },
            new[] { "plcName", "folderPath" }
        ),
        ["update_user_constant"] = Write(
            new[] { "tableName", "name" },
            new[] { "plcName", "folderPath", "dataType", "value" }
        ),
        ["delete_user_constant"] = Write(
            new[] { "tableName", "name" },
            new[] { "plcName", "folderPath" }
        ),
        ["create_block"] = Write(
            new[] { "blockPath", "blockType" },
            new[] { "language", "obEventClass" }
        ),
        ["delete_block"] = Write(new[] { "blockPath" }, Array.Empty<string>()),
        ["create_block_group"] = Write(new[] { "blockPath" }, Array.Empty<string>()),
        ["delete_block_group"] = Write(new[] { "blockPath" }, Array.Empty<string>()),
        ["create_type_group"] = Write(new[] { "typePath" }, Array.Empty<string>()),
        ["delete_type_group"] = Write(new[] { "typePath" }, Array.Empty<string>()),
    };

    /// <summary>Wire name, getter and "is a nonblank value required when listed as required" for every string field.</summary>
    private static readonly (string Name, Func<PlcOperationRequest, string?> Get)[] StringFields =
    {
        ("blockPath", op => op.BlockPath),
        ("typePath", op => op.TypePath),
        ("format", op => op.Format),
        ("plcName", op => op.PlcName),
        ("tableName", op => op.TableName),
        ("folderPath", op => op.FolderPath),
        ("content", op => op.Content),
        ("expectedContentHash", op => op.ExpectedContentHash),
        ("name", op => op.Name),
        ("newName", op => op.NewName),
        ("dataType", op => op.DataType),
        ("logicalAddress", op => op.LogicalAddress),
        ("value", op => op.Value),
        ("blockType", op => op.BlockType),
        ("language", op => op.Language),
        ("obEventClass", op => op.ObEventClass),
        ("exportDirectory", op => op.ExportDirectory),
    };

    private static readonly (string Name, Func<PlcOperationRequest, bool> IsSet)[] OperationFields =
        StringFields
            .Select(field =>
                (
                    field.Name,
                    IsSet: new Func<PlcOperationRequest, bool>(op => field.Get(op) is not null)
                )
            )
            .Concat(
                new (string, Func<PlcOperationRequest, bool>)[]
                {
                    ("withDependencies", op => op.WithDependencies is not null),
                    ("edits", op => op.Edits is not null),
                    ("externalAccessible", op => op.ExternalAccessible is not null),
                    ("externalVisible", op => op.ExternalVisible is not null),
                    ("externalWritable", op => op.ExternalWritable is not null),
                }
            )
            .ToArray();

    private static readonly IReadOnlySet<string> GroupPathOperations = new HashSet<string>(
        StringComparer.Ordinal
    )
    {
        "create_block",
        "create_block_group",
        "delete_block_group",
    };

    public static IReadOnlyList<string> ReadOperationNames { get; } =
        Specs.Where(entry => !entry.Value.IsWrite).Select(entry => entry.Key).ToArray();

    public static IReadOnlyList<string> WriteOperationNames { get; } =
        Specs.Where(entry => entry.Value.IsWrite).Select(entry => entry.Key).ToArray();

    /// <summary>Exposes write fields to catalog and field-forwarding tests so new fields cannot escape their coverage.</summary>
    public static bool TryGetWriteFields(
        string operation,
        out IReadOnlyList<string> required,
        out IReadOnlyList<string> optional
    )
    {
        if (Specs.TryGetValue(operation, out var spec) && spec.IsWrite)
        {
            required = spec.Required;
            optional = spec.Optional;
            return true;
        }

        required = optional = None;
        return false;
    }

    /// <summary>
    /// Call-level read validation: count, operationId envelope and a known read operation name.
    /// Item field errors are left to <see cref="ValidateReadItem"/> so one bad item fails alone.
    /// </summary>
    public static OperationValidation ValidateRead(
        IReadOnlyList<PlcOperationRequest>? operations
    ) => Validate(operations, write: false);

    /// <summary>
    /// Field validation for one read item that passed <see cref="ValidateRead"/>; returns the
    /// joined errors, or null when the item may run.
    /// </summary>
    public static string? ValidateReadItem(PlcOperationRequest operation)
    {
        var errors = new List<string>();
        if (ResolveSpec(operation, errors, write: false) is { } spec)
        {
            ValidateFields(operation, spec, errors, write: false);
        }

        return errors.Count == 0 ? null : string.Join("\n", errors);
    }

    public static OperationValidation ValidateWrite(
        IReadOnlyList<PlcOperationRequest>? operations
    ) => Validate(operations, write: true);

    public static IReadOnlyList<string> ValidateAccessMode(
        IReadOnlyList<PlcOperationRequest> operations,
        McpAccessMode mode
    )
    {
        var errors = new List<string>();
        foreach (var operation in operations)
        {
            if (operation is null || string.IsNullOrWhiteSpace(operation.Operation))
            {
                continue;
            }

            if (!OperationPolicyCatalog.IsAllowed(mode, operation.Operation))
            {
                errors.Add(
                    $"Operation '{operation.Operation}' (operationId '{operation.OperationId}') is not permitted in {McpAccessModeNames.ToName(mode)} mode."
                );
            }
        }

        return errors;
    }

    private static OperationValidation Validate(
        IReadOnlyList<PlcOperationRequest>? operations,
        bool write
    )
    {
        if (OperationBatchRules.CheckCount(operations?.Count ?? 0) is { } countError)
        {
            return OperationValidation.Invalid(WorkerFailureCategories.ValidationError, countError);
        }

        var errors = new List<string>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var envelopeValid = new List<PlcOperationRequest>();
        foreach (var operation in operations!)
        {
            if (OperationBatchRules.CheckItem(operation, seenIds) is { } itemError)
            {
                errors.Add(itemError);
                continue;
            }

            envelopeValid.Add(operation);
            // Reads check only the operation name here; ValidateReadItem fails bad fields per item.
            if (ResolveSpec(operation, errors, write) is { } spec && write)
            {
                ValidateFields(operation, spec, errors, write);
            }
        }

        if (write)
        {
            ValidateWriteCall(envelopeValid, errors);
        }

        return errors.Count == 0
            ? OperationValidation.Valid
            : OperationValidation.Invalid(
                WorkerFailureCategories.ValidationError,
                string.Join("\n", errors)
            );
    }

    private static Spec? ResolveSpec(PlcOperationRequest operation, List<string> errors, bool write)
    {
        if (string.IsNullOrWhiteSpace(operation.Operation))
        {
            errors.Add($"Operation name is required for operationId '{operation.OperationId}'.");
            return null;
        }

        if (!Specs.TryGetValue(operation.Operation, out var spec))
        {
            errors.Add(
                $"Unknown operation '{operation.Operation}' for operationId '{operation.OperationId}'. "
                    + $"Valid {(write ? "write" : "read")} operations: "
                    + $"{string.Join(", ", write ? WriteOperationNames : ReadOperationNames)}."
            );
            return null;
        }

        if (spec.IsWrite != write)
        {
            errors.Add(
                write
                    ? $"'{operation.Operation}' is a read operation; use plc_read."
                    : $"'{operation.Operation}' is a write operation; use plc_write."
            );
            return null;
        }

        return spec;
    }

    private static void ValidateFields(
        PlcOperationRequest operation,
        Spec spec,
        List<string> errors,
        bool write
    )
    {
        var prefix = $"Operation '{operation.Operation}' (operationId '{operation.OperationId}')";
        foreach (var (name, isSet) in OperationFields)
        {
            if (isSet(operation) && !spec.Required.Contains(name) && !spec.Optional.Contains(name))
            {
                var valid = spec.Optional.Count > 0 ? string.Join(", ", spec.Optional) : "(none)";
                errors.Add(
                    $"{prefix}: '{name}' is not valid for {operation.Operation}. Valid optional fields: {valid}."
                );
            }
        }

        var missing = spec.Required.Where(field => !IsPresent(operation, field)).ToArray();
        if (missing.Length > 0)
        {
            errors.Add($"{prefix} is missing required field(s): {string.Join(", ", missing)}.");
        }

        foreach (
            var (name, value) in new[]
            {
                ("plcName", operation.PlcName),
                ("tableName", operation.TableName),
                ("folderPath", operation.FolderPath),
            }
        )
        {
            if (value is not null && string.IsNullOrWhiteSpace(value))
            {
                errors.Add($"{prefix}: '{name}' must be nonblank when supplied.");
            }
        }

        var formatIsValid = true;
        if (operation.Format is not null)
        {
            try
            {
                _ = PlcFormatNames.Normalize(operation.Operation, operation.Format);
            }
            catch (ArgumentException exception)
            {
                formatIsValid = false;
                errors.Add($"{prefix}: {exception.Message}");
            }
        }

        ValidatePaths(operation, prefix, errors);

        if (
            operation.Operation == "list_opcua_server_interfaces"
            && operation.ExportDirectory is { } exportDirectory
        )
        {
            var check = TiaMcpServer.Contracts.Vci.VciPathPolicy.ValidateRoot(exportDirectory);
            if (!check.IsValid)
            {
                errors.Add(
                    $"{prefix}: exportDirectory '{exportDirectory}' is not valid ({check.Reason})."
                );
            }
        }

        if (write)
        {
            ValidateWriteItem(operation, prefix, formatIsValid, errors);
        }
    }

    private static void ValidatePaths(
        PlcOperationRequest operation,
        string prefix,
        List<string> errors
    )
    {
        if (
            GroupPathOperations.Contains(operation.Operation)
            && !string.IsNullOrWhiteSpace(operation.BlockPath)
        )
        {
            ValidateGroupPath(operation.BlockPath, prefix, errors);
        }
        else if (!string.IsNullOrWhiteSpace(operation.BlockPath))
        {
            try
            {
                _ = BlockAddress.Parse(operation.BlockPath);
            }
            catch (ArgumentException exception)
            {
                errors.Add($"{prefix}: {exception.Message}");
            }
        }

        if (!string.IsNullOrWhiteSpace(operation.TypePath))
        {
            try
            {
                var address = PlcTypeAddress.Parse(operation.TypePath);
                if (
                    operation.Operation is "create_type_group" or "delete_type_group"
                    && address.PlcName is null
                )
                {
                    errors.Add(
                        $"{prefix}: typePath '{operation.TypePath}' is a single name. Use 'PLC/Name' (the PLC root type group) "
                            + "or the deterministic 'PLC/Types/.../Name'."
                    );
                }
                else if (operation.Operation == "create_type" && !address.IsDeterministic)
                {
                    errors.Add(
                        $"{prefix}: create_type requires a deterministic typePath ('PLC/Types/.../TypeName' or 'PLC/Units/Unit/Types/.../TypeName')."
                    );
                }
            }
            catch (ArgumentException exception)
            {
                errors.Add($"{prefix}: {exception.Message}");
            }
        }
    }

    private static void ValidateWriteItem(
        PlcOperationRequest operation,
        string prefix,
        bool formatIsValid,
        List<string> errors
    )
    {
        if (operation.Operation == "create_block")
        {
            ValidateBlockCreation(operation, prefix, errors);
        }

        // Any escape, not just a decoded slash: write evidence and planned paths carry raw names.
        if (operation.TypePath is { } typePath && PlcTypeAddress.ContainsEscape(typePath))
        {
            errors.Add(
                $"{prefix}: typePath '{typePath}' uses a %2F or %25 escape, which is supported for reads only; plc_write cannot address such names yet."
            );
        }

        if (operation.Operation == "patch_block_logic" && operation.Edits is { } edits)
        {
            if (edits.Length == 0)
            {
                errors.Add($"{prefix}: edits must contain at least one text replacement.");
            }

            for (var index = 0; index < edits.Length; index++)
            {
                if (string.IsNullOrWhiteSpace(edits[index].OldText))
                {
                    errors.Add($"{prefix}: edits[{index}].oldText must be nonblank.");
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(operation.ExpectedContentHash) && formatIsValid)
        {
            ValidateHash(operation, prefix, errors);
        }
    }

    private static void ValidateBlockCreation(
        PlcOperationRequest operation,
        string prefix,
        List<string> errors
    )
    {
        var isOb = string.Equals(operation.BlockType, "OB", StringComparison.OrdinalIgnoreCase);
        if (operation.ObEventClass is not null)
        {
            if (!isOb)
            {
                errors.Add($"{prefix}: obEventClass applies only to blockType OB.");
            }
            else if (!ObEventClasses.TryGet(operation.ObEventClass, out _))
            {
                errors.Add(
                    $"{prefix}: obEventClass '{operation.ObEventClass}' is not valid. Valid values: {ObEventClasses.NamesForMessage()}."
                );
            }
        }

        // Shared with the worker, so dryRun refuses exactly the pairs apply refuses (#264).
        if (!string.IsNullOrWhiteSpace(operation.BlockType))
        {
            var (blockType, language) = BlockCreateRules.Normalize(
                operation.BlockType!,
                operation.Language
            );
            if (BlockCreateRules.Validate(blockType, language) is { } typeLanguageError)
            {
                errors.Add($"{prefix}: {typeLanguageError}");
            }
        }
    }

    private static void ValidateGroupPath(string blockPath, string prefix, List<string> errors)
    {
        try
        {
            if (BlockAddress.Parse(blockPath).PlcName is null)
            {
                errors.Add(
                    $"{prefix}: blockPath '{blockPath}' is a single name. Use 'PLC/Name' (the PLC root group) "
                        + "or the deterministic 'PLC/Blocks/.../Name'."
                );
            }
        }
        catch (ArgumentException exception)
        {
            errors.Add($"{prefix}: {exception.Message}");
        }
    }

    private static void ValidateHash(
        PlcOperationRequest operation,
        string prefix,
        List<string> errors
    )
    {
        var hash = operation.ExpectedContentHash!;
        if (!ContentHashRules.TryParse(hash, out var hashFormat, out _))
        {
            errors.Add(
                $"{prefix}: expectedContentHash '{hash}' is malformed. Expected '<format>:sha256:<64 lower-case hex>' "
                    + $"with format one of: {string.Join(", ", SourceFormatNames.Allowed)}."
            );
            return;
        }

        var writeFormat = PlcFormatNames.Normalize(operation.Operation, operation.Format);
        if (!string.Equals(hashFormat, writeFormat, StringComparison.Ordinal))
        {
            errors.Add(
                $"{prefix}: expectedContentHash was taken from the '{hashFormat}' format but the write uses the "
                    + $"'{writeFormat}' format. Read the object in the write format and use that hash."
            );
        }
    }

    private static void ValidateWriteCall(
        IReadOnlyList<PlcOperationRequest> operations,
        List<string> errors
    )
    {
        var createdBlocks = new HashSet<string>(StringComparer.Ordinal);
        foreach (var operation in operations)
        {
            if (operation is null || string.IsNullOrWhiteSpace(operation.BlockPath))
            {
                continue;
            }

            if (operation.Operation == "create_block")
            {
                createdBlocks.Add(BlockKey(operation.BlockPath));
            }
            else if (
                operation.Operation is "update_block_logic" or "patch_block_logic"
                && createdBlocks.Contains(BlockKey(operation.BlockPath))
            )
            {
                errors.Add(
                    $"Operation '{operation.Operation}' (operationId '{operation.OperationId}'): block '{operation.BlockPath}' "
                        + "is created earlier in this call, so no content hash can exist for it. Read it after the call."
                );
            }
        }

        ValidateTypeWriteCall(operations, errors);
    }

    private static void ValidateTypeWriteCall(
        IReadOnlyList<PlcOperationRequest> operations,
        List<string> errors
    )
    {
        var typeMutations = new List<PlcOperationRequest>();
        foreach (var operation in operations)
        {
            var typePath = operation.TypePath;
            if (string.IsNullOrWhiteSpace(typePath))
                continue;

            var prefix =
                $"Operation '{operation.Operation}' (operationId '{operation.OperationId}'): type '{typePath}'";
            bool SameType(PlcOperationRequest earlier) =>
                PlcTypeKey.SameType(earlier.TypePath!, typePath);

            switch (operation.Operation)
            {
                case "update_type_content":
                    if (
                        typeMutations.Exists(earlier =>
                            earlier.Operation == "create_type" && SameType(earlier)
                        )
                    )
                    {
                        errors.Add(
                            $"{prefix} is created earlier in this call, so no content hash can exist for it. Read it after the call."
                        );
                    }
                    break;
                case "create_type":
                case "delete_type":
                    if (typeMutations.FindLast(SameType)?.Operation == operation.Operation)
                    {
                        var action = operation.Operation == "create_type" ? "created" : "deleted";
                        errors.Add($"{prefix} is {action} earlier in this call.");
                    }
                    typeMutations.Add(operation);
                    break;
                case "delete_type_group":
                    typeMutations.RemoveAll(earlier =>
                        IsTypeInsideGroup(earlier.TypePath!, typePath)
                    );
                    break;
            }
        }
    }

    private static bool IsTypeInsideGroup(string typePath, string groupPath)
    {
        PlcTypeAddress type;
        PlcTypeAddress group;
        try
        {
            type = PlcTypeAddress.Parse(typePath);
            group = PlcTypeAddress.Parse(groupPath);
        }
        catch (ArgumentException)
        {
            // Field validation reports malformed paths.
            return false;
        }

        var names = StringComparer.OrdinalIgnoreCase;
        return type.IsDeterministic
            && names.Equals(type.PlcName, group.PlcName)
            && names.Equals(type.UnitName, group.UnitName)
            && type.FolderPath.Take(group.FolderPath.Count + 1)
                .SequenceEqual(group.FolderPath.Append(group.TypeName), names);
    }

    /// <summary>Spelling-independent identity of a block path ('PLC/Name' equals 'PLC/Blocks/Name').</summary>
    private static string BlockKey(string blockPath)
    {
        try
        {
            var address = BlockAddress.Parse(blockPath);
            return string.Join(
                    "/",
                    new[] { address.PlcName ?? string.Empty, address.UnitName ?? string.Empty }
                        .Concat(address.FolderPath)
                        .Append(address.BlockName)
                )
                .ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return blockPath.Trim().ToLowerInvariant();
        }
    }

    private static bool IsPresent(PlcOperationRequest operation, string field) =>
        field == "edits"
            ? operation.Edits is not null
            : StringFields.Any(entry =>
                entry.Name == field && !string.IsNullOrWhiteSpace(entry.Get(operation))
            );
}
