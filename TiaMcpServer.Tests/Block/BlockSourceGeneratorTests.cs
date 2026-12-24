using System.Xml.Linq;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class BlockSourceGeneratorTests
{
    [Theory]
    [InlineData("FB", "Task4Block")]
    [InlineData("FC", "Task4Block")]
    [InlineData("OB", "Task4Block")]
    [InlineData("FB", "Tank <1> & \"A\"")]
    [InlineData("FC", "Tank <1> & \"A\"")]
    [InlineData("OB", "Tank <1> & \"A\"")]
    public void Generate_SclBlock_HasNameAndCompileUnitWithEmptyNetworkSource(
        string blockType,
        string blockName
    )
    {
        var xml = BlockSourceGenerator.Generate(
            blockName,
            blockType,
            "SCL",
            blockType == "OB" ? "ProgramCycle" : null,
            blockType == "OB" ? 1 : null
        );

        var document = XDocument.Parse(xml);
        var block = document.Descendants($"SW.Blocks.{blockType}").Single();
        var attributes = block.Element("AttributeList");
        var compileUnit = block.Descendants("SW.Blocks.CompileUnit").Single();
        var unitAttributes = compileUnit.Element("AttributeList");
        var source = unitAttributes?.Element("NetworkSource");

        Assert.Equal(blockName, attributes?.Element("Name")?.Value);
        Assert.Equal("SCL", attributes?.Element("ProgrammingLanguage")?.Value);
        Assert.Equal("SCL", unitAttributes?.Element("ProgrammingLanguage")?.Value);
        Assert.NotNull(source);
        Assert.True(source!.IsEmpty);
    }

    [Fact]
    public void Generate_FbStlBlock_HasEmptyNetworkSource()
    {
        var xml = BlockSourceGenerator.Generate("Task4Block", "FB", "STL", null, null);

        var document = XDocument.Parse(xml);
        var compileUnit = document.Descendants("SW.Blocks.CompileUnit").Single();
        var source = compileUnit.Element("AttributeList")?.Element("NetworkSource");

        Assert.NotNull(source);
        Assert.True(source!.IsEmpty);
    }

    [Fact]
    public void GlobalDb_source_declares_the_DB_programming_language()
    {
        var xml = BlockSourceGenerator.Generate(
            "MyDb",
            "GLOBALDB",
            "DB",
            obEventClass: null,
            obNumber: null
        );

        Assert.Contains("<ProgrammingLanguage>DB</ProgrammingLanguage>", xml);
    }

    [Theory]
    [InlineData("GLOBALDB")]
    [InlineData("DB")]
    public void GlobalDb_source_leaves_memory_layout_to_Portal_for_root_and_unit_imports(
        string blockType
    )
    {
        var xml = BlockSourceGenerator.Generate(
            "MyDb",
            blockType,
            "DB",
            obEventClass: null,
            obNumber: null
        );

        BlockSourceValidator.Validate(blockType, "DB", xml);
        var attributes = XDocument
            .Parse(xml)
            .Descendants("SW.Blocks.GlobalDB")
            .Single()
            .Element("AttributeList")!;
        Assert.Null(attributes.Element("MemoryLayout"));
        Assert.DoesNotContain("<Optimized>", xml);
    }

    [Fact]
    public void GlobalDb_source_omits_header_attributes()
    {
        var xml = BlockSourceGenerator.Generate(
            "MyDb",
            "GLOBALDB",
            "DB",
            obEventClass: null,
            obNumber: null
        );

        Assert.DoesNotContain("HeaderAuthor", xml);
        Assert.DoesNotContain("HeaderVersion", xml);
    }

    [Theory]
    [InlineData("SCL")]
    [InlineData("STL")]
    public void Generated_sources_never_emit_a_StructuredText_element(string language)
    {
        var xml = BlockSourceGenerator.Generate(
            "MyBlock",
            "FB",
            language,
            obEventClass: null,
            obNumber: null
        );

        Assert.DoesNotContain("StructuredText", xml);
        Assert.DoesNotContain("StructuredText/v3", xml);
    }

    // Literal on purpose: reading them through ObFixtureStore would repeat the production lookup.
    // Classes with the same start information (for example Status and Update) share a value.
    private static readonly Dictionary<string, string> ObInputMembers = new()
    {
        ["ProgramCycle"] = "Initial_Call:Bool Remanence:Bool",
        ["Startup"] = "LostRetentive:Bool LostRTC:Bool",
        ["TimeOfDay"] = "CaughtUp:Bool SecondTime:Bool",
        ["TimeDelayInterrupt"] = "Sign:Word",
        ["CyclicInterrupt"] = "Initial_Call:Bool Event_Count:Int",
        ["HardwareInterrupt"] =
            "LADDR:HW_IO USI:Word IChannel:USInt EventType:Byte PointAddr:DWord",
        ["Status"] = "LADDR:HW_IO Slot:UInt Specifier:Word",
        ["Update"] = "LADDR:HW_IO Slot:UInt Specifier:Word",
        ["Profile"] = "LADDR:HW_IO Slot:UInt Specifier:Word",
        ["TimeErrorInterrupt"] = "Fault_ID:Byte Csg_OBnr:OB_ANY Csg_Prio:UInt",
        ["DiagnosticErrorInterrupt"] = "IO_State:Word LADDR:HW_ANY Channel:UInt MultiError:Bool",
        ["PullOrPlugOfModules"] = "LADDR:HW_IO Event_Class:Byte Fault_ID:Byte",
        ["RackOrStationFailure"] = "LADDR:HW_DEVICE Event_Class:Byte Fault_ID:Byte",
        ["ProgrammingError"] =
            "BlockNr:UInt Reaction:USInt Fault_ID:Byte BlockType:USInt Area:USInt DBNr:DB_ANY "
            + "Csg_OBNr:OB_ANY Csg_Prio:USInt Width:USInt",
        ["IOAccessError"] =
            "BlockNr:UInt Reaction:USInt Fault_ID:Byte BlockType:USInt Area:USInt DBNr:DB_ANY "
            + "Csg_OBNr:OB_ANY Csg_Prio:USInt Width:USInt",
    };

    public static IEnumerable<object[]> ObClassesAndLanguages()
    {
        foreach (var cls in ObEventClasses.All)
        {
            foreach (var language in new[] { "LAD", "FBD", "SCL", "STL" })
            {
                yield return new object[] { cls.Name, language };
            }
        }
    }

    [Theory]
    [MemberData(nameof(ObClassesAndLanguages))]
    public void ObDocumentCarriesClassNumberAndClassInterface(string obEventClass, string language)
    {
        var xml = BlockSourceGenerator.Generate("MyOb", "OB", language, obEventClass, 200);

        BlockSourceValidator.Validate("OB", language, xml);
        var attributes = XDocument
            .Parse(xml)
            .Descendants("SW.Blocks.OB")
            .Single()
            .Element("AttributeList")!;
        Assert.Equal(obEventClass, attributes.Element("SecondaryType")?.Value);
        Assert.Equal("200", attributes.Element("Number")?.Value);
        Assert.Equal("Optimized", attributes.Element("MemoryLayout")?.Value);
        Assert.Equal(language, attributes.Element("ProgrammingLanguage")?.Value);
        Assert.Null(attributes.Element("AutoNumber"));
        Assert.DoesNotContain("<Comment", xml);

        var members = attributes
            .Element("Interface")!
            .Elements()
            .Single()
            .Elements()
            .Single(section => (string?)section.Attribute("Name") == "Input")
            .Elements()
            .ToArray();
        Assert.Equal(
            ObInputMembers[obEventClass],
            string.Join(
                " ",
                members.Select(m =>
                    $"{m.Attribute("Name")?.Value}:{m.Attribute("Datatype")?.Value}"
                )
            )
        );
        Assert.All(members, m => Assert.Equal("true", m.Attribute("Informative")?.Value));
    }

    [Theory]
    [InlineData("FB", null)]
    [InlineData("FC", null)]
    [InlineData("OB", "ProgramCycle")]
    public void StlOmitsSetEnoAutomatically(string blockType, string? obEventClass)
    {
        var xml = BlockSourceGenerator.Generate(
            "MyBlock",
            blockType,
            "STL",
            obEventClass,
            obEventClass is null ? null : 1
        );

        Assert.DoesNotContain("SetENOAutomatically", xml);
    }

    [Theory]
    [InlineData("FB", null, "LAD")]
    [InlineData("FB", null, "SCL")]
    [InlineData("FC", null, "LAD")]
    [InlineData("FC", null, "SCL")]
    [InlineData("OB", "ProgramCycle", "LAD")]
    [InlineData("OB", "ProgramCycle", "SCL")]
    public void NonStlKeepsSetEnoAutomaticallyFalse(
        string blockType,
        string? obEventClass,
        string language
    )
    {
        var xml = BlockSourceGenerator.Generate(
            "MyBlock",
            blockType,
            language,
            obEventClass,
            obEventClass is null ? null : 1
        );

        Assert.Contains("<SetENOAutomatically>false</SetENOAutomatically>", xml);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("ProgramCycle", null)]
    [InlineData(null, 1)]
    [InlineData("NoSuchClass", 1)]
    [InlineData("programcycle", 1)]
    public void ObWithoutNumberOrUnknownClassIsValidationError(string? obEventClass, int? obNumber)
    {
        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockSourceGenerator.Generate("MyOb", "OB", "SCL", obEventClass, obNumber)
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
    }

    private static readonly XNamespace GraphNamespace =
        "http://www.siemens.com/automation/Openness/SW/NetworkSource/Graph/v6";
    private static readonly XNamespace InterfaceNamespace =
        "http://www.siemens.com/automation/Openness/SW/Interface/v5";

    [Fact]
    public void GraphFb_is_portals_default_sequence_under_the_requested_name()
    {
        var xml = BlockSourceGenerator.Generate("Seq<&>1", "FB", "GRAPH", null, null);

        BlockSourceValidator.Validate("FB", "GRAPH", xml);
        var block = XDocument.Parse(xml).Descendants("SW.Blocks.FB").Single();
        var attributes = block.Element("AttributeList")!;
        Assert.Equal("Seq<&>1", attributes.Element("Name")?.Value);
        Assert.Equal("true", attributes.Element("AutoNumber")?.Value);
        Assert.Null(attributes.Element("Number"));
        Assert.Equal("GRAPH", attributes.Element("ProgrammingLanguage")?.Value);
        var sequence = block.Descendants(GraphNamespace + "Sequence").Single();
        var step = sequence.Descendants(GraphNamespace + "Step").Single();
        Assert.Equal("true", (string?)step.Attribute("Init"));
        Assert.NotNull(step.Element(GraphNamespace + "Supervisions"));
        Assert.Single(sequence.Descendants(GraphNamespace + "Transition"));
    }

    [Fact]
    public void GraphFb_carries_the_system_interface_with_its_access_flags()
    {
        // Portal does not rebuild it on import: an empty interface fails to compile (ACK_EF not declared).
        var xml = BlockSourceGenerator.Generate("Seq", "FB", "GRAPH", null, null);

        var members = XDocument.Parse(xml).Descendants(InterfaceNamespace + "Member").ToArray();
        var ackEf = members.Single(member => (string?)member.Attribute("Name") == "ACK_EF");
        Assert.Contains(ackEf.Descendants(InterfaceNamespace + "BooleanAttribute"), flag =>
            (string?)flag.Attribute("Name") == "ExternalAccessible"
            && (string?)flag.Attribute("SystemDefined") == "true"
        );
        Assert.Contains(members, member =>
            (string?)member.Attribute("Name") == "RT_DATA"
            && (string?)member.Attribute("Datatype") == "G7_RTDataPlus_V6"
        );
    }

    [Fact]
    public void GraphFb_template_carries_no_project_specific_content()
    {
        var xml = BlockSourceGenerator.Generate("Seq", "FB", "GRAPH", null, null);

        Assert.DoesNotContain("DocumentInfo", xml);
        Assert.DoesNotContain("MultiLanguageText", xml);
        Assert.DoesNotContain("<Culture>", xml);
        Assert.DoesNotContain("__BLOCK_NAME__", xml);
    }

    [Fact]
    public void Object_ids_increase_monotonically_in_document_order()
    {
        var xml = BlockSourceGenerator.Generate(
            "MyBlock",
            "FB",
            "SCL",
            obEventClass: null,
            obNumber: null
        );

        var ids = System.Text.RegularExpressions.Regex.Matches(xml, "ID=\"(\\d+)\"");
        var previous = -1;
        foreach (System.Text.RegularExpressions.Match match in ids)
        {
            var current = int.Parse(match.Groups[1].Value);
            Assert.True(current > previous, $"ID {current} follows {previous} in document order.");
            previous = current;
        }
    }
}
