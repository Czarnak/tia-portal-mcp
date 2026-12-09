using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiTags;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.OpennessWorker.Worker;
using static TiaMcpServer.OpennessWorker.Openness.Hmi.HmiWriteRun;

namespace TiaMcpServer.OpennessWorker.Openness.Hmi;

public static class HmiTagWriter
{
    public static HmiWriteOutcomeInfo Create(HmiSoftware software, HmiWriteRequestInfo write) =>
        HmiWriteRun.Create(
            write.TagName!,
            HmiWriteExecutionTargetInfo.Tag,
            () => software.Tags,
            tags => tags.Create(write.TagName!, write.TableName!),
            (tags, name) => tags.Find(name),
            tag => tag.Name,
            tag => tag.Delete(),
            (tag, outcome) => Apply(tag, write, outcome)
        );

    public static HmiWriteOutcomeInfo Update(HmiSoftware software, HmiWriteRequestInfo write)
    {
        var tag = HmiTagLookup.FindUnique(software, write.TagName!, describe: true);
        HmiWriteExecutionScope.RecordTarget(
            HmiWriteExecutionTargetInfo.Tag,
            () => tag.Name,
            write.NewName
        );
        var outcome = HmiWriteExecutionScope.StartOutcome(write.NewName ?? write.TagName!);
        try
        {
            if (write.NewName is not null)
            {
                Set(outcome, "Name", () => tag.Name = write.NewName);
                HmiWriteExecutionScope.ObserveResultingName(() => tag.Name);
            }
            Apply(tag, write, outcome);
            return outcome;
        }
        catch (Exception ex) when (ex is EngineeringException or WorkerOperationException)
        {
            throw Failure(ex, outcome);
        }
    }

    public static HmiWriteOutcomeInfo Delete(HmiSoftware software, HmiWriteRequestInfo write)
    {
        var tag = HmiTagLookup.FindUnique(software, write.TagName!, describe: true);
        HmiWriteExecutionScope.RecordTarget(
            HmiWriteExecutionTargetInfo.Tag,
            () => tag.Name,
            attemptedName: null
        );
        var outcome = HmiWriteExecutionScope.StartOutcome(write.TagName!);
        try
        {
            Set(outcome, "Delete", tag.Delete);
            return outcome;
        }
        catch (Exception ex) when (ex is EngineeringException or WorkerOperationException)
        {
            throw Failure(ex, outcome);
        }
    }

    private static void Apply(HmiTag tag, HmiWriteRequestInfo write, HmiWriteOutcomeInfo outcome)
    {
        if (write.Connection is not null)
            Set(outcome, "Connection", () => tag.Connection = write.Connection);
        if (write.PlcTag is not null)
            Set(outcome, "PlcTag", () => tag.PlcTag = write.PlcTag);
        if (write.DataType is not null)
            Set(outcome, "DataType", () => tag.DataType = write.DataType);
        if (write.AcquisitionCycle is not null)
            Set(outcome, "AcquisitionCycle", () => tag.AcquisitionCycle = write.AcquisitionCycle);
        if (write.Comment is not null)
            SetText(outcome, "Comment", () => tag.Comment, write.Comment);
        if (write.DisplayName is not null)
            SetText(outcome, "DisplayName", () => tag.DisplayName, write.DisplayName);
        outcome.FailedProperty = null;
    }
}
