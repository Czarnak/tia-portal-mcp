using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Plc;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

public class PlcCommentPreviewTests
{
    [Fact]
    public void RenameBeforeCommentIncludesTheOriginalNameInThePreviewRead()
    {
        var rename = Request("update_tag");
        rename.NewName = "Renamed";
        var update = Request("update_tag", new PlcComment("pl-PL", "Nowy"));
        update.Name = "Renamed";
        Assert.Null(PlcWritePlanner.CommentTargets([rename]));
        var targets = PlcWritePlanner.CommentTargets([rename, update]);
        Assert.Contains(new PlcCommentTarget(null, "Signals", "Input"), targets!);
        Assert.Contains(new PlcCommentTarget(null, "Signals", "Renamed"), targets!);
    }

    [Theory]
    [InlineData("tag")]
    [InlineData("user_constant")]
    public void CreateThenClearShowsTheProposedTextAsTheNextCurrentValue(string member)
    {
        var state = State();
        var create = Request($"create_{member}", new PlcComment("en-US", "Start"));
        create.DataType = "Bool";
        if (member == "user_constant")
            create.Value = "true";

        Assert.Contains(
            new PlcFieldChange("comment[en-US]", null, "Start"),
            state.Resolve(create).Effect!.Changes
        );
        state.Apply(create);

        var update = Request($"update_{member}", new PlcComment("en-US", ""));
        var effect = state.Resolve(update).Effect!;
        Assert.Equal(create.OperationId, state.LastTouchedBy(effect.Target));
        Assert.Equal(
            new PlcFieldChange("comment[en-US]", "Start", ""),
            Assert.Single(effect.Changes)
        );
    }

    [Theory]
    [InlineData("tag")]
    [InlineData("user_constant")]
    public void PreviewMergesOnlyNamedCulturesAndLeavesTheInventoryUntouched(string member)
    {
        PlcComment[] initial = [new("en-US", "Start"), new("pl-PL", "Przycisk")];
        var state = State(initial);
        var operation = $"update_{member}";
        var first = Request(operation, new PlcComment("pl-pl", " Włącz "));
        Assert.Equal(
            new PlcFieldChange("comment[pl-PL]", "Przycisk", " Włącz "),
            Assert.Single(state.Resolve(first).Effect!.Changes)
        );
        state.Apply(first);
        var unrelated = Request(operation);
        unrelated.DataType = "Int";
        state.Apply(unrelated);

        var second = Request(operation, new("pl-PL", ""), new("en-US", "Run"));
        Assert.Equal(
            new[]
            {
                new PlcFieldChange("comment[pl-PL]", " Włącz ", ""),
                new PlcFieldChange("comment[en-US]", "Start", "Run"),
            },
            state.Resolve(second).Effect!.Changes
        );
        Assert.Equal("Przycisk", initial[1].Text);
    }

    [Fact]
    public void MissingTranslationIsDistinctFromEmptyText()
    {
        var state = State([new("en-US", "")]);
        var update = Request("update_tag", new("en-US", "Start"), new("pl-PL", "Przycisk"));

        var resolution = state.Resolve(update);
        Assert.Empty(resolution.Guards);
        Assert.Equal(
            new[]
            {
                new PlcFieldChange("comment[en-US]", "", "Start"),
                new PlcFieldChange("comment[pl-PL]", null, "Przycisk"),
            },
            resolution.Effect!.Changes
        );
    }

    private static PlcOperationRequest Request(string operation, params PlcComment[] comments)
    {
        var request = new PlcOperationRequest
        {
            OperationId = operation,
            Operation = operation,
            TableName = "Signals",
            Name = operation.EndsWith("_tag", StringComparison.Ordinal) ? "Input" : "MaxSpeed",
        };
        if (comments.Length > 0)
            request.Comment = comments;
        return request;
    }

    private static PlcWorkingState State(PlcComment[]? initial = null)
    {
        var table = new TagTableInfo { Name = "Signals", FolderPath = "/" };
        if (initial is not null)
        {
            table.Tags.Add(new TagInfo { Name = "Input", Comment = initial });
            table.UserConstants.Add(new UserConstantInfo { Name = "MaxSpeed", Comment = initial });
        }
        return PlcWorkingState.Create(
            new PlcTagInventoryPlcInfo { PlcName = "PLC_1", Tables = [table] },
            inventoryComplete: true,
            tree: null
        );
    }
}
