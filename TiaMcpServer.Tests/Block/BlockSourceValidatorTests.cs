using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class BlockSourceValidatorTests
{
    [Fact]
    public void Validate_RejectsSclWithoutCompileUnit()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockSourceValidator.Validate("FB", "SCL", "<Document><SW.Blocks.FB /></Document>")
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Contains("must contain a compile unit", exception.Message);
    }

    [Theory]
    [InlineData("SCL", "STL")]
    [InlineData("SCL", "LAD")]
    [InlineData("SCL", "scl")]
    [InlineData("STL", "SCL")]
    [InlineData("GRAPH", "SCL")]
    public void Validate_RejectsCompileUnitInAnotherLanguage(
        string blockLanguage,
        string compileUnitLanguage
    )
    {
        var xml = FbWithCompileUnit(
            $"<NetworkSource /><ProgrammingLanguage>{compileUnitLanguage}</ProgrammingLanguage>"
        );

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockSourceValidator.Validate("FB", blockLanguage, xml)
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Equal(
            $"Generated FB {blockLanguage} source must contain a compile unit.",
            exception.Message
        );
    }

    [Fact]
    public void Validate_RejectsSclCompileUnitWithoutAttributeList()
    {
        const string xml =
            "<Document><SW.Blocks.FB><ObjectList><SW.Blocks.CompileUnit><UnrelatedContent />"
            + "</SW.Blocks.CompileUnit></ObjectList></SW.Blocks.FB></Document>";

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockSourceValidator.Validate("FB", "SCL", xml)
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Contains("must contain a compile unit", exception.Message);
    }

    [Fact]
    public void Validate_RejectsSclCompileUnitWithoutLanguage()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockSourceValidator.Validate("FB", "SCL", FbWithCompileUnit("<NetworkSource />"))
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Contains("must contain a compile unit", exception.Message);
    }

    [Fact]
    public void Validate_RejectsSclCompileUnitWithNestedStructuredText()
    {
        // The language is present, so only the raw-text rule can refuse this source.
        var xml = FbWithCompileUnit(
            "<NetworkSource><Wrapper><StructuredText>BEGIN END_FUNCTION</StructuredText></Wrapper>"
                + "</NetworkSource><ProgrammingLanguage>SCL</ProgrammingLanguage>"
        );

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockSourceValidator.Validate("FB", "SCL", xml)
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Contains("raw text inside a StructuredText element", exception.Message);
    }

    [Fact]
    public void Validate_RejectsMismatchedBlockType()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockSourceValidator.Validate("FB", "LAD", "<Document><SW.Blocks.FC /></Document>")
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
    }

    [Theory]
    [InlineData("FB", "UNKNOWN")]
    [InlineData("DB", "SCL")]
    public void Generate_RejectsUnsupportedTypeLanguagePair(string blockType, string language)
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockSourceGenerator.Generate("Task4Block", blockType, language, null, null)
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
    }

    [Theory]
    [InlineData("OB")]
    [InlineData("FC")]
    public void GraphIsRejectedOutsideFunctionBlocks(string blockType)
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockSourceValidator.ValidateTypeLanguage(blockType, "GRAPH")
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Equal("GRAPH is supported only for function blocks (FB).", exception.Message);
    }

    [Fact]
    public void Validation_requires_a_graph_compile_unit_for_a_graph_block()
    {
        // The pre-#260 shape: Portal refuses it with "The CompileUnit of a GRAPH block should not be empty."
        const string withoutCompileUnit =
            "<Document><SW.Blocks.FB><AttributeList><ProgrammingLanguage>GRAPH</ProgrammingLanguage>"
            + "</AttributeList></SW.Blocks.FB></Document>";

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockSourceValidator.Validate("FB", "GRAPH", withoutCompileUnit)
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Contains("must contain a compile unit", exception.Message);
    }

    [Fact]
    public void ValidateTypeLanguage_RejectsUnknownDatabaseLanguage()
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockSourceValidator.ValidateTypeLanguage("DB", "UNKNOWN")
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
    }

    [Fact]
    public void Validation_accepts_an_scl_compile_unit_with_an_empty_network_source()
    {
        var xml = BlockSourceGenerator.Generate(
            "MyBlock",
            "FB",
            "SCL",
            obEventClass: null,
            obNumber: null
        );

        BlockSourceValidator.Validate("FB", "SCL", xml);
    }

    [Fact]
    public void Validation_rejects_a_raw_text_node_inside_StructuredText()
    {
        const string xml =
            @"<?xml version=""1.0"" encoding=""utf-8""?>
<Document>
  <SW.Blocks.FB ID=""0"">
    <ObjectList>
      <SW.Blocks.CompileUnit ID=""1"">
        <AttributeList>
          <NetworkSource>
            <StructuredText xmlns=""http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v4"">// raw</StructuredText>
          </NetworkSource>
          <ProgrammingLanguage>SCL</ProgrammingLanguage>
        </AttributeList>
      </SW.Blocks.CompileUnit>
    </ObjectList>
  </SW.Blocks.FB>
</Document>";

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockSourceValidator.Validate("FB", "SCL", xml)
        );

        Assert.Contains("StructuredText", exception.Message);
    }

    private static string FbWithCompileUnit(string compileUnitAttributes) =>
        "<Document><SW.Blocks.FB><ObjectList><SW.Blocks.CompileUnit><AttributeList>"
        + compileUnitAttributes
        + "</AttributeList></SW.Blocks.CompileUnit></ObjectList></SW.Blocks.FB></Document>";
}
