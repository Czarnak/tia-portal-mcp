using System.Security;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

internal static class BlockSourceGenerator
{
    private const string EngineeringVersion = "V21";
    private const string GraphFbNameToken = "__BLOCK_NAME__";

    // A GRAPH FB needs a step, a transition and the full system interface, which Portal does not
    // rebuild on import. The template is a reduced real V21 export of a UI-created GRAPH FB; see
    // scripts/probes/plc-graph-create/README.md for how it was reduced and how to refresh it.
    private static readonly Lazy<string> GraphFbTemplate = new(LoadGraphFbTemplate);

    public static string Generate(
        string blockName,
        string blockType,
        string language,
        string? obEventClass,
        int? obNumber
    )
    {
        BlockSourceValidator.ValidateTypeLanguage(blockType, language);

        var escapedBlockName = SecurityElement.Escape(blockName) ?? string.Empty;
        return blockType switch
        {
            "FB" when language == "GRAPH" => GraphFbTemplate.Value.Replace(
                GraphFbNameToken,
                escapedBlockName
            ),
            "FB" => GenerateFbXml(escapedBlockName, language),
            "FC" => GenerateFcXml(escapedBlockName, language),
            "OB" => GenerateObXml(escapedBlockName, language, obEventClass, obNumber),
            "GLOBALDB" or "DB" => GenerateGlobalDbXml(escapedBlockName),
            _ => throw ValidationFailure($"Unsupported block type for XML generation: {blockType}"),
        };
    }

    private static string GenerateFbXml(string blockName, string language)
    {
        return $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Document>
  <Engineering version=""{EngineeringVersion}"" />
  <SW.Blocks.FB ID=""0"">
    <AttributeList>
      <AutoNumber>true</AutoNumber>
      <HeaderAuthor></HeaderAuthor>
      <HeaderFamily></HeaderFamily>
      <HeaderName></HeaderName>
      <HeaderVersion>0.1</HeaderVersion>
      <Interface><Sections xmlns=""http://www.siemens.com/automation/Openness/SW/Interface/v5""><Section Name=""Input"" /><Section Name=""Output"" /><Section Name=""InOut"" /><Section Name=""Static"" /><Section Name=""Temp"" /><Section Name=""Constant"" /></Sections></Interface>
      <Name>{blockName}</Name>
      <Namespace></Namespace>
      <ProgrammingLanguage>{language}</ProgrammingLanguage>{GenerateSetEno(language)}
    </AttributeList>
    <ObjectList>
      <MultilingualText ID=""1"" CompositionName=""Comment"" />{GenerateCompileUnit(language, compileUnitId: 2)}
      <MultilingualText ID=""3"" CompositionName=""Title"" />
    </ObjectList>
  </SW.Blocks.FB>
</Document>";
    }

    private static string GenerateFcXml(string blockName, string language)
    {
        return $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Document>
  <Engineering version=""{EngineeringVersion}"" />
  <SW.Blocks.FC ID=""0"">
    <AttributeList>
      <AutoNumber>true</AutoNumber>
      <HeaderAuthor></HeaderAuthor>
      <HeaderFamily></HeaderFamily>
      <HeaderName></HeaderName>
      <HeaderVersion>0.1</HeaderVersion>
      <Interface><Sections xmlns=""http://www.siemens.com/automation/Openness/SW/Interface/v5""><Section Name=""Input"" /><Section Name=""Output"" /><Section Name=""InOut"" /><Section Name=""Temp"" /><Section Name=""Return""><Member Name=""Ret_Val"" Datatype=""Void"" /></Section></Sections></Interface>
      <Name>{blockName}</Name>
      <Namespace></Namespace>
      <ProgrammingLanguage>{language}</ProgrammingLanguage>{GenerateSetEno(language)}
    </AttributeList>
    <ObjectList>
      <MultilingualText ID=""1"" CompositionName=""Comment"" />{GenerateCompileUnit(language, compileUnitId: 2)}
      <MultilingualText ID=""3"" CompositionName=""Title"" />
    </ObjectList>
  </SW.Blocks.FC>
</Document>";
    }

