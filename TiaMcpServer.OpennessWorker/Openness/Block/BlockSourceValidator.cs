using System.Xml.Linq;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

internal static class BlockSourceValidator
{
    public static void Validate(string blockType, string language, string xml)
    {
        ValidateTypeLanguage(blockType, language);

        XDocument document;
        try
        {
            document = XDocument.Parse(xml, LoadOptions.None);
        }
        catch (Exception exception) when (exception is System.Xml.XmlException or ArgumentException)
        {
            throw ValidationFailure("Generated block source is not well-formed XML.");
        }

        var expectedBlockElement = blockType is "GLOBALDB" or "DB"
            ? "SW.Blocks.GlobalDB"
            : $"SW.Blocks.{blockType}";
        if (!document.Descendants(expectedBlockElement).Any())
        {
            throw ValidationFailure(
                $"Generated source does not contain a {expectedBlockElement} block."
            );
        }

        if (ContainsRawStructuredTextNode(document))
        {
            throw ValidationFailure(
                "Generated source places raw text inside a StructuredText element, which the "
                    + "Simatic ML schema forbids."
            );
        }

        if (language is "SCL" or "STL" or "GRAPH" && !HasCompileUnitFor(document, language))
        {
            throw ValidationFailure(
                $"Generated {blockType} {language} source must contain a compile unit."
            );
        }
    }

    internal static void ValidateTypeLanguage(string blockType, string language)
    {
        if (BlockCreateRules.Validate(blockType, language) is { } error)
        {
            throw ValidationFailure(error);
        }
    }

    private static bool HasCompileUnitFor(XDocument document, string language)
    {
        return document
            .Descendants("SW.Blocks.CompileUnit")
            .Select(compileUnit => compileUnit.Element("AttributeList"))
            .Where(attributeList => attributeList is not null)
            .Any(attributeList =>
                string.Equals(
                    attributeList!.Element("ProgrammingLanguage")?.Value,
                    language,
                    StringComparison.Ordinal
                )
            );
    }

    private static bool ContainsRawStructuredTextNode(XDocument document)
    {
        return document
            .Descendants()
            .Where(element => element.Name.LocalName == "StructuredText")
            .Any(element =>
                element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value))
            );
    }

    private static WorkerOperationException ValidationFailure(string message)
    {
        return new WorkerOperationException(WorkerFailureCategories.ValidationError, message);
    }
}
