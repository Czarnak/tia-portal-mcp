using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Xml.Linq;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;

// Issue #260 native probe: can V21 create a GRAPH FB natively (CreateFB) or by importing a real
// export, and does the generator's current GRAPH XML fail natively? Native outcome and fresh
// postconditions are recorded separately. Owned blocks are deleted; the project is never saved.
internal static class Program
{
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48";
    private const string Prefix = "ZZ_P260_";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    private static readonly List<object> Confirmations = new List<object>();

    static Program()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
        {
            var name = new AssemblyName(args.Name);
            if (!name.Name.StartsWith("Siemens.Engineering.", StringComparison.Ordinal)) return null;
            var path = Path.Combine(ApiPath, name.Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
    }

    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try { return Run(Options.Parse(args)); }
        catch (Exception error) { Emit("fatal", "error", Describe(error)); return 1; }
    }

    // Kept out of Main so the Siemens assemblies resolve after the resolver is installed.
    private static int Run(Options options)
    {
        Require(!Directory.Exists(options.Output) || !Directory.EnumerateFileSystemEntries(options.Output).Any(), "--output must be fresh or empty.");
        Directory.CreateDirectory(options.Output);

        // Never dispose the TiaPortalProcess: disposing it closes Portal.
        var process = TiaPortal.GetProcesses().SingleOrDefault(p => p.Id == options.Pid);
        Require(process != null, "No TIA Portal process with the given PID.");
        var portal = process.Attach();
        portal.Confirmation += OnConfirmation;

        var projects = portal.Projects.ToArray();
        Require(projects.Length == 1 && SamePath(projects[0].Path.FullName, options.Project), "Portal must hold exactly the approved project.");
        var project = projects[0];
        var plc = FindPlc(project, options.Plc);
        var group = FindGroup(plc.BlockGroup, options.Group);
        if (options.CleanupOnly)
        {
            DeleteOwned(plc);
            Emit("final", "remainingOwned", AllBlocks(plc.BlockGroup).Count(b => b.Name.StartsWith(Prefix, StringComparison.Ordinal)), "projectSaved", false);
            return 0;
        }
        Require(!AllBlocks(plc.BlockGroup).Any(b => b.Name.StartsWith(Prefix, StringComparison.Ordinal)), "Owned-prefix blocks already exist; run --cleanup-only first.");
        var importFiles = options.ImportDir == null ? new FileInfo[0] : new DirectoryInfo(options.ImportDir).GetFiles("*.xml").OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        foreach (var file in importFiles) XDocument.Load(file.FullName); // Fail before any mutation, never mid-run.

        var before = AllBlocks(plc.BlockGroup).Select(b => b.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        try
        {
        var plcs = Devices(project).SelectMany(d => Softwares(d.DeviceItems)).Distinct().ToArray();
        var graphBlocks = plcs.SelectMany(p => AllBlocks(p.BlockGroup).Where(b => SafeGet(() => b.ProgrammingLanguage.ToString()) as string == "GRAPH")
            .Select(b => p.Name + "/" + b.Name)).ToArray();
        Emit("ready", "projectPathSha256", Hash(project.Path.FullName.ToUpperInvariant()), "plc", plc.Name, "group", options.Group ?? "",
            "blockCountBefore", before.Length, "cases", options.Cases, "existingGraphBlocks", graphBlocks);

        var p1Export = new FileInfo(Path.Combine(options.Output, "P1-native-createfb-export.xml"));
        if (options.Cases.Contains("P1"))
            Case("P1", "CreateFB(name, true, 1, ProgrammingLanguage.GRAPH)", group, Prefix + "P1_CreateFB",
                name => group.Blocks.CreateFB(name, true, 1, ProgrammingLanguage.GRAPH), p1Export);

        if (options.Cases.Contains("P2"))
        {
            // Template: the P1 export if one landed, else a read-only export of an existing GRAPH FB.
            var template = p1Export.Exists ? p1Export : ExportTemplate(plcs, options.Template, options.Output);
            if (template == null) Emit("case-skipped", "caseId", "P2", "reason", "No P1 export and no --template GRAPH FB.");
            else
            {
                var renamed = XDocument.Load(template.FullName);
                renamed.Descendants("SW.Blocks.FB").Single().Element("AttributeList").Element("Name").Value = Prefix + "P2_ImportExport";
                var p2Source = Path.Combine(options.Output, "P2-import-source.xml");
                renamed.Save(p2Source);
                Case("P2", $"Blocks.Import(renamed export of {template.Name}, ImportOptions.None)", group, Prefix + "P2_ImportExport",
                    name => group.Blocks.Import(new FileInfo(p2Source), ImportOptions.None).Single(), new FileInfo(Path.Combine(options.Output, "P2-export.xml")));
            }
        }

        // P4: each prepared XML file is one case; the block name is overwritten with an owned name.
        foreach (var file in importFiles)
        {
            var id = "P4-" + Path.GetFileNameWithoutExtension(file.Name);
            var source = XDocument.Load(file.FullName);
            source.Descendants("SW.Blocks.FB").Single().Element("AttributeList").Element("Name").Value = Prefix + id.Replace('-', '_');
            var staged = Path.Combine(options.Output, id + "-import-source.xml");
            source.Save(staged);
            Emit("prepared-source", "caseId", id, "file", file.Name, "sha256", Hash(File.ReadAllText(staged)));
            Case(id, $"Blocks.Import({file.Name}, ImportOptions.None)", group, Prefix + id.Replace('-', '_'),
                name => group.Blocks.Import(new FileInfo(staged), ImportOptions.None).Single(), new FileInfo(Path.Combine(options.Output, id + "-export.xml")));
        }

        if (options.Cases.Contains("P3"))
        {
            var p3Source = Path.Combine(options.Output, "P3-generator-graph-fb.xml");
            File.WriteAllText(p3Source, CurrentGeneratorGraphFb(Prefix + "P3_Generator"), new UTF8Encoding(false));
            Case("P3", "Blocks.Import(current generator GRAPH FB XML, ImportOptions.None)", group, Prefix + "P3_Generator",
                name => group.Blocks.Import(new FileInfo(p3Source), ImportOptions.None).Single(), new FileInfo(Path.Combine(options.Output, "P3-export.xml")));
        }
        }
        finally { DeleteOwned(plc); }
        var after = AllBlocks(plc.BlockGroup).Select(b => b.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Emit("final", "inventoryRestored", before.SequenceEqual(after), "added", after.Except(before).ToArray(), "removed", before.Except(after).ToArray(),
            "confirmations", Confirmations, "projectSaved", false);
        portal.Confirmation -= OnConfirmation;
        return 0;
    }

    // Deletes only blocks carrying the probe's own prefix.
    private static void DeleteOwned(PlcSoftware plc)
    {
        foreach (var owned in AllBlocks(plc.BlockGroup).Where(b => b.Name.StartsWith(Prefix, StringComparison.Ordinal)).ToArray())
        {
            var ownedName = owned.Name;
            Emit("cleanup", "block", ownedName, "outcome", Attempt(() => { owned.Delete(); return "deleted"; }));
        }
    }

    private static void Case(string id, string nativeCall, PlcBlockGroup group, string name, Func<string, object> invoke, FileInfo export)
    {
        Require(group.Blocks.Find(name) == null, $"{id}: target name is already taken.");
        Emit("case-start", "caseId", id, "nativeCall", nativeCall, "blockName", name);
        var native = Attempt(() => { var returned = invoke(name); return new Dictionary<string, object> { ["returnedType"] = returned?.GetType().FullName }; });
        Emit("native-outcome", "caseId", id, "outcome", native);

        // Fresh lookup, independent of the native return or exception.
        var block = group.Blocks.Find(name);
        var state = block == null ? null : new Dictionary<string, object>
        {
            ["type"] = block.GetType().Name,
            ["programmingLanguage"] = SafeGet(() => block.ProgrammingLanguage.ToString()),
            ["number"] = SafeGet(() => (object)block.Number),
            ["isConsistent"] = SafeGet(() => (object)block.IsConsistent),
        };
        Emit("postcondition", "caseId", id, "exists", block != null, "state", state);
        if (block == null) return;

        Emit("export", "caseId", id, "file", export.Name, "outcome", Attempt(() => { block.Export(export, ExportOptions.None); return "exported"; }));
        // Diagnostic only: proves whether the landed skeleton compiles; never a fallback for the native result.
        Emit("diagnostic-compile", "caseId", id, "outcome", Attempt(() => Compile(block)));
        var compiled = new FileInfo(Path.Combine(export.DirectoryName, Path.GetFileNameWithoutExtension(export.Name) + "-after-compile.xml"));
        Emit("export-after-compile", "caseId", id, "file", compiled.Name, "isConsistent", SafeGet(() => (object)block.IsConsistent),
            "outcome", Attempt(() => { block.Export(compiled, ExportOptions.None); return "exported"; }));
    }

    // Read-only: exports an existing GRAPH FB ("PlcName/BlockName") as the P2 template.
    private static FileInfo ExportTemplate(IEnumerable<PlcSoftware> plcs, string template, string output)
    {
        if (template == null) return null;
        var slash = template.IndexOf('/');
        Require(slash > 0, "--template must be 'PlcName/BlockName'.");
        var source = plcs.SingleOrDefault(p => p.Name == template.Substring(0, slash));
        var block = source == null ? null : AllBlocks(source.BlockGroup).SingleOrDefault(b => b.Name == template.Substring(slash + 1));
        Require(block is FB && block.ProgrammingLanguage == ProgrammingLanguage.GRAPH, $"Template '{template}' is not an existing GRAPH FB.");
        var file = new FileInfo(Path.Combine(output, "P2-template-export.xml"));
        block.Export(file, ExportOptions.None);
        Emit("template-exported", "template", template, "file", file.Name, "sha256", Hash(File.ReadAllText(file.FullName)));
        return file;
    }

    private static object Compile(PlcBlock block)
    {
        var result = block.GetService<ICompilable>().Compile();
        return new Dictionary<string, object>
        {
            ["state"] = result.State.ToString(), ["errors"] = result.ErrorCount, ["warnings"] = result.WarningCount,
            ["messages"] = Messages(result.Messages).Take(40).ToArray(),
        };
    }

    private static IEnumerable<string> Messages(CompilerResultMessageComposition messages)
    {
        foreach (CompilerResultMessage message in messages)
        {
            if (!string.IsNullOrEmpty(message.Description)) yield return $"{message.State}: {message.Path} {message.Description}";
            foreach (var child in Messages(message.Messages)) yield return child;
        }
    }

    // Byte-for-byte the FB template that BlockSourceGenerator emits for language GRAPH (no compile unit).
    private static string CurrentGeneratorGraphFb(string blockName) => $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Document>
  <Engineering version=""V21"" />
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
      <ProgrammingLanguage>GRAPH</ProgrammingLanguage>
      <SetENOAutomatically>false</SetENOAutomatically>
    </AttributeList>
    <ObjectList>
      <MultilingualText ID=""1"" CompositionName=""Comment"" />
      <MultilingualText ID=""3"" CompositionName=""Title"" />
    </ObjectList>
  </SW.Blocks.FB>
</Document>";

    private static PlcSoftware FindPlc(Project project, string plcName)
    {
        var all = Devices(project).SelectMany(d => Softwares(d.DeviceItems)).Distinct().ToArray();
        var matches = plcName == null ? all : all.Where(p => p.Name == plcName).ToArray();
        Require(matches.Length == 1, $"Expected exactly one PLC software{(plcName == null ? "; pass --plc" : $" named '{plcName}'")}, found {matches.Length}: {string.Join(", ", all.Select(p => p.Name))}.");
        return matches[0];
    }

    private static PlcBlockGroup FindGroup(PlcBlockGroup root, string path)
    {
        var group = root;
        foreach (var segment in (path ?? "").Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            group = group.Groups.Find(segment);
            Require(group != null, $"Block group '{path}' does not exist; the probe never creates groups.");
        }
        return group;
    }

    private static IEnumerable<Device> Devices(Project project) =>
        project.Devices.Concat(project.DeviceGroups.SelectMany(Devices)).Concat(project.UngroupedDevicesGroup.Devices);

    private static IEnumerable<Device> Devices(DeviceUserGroup group) => group.Devices.Concat(group.Groups.SelectMany(Devices));

    private static IEnumerable<PlcSoftware> Softwares(DeviceItemComposition items)
    {
        foreach (DeviceItem item in items)
        {
            if (item.GetService<SoftwareContainer>()?.Software is PlcSoftware software) yield return software;
            foreach (var child in Softwares(item.DeviceItems)) yield return child;
        }
    }

    private static IEnumerable<PlcBlock> AllBlocks(PlcBlockGroup group) =>
        group.Blocks.Concat(group.Groups.SelectMany(AllBlocks));

    private static void OnConfirmation(object sender, ConfirmationEventArgs args)
    {
        // Refuse every confirmation: no case should need one, and a refusal must stay observable.
        var refusal = new[] { ConfirmationChoices.No, ConfirmationChoices.Cancel, ConfirmationChoices.Abort }.FirstOrDefault(c => args.Choices.HasFlag(c));
        lock (Confirmations) Confirmations.Add(new Dictionary<string, object> { ["caption"] = args.Caption, ["text"] = args.Text, ["choices"] = args.Choices.ToString(), ["refused"] = refusal.ToString() });
        if (refusal != 0) args.Result = (ConfirmationResult)Enum.Parse(typeof(ConfirmationResult), refusal.ToString());
    }

    private static object Attempt(Func<object> action)
    {
        try { return new Dictionary<string, object> { ["ok"] = true, ["value"] = action() }; }
        catch (Exception error) when (!(error is NonRecoverableException)) { return new Dictionary<string, object> { ["ok"] = false, ["error"] = Describe(error) }; }
    }

    private static object SafeGet(Func<object> read)
    {
        try { return read(); }
        catch (Exception error) when (!(error is NonRecoverableException)) { return "unreadable: " + error.GetType().Name; }
    }

    private static object Describe(Exception error) => error == null ? null : new Dictionary<string, object>
    {
        ["type"] = error.GetType().FullName, ["message"] = error.Message, ["inner"] = Describe(error.InnerException),
    };

    private static void Emit(string kind, params object[] pairs)
    {
        var record = new Dictionary<string, object> { ["event"] = kind, ["utc"] = DateTime.UtcNow.ToString("o") };
        for (var i = 0; i + 1 < pairs.Length; i += 2) record[(string)pairs[i]] = pairs[i + 1];
        Console.WriteLine(Json.Serialize(record));
    }

    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static string Hash(string text) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant(); }

    private sealed class Options
    {
        public int Pid; public bool CleanupOnly; public string Project, Plc, Group, Output, Template, ImportDir; public string[] Cases = { "P1", "P2", "P3" };

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (var i = 0; i < args.Length; i += 2)
            {
                Require(i + 1 < args.Length, $"Missing value for {args[i]}.");
                switch (args[i])
                {
                    case "--pid": o.Pid = int.Parse(args[i + 1]); break;
                    case "--project": o.Project = args[i + 1]; break;
                    case "--plc": o.Plc = args[i + 1]; break;
                    case "--group": o.Group = args[i + 1]; break;
                    case "--output": o.Output = args[i + 1]; break;
                    case "--template": o.Template = args[i + 1]; break;
                    case "--import-dir": o.ImportDir = args[i + 1]; break;
                    case "--cleanup-only": o.CleanupOnly = args[i + 1] == "true"; break;
                    case "--cases": o.Cases = args[i + 1].Split(','); break;
                    default: throw new ArgumentException($"Unknown option {args[i]}.");
                }
            }
            Require(o.Pid > 0 && File.Exists(o.Project) && !string.IsNullOrEmpty(o.Output), "Required: --pid, --project (existing .ap21), --output.");
            return o;
        }
    }
}
