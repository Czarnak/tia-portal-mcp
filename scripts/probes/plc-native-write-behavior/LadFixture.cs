using System;
using System.Security;

internal static class LadFixture
{
    internal static string Build(string kind, string name)
    {
        if (kind != "FB" && kind != "FC")
            throw new ArgumentException("A LAD fixture must be an FB or FC.", nameof(kind));
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A fixture name is required.", nameof(name));

        var escapedName = SecurityElement.Escape(name);
        // Match BlockSourceGenerator's section order and empty LAD body. The Output
        // section is retained so a later XML import can add a ProbeAdded member.
        var sections = @"<Section Name=""Input"" /><Section Name=""Output""><Member Name=""ProbeOriginal"" Datatype=""Bool"" /></Section><Section Name=""InOut"" />"
            + (kind == "FB"
                ? @"<Section Name=""Static"" /><Section Name=""Temp"" /><Section Name=""Constant"" />"
                : @"<Section Name=""Temp"" /><Section Name=""Return""><Member Name=""Ret_Val"" Datatype=""Void"" /></Section>");

        return $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Document>
  <Engineering version=""V21"" />
  <SW.Blocks.{kind} ID=""0"">
    <AttributeList>
      <AutoNumber>true</AutoNumber>
      <HeaderAuthor></HeaderAuthor>
      <HeaderFamily></HeaderFamily>
      <HeaderName></HeaderName>
      <HeaderVersion>0.1</HeaderVersion>
      <Interface><Sections xmlns=""http://www.siemens.com/automation/Openness/SW/Interface/v5"">{sections}</Sections></Interface>
      <Name>{escapedName}</Name>
      <Namespace></Namespace>
      <ProgrammingLanguage>LAD</ProgrammingLanguage>
      <SetENOAutomatically>false</SetENOAutomatically>
    </AttributeList>
    <ObjectList>
      <MultilingualText ID=""1"" CompositionName=""Comment"" />
      <MultilingualText ID=""3"" CompositionName=""Title"" />
    </ObjectList>
  </SW.Blocks.{kind}>
</Document>";
    }
}
