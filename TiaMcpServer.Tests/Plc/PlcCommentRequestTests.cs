using System.Text.Json;
using TiaMcpServer.Plc;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

public class PlcCommentRequestTests
{
    private static PlcOperationRequest Read(string json) =>
        JsonSerializer.Deserialize<PlcOperationRequest>(json, JsonSerializerOptions.Web)!;

    private static PlcOperationRequest WithComment(string json) =>
        Read(
            $$"""
            {"operationId":"a","operation":"update_tag","tableName":"IO","name":"Start","comment":{{json}}}
            """
        );

    [Theory]
    [InlineData("create_tag")]
    [InlineData("update_tag")]
    [InlineData("create_user_constant")]
    [InlineData("update_user_constant")]
    public void CommentCanonicalizesCulturesAndPreservesText(string operation)
    {
        var item = WithComment(
            """[{"culture":"en-us","text":"  Start  "},{"culture":"pl-PL","text":""}]"""
        );
        item.Operation = operation;
        if (operation.StartsWith("create_", StringComparison.Ordinal))
            item.DataType = "Bool";
        if (operation == "create_user_constant")
            item.Value = "true";

        var result = PlcOperationCatalog.ValidateWrite([item]);
        Assert.True(result.IsValid, result.Error);
        var comment = JsonSerializer
            .SerializeToElement(item, JsonSerializerOptions.Web)
            .GetProperty("comment");
        Assert.Equal("en-US", comment[0].GetProperty("culture").GetString());
        Assert.Equal("  Start  ", comment[0].GetProperty("text").GetString());
        Assert.Equal("", comment[1].GetProperty("text").GetString());
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[null]")]
    [InlineData("""[{"culture":"","text":""}]""")]
    [InlineData("""[{"culture":"  ","text":"start"}]""")]
    [InlineData("""[{"text":"start"}]""")]
    [InlineData("""[{"culture":"en-US"}]""")]
    [InlineData("""[{"culture":"en-US","text":null}]""")]
    [InlineData("""[{"culture":"en-US","text":""},{"culture":"en-us","text":"Start"}]""")]
    public void InvalidCommentIsRejectedBeforeDispatch(string json)
    {
        var result = PlcOperationCatalog.ValidateWrite([WithComment(json)]);
        Assert.False(result.IsValid);
        Assert.Contains("comment", result.Error);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""[{"culture":"en-US","text":"","extra":"invalid"}]""")]
    public void MalformedCommentIsRejectedByStrictRequestShape(string json) =>
        Assert.Throws<JsonException>(() => WithComment(json));

    [Fact]
    public void OmittedCommentRemainsOmittedOnRoundTrip()
    {
        var item = Read(
            """{"operationId":"a","operation":"update_tag","tableName":"IO","name":"Start"}"""
        );
        var json = JsonSerializer.Serialize(item, JsonSerializerOptions.Web);
        Assert.DoesNotContain("\"comment\"", json);
        Assert.True(PlcOperationCatalog.ValidateWrite([Read(json)]).IsValid);
    }

    [Fact]
    public void CommentCannotBeSuppliedOnDeleteOrRead()
    {
        var item = WithComment("""[{"culture":"pl-PL","text":"Start"}]""");
        item.Operation = "delete_tag";
        Assert.Contains("comment", PlcOperationCatalog.ValidateWrite([item]).Error);
        item.Operation = "list_tag_tables";
        Assert.Contains("comment", PlcOperationCatalog.ValidateReadItem(item));
    }

    [Fact]
    public void IncludeCommentsIsExclusiveToListTagTablesEvenWhenFalse()
    {
        var item = Read(
            """{"operationId":"a","operation":"list_tag_tables","includeComments":false}"""
        );
        Assert.Null(PlcOperationCatalog.ValidateReadItem(item));
        item.Operation = "get_block_content";
        Assert.Contains("includeComments", PlcOperationCatalog.ValidateReadItem(item));
        item.Operation = "update_user_constant";
        Assert.Contains("includeComments", PlcOperationCatalog.ValidateWrite([item]).Error);
    }
}
