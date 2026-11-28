using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.Library;
using Siemens.Engineering.Library.Types;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.SW.Types;
using Siemens.Engineering.SW.Units;

// Explicitly authorised manifest recovery only. No fixture creation or candidate routes.
internal static class RecoveryProgram
{
    internal const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48";
    internal static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 512 };
    private static readonly object Sync = new object();
    private static StreamWriter journal;
    internal static object CommandId;
    static RecoveryProgram()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
        {
            var requested = new AssemblyName(args.Name);
            if (!requested.Name.StartsWith("Siemens.Engineering.", StringComparison.Ordinal)) return null;
            var path = Path.Combine(ApiPath, requested.Name + ".dll");
            if (!File.Exists(path)) return null;
            var loaded = Assembly.LoadFrom(path);
            if (loaded.GetName().FullName != requested.FullName) throw new FileLoadException("Installed Openness identity mismatch.", path);
            return loaded;
        };
    }
    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            if (args.SequenceEqual(new[] { "--self-test" })) return SelfTest();
            var options = RecoveryOptions.Parse(args);
            var ledger = RecoveryLedger.Load(options);
            Require(File.Exists(options.Project) && File.Exists(options.Library), "Explicit target files must exist.");
            Require(!Directory.Exists(options.Output) || !Directory.EnumerateFileSystemEntries(options.Output).Any(), "Recovery output must be fresh/empty.");
            Directory.CreateDirectory(options.Output);
            using (var log = new StreamWriter(new FileStream(Path.Combine(options.Output, "journal.jsonl"), FileMode.CreateNew), new UTF8Encoding(false)) { AutoFlush = true })
            {
                journal = log;
                try { ledger.CopyInputs(options.Output); return Serve(options, ledger); }
                catch (Exception error) { Emit(D("event", "fatal", "error", Error(error))); return 1; }
                finally { journal = null; }
            }
        }
        catch (Exception error) { Emit(D("event", "fatal", "error", Error(error))); return 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Serve(RecoveryOptions options, RecoveryLedger ledger)
    { using (var server = new RecoveryServer(options, ledger)) return server.Loop(); }
    internal static Dictionary<string, object> D(params object[] pairs)
    { var result = new Dictionary<string, object>(StringComparer.Ordinal); for (var i = 0; i < pairs.Length; i += 2) result.Add((string)pairs[i], pairs[i + 1]); return result; }
    internal static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    internal static string Text(IDictionary<string, object> data, string key)
    { Require(data.TryGetValue(key, out var value) && value is string && !string.IsNullOrWhiteSpace((string)value), "Required text: " + key); return (string)data[key]; }
    internal static object[] Array(object value) { Require(value is object[], "Expected a JSON array."); return (object[])value; }
    internal static Dictionary<string, object> Object(object value) { Require(value is Dictionary<string, object>, "Expected a JSON object."); return (Dictionary<string, object>)value; }
    internal static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    internal static bool Under(string path, string root) => Path.GetFullPath(path).StartsWith(Path.GetFullPath(root).TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    internal static string Hash(byte[] data) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(data)).Replace("-", "").ToLowerInvariant(); }
    internal static string Hash(string value) => Hash(Encoding.UTF8.GetBytes(value));
    internal static object Error(Exception error)
    {
        var chain = new List<object>();
        for (var current = error; current != null && chain.Count < 8; current = current.InnerException)
            chain.Add(D("type", current.GetType().FullName, "hresult", current.HResult, "message", current.Message?.Substring(0, Math.Min(current.Message.Length, 4000))));
        return D("type", error.GetType().FullName, "message", error.Message, "chain", chain);
    }
    internal static void Emit(Dictionary<string, object> data)
    {
        data["utc"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        lock (Sync)
        {
            var line = Json.Serialize(data); journal?.WriteLine(line); journal?.Flush(); Console.WriteLine(line); Console.Out.Flush();
        }
    }
    internal static T Step<T>(string name, Func<T> action, object detail = null)
    {
        Emit(D("event", "progress", "id", CommandId, "step", name, "boundary", "before", "detail", detail));
        try { var result = action(); Emit(D("event", "progress", "id", CommandId, "step", name, "boundary", "after")); return result; }
        catch (Exception error) { Emit(D("event", "progress", "id", CommandId, "step", name, "boundary", "exception", "error", Error(error))); throw; }
    }
    internal static void Step(string name, Action action, object detail = null) { Step(name, () => { action(); return true; }, detail); }
    internal static void WriteJson(string path, object data) { File.WriteAllText(path, Json.Serialize(data), new UTF8Encoding(false)); }
    internal static string Canonical(object value)
    {
        if (value is IDictionary<string, object> dictionary)
            return "{" + string.Join(",", dictionary.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => Json.Serialize(p.Key) + ":" + Canonical(p.Value))) + "}";
        if (value is IEnumerable sequence && !(value is string))
        { var items = new List<string>(); foreach (var item in sequence) items.Add(Canonical(item)); return "[" + string.Join(",", items) + "]"; }
        return Json.Serialize(value);
    }
    private static int SelfTest()
    {
        var prefix = "PR245Native_Test0001_";
        var id = "R-FB-Plain-Xml"; var token = Hash(id).Substring(0, 10);
        var ledger = new RecoveryLedger(prefix);
        var target = D("name", prefix + "O" + token + "AFB", "kind", "FB", "nested", false, "typeGuid", null);
        var manifest = D("caseId", id, "plc", "PLC_1", "kind", "FB", "operation", "content", "group", prefix + "G" + token,
            "nestedGroup", null, "targets", new object[] { target }, "knownSources", new object[] { prefix + "S123456789abc" }, "collateralNames", new object[0]);
        ledger.AddManifest(manifest, id);
        var expected = ledger.Targets.Values.Single();
        ledger.AdmitLeaf(expected.Path, expected.Name, "FB", null);
        var refused = 0;
        Action<Action> rejects = test => { try { test(); throw new Exception("Unsafe admission succeeded."); } catch (InvalidOperationException) { refused++; } };
        rejects(() => ledger.AdmitLeaf(expected.Path + "-moved", expected.Name, "FB", null));
        rejects(() => ledger.AdmitLeaf(expected.Path, expected.Name, "FC", null));
        rejects(() => ledger.AdmitLeaf(expected.Path, expected.Name, "FB", Guid.NewGuid().ToString("D")));
        rejects(() => ledger.AdmitGroup("PLC_1/Blocks/" + prefix + "EmptyUnknown", "block"));
        rejects(() => ledger.AdmitSource("PLC_1/Sources/" + prefix + "Unknown"));
        rejects(() => RecoveryOptions.Parse(new[] { "--pid", "0", "--project", @"C:\Disposable\P\P.ap21", "--library", @"C:\Disposable\L\L.al21",
            "--output", @"C:\Results", "--run-id", "Test0001", "--recover-from", @"C:\Old" }));
        Require(Canonical(D("b", 2, "a", 1)) == Canonical(D("a", 1, "b", 2)), "Structural comparison depends on property order.");
        Emit(D("event", "self-test", "ok", true, "refused", refused, "nativeCalls", 0, "candidateRoutes", 0)); return 0;
    }
}
internal sealed class RecoveryOptions
{
    internal int Pid;
    internal string Project, Library, Output, RunId, Source;
    internal string Prefix => "PR245Native_" + RunId + "_";
    internal static RecoveryOptions Parse(string[] args)
    {
        var keys = new HashSet<string>(new[] { "--pid", "--project", "--library", "--output", "--run-id", "--recover-from" }, StringComparer.Ordinal);
        if (args.Length != keys.Count * 2) throw new InvalidOperationException("All six key/value options are required.");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2) { RecoveryProgram.Require(keys.Contains(args[i]) && !values.ContainsKey(args[i]), "Unknown/duplicate option."); values.Add(args[i], args[i + 1]); }
        RecoveryProgram.Require(int.TryParse(values["--pid"], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) && pid > 0, "Exact positive Portal PID required.");
        foreach (var key in new[] { "--project", "--library", "--output", "--recover-from" }) RecoveryProgram.Require(Path.IsPathRooted(values[key]), "Absolute path required: " + key);
        RecoveryProgram.Require(string.Equals(Path.GetExtension(values["--project"]), ".ap21", StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetExtension(values["--library"]), ".al21", StringComparison.OrdinalIgnoreCase), "Exact .ap21/.al21 targets required.");
        RecoveryProgram.Require(Regex.IsMatch(values["--run-id"], @"\A[A-Za-z0-9]{4,12}\z"), "Invalid original run-id.");
        var output = Path.GetFullPath(values["--output"]); var source = Path.GetFullPath(values["--recover-from"]);
        RecoveryProgram.Require(!RecoveryProgram.SamePath(output, source) && !RecoveryProgram.Under(output, source) && !RecoveryProgram.Under(source, output), "Recovery source/output must be disjoint.");
        return new RecoveryOptions { Pid = pid, Project = Path.GetFullPath(values["--project"]), Library = Path.GetFullPath(values["--library"]),
            Output = output, Source = source, RunId = values["--run-id"] };
    }
}
internal sealed class ExpectedTarget
{
    internal string Name, Kind, Path, Plc, TypeGuid;
}
internal sealed class ExpectedGroup
{
    internal string Name, Kind, Path, Plc;
}
internal sealed class RecoveryLedger
{
    internal readonly string Prefix;
    internal readonly Dictionary<string, ExpectedTarget> Targets = new Dictionary<string, ExpectedTarget>(StringComparer.Ordinal);
    internal readonly Dictionary<string, ExpectedGroup> Groups = new Dictionary<string, ExpectedGroup>(StringComparer.Ordinal);
    internal readonly Dictionary<string, string> Sources = new Dictionary<string, string>(StringComparer.Ordinal);
    internal readonly Dictionary<string, string> Types = new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> inputs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    internal object Baseline;
    internal string BaselineHash;
    internal int CaseCount;
    internal RecoveryLedger(string prefix) { Prefix = prefix; }
    internal bool OwnedName(string name) => name != null && name.StartsWith(Prefix, StringComparison.Ordinal);
    internal static RecoveryLedger Load(RecoveryOptions options)
    {
        var model = new RecoveryLedger(options.Prefix);
        var journalPath = Path.Combine(options.Source, "journal.jsonl"); string readyLine = null;
        using (var reader = new StreamReader(journalPath, Encoding.UTF8))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var entry = RecoveryProgram.Object(RecoveryProgram.Json.DeserializeObject(line));
                if (entry.TryGetValue("event", out var name) && Equals(name, "ready")) { readyLine = line; break; }
            }
        }
        RecoveryProgram.Require(readyLine != null, "No original ready/context record.");
        var ready = RecoveryProgram.Object(RecoveryProgram.Json.DeserializeObject(readyLine));
        RecoveryProgram.Require(Convert.ToInt32(ready["portalPid"], CultureInfo.InvariantCulture) == options.Pid
            && RecoveryProgram.SamePath(RecoveryProgram.Text(ready, "projectPath"), options.Project)
            && RecoveryProgram.SamePath(RecoveryProgram.Text(ready, "libraryPath"), options.Library)
            && Equals(ready["prefix"], options.Prefix), "Original run context does not match explicit recovery authority.");
        model.inputs["original-ready.json"] = Encoding.UTF8.GetBytes(readyLine);
        var baselineBytes = File.ReadAllBytes(Path.Combine(options.Source, "original-baseline.json"));
        model.Baseline = RecoveryProgram.Json.DeserializeObject(Encoding.UTF8.GetString(baselineBytes).TrimStart('\ufeff'));
        model.BaselineHash = RecoveryProgram.Hash(baselineBytes); model.inputs["original-baseline.json"] = baselineBytes;
        var inventory = RecoveryProgram.Object(ready["inventory"]);
        RecoveryProgram.Require(RecoveryProgram.Canonical(inventory["baseline"]) == RecoveryProgram.Canonical(model.Baseline)
            && RecoveryProgram.Array(inventory["ownedRemaining"]).Length == 0, "Original baseline/ready evidence is inconsistent or namespace was not fresh.");
        var directories = Directory.GetDirectories(Path.Combine(options.Source, "cases")).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        RecoveryProgram.Require(directories.Length != 0, "No recorded cases.");
        foreach (var directory in directories)
        {
            var id = Path.GetFileName(directory);
            RecoveryProgram.Require(Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,56}\z"), "Unsafe recorded case directory.");
            var bytes = File.ReadAllBytes(Path.Combine(directory, "case-state.json"));
            var data = RecoveryProgram.Object(RecoveryProgram.Json.DeserializeObject(Encoding.UTF8.GetString(bytes).TrimStart('\ufeff')));
            model.AddManifest(data, id); model.inputs["cases/" + id + ".json"] = bytes;
        }
        RecoveryProgram.Require(model.Targets.Count != 0, "No recorded targets; this loader will not guess interrupted allocations.");
        return model;
    }
    internal void AddManifest(Dictionary<string, object> data, string directoryId)
    {
        var id = RecoveryProgram.Text(data, "caseId");
        RecoveryProgram.Require(id == directoryId, "Manifest caseId/directory mismatch.");
        var plc = RecoveryProgram.Text(data, "plc");
        RecoveryProgram.Require(plc == "PLC_1", "Original probe supports only exact PLC_1; no selector alias recovery.");
        var token = RecoveryProgram.Hash(id).Substring(0, 10);
        var group = RecoveryProgram.Text(data, "group");
        RecoveryProgram.Require(group == Prefix + "G" + token, "Manifest group is outside the exact derived run namespace.");
        var nested = data["nestedGroup"] as string;
        RecoveryProgram.Require(nested == null || nested == Prefix + "N" + token, "Unexpected recorded nested-group identity.");
        var caseKind = RecoveryProgram.Text(data, "kind"); var operation = RecoveryProgram.Text(data, "operation");
        RecoveryProgram.Require(new[] { "FB", "FC", "UDT" }.Contains(caseKind) && new[] { "content", "delete", "delete_group" }.Contains(operation), "Invalid recorded case dimensions.");
        RecoveryProgram.Require(data["nestedGroup"] == null || data["nestedGroup"] is string, "Malformed nested-group field.");
        var isTypeGroup = caseKind == "UDT" && operation != "delete_group";
        var root = plc + (isTypeGroup ? "/Types/" : "/Blocks/") + group;
        AddGroup(root, group, isTypeGroup ? "type" : "block", plc);
        if (nested != null)
        {
            RecoveryProgram.Require(!isTypeGroup && RecoveryProgram.Text(data, "operation") == "delete_group", "Unexpected nested group scope.");
            AddGroup(root + "/" + nested, nested, "block", plc);
        }
        foreach (var value in RecoveryProgram.Array(data["targets"]))
        {
            var item = RecoveryProgram.Object(value); var name = RecoveryProgram.Text(item, "name"); var kind = RecoveryProgram.Text(item, "kind");
            RecoveryProgram.Require(OwnedName(name) && Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]{1,63}\z") && new[] { "FB", "FC", "UDT" }.Contains(kind), "Invalid exact recorded target.");
            RecoveryProgram.Require(item["nested"] is bool, "Recorded target placement is missing.");
            var child = (bool)item["nested"];
            RecoveryProgram.Require(!child || nested != null, "Nested target lacks a recorded group.");
            RecoveryProgram.Require((kind == "UDT") == isTypeGroup, "Recorded target/group kind mismatch.");
            var path = root + (child ? "/" + nested : "") + "/" + name;
            RecoveryProgram.Require(!Targets.ContainsKey(path) && !Targets.Values.Any(t => t.Name == name), "Duplicate recorded target identity.");
            var guid = item["typeGuid"] as string;
            RecoveryProgram.Require(item["typeGuid"] == null || item["typeGuid"] is string, "Malformed recorded type GUID.");
            if (guid != null)
            {
                RecoveryProgram.Require(Guid.TryParse(guid, out var parsed) && parsed != Guid.Empty && !Types.ContainsKey(name)
                    && !Types.Values.Contains(guid, StringComparer.OrdinalIgnoreCase), "Invalid/duplicate recorded type GUID.");
                Types.Add(name, guid);
            }
            Targets.Add(path, new ExpectedTarget { Name = name, Kind = kind, Path = path, Plc = plc, TypeGuid = guid });
        }
        foreach (var value in RecoveryProgram.Array(data["knownSources"]))
        {
            var name = value as string;
            RecoveryProgram.Require(OwnedName(name) && Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]{1,63}\z"), "Invalid recorded source name.");
            var path = plc + "/Sources/" + name; RecoveryProgram.Require(!Sources.ContainsKey(path), "Duplicate recorded source."); Sources.Add(path, name);
        }
        RecoveryProgram.Require(RecoveryProgram.Array(data["collateralNames"]).Length == 0, "Collateral names lack persisted kind/path proof; explicit narrower evidence is required.");
        CaseCount++;
    }
    private void AddGroup(string path, string name, string kind, string plc)
    { RecoveryProgram.Require(!Groups.ContainsKey(path), "Duplicate recorded group."); Groups.Add(path, new ExpectedGroup { Path = path, Name = name, Kind = kind, Plc = plc }); }
    internal ExpectedTarget AdmitLeaf(string path, string name, string kind, string linkedTypeGuid)
    {
        RecoveryProgram.Require(Targets.TryGetValue(path, out var expected) && expected.Name == name && expected.Kind == kind, "Unrecorded, moved or wrong-kind target: " + path);
        RecoveryProgram.Require(linkedTypeGuid == null || expected.TypeGuid != null && string.Equals(linkedTypeGuid, expected.TypeGuid, StringComparison.OrdinalIgnoreCase), "Foreign linkage at " + path);
        return expected;
    }
    internal ExpectedGroup AdmitGroup(string path, string kind)
    { RecoveryProgram.Require(Groups.TryGetValue(path, out var expected) && expected.Kind == kind, "Unrecorded group (including empty): " + path); return expected; }
    internal void AdmitSource(string path) { RecoveryProgram.Require(Sources.ContainsKey(path), "Unrecorded or moved source: " + path); }
    internal void CopyInputs(string output)
    {
        var hashes = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            var path = Path.Combine(output, "inputs", input.Key.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var file = new FileStream(path, FileMode.CreateNew)) file.Write(input.Value, 0, input.Value.Length);
            hashes.Add(input.Key, RecoveryProgram.Hash(input.Value));
        }
        RecoveryProgram.WriteJson(Path.Combine(output, "input-provenance.json"), RecoveryProgram.D("mode", "explicit-manifest-name-kind-guid-structure-recovery",
            "originalNativeGroupIdsPersisted", false, "caseCount", CaseCount, "targetCount", Targets.Count, "groupCount", Groups.Count, "typeCount", Types.Count,
            "sourceCount", Sources.Count, "baselineSha256", BaselineHash, "inputs", hashes, "candidateReplay", false));
    }
}
internal sealed class RecoveryServer : IDisposable
{
    private readonly RecoveryOptions options; private readonly RecoveryLedger ledger;
    private TiaPortal portal; private Project project; private UserGlobalLibrary library;
    private bool openedLibrary, lost, unsafeConfirmation, cleanupConsumed; private string mutation;
    private List<PlcSoftware> plcs;
    private readonly List<Tuple<PlcSoftware, Device>> plcOwners = new List<Tuple<PlcSoftware, Device>>();
    private ScopePins pins;
    private readonly List<object> receipts = new List<object>();
    private readonly HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
    internal RecoveryServer(RecoveryOptions options, RecoveryLedger ledger)
    {
        this.options = options; this.ledger = ledger;
        try
        {
            var matches = RecoveryProgram.Step("Find exact Portal", () => TiaPortal.GetProcesses().Where(p => p.Id == options.Pid).ToArray());
            RecoveryProgram.Require(matches.Length == 1, "Exact Portal PID is unavailable.");
            portal = RecoveryProgram.Step("Attach exact Portal", () => matches[0].Attach());
            portal.Disposed += Disposed; portal.Confirmation += Confirmation;
            project = CurrentProject();
            library = portal.GlobalLibraries.OfType<UserGlobalLibrary>().SingleOrDefault(l => RecoveryProgram.SamePath(l.Path.FullName, options.Library));
            if (library == null)
            { library = RecoveryProgram.Step("Open only supplied global library read-only", () => portal.GlobalLibraries.Open(new FileInfo(options.Library), OpenMode.ReadOnly)); openedLibrary = true; }
            Verify();
            plcs = DiscoverPlcs();
            pins = Preflight();
        }
        catch
        {
            try { Dispose(); } catch (Exception cleanup) { RecoveryProgram.Emit(RecoveryProgram.D("event", "startup-cleanup-error", "error", RecoveryProgram.Error(cleanup))); }
            throw;
        }
    }
    private void Disposed(object sender, EventArgs args) { lost = true; }
    private Project CurrentProject()
    {
        RecoveryProgram.Require(!lost && portal.GetCurrentProcess().Id == options.Pid, "Exact Portal attachment lost.");
        var all = portal.Projects.ToArray();
        RecoveryProgram.Require(all.Length == 1 && RecoveryProgram.SamePath(all[0].Path.FullName, options.Project), "Exact already-open project required.");
        return all[0];
    }
    private void Verify()
    {
        RecoveryProgram.Require(object.Equals(CurrentProject(), project), "Project owner changed.");
        var current = portal.GlobalLibraries.OfType<UserGlobalLibrary>().SingleOrDefault(l => RecoveryProgram.SamePath(l.Path.FullName, options.Library));
        RecoveryProgram.Require(current != null && object.Equals(current, library) && (!openedLibrary || library.IsReadOnly), "Supplied global-library owner/mode changed.");
    }
    private void Confirmation(object sender, ConfirmationEventArgs args)
    {
        var authorised = mutation != null;
        ConfirmationResult? response = authorised && args.Choices.HasFlag(ConfirmationChoices.Yes) ? ConfirmationResult.Yes
            : authorised && args.Choices.HasFlag(ConfirmationChoices.Ok) ? ConfirmationResult.Ok
            : args.Choices.HasFlag(ConfirmationChoices.No) ? ConfirmationResult.No
            : args.Choices.HasFlag(ConfirmationChoices.Cancel) ? ConfirmationResult.Cancel
            : args.Choices.HasFlag(ConfirmationChoices.Abort) ? ConfirmationResult.Abort : (ConfirmationResult?)null;
        var declined = response == ConfirmationResult.No || response == ConfirmationResult.Cancel || response == ConfirmationResult.Abort;
        if (!authorised || declined || !response.HasValue) unsafeConfirmation = true;
        RecoveryProgram.Emit(RecoveryProgram.D("event", "confirmation", "id", RecoveryProgram.CommandId, "step", mutation, "caption", args.Caption,
            "text", args.Text, "detailText", args.DetailText, "choices", args.Choices.ToString(), "response", response?.ToString(),
            "source", authorised ? "explicit-recorded-fixture-cleanup-authorisation" : "unexpected-refused", "helperDeclined", declined));
        if (response.HasValue) args.Result = response.Value; else throw new InvalidOperationException("No safe response to unexpected confirmation.");
    }
    private T Mutate<T>(string name, Func<T> action, object detail = null)
    {
        Verify(); var prior = mutation; mutation = name;
        try
        {
            var result = RecoveryProgram.Step(name, action, detail);
            RecoveryProgram.Require(!unsafeConfirmation, "Unexpected/declined confirmation makes cleanup unresolved.");
            return result;
        }
        finally { mutation = prior; SaveState(); }
    }
    private void Mutate(string name, Action action, object detail = null) { Mutate(name, () => { action(); return true; }, detail); }
    internal int Loop()
    {
        RecoveryProgram.Emit(RecoveryProgram.D("event", "ready", "mode", "cleanup-only", "portalPid", options.Pid, "projectPath", options.Project,
            "libraryPath", options.Library, "prefix", options.Prefix, "originalNativeGroupIdsPersisted", false,
            "ownershipBasis", "new explicit authorisation of manifest names, recorded type GUIDs and exact structure; fresh handles pinned",
            "manifestSummary", Summary(), "inventory", Inventory()));
        string line;
        while ((line = Console.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var exit = false;
            try
            {
                var command = RecoveryProgram.Object(RecoveryProgram.Json.DeserializeObject(line));
                RecoveryProgram.Require(command.Keys.All(k => k == "id" || k == "command") && command.ContainsKey("id"), "Only id/command accepted.");
                RecoveryProgram.CommandId = command["id"]; var id = Convert.ToString(command["id"], CultureInfo.InvariantCulture);
                RecoveryProgram.Require(Regex.IsMatch(id ?? "", @"\A[A-Za-z0-9_.-]{1,120}\z") && ids.Add(id), "Invalid/reused command id.");
                Verify(); var name = RecoveryProgram.Text(command, "command"); object result;
                switch (name)
                {
                    case "inventory": pins = Preflight(); result = Inventory(); break;
                    case "cleanup": RecoveryProgram.Require(!cleanupConsumed, "Cleanup was already attempted; no replay."); cleanupConsumed = true; result = Cleanup(); break;
                    case "exit": result = RecoveryProgram.D("projectSaved", false, "borrowedObjectsClosed", false); exit = true; break;
                    default: throw new InvalidOperationException("Cleanup artifact exposes only inventory, cleanup and exit; no candidate routes.");
                }
                RecoveryProgram.Emit(RecoveryProgram.D("event", "response", "id", RecoveryProgram.CommandId, "ok", true, "result", result, "error", null));
            }
            catch (Exception error)
            {
                if (error is NonRecoverableException) lost = true;
                SaveState();
                RecoveryProgram.Emit(RecoveryProgram.D("event", "response", "id", RecoveryProgram.CommandId, "ok", false, "result",
                    RecoveryProgram.D("receipts", receipts, "cleanupAttempted", cleanupConsumed, "portalLost", lost), "error", RecoveryProgram.Error(error)));
                if (lost || unsafeConfirmation) return 3;
            }
            finally { RecoveryProgram.CommandId = null; }
            if (exit) break;
        }
        return 0;
    }
    private object Summary() => RecoveryProgram.D("cases", ledger.CaseCount, "targets", ledger.Targets.Count, "groups", ledger.Groups.Count,
        "types", ledger.Types.Count, "sources", ledger.Sources.Count, "baselineSha256", ledger.BaselineHash);
    private void SaveState()
    { RecoveryProgram.WriteJson(Path.Combine(options.Output, "recovery-state.json"), RecoveryProgram.D("mode", "cleanup-only", "prefix", options.Prefix, "cleanupAttempted", cleanupConsumed, "portalLost", lost, "receipts", receipts)); }
    private List<PlcSoftware> DiscoverPlcs()
    {
        RecoveryProgram.Emit(RecoveryProgram.D("event", "progress", "step", "Discover PLC software handles", "boundary", "before"));
        var result = new List<PlcSoftware>();
        foreach (var device in Devices(project))
            foreach (var plc in Software(device.DeviceItems))
                if (!result.Any(p => object.Equals(p, plc))) { result.Add(plc); plcOwners.Add(Tuple.Create(plc, device)); }
        foreach (var name in ledger.Targets.Values.Select(t => t.Plc).Distinct())
            RecoveryProgram.Require(result.Count(p => p.Name == name) == 1, "Recorded PLC selector is missing or ambiguous.");
        RecoveryProgram.Emit(RecoveryProgram.D("event", "progress", "step", "Discover PLC software handles", "boundary", "after", "count", result.Count));
        return result;
    }
    private static IEnumerable<Device> Devices(Project p)
    { foreach (var d in p.Devices) yield return d; foreach (var g in p.DeviceGroups) foreach (var d in Devices(g)) yield return d; foreach (var d in p.UngroupedDevicesGroup.Devices) yield return d; }
    private static IEnumerable<Device> Devices(DeviceUserGroup g)
    { foreach (var d in g.Devices) yield return d; foreach (var c in g.Groups) foreach (var d in Devices(c)) yield return d; }
    private static IEnumerable<PlcSoftware> Software(DeviceItemComposition items)
    {
        foreach (var item in items)
        {
            var software = item.GetService<SoftwareContainer>()?.Software as PlcSoftware; if (software != null) yield return software;
            foreach (var child in Software(item.DeviceItems)) yield return child;
        }
    }
    private static string Kind(IEngineeringServiceProvider obj) => obj is FB ? "FB" : obj is FC ? "FC" : obj is PlcType ? "UDT" : obj.GetType().Name;
    private static string LinkedGuid(IEngineeringServiceProvider obj)
    {
        var info = obj.GetService<LibraryTypeInstanceInfo>();
        if (info == null) return null; // explicitly observed unlinked, never an inspection failure
        var version = info.LibraryTypeVersion;
        RecoveryProgram.Require(version != null && version.TypeObject != null && version.TypeObject.Guid != Guid.Empty,
            "Linked target version/type evidence is unavailable; it must not be treated as plain.");
        return version.TypeObject.Guid.ToString("D");
    }
    private ScopePins Preflight()
    {
        Verify(); RecoveryProgram.Emit(RecoveryProgram.D("event", "progress", "id", RecoveryProgram.CommandId, "step", "Whole recorded namespace preflight", "boundary", "before"));
        var found = new ScopePins();
        foreach (var plc in plcs)
        {
            ScanBlocks(plc.BlockGroup, plc.Name + "/Blocks", false, found);
            ScanTypes(plc.TypeGroup, plc.Name + "/Types", false, found);
            ScanSources(plc.ExternalSourceGroup, plc.Name + "/Sources", false, found);
            var provider = plc.GetService<PlcUnitProvider>();
            if (provider != null)
            {
                foreach (var unit in provider.UnitGroup.Units)
                {
                    RecoveryProgram.Require(!ledger.OwnedName(unit.Name), "Probe never created software units; an unrecorded unit exists.");
                    var path = plc.Name + "/Units/" + unit.Name;
                    // No unit paths exist in the ledger: scans reject any moved
                    // recorded or otherwise prefixed leaf/group/source there.
                    ScanBlocks(unit.BlockGroup, path + "/Blocks", false, found);
                    ScanTypes(unit.TypeGroup, path + "/Types", false, found);
                    ScanSources(unit.ExternalSourceGroup, path + "/Sources", false, found);
                }
                var property = provider.UnitGroup.GetType().GetProperty("SafetyUnits");
                RecoveryProgram.Require(property != null, "Safety-unit inventory is unavailable; whole-namespace cleanup is unqualified.");
                IEnumerable safety;
                try { safety = property.GetValue(provider.UnitGroup, null) as IEnumerable; }
                catch (TargetInvocationException error) when (error.InnerException != null)
                { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
                RecoveryProgram.Require(safety != null && !safety.Cast<object>().Any(),
                    "This bounded recovery does not qualify safety-unit contents; no cleanup is permitted while safety units exist.");
            }
        }
        ScanLibrary(project.ProjectLibrary.TypeFolder, "", false, found);
        foreach (var type in found.Types.Values) CheckInstances(type, found);
        RecoveryProgram.Emit(RecoveryProgram.D("event", "progress", "id", RecoveryProgram.CommandId, "step", "Whole recorded namespace preflight", "boundary", "after",
            "detail", RecoveryProgram.D("liveTargets", found.Targets.Count, "liveGroups", found.Groups.Count, "liveTypes", found.Types.Count, "liveSources", found.Sources.Count)));
        RecoveryProgram.WriteJson(Path.Combine(options.Output, "last-preflight.json"), found.Describe());
        return found;
    }
    private void ScanBlocks(PlcBlockGroup group, string path, bool owned, ScopePins found)
    {
        foreach (var block in group.Blocks)
            if (owned || ledger.OwnedName(block.Name)) AddLeaf(block, block.Name, path + "/" + block.Name, found);
        foreach (var child in group.Groups)
        {
            var next = path + "/" + child.Name; var scope = owned || ledger.OwnedName(child.Name);
            if (scope) { ledger.AdmitGroup(next, "block"); found.Groups.Add(next, child); }
            ScanBlocks(child, next, scope, found);
        }
    }
    private void ScanTypes(PlcTypeGroup group, string path, bool owned, ScopePins found)
    {
        foreach (var type in group.Types)
            if (owned || ledger.OwnedName(type.Name)) AddLeaf(type, type.Name, path + "/" + type.Name, found);
        foreach (var child in group.Groups)
        {
            var next = path + "/" + child.Name; var scope = owned || ledger.OwnedName(child.Name);
            if (scope) { ledger.AdmitGroup(next, "type"); found.Groups.Add(next, child); }
            ScanTypes(child, next, scope, found);
        }
    }
    private void AddLeaf(IEngineeringServiceProvider obj, string name, string path, ScopePins found)
    {
        var kind = Kind(obj); var guid = LinkedGuid(obj); ledger.AdmitLeaf(path, name, kind, guid);
        found.Targets.Add(path, obj); found.Verifications.Add(RecoveryProgram.D("kind", kind, "path", path, "linkedTypeGuid", guid));
    }
    private void ScanSources(PlcExternalSourceGroup group, string path, bool owned, ScopePins found)
    {
        foreach (var source in group.ExternalSources)
            if (owned || ledger.OwnedName(source.Name)) { var key = path + "/" + source.Name; ledger.AdmitSource(key); found.Sources.Add(key, source); }
        foreach (var child in group.Groups)
        {
            RecoveryProgram.Require(!owned && !ledger.OwnedName(child.Name), "Probe never created source groups; an unrecorded source group exists.");
            ScanSources(child, path + "/" + child.Name, false, found);
        }
    }
    private void ScanLibrary(LibraryTypeFolder folder, string path, bool owned, ScopePins found)
    {
        foreach (var type in folder.Types)
            if (owned || ledger.OwnedName(type.Name))
            {
                RecoveryProgram.Require(path == options.Prefix + "Types" && ledger.Types.TryGetValue(type.Name, out var guid)
                    && string.Equals(guid, type.Guid.ToString("D"), StringComparison.OrdinalIgnoreCase), "Unrecorded, moved or replaced library type: " + path + "/" + type.Name);
                found.Types.Add(type.Name, type);
                found.Verifications.Add(RecoveryProgram.D("kind", "libraryType", "name", type.Name, "typeGuid", type.Guid.ToString("D")));
            }
        foreach (var child in folder.Folders)
        {
            var next = path.Length == 0 ? child.Name : path + "/" + child.Name;
            var scope = owned || ledger.OwnedName(child.Name);
            if (scope)
            {
                RecoveryProgram.Require(path.Length == 0 && child.Name == options.Prefix + "Types", "Unrecorded library folder, including an empty one: " + next);
                found.Folder = child;
            }
            ScanLibrary(child, next, scope, found);
        }
    }
    private List<IEngineeringServiceProvider> CheckInstances(LibraryType type, ScopePins scope, bool inWorkOnly = false)
    {
        var all = new List<IEngineeringServiceProvider>();
        foreach (var version in type.Versions)
        {
            RecoveryProgram.Require(version.State == LibraryTypeVersionState.InWork || version.State == LibraryTypeVersionState.Committed, "Unknown owned version state.");
            foreach (var plc in plcs)
                foreach (var instance in version.FindInstances(plc))
                {
                    var obj = instance.LibraryTypeInstance as IEngineeringServiceProvider;
                    RecoveryProgram.Require(obj != null, "Owned type has an unsupported/unrecorded instance.");
                    var matches = scope.Targets.Where(p => object.Equals(p.Value, obj)).ToArray();
                    RecoveryProgram.Require(matches.Length == 1 && ledger.Targets[matches[0].Key].TypeGuid != null
                        && string.Equals(ledger.Targets[matches[0].Key].TypeGuid, type.Guid.ToString("D"), StringComparison.OrdinalIgnoreCase),
                        "Owned type has an instance outside the exact recorded path/kind/GUID ledger.");
                    RecoveryProgram.Require(instance.LibraryTypeVersion.Guid == version.Guid, "Native instance version evidence disagrees.");
                    scope.Verifications.Add(RecoveryProgram.D("kind", "libraryInstance", "path", matches[0].Key, "typeGuid", type.Guid.ToString("D"),
                        "versionGuid", version.Guid.ToString("D"), "versionState", version.State.ToString()));
                    if ((!inWorkOnly || version.State == LibraryTypeVersionState.InWork) && !all.Any(current => object.Equals(current, obj))) all.Add(obj);
                }
        }
        return all;
    }
    private object Cleanup()
    {
        pins = Preflight();
        foreach (var name in ledger.Types.Keys.OrderBy(n => n, StringComparer.Ordinal))
        {
            if (!pins.Types.TryGetValue(name, out var type)) continue;
            if (!type.Versions.Any(v => v.State == LibraryTypeVersionState.InWork)) continue;
            var instances = CheckInstances(type, pins, true);
            if (instances.Count == 0) continue; // no test instance needs conversion before owned type deletion
            foreach (var obj in instances)
            {
                Verify();
                var expected = pins.Targets.Single(p => object.Equals(p.Value, obj)).Key;
                var adjacent = Resolve(ledger.Targets[expected]);
                RecoveryProgram.Require(adjacent != null && object.Equals(adjacent, obj), "Recorded instance changed before cleanup compile.");
                var compilable = obj.GetService<ICompilable>(); RecoveryProgram.Require(compilable != null, "Exact recorded instance has no ICompilable service.");
                var compiled = Mutate("Compile exact recorded InWork instance for cleanup", () => compilable.Compile(), RecoveryProgram.D("type", name));
                var receipt = RecoveryProgram.D("action", "compile", "type", name, "state", compiled.State.ToString(), "errors", compiled.ErrorCount, "warnings", compiled.WarningCount);
                receipts.Add(receipt); SaveState(); RecoveryProgram.Require(compiled.ErrorCount == 0, "Cleanup compile reported errors; release was not attempted.");
            }
            pins = Preflight();
            Verify(); var current = project.ProjectLibrary.TypeFolder.Folders.Find(options.Prefix + "Types")?.Types.Find(name);
            RecoveryProgram.Require(current != null && object.Equals(current, type) && string.Equals(current.Guid.ToString("D"), ledger.Types[name], StringComparison.OrdinalIgnoreCase), "Owned type changed before cleanup release.");
            var inWork = current.Versions.Single(v => v.State == LibraryTypeVersionState.InWork);
            var released = current.Versions.Where(v => v.State == LibraryTypeVersionState.Committed).Select(v => v.VersionNumber).OrderBy(v => v).LastOrDefault();
            var number = released == null ? new Version(0, 0, 1) : new Version(released.Major, released.Minor, checked(released.Build + 1));
            var before = inWork.Guid.ToString("D");
            Mutate("Release only recorded owned InWork type for deletion", () => inWork.Release(CreateOrReleaseDependenciesMode.DoNotAutomaticallyCreateOrReleaseDependencies,
                number, "recorded fixture cleanup", "Explicit manifest recovery; no save"), RecoveryProgram.D("type", name, "typeGuid", ledger.Types[name], "inWorkGuid", before));
            receipts.Add(RecoveryProgram.D("action", "release", "type", name, "typeGuid", ledger.Types[name], "versionNumber", number.ToString(), "priorInWorkGuid", before)); SaveState();
            pins = Preflight();
        }
        foreach (var path in ledger.Sources.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!pins.Sources.TryGetValue(path, out var source)) continue;
            Verify(); var plc = plcs.Single(p => path.StartsWith(p.Name + "/Sources/", StringComparison.Ordinal));
            var current = plc.ExternalSourceGroup.ExternalSources.Find(ledger.Sources[path]);
            RecoveryProgram.Require(current != null && object.Equals(current, source), "Recorded source identity changed.");
            TransactionDelete("Delete exact recorded source", () =>
            {
                var adjacent = plc.ExternalSourceGroup.ExternalSources.Find(ledger.Sources[path]);
                RecoveryProgram.Require(adjacent != null && object.Equals(adjacent, current), "Source identity changed inside cleanup transaction.");
                adjacent.Delete();
            }, path);
            receipts.Add(RecoveryProgram.D("action", "delete-source", "path", path)); SaveState();
        }
        foreach (var expected in ledger.Targets.Values.OrderByDescending(t => t.Path.Length))
        {
            if (!pins.Targets.TryGetValue(expected.Path, out var obj)) continue;
            var current = Resolve(expected);
            RecoveryProgram.Require(current != null && object.Equals(current, obj), "Recorded leaf identity changed before deletion.");
            ledger.AdmitLeaf(expected.Path, expected.Name, Kind(current), LinkedGuid(current));
            TransactionDelete("Delete exact recorded PLC fixture", () =>
            {
                var adjacent = Resolve(expected);
                RecoveryProgram.Require(adjacent != null && object.Equals(adjacent, current), "Leaf identity changed inside cleanup transaction.");
                ledger.AdmitLeaf(expected.Path, expected.Name, Kind(adjacent), LinkedGuid(adjacent));
                if (adjacent is PlcType t) t.Delete(); else ((PlcBlock)adjacent).Delete();
            }, expected.Path);
            receipts.Add(RecoveryProgram.D("action", "delete-target", "path", expected.Path)); SaveState();
        }
        pins = Preflight();
        foreach (var name in ledger.Types.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!pins.Types.TryGetValue(name, out var type)) continue;
            RecoveryProgram.Require(CheckInstances(type, pins).Count == 0, "Recorded type still has an instance; no type deletion attempted.");
            Verify(); var current = project.ProjectLibrary.TypeFolder.Folders.Find(options.Prefix + "Types")?.Types.Find(name);
            RecoveryProgram.Require(current != null && object.Equals(current, type) && string.Equals(current.Guid.ToString("D"), ledger.Types[name], StringComparison.OrdinalIgnoreCase), "Recorded type GUID/identity changed before deletion.");
            TransactionDelete("Delete exact recorded project-library type", () =>
            {
                var adjacent = project.ProjectLibrary.TypeFolder.Folders.Find(options.Prefix + "Types")?.Types.Find(name);
                RecoveryProgram.Require(adjacent != null && object.Equals(adjacent, current) && string.Equals(adjacent.Guid.ToString("D"), ledger.Types[name], StringComparison.OrdinalIgnoreCase),
                    "Library type identity changed inside cleanup transaction.");
                RecoveryProgram.Require(CheckInstances(adjacent, pins).Count == 0, "A library instance appeared before type deletion.");
                adjacent.Delete();
            }, name);
            receipts.Add(RecoveryProgram.D("action", "delete-type", "name", name, "typeGuid", ledger.Types[name])); SaveState();
        }
        pins = Preflight();
        foreach (var expected in ledger.Groups.Values.OrderByDescending(g => g.Path.Length))
        {
            if (!pins.Groups.TryGetValue(expected.Path, out var pin)) continue;
            var current = ResolveGroup(expected);
            RecoveryProgram.Require(current != null && object.Equals(current, pin), "Freshly pinned recorded group identity changed.");
            if (current is PlcBlockUserGroup block)
                RecoveryProgram.Require(block.Blocks.Count == 0 && block.Groups.Count == 0, "Recorded group is not empty; unknown contents are not deleted.");
            else if (current is PlcTypeUserGroup data)
                RecoveryProgram.Require(data.Types.Count == 0 && data.Groups.Count == 0, "Recorded type group is not empty.");
            else throw new InvalidOperationException("Unsupported recorded group.");
            TransactionDelete("Delete empty exact recorded group", () =>
            {
                var adjacent = ResolveGroup(expected);
                RecoveryProgram.Require(adjacent != null && object.Equals(adjacent, current), "Group identity changed inside cleanup transaction.");
                if (adjacent is PlcBlockUserGroup b)
                { RecoveryProgram.Require(b.Blocks.Count == 0 && b.Groups.Count == 0, "Group contents changed before deletion."); b.Delete(); }
                else
                { var t = (PlcTypeUserGroup)adjacent; RecoveryProgram.Require(t.Types.Count == 0 && t.Groups.Count == 0, "Type-group contents changed before deletion."); t.Delete(); }
            }, expected.Path);
            receipts.Add(RecoveryProgram.D("action", "delete-group", "path", expected.Path)); SaveState();
        }
        pins = Preflight();
        if (pins.Folder != null)
        {
            var current = project.ProjectLibrary.TypeFolder.Folders.Find(options.Prefix + "Types");
            RecoveryProgram.Require(current != null && object.Equals(current, pins.Folder) && current.Types.Count == 0 && current.Folders.Count == 0, "Recorded library folder identity/contents changed.");
            TransactionDelete("Delete empty recorded library folder", () =>
            {
                var adjacent = project.ProjectLibrary.TypeFolder.Folders.Find(options.Prefix + "Types");
                RecoveryProgram.Require(adjacent != null && object.Equals(adjacent, current) && adjacent.Types.Count == 0 && adjacent.Folders.Count == 0,
                    "Library folder identity/contents changed inside cleanup transaction.");
                adjacent.Delete();
            }, options.Prefix + "Types");
            receipts.Add(RecoveryProgram.D("action", "delete-library-folder", "name", options.Prefix + "Types")); SaveState();
        }
        pins = Preflight();
        RecoveryProgram.Require(pins.Targets.Count == 0 && pins.Groups.Count == 0 && pins.Types.Count == 0 && pins.Sources.Count == 0 && pins.Folder == null, "Recorded namespace remains.");
        var final = Inventory(); RecoveryProgram.WriteJson(Path.Combine(options.Output, "final-inventory.json"), final);
        return RecoveryProgram.D("namespaceRemoved", true, "receipts", receipts, "inventory", final, "projectSaved", false, "globalLibraryMutated", false);
    }
    private void TransactionDelete(string name, Action action, string path)
    {
        Verify();
        using (var access = RecoveryProgram.Step("Cleanup ExclusiveAccess", () => portal.ExclusiveAccess("Delete only explicitly authorised recorded probe fixtures")))
        using (var transaction = RecoveryProgram.Step("Cleanup Transaction begin", () => access.Transaction(project, "Explicit recorded fixture cleanup")))
        {
            Mutate(name, action, RecoveryProgram.D("recordedPath", path, "authority", "manifest names/GUIDs/structure plus fresh handle"));
            RecoveryProgram.Require(transaction.CanCommit, "Cleanup transaction cannot commit.");
            transaction.CommitOnDispose();
        }
        RecoveryProgram.Emit(RecoveryProgram.D("event", "progress", "id", RecoveryProgram.CommandId, "step", "Cleanup Transaction disposed", "boundary", "after", "path", path));
    }
    private IEngineeringServiceProvider Resolve(ExpectedTarget target)
    {
        Verify(); var plc = plcs.Single(p => p.Name == target.Plc); var pieces = target.Path.Substring((target.Plc + (target.Kind == "UDT" ? "/Types/" : "/Blocks/")).Length).Split('/');
        if (target.Kind == "UDT")
        { PlcTypeGroup group = plc.TypeGroup; foreach (var segment in pieces.Take(pieces.Length - 1)) { group = group.Groups.Find(segment); if (group == null) return null; } return group.Types.Find(target.Name); }
        else
        { PlcBlockGroup group = plc.BlockGroup; foreach (var segment in pieces.Take(pieces.Length - 1)) { group = group.Groups.Find(segment); if (group == null) return null; } return group.Blocks.Find(target.Name); }
    }
    private IEngineeringObject ResolveGroup(ExpectedGroup expected)
    {
        Verify(); var plc = plcs.Single(p => p.Name == expected.Plc); var pieces = expected.Path.Substring((expected.Plc + (expected.Kind == "type" ? "/Types/" : "/Blocks/")).Length).Split('/');
        if (expected.Kind == "type") { PlcTypeGroup group = plc.TypeGroup; foreach (var part in pieces) { group = group.Groups.Find(part); if (group == null) return null; } return group; }
        else { PlcBlockGroup group = plc.BlockGroup; foreach (var part in pieces) { group = group.Groups.Find(part); if (group == null) return null; } return group; }
    }
    private object Inventory()
    {
        Verify(); var current = Baseline();
        return RecoveryProgram.D("complete", true, "portalPid", options.Pid, "projectPath", project.Path.FullName, "projectIsModified", project.IsModified,
            "library", RecoveryProgram.D("path", library.Path.FullName, "isReadOnly", library.IsReadOnly, "isModified", library.IsModified, "openedByHelper", openedLibrary),
            "baseline", current, "originalBaselineSha256", ledger.BaselineHash, "matchesOriginalBaseline", RecoveryProgram.Canonical(current) == RecoveryProgram.Canonical(ledger.Baseline),
            "recordedNamespace", pins.Describe());
    }
    private object Baseline()
    {
        var rows = new List<object>();
        foreach (var plc in plcs.OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            var owners = plcOwners.Where(pair => object.Equals(pair.Item1, plc)).Select(pair => pair.Item2).ToArray();
            RecoveryProgram.Require(owners.Length == 1, "PLC owner evidence changed.");
            RecoveryProgram.Step("Read current structural PLC inventory", () => rows.Add(RecoveryProgram.D("device", owners[0].Name, "name", plc.Name,
                "blocks", Blocks(plc.BlockGroup, plc.Name + "/Blocks"), "types", Types(plc.TypeGroup, plc.Name + "/Types"),
                "externalSources", plc.ExternalSourceGroup.ExternalSources.Select(s => s.Name).OrderBy(s => s, StringComparer.Ordinal).ToArray())), RecoveryProgram.D("plc", plc.Name));
        }
        return RecoveryProgram.D("plcs", rows, "projectLibrary", Library(project.ProjectLibrary.TypeFolder, ""), "globalLibrary", Library(library.TypeFolder, ""));
    }
    private static object Blocks(PlcBlockGroup g, string path) => RecoveryProgram.D("path", path, "blocks", g.Blocks.OrderBy(b => b.Name, StringComparer.Ordinal).Select(b => RecoveryProgram.D("name", b.Name, "kind", b.GetType().Name)).ToArray(),
        "groups", g.Groups.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => Blocks(c, path + "/" + c.Name)).ToArray());
    private static object Types(PlcTypeGroup g, string path) => RecoveryProgram.D("path", path, "types", g.Types.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t => t.Name).ToArray(),
        "groups", g.Groups.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => Types(c, path + "/" + c.Name)).ToArray());
    private static object Library(LibraryTypeFolder f, string path) => RecoveryProgram.D("path", path, "types", f.Types.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t => RecoveryProgram.D("name", t.Name, "guid", t.Guid.ToString("D"),
        "versions", t.Versions.Select(v => RecoveryProgram.D("guid", v.Guid.ToString("D"), "number", v.VersionNumber.ToString(), "state", v.State.ToString(), "isDefault", v.IsDefault)).ToArray())).ToArray(),
        "folders", f.Folders.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => Library(c, path + "/" + c.Name)).ToArray());
    public void Dispose()
    {
        if (portal == null) return;
        try
        {
            if (openedLibrary && library != null && !lost)
            {
                RecoveryProgram.Require(library.IsReadOnly && !library.IsModified, "Helper-owned library mode/modified state changed; no close attempted.");
                RecoveryProgram.Step("Close only helper-owned read-only global library", () => library.Close());
            }
        }
        finally { portal.Confirmation -= Confirmation; portal.Disposed -= Disposed; portal.Dispose(); portal = null; }
    }
    private sealed class ScopePins
    {
        internal readonly Dictionary<string, IEngineeringServiceProvider> Targets = new Dictionary<string, IEngineeringServiceProvider>(StringComparer.Ordinal);
        internal readonly Dictionary<string, IEngineeringObject> Groups = new Dictionary<string, IEngineeringObject>(StringComparer.Ordinal);
        internal readonly Dictionary<string, PlcExternalSource> Sources = new Dictionary<string, PlcExternalSource>(StringComparer.Ordinal);
        internal readonly Dictionary<string, LibraryType> Types = new Dictionary<string, LibraryType>(StringComparer.Ordinal);
        internal LibraryTypeUserFolder Folder;
        internal readonly List<object> Verifications = new List<object>();
        internal object Describe() => RecoveryProgram.D("targets", Targets.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray(), "groups", Groups.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray(),
            "sources", Sources.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray(), "types", Types.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray(), "libraryFolder", Folder == null ? null : Folder.Name, "verifications", Verifications);
    }
}
