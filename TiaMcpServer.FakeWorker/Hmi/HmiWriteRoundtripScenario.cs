using System.Text.Json;
using TiaMcpServer.Contracts.CrossReferences;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Worker;

namespace TiaMcpServer.FakeWorker.Hmi;

/// <summary>Stateful synthetic HMI writes and public read-back; no Siemens objects are loaded.</summary>
internal sealed class HmiWriteRoundtripScenario
{
    private const string Device = "Device";
    private const string Software = "H";
    internal const string DefaultTable = "Default tag table";
    private readonly List<string> _tables = ["Existing", DefaultTable];
    private readonly List<HmiTagRowInfo> _tags = [];
    private readonly List<HmiAlarmRowInfo> _alarms = [];

    private static bool Same(string? a, string? b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Ok(object value, HmiWriteExecutionInfo? execution = null) =>
        JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = true,
                Payload = WorkerJson.SerializePayload(value),
                HmiWriteExecution = execution,
            },
            WorkerJson.Envelope
        );

    /// <summary>Portal's duplicate-create rejections captured through the installed tool (V21, 2026-10-30: P1 table, P4 tag, P8/P9 alarms).</summary>
    internal const string NativeDuplicateTableMessage =
        "Error when calling method 'Create' of type 'Siemens.Engineering.HmiUnified.HmiTags.HmiTagTableComposition'.\r\n\r\n-The value must be unique.\r\n";
    internal const string NativeDuplicateTagMessage =
        "Error when calling method 'Create' of type 'Siemens.Engineering.HmiUnified.HmiTags.HmiTagComposition'.\r\n\r\n-The value must be unique.\r\n";
    internal const string NativeDuplicateDiscreteAlarmMessage =
        "Error when calling method 'Create' of type 'Siemens.Engineering.HmiUnified.HmiAlarm.HmiDiscreteAlarmComposition'.\r\n\r\n-The value must be unique.\r\n";
    internal const string NativeDuplicateAnalogAlarmMessage =
        "Error when calling method 'Create' of type 'Siemens.Engineering.HmiUnified.HmiAlarm.HmiAnalogAlarmComposition'.\r\n\r\n-The value must be unique.\r\n";

    /// <summary>Portal's DataType rejection on a PLC-bound tag captured through the installed tool (2026-10-30, P15-update).</summary>
    internal const string NativeBoundDataTypeMessage =
        "Error when calling method 'set_DataType' of type 'Siemens.Engineering.HmiUnified.HmiTags.HmiTag'.\r\n\r\n-Set is not allowed for disabled fields\r\n";

    private static string Rejected(
        string message,
        HmiWriteOutcomeInfo outcome,
        HmiWriteExecutionInfo execution
    ) =>
        JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = false,
                FailureCategory = "engineering_rejected",
                Error = "TIA Portal rejected the operation: " + message,
                HmiWriteOutcome = outcome,
                EngineeringError = new()
                {
                    Type = "EngineeringTargetInvocationException",
                    Message = message,
                },
                HmiWriteExecution = execution,
            },
            WorkerJson.Envelope
        );

    private string? Duplicate(
        string method,
        HmiWriteRequestInfo w,
        HmiWriteOutcomeInfo outcome,
        HmiWriteExecutionInfo execution
    )
    {
        var exists = method switch
        {
            "hmi_create_tag_table" => _tables.Any(t => Same(t, w.TableName)),
            "hmi_create_tag" => _tags.Any(t => Same(t.Name, w.TagName)),
            "hmi_create_alarm" => _alarms.Any(a =>
                Same(a.Name, w.AlarmName) && a.Kind == w.AlarmKind
            ),
            _ => false,
        };
        if (!exists)
            return null;
        outcome.FailedProperty = "Create";
        outcome.Cleanup = HmiCleanupStates.NotNeeded;
        return Rejected(
            method switch
            {
                "hmi_create_tag_table" => NativeDuplicateTableMessage,
                "hmi_create_tag" => NativeDuplicateTagMessage,
                _ => w.AlarmKind == "analog"
                    ? NativeDuplicateAnalogAlarmMessage
                    : NativeDuplicateDiscreteAlarmMessage,
            },
            outcome,
            execution
        );
    }

    private static string Failed(
        string category,
        string message,
        HmiWriteExecutionInfo? execution = null,
        HmiWriteOutcomeInfo? outcome = null,
        List<string>? warnings = null
    ) =>
        JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = false,
                FailureCategory = category,
                Error = message,
                HmiWriteExecution = execution,
                HmiWriteOutcome = outcome,
                Warnings = warnings,
            },
            WorkerJson.Envelope
        );

    private static string Missing(bool write = false) =>
        Failed(
            WorkerFailureCategories.TargetNotFound,
            "Synthetic object not found.",
            write ? new HmiWriteExecutionInfo { MutationState = HmiWriteExecutionInfo.None } : null
        );

    public string Handle(string line)
    {
        var r = JsonSerializer.Deserialize<WorkerRequest>(line, WorkerJson.Envelope)!;
        var q = r.HmiQuery;
        switch (r.Method)
        {
            case "read_hardware_config":
                return Ok(new HardwareConfigInfo());
            case "read_cross_references":
                return Ok(
                    new CrossReferenceReport
                    {
                        IsComplete = true,
                        OwnerQueryCount = 1,
                        SuccessfulOwnerQueryCount = 1,
                        Target = r.CrossReferenceSelector!,
                    }
                );
            case "hmi_list_hmi_devices":
                return Ok(
                    new HmiDeviceListInfo
                    {
                        Devices =
                        [
                            new()
                            {
                                SoftwareName = Software,
                                DeviceName = Device,
                                Kind = "unified",
                            },
                        ],
                    }
                );
            case "hmi_list_project_languages":
                return Ok(new HmiProjectLanguagesInfo { Languages = ["en-US", "pl-PL"] });
            case "hmi_list_tag_tables":
                return Ok(
                    new HmiTagTableTreeInfo
                    {
                        Tables = _tables
                            .Select(t => new HmiTagTableInfo
                            {
                                Name = t,
                                TagCount = _tags.Count(tag => Same(tag.Table, t)),
                            })
                            .ToList(),
                    }
                );
            case "hmi_list_tags":
                return Ok(
                    new HmiTagListInfo
                    {
                        Tags = _tags
                            .Where(t => q?.TableName is null || Same(t.Table, q.TableName))
                            .ToList(),
                        Page = new(
                            0,
                            2000,
                            _tags.Count(t => q?.TableName is null || Same(t.Table, q.TableName)),
                            null
                        ),
                    }
                );
            case "hmi_list_connections":
                return Ok(
                    new HmiConnectionListInfo { Connections = [new() { Name = "Connection" }] }
                );
            case "hmi_list_alarm_classes":
                return Ok(new HmiAlarmClassesInfo { AlarmClasses = [new() { Name = "Alarm" }] });
            case "hmi_list_alarms":
                return Ok(
                    new HmiAlarmListInfo
                    {
                        Alarms = _alarms.ToList(),
                        Page = new(0, 2000, _alarms.Count, null),
                    }
                );
            case "hmi_get_tag":
                return _tags.FirstOrDefault(t => Same(t.Name, q!.TagName)) is { } tag
                    ? Ok(new HmiTagDetailInfo { Tag = tag })
                    : Missing();
            case "hmi_get_alarm":
                return
                    _alarms.FirstOrDefault(a => Same(a.Name, q!.AlarmName) && a.Kind == q.AlarmKind)
                        is { } alarm
                    ? Ok(new HmiAlarmDetailInfo { Alarm = alarm })
                    : Missing();
            case "hmi_validate":
                return Ok(
                    new HmiValidationInfo
                    {
                        Page = new(0, 2000, 1, null),
                        Scanned = 1,
                        Clean = 1,
                    }
                );
        }
        if (
            r.HmiWrite is not { } w
            || w.HmiName is not null && !Same(w.HmiName, Software) && !Same(w.HmiName, Device)
        )
            return Missing(write: r.HmiWrite is not null);
        var (kind, name) = r.Method switch
        {
            "hmi_create_tag_table" or "hmi_update_tag_table" or "hmi_delete_tag_table" => (
                HmiWriteExecutionTargetInfo.TagTable,
                w.TableName
            ),
            "hmi_create_tag" or "hmi_update_tag" or "hmi_delete_tag" => (
                HmiWriteExecutionTargetInfo.Tag,
                w.TagName
            ),
            "hmi_create_alarm" or "hmi_update_alarm" or "hmi_delete_alarm" => (
                HmiWriteExecutionTargetInfo.Alarm,
                w.AlarmName
            ),
            _ => (null, null),
        };
        if (kind is null)
            return Missing(write: true);
        var creates = r.Method.StartsWith("hmi_create_", StringComparison.Ordinal);
        var table =
            kind == HmiWriteExecutionTargetInfo.TagTable || r.Method == "hmi_create_tag"
                ? _tables.Find(n => Same(n, w.TableName))
                : null;
        var tagRow =
            kind == HmiWriteExecutionTargetInfo.Tag ? _tags.Find(t => Same(t.Name, name)) : null;
        var alarmRow =
            kind == HmiWriteExecutionTargetInfo.Alarm
                ? _alarms.Find(a => Same(a.Name, name) && a.Kind == w.AlarmKind)
                : null;
        var original = creates ? null : table ?? tagRow?.Name ?? alarmRow?.Name;
        if (!creates && original is null)
            return Missing(write: true);

        var target = new HmiWriteExecutionTargetInfo
        {
            DeviceName = Device,
            SoftwareName = Software,
            Kind = kind,
            AlarmKind = w.AlarmKind,
            OriginalName = original,
            AttemptedName = creates ? name : w.NewName,
        };
        var execution = new HmiWriteExecutionInfo
        {
            MutationState = HmiWriteExecutionInfo.Possible,
            Target = target,
        };
        var outcome = new HmiWriteOutcomeInfo
        {
            ObjectName = w.NewName ?? w.TagName ?? w.AlarmName ?? w.TableName!,
        };
        if (Duplicate(r.Method, w, outcome, execution) is { } duplicate)
            return duplicate;
        switch (r.Method)
        {
            case "hmi_create_tag_table":
                _tables.Add(w.TableName!);
                target.ResultingName = w.TableName;
                outcome.AppliedProperties.Add("Create");
                break;
            case "hmi_update_tag_table":
                _tables[_tables.IndexOf(table!)] = w.NewName!;
                foreach (var tag in _tags.Where(t => Same(t.Table, table)))
                    tag.Table = w.NewName;
                target.ResultingName = w.NewName;
                outcome.AppliedProperties.Add("Name");
                break;
            case "hmi_delete_tag_table":
                foreach (var candidate in w.TagCandidates ?? [])
                {
                    if (
                        !Same(candidate.DeviceName, Device)
                        || !Same(candidate.SoftwareName, Software)
                    )
                        continue;
                    var matched = _tags.Find(t =>
                        Same(t.Table, table) && Same(t.Name, candidate.TagName)
                    );
                    if (
                        matched is not null
                        && !execution.AffectedTagNames.Contains(
                            matched.Name,
                            StringComparer.OrdinalIgnoreCase
                        )
                    )
                        execution.AffectedTagNames.Add(matched.Name);
                }
                if (Same(table, DefaultTable))
                {
                    outcome.FailedProperty = "Delete";
                    return Rejected(
                        "Synthetic Portal refuses to delete the default table.",
                        outcome,
                        execution
                    );
                }
                _tables.Remove(table!);
                _tags.RemoveAll(t => Same(t.Table, table));
                outcome.AppliedProperties.Add("Delete");
                break;
            case "hmi_create_tag":
            case "hmi_update_tag":
                if (creates && table is null)
                {
                    outcome.FailedProperty = "Create";
                    outcome.Cleanup = HmiCleanupStates.NotNeeded;
                    return Rejected(
                        "Synthetic Portal could not find the create target's table.",
                        outcome,
                        execution
                    );
                }
                var row = creates
                    ? new HmiTagRowInfo
                    {
                        Name = w.TagName!,
                        Table = table,
                        Connection = "<Internal tag>",
                    }
                    : tagRow!;
                if (creates)
                {
                    _tags.Add(row);
                    outcome.AppliedProperties.Add("Create");
                }
                if (creates)
                    target.ResultingName = row.Name;
                if (w.NewName is not null)
                {
                    foreach (
                        var alarm in _alarms.Where(a =>
                            a.TriggerTag is not null
                            && (
                                Same(a.TriggerTag, row.Name)
                                || a.TriggerTag.StartsWith(
                                    row.Name + ".",
                                    StringComparison.OrdinalIgnoreCase
                                )
                            )
                        )
                    )
                        alarm.TriggerTag = w.NewName + alarm.TriggerTag![row.Name.Length..];
                    row.Name = w.NewName;
                    outcome.AppliedProperties.Add("Name");
                    target.ResultingName = row.Name;
                }
                if (w.Connection is not null)
                {
                    row.Connection = w.Connection;
                    outcome.AppliedProperties.Add("Connection");
                }
                if (w.PlcTag == "MalformedOutcome")
                {
                    outcome.ObjectName = "";
                    outcome.CleanupMessage = "malformed evidence must not be echoed";
                    return Failed(
                        WorkerFailureCategories.WorkerOperationFailed,
                        "Synthetic setter failed after create.",
                        execution,
                        outcome,
                        [new string('x', 61000)]
                    );
                }
                if (w.PlcTag == "PortalLost")
                {
                    outcome.AppliedProperties.Clear();
                    outcome.AppliedProperties.Add("Create");
                    return Failed(
                        WorkerFailureCategories.PortalLost,
                        "Synthetic portal loss.",
                        execution,
                        outcome
                    );
                }
                if (w.PlcTag is "Missing" or "CleanupFails")
                {
                    outcome.FailedProperty = "PlcTag";
                    if (creates)
                    {
                        outcome.Cleanup = w.PlcTag == "Missing" ? "deleted" : "failed";
                        if (outcome.Cleanup == "deleted")
                            _tags.Remove(row);
                        else
                            outcome.CleanupMessage = "Synthetic cleanup identity changed.";
                    }
                    return Failed(
                        WorkerFailureCategories.WorkerOperationFailed,
                        "Synthetic PLC tag rejected.",
                        execution,
                        outcome
                    );
                }
                if (w.PlcTag is not null)
                {
                    row.PlcTag = w.PlcTag;
                    row.PlcName = "PLC";
                    row.DataType = "Bool";
                    outcome.AppliedProperties.Add("PlcTag");
                }
                if (w.DataType is not null && row.PlcTag is not null)
                {
                    outcome.FailedProperty = "DataType";
                    if (creates)
                    {
                        _tags.Remove(row);
                        outcome.Cleanup = HmiCleanupStates.Deleted;
                    }
                    return Rejected(NativeBoundDataTypeMessage, outcome, execution);
                }
                if (w.DataType is not null)
                {
                    row.DataType = w.DataType;
                    outcome.AppliedProperties.Add("DataType");
                }
                if (w.AcquisitionCycle is not null)
                {
                    row.AcquisitionCycle = w.AcquisitionCycle;
                    outcome.AppliedProperties.Add("AcquisitionCycle");
                }
                if (w.Comment is not null)
                {
                    var changedCulture = false;
                    foreach (var comment in w.Comment)
                    {
                        if (!Same(comment.Culture, "en-US") && !Same(comment.Culture, "pl-PL"))
                        {
                            outcome.FailedProperty = "Comment";
                            if (creates)
                            {
                                _tags.Remove(row);
                                outcome.Cleanup = HmiCleanupStates.Deleted;
                            }
                            if (!changedCulture && outcome.AppliedProperties.Count == 0)
                            {
                                execution.MutationState = HmiWriteExecutionInfo.None;
                                target.ResultingName = null;
                            }
                            return Failed(
                                WorkerFailureCategories.TargetNotFound,
                                "Synthetic comment culture was not found.",
                                execution,
                                outcome
                            );
                        }
                        row.Comment ??= [];
                        row.Comment.RemoveAll(t => Same(t.Culture, comment.Culture));
                        row.Comment.Add(comment);
                        changedCulture = true;
                    }
                    outcome.AppliedProperties.Add("Comment");
                }
                if (w.DisplayName is not null)
                {
                    row.DisplayName = w.DisplayName;
                    outcome.AppliedProperties.Add("DisplayName");
                }
                break;
            case "hmi_delete_tag":
                _tags.Remove(tagRow!);
                outcome.AppliedProperties.Add("Delete");
                break;
            case "hmi_create_alarm":
            case "hmi_update_alarm":
                alarmRow = creates
                    ? new HmiAlarmRowInfo { Name = w.AlarmName!, Kind = w.AlarmKind! }
                    : alarmRow!;
                if (creates)
                {
                    _alarms.Add(alarmRow);
                    outcome.AppliedProperties.Add("Create");
                }
                if (w.NewName is not null)
                {
                    alarmRow.Name = w.NewName;
                    outcome.AppliedProperties.Add("Name");
                }
                if (w.TriggerTag is not null)
                {
                    alarmRow.TriggerTag = w.TriggerTag;
                    outcome.AppliedProperties.Add("RaisedStateTag");
                }
                if (w.BitNumber is not null)
                {
                    alarmRow.TriggerBit = w.BitNumber;
                    outcome.AppliedProperties.Add("RaisedStateTagBitNumber");
                }
                if (w.TriggerMode is not null)
                {
                    alarmRow.TriggerMode = w.TriggerMode;
                    outcome.AppliedProperties.Add("TriggerMode");
                }
                if (w.Condition is not null)
                {
                    alarmRow.Condition = w.Condition;
                    outcome.AppliedProperties.Add("Condition");
                }
                if (w.ConditionValueInt32 is { } integer)
                {
                    alarmRow.ConditionValue = new(
                        "System.Int32",
                        JsonSerializer.SerializeToElement(integer)
                    );
                    outcome.AppliedProperties.Add("ConditionValue");
                }
                if (w.ConditionValueDouble is { } number)
                {
                    alarmRow.ConditionValue = new(
                        "System.Double",
                        JsonSerializer.SerializeToElement(number)
                    );
                    outcome.AppliedProperties.Add("ConditionValue");
                }
                if (w.AlarmClass is not null)
                {
                    alarmRow.AlarmClass = w.AlarmClass;
                    outcome.AppliedProperties.Add("AlarmClass");
                }
                if (w.Priority is not null)
                {
                    alarmRow.Priority = w.Priority;
                    outcome.AppliedProperties.Add("Priority");
                }
                if (w.EventText is not null)
                {
                    alarmRow.EventText = w.EventText;
                    outcome.AppliedProperties.Add("EventText");
                }
                if (w.InfoText is not null)
                {
                    alarmRow.InfoText = w.InfoText;
                    outcome.AppliedProperties.Add("InfoText");
                }
                if (creates || w.NewName is not null)
                    target.ResultingName = alarmRow.Name;
                break;
            case "hmi_delete_alarm":
                _alarms.Remove(alarmRow!);
                outcome.AppliedProperties.Add("Delete");
                break;
        }
        if (outcome.AppliedProperties.Count == 0)
        {
            execution.MutationState = HmiWriteExecutionInfo.None;
            target.ResultingName = null;
        }
        return Ok(outcome, execution);
    }
}
