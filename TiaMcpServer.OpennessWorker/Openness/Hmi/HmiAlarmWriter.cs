using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiAlarm;
using Siemens.Engineering.HmiUnified.HmiAlarm.HmiAlarmCommon;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;
using static TiaMcpServer.OpennessWorker.Openness.Hmi.HmiWriteRun;

namespace TiaMcpServer.OpennessWorker.Openness.Hmi;

public static class HmiAlarmWriter
{
    public static HmiWriteOutcomeInfo Create(HmiSoftware software, HmiWriteRequestInfo write) =>
        write.AlarmKind switch
        {
            "discrete" => HmiWriteRun.Create(
                write.AlarmName!,
                HmiWriteExecutionTargetInfo.Alarm,
                () => software.DiscreteAlarms,
                alarms => alarms.Create(write.AlarmName!),
                (alarms, name) => alarms.Find(name),
                alarm => alarm.Name,
                alarm => alarm.Delete(),
                (alarm, outcome) => Apply(alarm, write, outcome),
                write.AlarmKind
            ),
            "analog" => HmiWriteRun.Create(
                write.AlarmName!,
                HmiWriteExecutionTargetInfo.Alarm,
                () => software.AnalogAlarms,
                alarms => alarms.Create(write.AlarmName!),
                (alarms, name) => alarms.Find(name),
                alarm => alarm.Name,
                alarm => alarm.Delete(),
                (alarm, outcome) => Apply(alarm, write, outcome),
                write.AlarmKind
            ),
            _ => throw InvalidKind(),
        };

    public static HmiWriteOutcomeInfo Update(HmiSoftware software, HmiWriteRequestInfo write)
    {
        var alarm = Find(software, write);
        HmiWriteExecutionScope.RecordTarget(
            HmiWriteExecutionTargetInfo.Alarm,
            () => Name(alarm),
            write.NewName,
            write.AlarmKind
        );
        var outcome = HmiWriteExecutionScope.StartOutcome(write.NewName ?? write.AlarmName!);
        try
        {
            if (write.NewName is not null)
            {
                if (alarm is HmiDiscreteAlarm discrete)
                    Set(outcome, "Name", () => discrete.Name = write.NewName);
                else
                    Set(outcome, "Name", () => ((HmiAnalogAlarm)alarm).Name = write.NewName);
                HmiWriteExecutionScope.ObserveResultingName(() => Name(alarm));
            }
            Apply(alarm, write, outcome);
            return outcome;
        }
        catch (Exception ex) when (ex is EngineeringException or WorkerOperationException)
        {
            throw Failure(ex, outcome);
        }
    }

    public static HmiWriteOutcomeInfo Delete(HmiSoftware software, HmiWriteRequestInfo write)
    {
        var alarm = Find(software, write);
        HmiWriteExecutionScope.RecordTarget(
            HmiWriteExecutionTargetInfo.Alarm,
            () => Name(alarm),
            attemptedName: null,
            write.AlarmKind
        );
        var outcome = HmiWriteExecutionScope.StartOutcome(write.AlarmName!);
        try
        {
            if (alarm is HmiDiscreteAlarm discrete)
                Set(outcome, "Delete", discrete.Delete);
            else
                Set(outcome, "Delete", ((HmiAnalogAlarm)alarm).Delete);
            return outcome;
        }
        catch (Exception ex) when (ex is EngineeringException or WorkerOperationException)
        {
            throw Failure(ex, outcome);
        }
    }

    private static string Name(AlarmBase alarm) =>
        alarm is HmiDiscreteAlarm discrete ? discrete.Name : ((HmiAnalogAlarm)alarm).Name;

    private static AlarmBase Find(HmiSoftware software, HmiWriteRequestInfo write)
    {
        var matches = write.AlarmKind switch
        {
            "discrete" => HmiReadLog
                .Guard(
                    () => software.DiscreteAlarms.ToList(),
                    "The discrete alarms",
                    describe: true
                )
                .Where(a =>
                    string.Equals(
                        HmiReadLog.Guard(() => a.Name, "An alarm name", describe: true),
                        write.AlarmName,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                .Cast<AlarmBase>()
                .ToList(),
            "analog" => HmiReadLog
                .Guard(() => software.AnalogAlarms.ToList(), "The analog alarms", describe: true)
                .Where(a =>
                    string.Equals(
                        HmiReadLog.Guard(() => a.Name, "An alarm name", describe: true),
                        write.AlarmName,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                .Cast<AlarmBase>()
                .ToList(),
            _ => throw InvalidKind(),
        };
        if (matches.Count == 0)
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"The {write.AlarmKind} alarm '{write.AlarmName}' was not found."
            );
        if (matches.Count > 1)
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetAmbiguous,
                $"Several {write.AlarmKind} alarms are named '{write.AlarmName}'."
            );
        return matches[0];
    }

    private static WorkerOperationException InvalidKind() =>
        new(WorkerFailureCategories.ValidationError, "Use discrete or analog for alarmKind.");

    private static void Apply(
        AlarmBase alarm,
        HmiWriteRequestInfo write,
        HmiWriteOutcomeInfo outcome
    )
    {
        if (write.TriggerTag is not null)
            Set(outcome, "RaisedStateTag", () => alarm.RaisedStateTag = write.TriggerTag);
        if (alarm is HmiDiscreteAlarm discrete)
        {
            if (write.BitNumber.HasValue)
                Set(
                    outcome,
                    "RaisedStateTagBitNumber",
                    () => discrete.RaisedStateTagBitNumber = checked((uint)write.BitNumber.Value)
                );
            if (write.TriggerMode is not null)
                Set(
                    outcome,
                    "TriggerMode",
                    () =>
                        discrete.TriggerMode = (HmiDiscreteAlarmTriggerMode)
                            Enum.Parse(typeof(HmiDiscreteAlarmTriggerMode), write.TriggerMode)
                );
        }
        else
        {
            var analog = (HmiAnalogAlarm)alarm;
            if (write.Condition is not null)
                Set(
                    outcome,
                    "Condition",
                    () =>
                        analog.Condition = (HmiAlarmCondition)
                            Enum.Parse(typeof(HmiAlarmCondition), write.Condition)
                );
            if (write.ConditionValueInt32.HasValue)
                Set(
                    outcome,
                    "ConditionValue",
                    () => analog.ConditionValue = write.ConditionValueInt32.Value
                );
            else if (write.ConditionValueDouble.HasValue)
                Set(
                    outcome,
                    "ConditionValue",
                    () => analog.ConditionValue = write.ConditionValueDouble.Value
                );
        }
        if (write.AlarmClass is not null)
            Set(outcome, "AlarmClass", () => alarm.AlarmClass = write.AlarmClass);
        if (write.Priority.HasValue)
            Set(outcome, "Priority", () => alarm.Priority = checked((byte)write.Priority.Value));
        if (write.EventText is not null)
            SetText(outcome, "EventText", () => alarm.EventText, write.EventText);
        if (write.InfoText is not null)
            SetText(outcome, "InfoText", () => alarm.InfoText, write.InfoText);
        outcome.FailedProperty = null;
    }
}
