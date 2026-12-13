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
using Siemens.Engineering.CrossReference;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.Library;
using Siemens.Engineering.Library.Types;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.SW.Types;
using Siemens.Engineering.SW.Units;

// Issue #271 native probe: how does V21 behave when PLC data types are created (source generation,
// XML import) and deleted, and what do cross-references report for a UDT? Native outcome and fresh
// postconditions are recorded separately. Owned objects carry the ZZ_P271_ prefix and are deleted in
// a finally; the project is never saved.
internal static class Program
{
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48";
    private const string Prefix = "ZZ_P271_";
    private const string GroupName = Prefix + "Grp";
    private const string LibraryFolderName = Prefix + "Lib";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    private static readonly List<object> Confirmations = new List<object>();
    private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

    private static Options options;
    private static TiaPortal portal;
    private static Project project;
    private static PlcSoftware plc;
    private static PlcUnit unit;
    private static int counter;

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
        Console.OutputEncoding = Utf8NoBom;
        try { return Run(Options.Parse(args)); }
        catch (Exception error) { Emit("fatal", "error", Describe(error)); return 1; }
    }

    // Kept out of Main so the Siemens assemblies resolve after the resolver is installed.
    private static int Run(Options parsed)
    {
        options = parsed;
        Require(!Directory.Exists(options.Output) || !Directory.EnumerateFileSystemEntries(options.Output).Any(), "--output must be fresh or empty.");
        Directory.CreateDirectory(options.Output);

        // Never dispose the TiaPortalProcess: disposing it closes Portal.
        var process = TiaPortal.GetProcesses().SingleOrDefault(p => p.Id == options.Pid);
        Require(process != null, "No TIA Portal process with the given PID.");
        portal = process.Attach();
        portal.Confirmation += OnConfirmation;

        var projects = portal.Projects.ToArray();
        Require(projects.Length == 1 && SamePath(projects[0].Path.FullName, options.Project), "Portal must hold exactly the approved project.");
        project = projects[0];

        if (options.Cases.Length == 1 && options.Cases[0] == "none")
        {
            Emit("inventory", "projectPathSha256", Hash(project.Path.FullName.ToUpperInvariant()), "plcs", Inventory());
            return 0;
        }

        plc = FindPlc(options.Plc);
        unit = options.Unit == null ? null : FindUnit(options.Unit);
        if (options.CleanupOnly)
        {
            Cleanup();
            Emit("final", "remainingOwned", OwnedSnapshot(), "projectSaved", false);
            return 0;
        }
        Require(OwnedSnapshot().Length == 0, "Owned-prefix objects already exist; run --cleanup-only true first.");

        var before = Snapshot();
        Emit("ready", "projectPathSha256", Hash(project.Path.FullName.ToUpperInvariant()), "plc", plc.Name, "unit", unit?.Name,
            "cases", options.Cases, "inventoryCount", before.Length);
        try
        {
            var group = Fixture("create owned type group", () => plc.TypeGroup.Groups.Create(GroupName));
            var seed = SeedXml();
            if (Has("P1")) RunCase("P1", () => P1(group, seed));
            if (Has("P2")) RunCase("P2", () => P2(group));
            if (Has("P3")) RunCase("P3", () => P3(group, seed));
            if (Has("P4")) RunCase("P4", () => P4(group, seed));
            if (Has("P5")) RunCase("P5", P5);
            if (Has("P6")) RunCase("P6", P6AndP8);
            if (Has("P7")) RunCase("P7", P7);
        }
        finally { Cleanup(); }

        var after = Snapshot();
        Emit("final", "inventoryRestored", before.SequenceEqual(after), "added", after.Except(before).ToArray(), "removed", before.Except(after).ToArray(),
            "confirmations", Confirmations, "projectSaved", false);
        portal.Confirmation -= OnConfirmation;
        return 0;
    }

    // ---- P1: where does a new type land? ----------------------------------------------------
    private static void P1(PlcTypeUserGroup group, XDocument seed)
    {
        CreateCase("P1-src-root", "GenerateBlocksFromSource(GenerateBlockOption.None) [PLC sources]", "P1_SrcRoot",
            n => GenerateSource(plc.ExternalSourceGroup, null, n, Udt(n, "P1")));
        CreateCase("P1-src-group", "GenerateBlocksFromSource(PlcTypeUserGroup, GenerateBlockOption.None)", "P1_SrcGroup",
            n => GenerateSource(plc.ExternalSourceGroup, group, n, Udt(n, "P1")));
        CreateCase("P1-xml-root", "Types root .Types.Import(file, ImportOptions.None)", "P1_XmlRoot",
            n => ImportXml(plc.TypeGroup, XmlVariant(seed, n, "P1")));
        CreateCase("P1-xml-group", "PlcTypeUserGroup.Types.Import(file, ImportOptions.None)", "P1_XmlGroup",
            n => ImportXml(group, XmlVariant(seed, n, "P1")));
        if (unit == null) { Emit("case-skipped", "caseId", "P1-unit", "reason", "No --unit given."); return; }
        CreateCase("P1-src-unit", "GenerateBlocksFromSource(GenerateBlockOption.None) [unit sources]", "P1_SrcUnit",
            n => GenerateSource(unit.ExternalSourceGroup, null, n, Udt(n, "P1")));
        CreateCase("P1-xml-unit", "unit Types root .Types.Import(file, ImportOptions.None)", "P1_XmlUnit",
            n => ImportXml(unit.TypeGroup, XmlVariant(seed, n, "P1")));
    }

    private static void CreateCase(string id, string nativeCall, string stem, Func<string, object> invoke)
    {
        var name = Prefix + stem;
        Case(id, nativeCall, new[] { name }, () => invoke(name));
    }

    // ---- P2: source generation of a name that already exists at the same path ----------------
    private static void P2(PlcTypeUserGroup group)
    {
        var root = Prefix + "P2_Root";
        Fixture("P2 existing at root", () => GenerateSource(plc.ExternalSourceGroup, null, root, Udt(root, "A")));
        Case("P2-src-root", "GenerateBlocksFromSource(GenerateBlockOption.None) over an existing root type", new[] { root },
            () => GenerateSource(plc.ExternalSourceGroup, null, root, Udt(root, "B")));

        var grouped = Prefix + "P2_Group";
        Fixture("P2 existing in group", () => GenerateSource(plc.ExternalSourceGroup, group, grouped, Udt(grouped, "A")));
        Case("P2-src-group", "GenerateBlocksFromSource(PlcTypeUserGroup, None) over an existing type in that group", new[] { grouped },
            () => GenerateSource(plc.ExternalSourceGroup, group, grouped, Udt(grouped, "B")));
    }

    // ---- P3: the same name exists in a different folder ---------------------------------------
    private static void P3(PlcTypeUserGroup group, XDocument seed)
    {
        CrossFolder("P3-src-group-to-root", "GenerateBlocksFromSource(None) while the name exists in a user group", "P3_SrcGroupToRoot", group,
            n => GenerateSource(plc.ExternalSourceGroup, null, n, Udt(n, "B")));
        CrossFolder("P3-src-root-to-group", "GenerateBlocksFromSource(PlcTypeUserGroup, None) while the name exists at the root", "P3_SrcRootToGroup", null,
            n => GenerateSource(plc.ExternalSourceGroup, group, n, Udt(n, "B")));
        CrossFolder("P3-xml-group-to-root", "Types root .Types.Import(None) while the name exists in a user group", "P3_XmlGroupToRoot", group,
            n => ImportXml(plc.TypeGroup, XmlVariant(seed, n, "B")));
        CrossFolder("P3-xml-root-to-group", "PlcTypeUserGroup.Types.Import(None) while the name exists at the root", "P3_XmlRootToGroup", null,
            n => ImportXml(group, XmlVariant(seed, n, "B")));
        if (unit == null) { Emit("case-skipped", "caseId", "P3-unit", "reason", "No --unit given."); return; }
        CrossFolder("P3-src-plc-to-unit", "unit GenerateBlocksFromSource(None) while the name exists at the PLC Types root", "P3_SrcPlcToUnit", null,
            n => GenerateSource(unit.ExternalSourceGroup, null, n, Udt(n, "B")));
        var unitName = Prefix + "P3_SrcUnitToPlc";
        Fixture("P3-src-unit-to-plc existing in unit", () => GenerateSource(unit.ExternalSourceGroup, null, unitName, Udt(unitName, "A")));
        Case("P3-src-unit-to-plc", "PLC GenerateBlocksFromSource(None) while the name exists in the unit", new[] { unitName },
            () => GenerateSource(plc.ExternalSourceGroup, null, unitName, Udt(unitName, "B")));
    }

    private static void CrossFolder(string id, string nativeCall, string stem, PlcTypeUserGroup existingGroup, Func<string, object> invoke)
    {
        var name = Prefix + stem;
        Fixture(id + " existing", () => GenerateSource(plc.ExternalSourceGroup, existingGroup, name, Udt(name, "A")));
        Case(id, nativeCall, new[] { name }, () => invoke(name));
    }

    // ---- P4: XML ImportOptions.None against an existing name at the same path -----------------
    private static void P4(PlcTypeUserGroup group, XDocument seed)
    {
        var root = Prefix + "P4_Root";
        Fixture("P4 existing at root", () => GenerateSource(plc.ExternalSourceGroup, null, root, Udt(root, "A")));
        var rootFile = XmlVariant(seed, root, "B");
        Case("P4-xml-root", "Types root .Types.Import(file, ImportOptions.None) over an existing root type", new[] { root },
            () => ImportXml(plc.TypeGroup, rootFile));

        var grouped = Prefix + "P4_Group";
        Fixture("P4 existing in group", () => GenerateSource(plc.ExternalSourceGroup, group, grouped, Udt(grouped, "A")));
        var groupFile = XmlVariant(seed, grouped, "B");
        Case("P4-xml-group", "PlcTypeUserGroup.Types.Import(file, ImportOptions.None) over an existing type in that group", new[] { grouped },
            () => ImportXml(group, groupFile));
    }

    // ---- P5: plain delete ----------------------------------------------------------------------
    private static void P5()
    {
        var name = Prefix + "P5_Plain";
        Fixture("P5 plain type", () => GenerateSource(plc.ExternalSourceGroup, null, name, Udt(name, "A")));
        var type = plc.TypeGroup.Types.Find(name);
        Require(type != null, "P5 fixture type is missing.");
        Case("P5-delete-plain", "PlcType.Delete() on an unused, unlinked type", new[] { name }, () => { type.Delete(); return "returned"; });
    }

    // ---- P6 + P8: delete a used type; cross-references before and after compile ---------------
    private static void P6AndP8()
    {
        var used = Prefix + "P6_Used";
        var nested = Prefix + "P6_Nested";
        var db = Prefix + "P6_DB";
        var fb = Prefix + "P6_FB";
        Fixture("P6 used type", () => GenerateSource(plc.ExternalSourceGroup, null, used, Udt(used, "A")));
        Fixture("P6 nested UDT user", () => GenerateSource(plc.ExternalSourceGroup, null, nested, Udt(nested, "A", $"      Inner : \"{used}\";\r\n")));
        Fixture("P6 global DB user", () => GenerateSource(plc.ExternalSourceGroup, null, db, GlobalDb(db, used), ".db"));
        Fixture("P6 FB interface user", () => GenerateSource(plc.ExternalSourceGroup, null, fb, FunctionBlock(fb, used), ".scl"));

        var type = plc.TypeGroup.Types.Find(used);
        Require(type != null, "P6 fixture type is missing.");
        Emit("users-state", "caseId", "P8-uncompiled", "users", UserState(nested, db, fb, false));
        Emit("cross-references", "caseId", "P8-uncompiled", "target", used, "result", Attempt(() => CrossReferences(type)));

        foreach (var name in new[] { used, nested })
            Emit("diagnostic-compile", "caseId", "P8", "object", name, "outcome", Attempt(() => Compile(plc.TypeGroup.Types.Find(name))));
        foreach (var name in new[] { db, fb })
            Emit("diagnostic-compile", "caseId", "P8", "object", name, "outcome", Attempt(() => Compile(plc.BlockGroup.Blocks.Find(name))));
        Emit("users-state", "caseId", "P8-compiled", "users", UserState(nested, db, fb));
        Emit("cross-references", "caseId", "P8-compiled", "target", used, "result", Attempt(() => CrossReferences(type)));

        Case("P6-delete-used", "PlcType.Delete() on a type used by a UDT member, a global DB member and an FB input", new[] { used, nested },
            () => { type.Delete(); return "returned"; });
        Emit("users-state", "caseId", "P6-after-delete", "users", UserState(nested, db, fb));
        Emit("diagnostic-compile", "caseId", "P6-after-delete", "object", nested, "outcome", Attempt(() => Compile(plc.TypeGroup.Types.Find(nested))));
        foreach (var name in new[] { db, fb })
            Emit("diagnostic-compile", "caseId", "P6-after-delete", "object", name, "outcome", Attempt(() => Compile(plc.BlockGroup.Blocks.Find(name))));
        Emit("users-state", "caseId", "P6-after-compile", "users", UserState(nested, db, fb));
    }

    private static object UserState(string nested, string db, string fb, bool readMembers = true)
    {
        var dbBlock = plc.BlockGroup.Blocks.Find(db);
        var fbBlock = plc.BlockGroup.Blocks.Find(fb);
        return new Dictionary<string, object>
        {
            [nested] = Locate(nested, readMembers),
            [db] = BlockState(dbBlock, readMembers),
            [fb] = BlockState(fbBlock, readMembers),
        };
    }

    private static object BlockState(PlcBlock block, bool readMembers) => block == null ? null : new Dictionary<string, object>
    {
        ["type"] = block.GetType().Name,
        ["isConsistent"] = SafeGet(() => (object)block.IsConsistent),
        ["members"] = readMembers ? SafeGet(() => Members(ExportFile(block, block.Name))) : "not read (would compile)",
    };

    // ---- P7: delete committed and in-work library-linked types --------------------------------
    private static void P7()
    {
        var folder = Fixture("create owned library folder", () => project.ProjectLibrary.TypeFolder.Folders.Create(LibraryFolderName));
        foreach (var state in new[] { "Committed", "InWork" })
        {
            var name = Prefix + "P7_" + state;
            Fixture($"P7 {state} type", () => GenerateSource(plc.ExternalSourceGroup, null, name, Udt(name, "A")));
            Fixture($"P7 {state} compile", () => Compile(plc.TypeGroup.Types.Find(name)));
            ConvertToLibraryType(folder, name);
            if (state == "Committed")
                Fixture("P7 release 0.0.1", () => { ReleaseInWork(folder.Types.Find(name)); return "released"; });
            Emit("library-state", "caseId", "P7-" + state, "phase", "before", "state", LibraryState(folder, name));
            var type = plc.TypeGroup.Types.Find(name);
            Require(type != null, $"P7 {state} instance is missing.");
            Case("P7-delete-" + state, $"PlcType.Delete() on a {state} library-linked type (no transaction, production parity)", new[] { name },
                () => { type.Delete(); return "returned"; });
            Emit("library-state", "caseId", "P7-" + state, "phase", "after", "state", LibraryState(folder, name));
        }
    }

    private static void ConvertToLibraryType(LibraryTypeUserFolder folder, string name)
    {
        var dir = new DirectoryInfo(Path.Combine(options.Output, "conversion-" + name));
        dir.Create();
        var original = plc.TypeGroup.Types.Find(name);
        original.Export(new FileInfo(Path.Combine(dir.FullName, name + ".xml")), ExportOptions.None);
        Fixture("convert to library type " + name, () =>
        {
            using (var access = portal.ExclusiveAccess("Convert owned native-probe type"))
            using (var transaction = access.Transaction(project, "Convert owned native-probe type"))
            {
                var current = plc.TypeGroup.Types.Find(name);
                Require(object.Equals(original, current), "Fixture identity changed before conversion.");
                current.Delete();
                var made = folder.Types.CreateFromDocuments(dir, name, plc.TypeGroup, LibraryImportOptions.None).CreatedType;
                Require(made != null && made.Name == name, "Conversion did not create the owned library type.");
                var linked = plc.TypeGroup.Types.Find(name)?.GetService<LibraryTypeInstanceInfo>()?.LibraryTypeVersion;
                Require(linked != null && linked.TypeObject.Guid == made.Guid, "Conversion did not link the owned instance.");
                Require(transaction.CanCommit, "Conversion transaction cannot commit.");
                transaction.CommitOnDispose();
                return "converted";
            }
        });
    }

    private static void ReleaseInWork(LibraryType type)
    {
        var version = type.Versions.Single(v => v.State == LibraryTypeVersionState.InWork);
        var committed = type.Versions.Where(v => v.State == LibraryTypeVersionState.Committed).Select(v => v.VersionNumber).ToArray();
        var number = committed.Length == 0 ? new Version(0, 0, 1) : new Version(0, 0, committed.Max(v => v.Build) + 1);
        version.Release(CreateOrReleaseDependenciesMode.DoNotAutomaticallyCreateOrReleaseDependencies, number, "native probe", "owned fixture");
    }

    private static object LibraryState(LibraryTypeUserFolder folder, string name)
    {
        var type = folder.Types.Find(name);
        if (type == null) return new Dictionary<string, object> { ["libraryTypeExists"] = false };
        return new Dictionary<string, object>
        {
            ["libraryTypeExists"] = true,
            ["versions"] = type.Versions.Select(v => (object)new Dictionary<string, object>
            {
                ["version"] = v.VersionNumber.ToString(),
                ["state"] = v.State.ToString(),
                ["instancesInPlc"] = SafeGet(() => (object)v.FindInstances(plc).Count),
            }).ToArray(),
        };
    }

    // ---- Native call helpers -------------------------------------------------------------------
    // Mirrors the worker's ExternalSourceScope: register under the scope's source group, generate,
    // always remove the node again.
    private static object GenerateSource(PlcExternalSourceSystemGroup sources, PlcTypeUserGroup group, string stem, string text, string extension = ".udt")
    {
        var dir = Path.Combine(options.Output, $"src-{++counter:D2}-{stem}");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, stem + extension);
        File.WriteAllBytes(file, Utf8NoBom.GetPreamble().Concat(Utf8NoBom.GetBytes(text)).ToArray());
        var source = sources.ExternalSources.CreateFromFile($"{Prefix}Src{counter:D2}", file);
        try
        {
            var generated = group != null
                ? source.GenerateBlocksFromSource(group, GenerateBlockOption.None)
                : source.GenerateBlocksFromSource(GenerateBlockOption.None);
            return Names(generated);
        }
        finally
        {
            var removal = Attempt(() => { source.Delete(); return "deleted"; });
            Emit("source-node-removal", "source", $"{Prefix}Src{counter:D2}", "outcome", removal);
        }
    }

    private static object ImportXml(PlcTypeGroup group, string file) =>
        Names(group.Types.Import(new FileInfo(file), ImportOptions.None).Cast<IEngineeringObject>());

    private static object Names(IEnumerable<IEngineeringObject> objects) => objects?.Select(o =>
        o is PlcType t ? "UDT:" + t.Name : o is PlcBlock b ? b.GetType().Name + ":" + b.Name : o?.GetType().Name).ToArray();

    private static XDocument SeedXml()
    {
        var name = Prefix + "Seed";
        Fixture("seed type for XML variants", () => GenerateSource(plc.ExternalSourceGroup, null, name, Udt(name, null)));
        var type = plc.TypeGroup.Types.Find(name);
        Require(type != null, "Seed type is missing.");
        var file = ExportFile(type, name);
        Fixture("delete seed type", () => { type.Delete(); return "deleted"; });
        return XDocument.Load(file);
    }

    private static string XmlVariant(XDocument seed, string name, string marker)
    {
        var doc = new XDocument(seed);
        var type = doc.Descendants().Single(e => e.Name.LocalName == "SW.Types.PlcStruct");
        type.Element("AttributeList").Element("Name").Value = name;
        var original = doc.Descendants().Single(e => e.Name.LocalName == "Member" && (string)e.Attribute("Name") == "ProbeOriginal");
        var clone = new XElement(original);
        clone.SetAttributeValue("Name", "Marker_" + marker);
        clone.SetAttributeValue("Datatype", "Int");
        original.AddAfterSelf(clone);
        var file = Path.Combine(options.Output, $"xml-{++counter:D2}-{name}.xml");
        doc.Save(file);
        return file;
    }

    private static string Udt(string name, string marker, string extra = "") =>
        $"TYPE \"{name}\"\r\nVERSION : 0.1\r\n   STRUCT\r\n      ProbeOriginal : Bool;\r\n"
        + (marker == null ? "" : $"      Marker_{marker} : Int;\r\n") + extra + "   END_STRUCT;\r\n\r\nEND_TYPE\r\n";

    private static string GlobalDb(string name, string type) =>
        $"DATA_BLOCK \"{name}\"\r\n{{ S7_Optimized_Access := 'TRUE' }}\r\nVERSION : 0.1\r\nNON_RETAIN\r\n   STRUCT\r\n      Value : \"{type}\";\r\n   END_STRUCT;\r\n\r\nBEGIN\r\n\r\nEND_DATA_BLOCK\r\n";

    private static string FunctionBlock(string name, string type) =>
        $"FUNCTION_BLOCK \"{name}\"\r\n{{ S7_Optimized_Access := 'TRUE' }}\r\nVERSION : 0.1\r\n   VAR_INPUT\r\n      Arg : \"{type}\";\r\n   END_VAR\r\n\r\nBEGIN\r\n\r\nEND_FUNCTION_BLOCK\r\n";

    // ---- Observation -----------------------------------------------------------------------------
    private static void Case(string id, string nativeCall, string[] watch, Func<object> invoke)
    {
        Emit("case-start", "caseId", id, "nativeCall", nativeCall, "before", watch.ToDictionary(n => n, Locate));
        var native = Attempt(invoke);
        Emit("native-outcome", "caseId", id, "outcome", native);
        // Fresh lookup, independent of the native return or exception.
        Emit("postcondition", "caseId", id, "after", watch.ToDictionary(n => n, Locate), "strayOwnedSources", OwnedSources().Select(s => s.Name).ToArray());
    }

    // Every type of this name in the PLC and the optional unit, with its folder, members and link.
    // Inconsistent types cannot be exported, so reading members compiles first unless observe is false.
    private static object Locate(string name) => Locate(name, true);

    private static object Locate(string name, bool readMembers) => AllTypes().Where(x => x.Type.Name == name).Select(x => (object)new Dictionary<string, object>
    {
        ["path"] = x.Path,
        ["isConsistent"] = SafeGet(() => (object)x.Type.IsConsistent),
        ["members"] = readMembers ? SafeGet(() => Members(ExportFile(x.Type, x.Type.Name))) : "not read (would compile)",
        ["library"] = SafeGet(() =>
        {
            var version = x.Type.GetService<LibraryTypeInstanceInfo>()?.LibraryTypeVersion;
            return version == null ? null : (object)(version.VersionNumber + " " + version.State);
        }),
    }).ToArray();

    private static string ExportFile(IEngineeringServiceProvider obj, string name)
    {
        var file = new FileInfo(Path.Combine(options.Output, "exports", $"{++counter:D3}-{name}.xml"));
        file.Directory.Create();
        var consistent = obj is PlcType t ? t.IsConsistent : ((PlcBlock)obj).IsConsistent;
        if (!consistent) Emit("compile-for-export", "object", name, "outcome", Attempt(() => Compile(obj)));
        if (obj is PlcType type) type.Export(file, ExportOptions.None);
        else ((PlcBlock)obj).Export(file, ExportOptions.None);
        return file.FullName;
    }

    private static object Members(string file) => XDocument.Load(file).Descendants()
        .Where(e => e.Name.LocalName == "Member" && e.Parent?.Name.LocalName == "Section")
        .Select(e => (string)e.Attribute("Name") + ":" + (string)e.Attribute("Datatype")).ToArray();

    private static object CrossReferences(IEngineeringServiceProvider owner)
    {
        var service = owner.GetService<CrossReferenceService>();
        if (service == null) return "service unavailable";
        var result = service.GetCrossReferences(CrossReferenceFilter.AllObjects);
        return result.Sources.Cast<SourceObject>().Select(SourceInfo).ToArray();
    }

    private static object SourceInfo(SourceObject s) => new Dictionary<string, object>
    {
        ["name"] = SafeGet(() => s.Name), ["typeName"] = SafeGet(() => s.TypeName), ["path"] = SafeGet(() => s.Path),
        ["references"] = SafeGet(() => s.References.Cast<ReferenceObject>().Select(r => (object)new Dictionary<string, object>
        {
            ["name"] = SafeGet(() => r.Name), ["typeName"] = SafeGet(() => r.TypeName), ["path"] = SafeGet(() => r.Path),
            ["locations"] = SafeGet(() => r.Locations.Cast<Location>().Select(l => (object)new Dictionary<string, object>
            {
                ["name"] = SafeGet(() => l.Name), ["typeName"] = SafeGet(() => l.TypeName), ["access"] = SafeGet(() => l.Access.ToString()),
                ["referenceType"] = SafeGet(() => l.ReferenceType.ToString()), ["referenceLocation"] = SafeGet(() => l.ReferenceLocation),
                ["referencedAsName"] = SafeGet(() => l.ReferencedAsName),
            }).ToArray()),
        }).ToArray()),
        ["children"] = SafeGet(() => s.Children.Cast<SourceObject>().Select(SourceInfo).ToArray()),
    };

    private static object Compile(IEngineeringServiceProvider obj)
    {
        Require(obj != null, "Compile target is missing.");
        var result = obj.GetService<ICompilable>().Compile();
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

    // ---- Cleanup: owned objects only --------------------------------------------------------------
    private static void Cleanup()
    {
        foreach (var source in OwnedSources().ToArray())
            Emit("cleanup", "source", source.Name, "outcome", Attempt(() => { source.Delete(); return "deleted"; }));

        var folder = project.ProjectLibrary.TypeFolder.Folders.Find(LibraryFolderName);
        // An in-work instance may refuse deletion; releasing it first makes the instance deletable.
        if (folder != null)
            foreach (var type in folder.Types.ToArray())
                if (type.Versions.Any(v => v.State == LibraryTypeVersionState.InWork && SafeCount(v) > 0))
                    Emit("cleanup", "release", type.Name, "outcome", Attempt(() => { ReleaseInWork(type); return "released"; }));

        foreach (var block in OwnedBlocks().ToArray())
        {
            var name = block.Name;
            Emit("cleanup", "block", name, "outcome", Attempt(() => { block.Delete(); return "deleted"; }));
        }
        for (var pass = 0; pass < 4; pass++)
        {
            var left = AllTypes().Where(x => x.Type.Name.StartsWith(Prefix, StringComparison.Ordinal)).ToArray();
            if (left.Length == 0) break;
            foreach (var x in left)
                Emit("cleanup", "type", x.Path, "outcome", Attempt(() => { x.Type.Delete(); return "deleted"; }));
        }

        if (folder != null)
        {
            foreach (var type in folder.Types.ToArray())
            {
                var name = type.Name;
                Emit("cleanup", "libraryType", name, "outcome", Attempt(() =>
                {
                    using (var access = portal.ExclusiveAccess("Delete owned native-probe library type"))
                    using (var transaction = access.Transaction(project, "Delete owned native-probe library type"))
                    {
                        type.Delete();
                        Require(transaction.CanCommit, "Cleanup transaction cannot commit.");
                        transaction.CommitOnDispose();
                        return "deleted";
                    }
                }));
            }
            Emit("cleanup", "libraryFolder", LibraryFolderName, "outcome", Attempt(() =>
            {
                using (var access = portal.ExclusiveAccess("Delete owned native-probe library folder"))
                using (var transaction = access.Transaction(project, "Delete owned native-probe library folder"))
                {
                    folder.Delete();
                    Require(transaction.CanCommit, "Cleanup transaction cannot commit.");
                    transaction.CommitOnDispose();
                    return "deleted";
                }
            }));
        }

        var group = plc.TypeGroup.Groups.Find(GroupName);
        if (group != null) Emit("cleanup", "typeGroup", GroupName, "outcome", Attempt(() => { group.Delete(); return "deleted"; }));
    }

    private static int SafeCount(LibraryTypeVersion version)
    {
        try { return version.FindInstances(plc).Count; }
        catch (Exception error) when (!(error is NonRecoverableException)) { return -1; }
    }

    // ---- Inventory ------------------------------------------------------------------------------
    private sealed class TypeAt { public string Path; public PlcType Type; }

    private static IEnumerable<TypeAt> AllTypes()
    {
        var scopes = new List<KeyValuePair<string, PlcTypeGroup>> { new KeyValuePair<string, PlcTypeGroup>("plc", plc.TypeGroup) };
        if (unit != null) scopes.Add(new KeyValuePair<string, PlcTypeGroup>("unit:" + unit.Name, unit.TypeGroup));
        return scopes.SelectMany(s => TypesIn(s.Value, s.Key));
    }

    private static IEnumerable<TypeAt> TypesIn(PlcTypeGroup group, string path)
    {
        foreach (PlcType type in group.Types) yield return new TypeAt { Path = path + "/" + type.Name, Type = type };
        foreach (PlcTypeUserGroup child in group.Groups)
            foreach (var found in TypesIn(child, path + "/" + child.Name)) yield return found;
    }

    private static IEnumerable<PlcBlock> OwnedBlocks()
    {
        var blocks = AllBlocks(plc.BlockGroup);
        if (unit != null) blocks = blocks.Concat(AllBlocks(unit.BlockGroup));
        return blocks.Where(b => b.Name.StartsWith(Prefix, StringComparison.Ordinal));
    }

    private static IEnumerable<PlcExternalSource> OwnedSources()
    {
        IEnumerable<PlcExternalSource> sources = plc.ExternalSourceGroup.ExternalSources;
        if (unit != null) sources = sources.Concat(unit.ExternalSourceGroup.ExternalSources);
        return sources.Where(s => s.Name.StartsWith(Prefix, StringComparison.Ordinal));
    }

    private static string[] OwnedSnapshot() => Snapshot().Where(s => s.Contains(Prefix)).ToArray();

    private static string[] Snapshot()
    {
        var entries = AllTypes().Select(x => "type " + x.Path)
            .Concat(AllBlocks(plc.BlockGroup).Select(b => "block plc/" + b.Name))
            .Concat(unit == null ? new string[0] : AllBlocks(unit.BlockGroup).Select(b => "block unit/" + b.Name))
            .Concat(plc.ExternalSourceGroup.ExternalSources.Select(s => "source plc/" + s.Name))
            .Concat(unit == null ? new string[0] : unit.ExternalSourceGroup.ExternalSources.Select(s => "source unit/" + s.Name))
            .Concat(plc.TypeGroup.Groups.Select(g => "typeGroup " + g.Name))
            .Concat(project.ProjectLibrary.TypeFolder.Folders.Select(f => "libraryFolder " + f.Name));
        return entries.OrderBy(e => e, StringComparer.Ordinal).ToArray();
    }

    private static object Inventory() => Devices(project).SelectMany(d => Softwares(d.DeviceItems)).Distinct().Select(p => (object)new Dictionary<string, object>
    {
        ["plc"] = p.Name,
        ["units"] = SafeGet(() => p.GetService<PlcUnitProvider>()?.UnitGroup.Units.Select(u => u.Name).ToArray()),
        ["rootTypes"] = SafeGet(() => (object)p.TypeGroup.Types.Count),
        ["typeGroups"] = SafeGet(() => p.TypeGroup.Groups.Select(g => g.Name).ToArray()),
    }).ToArray();

    private static PlcSoftware FindPlc(string plcName)
    {
        var all = Devices(project).SelectMany(d => Softwares(d.DeviceItems)).Distinct().ToArray();
        var matches = all.Where(p => p.Name == plcName).ToArray();
        Require(matches.Length == 1, $"Expected exactly one PLC software named '{plcName}', found {matches.Length}.");
        return matches[0];
    }

    private static PlcUnit FindUnit(string unitName)
    {
        var provider = plc.GetService<PlcUnitProvider>();
        Require(provider != null, "The PLC has no software units.");
        var match = provider.UnitGroup.Units.Cast<PlcUnit>().SingleOrDefault(u => u.Name == unitName);
        Require(match != null, $"Software unit '{unitName}' does not exist; the probe never creates units.");
        return match;
    }

    private static IEnumerable<Device> Devices(Project p) =>
        p.Devices.Concat(p.DeviceGroups.SelectMany(Devices)).Concat(p.UngroupedDevicesGroup.Devices);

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

    // ---- Plumbing -------------------------------------------------------------------------------
    private static bool Has(string caseId) => options.Cases.Contains(caseId);

    // A case whose fixture fails is reported and skipped; the remaining cases still run.
    private static void RunCase(string id, Action run)
    {
        try { run(); }
        catch (Exception error) when (!(error is NonRecoverableException)) { Emit("case-aborted", "caseId", id, "error", Describe(error)); }
    }

    private static T Fixture<T>(string label, Func<T> action)
    {
        try
        {
            var value = action();
            Emit("fixture", "step", label, "ok", true, "value", value is IEngineeringObject ? value.GetType().Name : (object)value);
            return value;
        }
        catch (Exception error) when (!(error is NonRecoverableException))
        {
            Emit("fixture", "step", label, "ok", false, "error", Describe(error));
            throw;
        }
    }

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
        catch (Exception error) when (!(error is NonRecoverableException)) { return "unreadable: " + error.GetType().Name + ": " + error.Message; }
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
        public int Pid; public bool CleanupOnly; public string Project, Plc, Unit, Output;
        public string[] Cases = { "P1", "P2", "P3", "P4", "P5", "P6", "P7" };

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
                    case "--unit": o.Unit = args[i + 1]; break;
                    case "--output": o.Output = args[i + 1]; break;
                    case "--cleanup-only": o.CleanupOnly = args[i + 1] == "true"; break;
                    case "--cases": o.Cases = args[i + 1].Split(','); break;
                    default: throw new ArgumentException($"Unknown option {args[i]}.");
                }
            }
            Require(o.Pid > 0 && File.Exists(o.Project) && !string.IsNullOrEmpty(o.Output), "Required: --pid, --project (existing .ap21), --output.");
            Require(o.Cases.SequenceEqual(new[] { "none" }) || o.Plc != null, "--plc is required unless --cases none.");
            return o;
        }
    }
}