    private static string GenerateObXml(
        string blockName,
        string language,
        string? obEventClass,
        int? obNumber
    )
    {
        if (obEventClass is null || obNumber is null)
        {
            throw ValidationFailure("An OB requires an OB event class and a number.");
        }

        // LoadSections rejects an unknown class; the class names need no XML escaping.
        var sections = ObFixtureStore.LoadSections(obEventClass);
        return $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Document>
  <Engineering version=""{EngineeringVersion}"" />
  <SW.Blocks.OB ID=""0"">
    <AttributeList>
      <Interface>{sections}</Interface>
      <MemoryLayout>Optimized</MemoryLayout>
      <Name>{blockName}</Name>
      <Namespace></Namespace>
      <Number>{obNumber.Value}</Number>
      <ProgrammingLanguage>{language}</ProgrammingLanguage>
      <SecondaryType>{obEventClass}</SecondaryType>{GenerateSetEno(language)}
    </AttributeList>
    <ObjectList>
      <MultilingualText ID=""1"" CompositionName=""Comment"" />{GenerateCompileUnit(language, compileUnitId: 2)}
      <MultilingualText ID=""3"" CompositionName=""Title"" />
    </ObjectList>
  </SW.Blocks.OB>
</Document>";
    }

    private static string GenerateGlobalDbXml(string blockName)
    {
        // Portal supplies the layout; software-unit DBs reject a writable MemoryLayout.
        return $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Document>
  <Engineering version=""{EngineeringVersion}"" />
  <SW.Blocks.GlobalDB ID=""0"">
    <AttributeList>
      <AutoNumber>true</AutoNumber>
      <Interface><Sections xmlns=""http://www.siemens.com/automation/Openness/SW/Interface/v5""><Section Name=""Static"" /></Sections></Interface>
      <Name>{blockName}</Name>
      <Namespace></Namespace>
      <ProgrammingLanguage>DB</ProgrammingLanguage>
    </AttributeList>
    <ObjectList>
      <MultilingualText ID=""1"" CompositionName=""Comment"" />
      <MultilingualText ID=""2"" CompositionName=""Title"" />
    </ObjectList>
  </SW.Blocks.GlobalDB>
</Document>";
    }

    /// <summary>STL blocks carry no SetENOAutomatically attribute (issue #75).</summary>
    private static string GenerateSetEno(string language)
    {
        return language == "STL"
            ? string.Empty
            : @"
      <SetENOAutomatically>false</SetENOAutomatically>";
    }

    /// <summary>
    /// Emits a compile unit for languages that require one. The NetworkSource is empty and
    /// self-closing: real V21 exports contain that exact shape (five occur in a single LAD FB
    /// export), and it avoids hand-authoring a StructuredText token stream, which is what made
    /// the previous SCL template schema-invalid.
    /// </summary>
    private static string GenerateCompileUnit(string language, int compileUnitId)
    {
        if (language is not ("SCL" or "STL"))
        {
            return string.Empty;
        }

        return $@"
      <SW.Blocks.CompileUnit ID=""{compileUnitId}"" CompositionName=""CompileUnits"">
        <AttributeList>
          <NetworkSource />
          <ProgrammingLanguage>{language}</ProgrammingLanguage>
        </AttributeList>
      </SW.Blocks.CompileUnit>";
    }

    private static string LoadGraphFbTemplate()
    {
        using var stream = typeof(BlockSourceGenerator).Assembly.GetManifestResourceStream(
            "TiaMcpServer.BlockFixtures.GraphFb.xml"
        );
        if (stream is null)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.WorkerOperationFailed,
                "The GRAPH FB template is not embedded in the worker."
            );
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static WorkerOperationException ValidationFailure(string message)
    {
        return new WorkerOperationException(WorkerFailureCategories.ValidationError, message);
    }
}
