using System;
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
using System.Xml;
using System.Xml.Linq;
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

internal static class Program
{
    internal const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48";
    internal static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 512 };
    private static readonly object OutputLock = new object();
    private static StreamWriter journal;
    internal static object CommandId;
    internal static string CurrentCase;
    static Program()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
        {
            var name = new AssemblyName(args.Name);
            if (!name.Name.StartsWith("Siemens.Engineering.", StringComparison.Ordinal)) return null;
            var path = Path.Combine(ApiPath, name.Name + ".dll");
            if (!File.Exists(path)) return null;
            var loaded = Assembly.LoadFrom(path);
            if (name.FullName != loaded.GetName().FullName) throw new FileLoadException("Installed Openness identity mismatch.", path);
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
            var options = Options.Parse(args);
            Require(File.Exists(options.Project) && File.Exists(options.Library), "Explicit project/library files must exist.");
            if (Directory.Exists(options.Output) && Directory.EnumerateFileSystemEntries(options.Output).Any())
                throw new ArgumentException("--output must be fresh or empty.");
            Directory.CreateDirectory(options.Output);
            using (var log = new StreamWriter(new FileStream(Path.Combine(options.Output, "journal.jsonl"), FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false)) { AutoFlush = true })
            {
                journal = log;
                try { return Serve(options); }
                catch (Exception error) { Emit(D("event", "fatal", "error", Error(error))); return 1; }
                finally { journal = null; }
            }
        }
        catch (Exception error) { Emit(D("event", "fatal", "error", Error(error))); return 1; }
        finally { journal = null; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Serve(Options options) { using (var server = new NativeServer(options)) return server.Loop(); }
    internal static Dictionary<string, object> D(params object[] values)
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        for (var i = 0; i < values.Length; i += 2) result.Add((string)values[i], values[i + 1]);
        return result;
    }
    internal static void Emit(Dictionary<string, object> value)
    {
        value["utc"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        lock (OutputLock)
        {
            var line = Json.Serialize(value);
            journal?.WriteLine(line);
            journal?.Flush();
            Console.WriteLine(line);
            Console.Out.Flush();
        }
    }
    internal static void Progress(string step, string boundary, object detail = null)
    { Emit(D("event", "progress", "id", CommandId, "caseId", CurrentCase, "step", step, "boundary", boundary, "detail", detail)); }
    internal static T Step<T>(string step, Func<T> action)
    {
        Progress(step, "before");
        try { var result = action(); Progress(step, "after"); return result; }
        catch (Exception error) { Progress(step, "exception", Error(error)); throw; }
    }
    internal static void Step(string step, Action action) { Step(step, () => { action(); return true; }); }
    internal static object Error(Exception error)
    {
        var chain = new List<object>();
        for (var current = error; current != null && chain.Count < 8; current = current.InnerException)
            chain.Add(D("type", current.GetType().FullName, "hresult", current.HResult,
                "message", current.Message == null ? null : current.Message.Substring(0, Math.Min(current.Message.Length, 4000))));
        return D("type", error.GetType().FullName, "message", error.Message, "chain", chain);
    }
    internal static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    internal static string Text(IDictionary<string, object> value, string key, string fallback = null)
    {
        if (!value.TryGetValue(key, out var found)) return fallback;
        if (!(found is string text) || string.IsNullOrWhiteSpace(text)) throw new ArgumentException(key + " must be nonblank text.");
        return text;
    }
    internal static bool SamePath(string first, string second) =>
        string.Equals(Path.GetFullPath(first).TrimEnd('\\', '/'), Path.GetFullPath(second).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    internal static void WriteJson(string path, object value)
    {
        using (var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false)))
            writer.Write(Json.Serialize(value));
    }
    internal static string Hash(string text) { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant(); }
    internal static bool NeedsDiagnosticCompile(string operation, string route, string expectedKind, object snapshot, bool lost)
    {
        if (lost || operation != "content" || route == "source" || !(snapshot is IDictionary<string, object> state)) return false;
        return state.TryGetValue("complete", out var complete) && Equals(complete, false)
            && state.TryGetValue("exists", out var exists) && Equals(exists, true)
            && state.TryGetValue("actualKind", out var kind) && Equals(kind, expectedKind)
            && state.TryGetValue("contentReadBackComplete", out var content) && Equals(content, false);
    }
    internal static object SelectReadback(object immediate, object diagnostic, out string stage)
    {
        if (diagnostic is IDictionary<string, object> observed && observed.TryGetValue("complete", out var complete) && Equals(complete, true))
        { stage = "diagnosticCompile"; return diagnostic; }
        stage = immediate is IDictionary<string, object> original && original.TryGetValue("complete", out var known) && Equals(known, true)
            ? "immediate" : "immediateIncomplete";
        return immediate;
    }
    private static int SelfTest()
    {
        var good = new[] { "--pid", "12345", "--project", @"C:\Disposable\Project\Project.ap21", "--library", @"C:\Disposable\Library\Library.al21",
            "--output", @"C:\ProbeResults\self-test", "--run-id", "abc12345" };
        Options.Parse(good);
        var refused = 0;
        foreach (var change in new[] { new[] { "--pid", "0" }, new[] { "--project", "relative.ap21" },
            new[] { "--library", @"C:\Disposable\bad.txt" }, new[] { "--run-id", "../bad" }, new[] { "--output", "relative-output" } })
        {
            var modified = (string[])good.Clone(); modified[Array.IndexOf(modified, change[0]) + 1] = change[1];
            try { Options.Parse(modified); throw new Exception("Unsafe option accepted."); }
            catch (ArgumentException) { refused++; }
        }
        var immediate = D("complete", false, "exists", true, "actualKind", "FB", "contentReadBackComplete", false,
            "markerPresent", null, "error", "An arbitrary export error; no message classification.");
        var original = Json.Serialize(immediate);
        Require(NeedsDiagnosticCompile("content", "xml", "FB", immediate, false), "Known exact-kind incomplete content must permit a diagnostic compile.");
        Require(!NeedsDiagnosticCompile("content", "xml", "FB", immediate, true)
            && !NeedsDiagnosticCompile("content", "xml", "FC", immediate, false)
            && !NeedsDiagnosticCompile("delete", "xml", "FB", immediate, false)
            && !NeedsDiagnosticCompile("content", "source", "FB", immediate, false), "Diagnostic compile scope broadened.");
        var unknown = new Dictionary<string, object>(immediate); unknown["exists"] = null;
        Require(!NeedsDiagnosticCompile("content", "xml", "FB", unknown, false), "Unknown target existence permitted diagnostic compile.");
        unknown = new Dictionary<string, object>(immediate); unknown["contentReadBackComplete"] = null;
        Require(!NeedsDiagnosticCompile("content", "xml", "FB", unknown, false), "Unknown readback state permitted diagnostic compile.");
        var diagnostic = D("complete", true, "exists", true, "actualKind", "FB", "contentReadBackComplete", true, "markerPresent", true);
        Require(object.ReferenceEquals(SelectReadback(immediate, diagnostic, out var stage), diagnostic) && stage == "diagnosticCompile"
            && Json.Serialize(immediate) == original, "Diagnostic selection changed immediate native evidence.");
        Require(object.ReferenceEquals(SelectReadback(immediate, D("complete", false), out stage), immediate) && stage == "immediateIncomplete",
            "Incomplete diagnostic evidence replaced the preserved immediate snapshot.");
        Emit(D("event", "self-test", "ok", true, "refused", refused, "diagnosticReadbackChecks", 9, "nativeCalls", 0));
        return 0;
    }
}
internal sealed class Options
{
    internal int Pid;
    internal string Project, Library, Output, RunId;
    internal string Prefix => "PR245Native_" + RunId + "_";
    internal static Options Parse(string[] args)
    {
        if (args.Length % 2 != 0) throw new ArgumentException("Expected key/value options.");
        var allowed = new HashSet<string>(new[] { "--pid", "--project", "--library", "--output", "--run-id" }, StringComparer.Ordinal);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2)
            if (!allowed.Contains(args[i]) || values.ContainsKey(args[i])) throw new ArgumentException("Unknown/duplicate option.");
            else values.Add(args[i], args[i + 1]);
        if (values.Count != allowed.Count) throw new ArgumentException("All five target/output options are required.");
        if (!int.TryParse(values["--pid"], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid <= 0)
            throw new ArgumentException("--pid must be a positive exact Portal PID.");
        var project = values["--project"]; var library = values["--library"]; var output = values["--output"];
        if (!Path.IsPathRooted(project) || !string.Equals(Path.GetExtension(project), ".ap21", StringComparison.OrdinalIgnoreCase)
            || !Path.IsPathRooted(library) || !string.Equals(Path.GetExtension(library), ".al21", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Explicit absolute .ap21 project and .al21 global-library paths are required.");
        if (!Path.IsPathRooted(output)) throw new ArgumentException("--output must be an explicit fresh absolute directory.");
        var run = values["--run-id"];
        if (!Regex.IsMatch(run, @"\A[A-Za-z0-9]{4,12}\z", RegexOptions.CultureInvariant)) throw new ArgumentException("run-id must be 4-12 ASCII letters/digits.");
        return new Options { Pid = pid, Project = Path.GetFullPath(project), Library = Path.GetFullPath(library), Output = Path.GetFullPath(output), RunId = run };
    }
}
internal sealed class NativeServer : IDisposable
{
    private readonly Options options;
    private readonly Dictionary<string, Case> cases = new Dictionary<string, Case>(StringComparer.Ordinal);
    private readonly HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<object> confirmations = new List<object>();
    private TiaPortal portal;
    private Project project;
    private UserGlobalLibrary library;
    private bool openedLibrary;
    private bool portalLost;
    private bool unexpectedConfirmation;
    private bool confirmationSubscribed;
    private string ownedStep;
    private static readonly HashSet<string> OwnedConfirmationSteps = new HashSet<string>(new[] {
        "fixture:create-source", "fixture:generate", "fixture:import", "fixture:convert-delete", "fixture:convert-create", "fixture:release", "fixture:edit",
        "candidate:xml-import", "candidate:source-create", "candidate:source-generate", "candidate:simatic-import", "candidate:delete", "candidate:delete-group",
        "cleanup:delete-object", "cleanup:delete-type", "cleanup:delete-group", "cleanup:delete-source", "diagnostic:compile" }, StringComparer.Ordinal);
    private object originalBaseline;
    private LibraryTypeUserFolder typeFolder;
    private int observations;
    private List<Tuple<string, PlcSoftware>> plcCache;
    internal NativeServer(Options options)
    {
        this.options = options;
        try
        {
        var processes = Program.Step("Find exact Portal PID", () => TiaPortal.GetProcesses().Where(p => p.Id == options.Pid).ToArray());
        Program.Require(processes.Length == 1, "The exact Portal PID is not available.");
        portal = Program.Step("Attach exact Portal PID", () => processes[0].Attach());
        portal.Disposed += PortalDisposed;
        using (OwnConfirmationScope("startup"))
        {
        project = ResolveProject();
        library = Program.Step("Find supplied global library", () => portal.GlobalLibraries.OfType<UserGlobalLibrary>()
            .SingleOrDefault(l => Program.SamePath(l.Path.FullName, options.Library)));
        if (library == null)
        {
            library = Program.Step("Open supplied global library read-only", () => portal.GlobalLibraries.Open(new FileInfo(options.Library), OpenMode.ReadOnly));
            openedLibrary = true;
        }
        Program.Require(library.IsReadOnly, "Supplied Library1 must be read-only; a borrowed writable handle will not be changed.");
        Verify();
        originalBaseline = TreeInventory();
        Program.WriteJson(Path.Combine(options.Output, "original-baseline.json"), originalBaseline);
        }
        }
        catch
        {
            try { Dispose(); }
            catch (Exception cleanup) { Program.Emit(Program.D("event", "startup-cleanup-error", "error", Program.Error(cleanup))); }
            throw;
        }
    }
    private void PortalDisposed(object sender, EventArgs args) { portalLost = true; Program.Progress("Portal Disposed event", "observed"); }
    private void Confirmation(object sender, ConfirmationEventArgs args)
    {
        var owned = Program.CurrentCase != null && cases.ContainsKey(Program.CurrentCase) && ownedStep != null && OwnedConfirmationSteps.Contains(ownedStep);
        ConfirmationResult? response = owned && args.Choices.HasFlag(ConfirmationChoices.Yes) ? ConfirmationResult.Yes
            : owned && args.Choices.HasFlag(ConfirmationChoices.Ok) ? ConfirmationResult.Ok
            : args.Choices.HasFlag(ConfirmationChoices.No) ? ConfirmationResult.No
            : args.Choices.HasFlag(ConfirmationChoices.Cancel) ? ConfirmationResult.Cancel
            : args.Choices.HasFlag(ConfirmationChoices.Abort) ? ConfirmationResult.Abort : (ConfirmationResult?)null;
        var declined = response == ConfirmationResult.No || response == ConfirmationResult.Cancel || response == ConfirmationResult.Abort;
        if (!owned || declined || !response.HasValue) unexpectedConfirmation = true;
        var record = Program.D("caption", args.Caption, "text", args.Text, "detailText", args.DetailText,
            "choices", args.Choices.ToString(), "response", response?.ToString(), "source", owned ? "authorised-owned-step" : "unexpected-confirmation-refused",
            "ownedStep", ownedStep, "helperDeclined", declined, "unexpected", !owned, "id", Program.CommandId, "caseId", Program.CurrentCase);
        lock (confirmations) confirmations.Add(record);
        Program.Progress("Openness Confirmation event", "observed", record);
        if (response.HasValue) args.Result = response.Value;
        else throw new InvalidOperationException("Unexpected confirmation has no refusal choice; no answer was supplied.");
        Program.Progress("Openness Confirmation response", "after", Program.D("result", args.Result.ToString()));
    }
    private Project ResolveProject()
    {
        Program.Require(!portalLost && portal.GetCurrentProcess().Id == options.Pid, "Exact Portal attachment was lost.");
        var all = portal.Projects.ToArray();
        Program.Require(all.Length == 1 && Program.SamePath(all[0].Path.FullName, options.Project), "Portal must contain only the exact already-open approved project.");
        return all[0];
    }
    private void Verify()
    {
        var current = ResolveProject();
        Program.Require(object.Equals(current, project), "Approved project owner changed.");
        var currentLibrary = portal.GlobalLibraries.OfType<UserGlobalLibrary>().SingleOrDefault(l => Program.SamePath(l.Path.FullName, options.Library));
        Program.Require(currentLibrary != null && object.Equals(currentLibrary, library) && library.IsReadOnly, "Exact read-only global library owner changed.");
    }
    // Only the helper's own synchronous work may divert Portal confirmations.
    // While waiting on stdin there is no Confirmation subscriber, so another client uses native UI.
    private IDisposable OwnConfirmationScope(string purpose)
    {
        Program.Require(portal != null && !confirmationSubscribed, "Confirmation scope must be fresh and non-nested.");
        portal.Confirmation += Confirmation;
        confirmationSubscribed = true;
        var scope = new ConfirmationScope(this, purpose);
        try
        {
            Program.Progress("Helper Confirmation subscription", "subscribed", Program.D("scope", purpose));
            return scope;
        }
        catch { scope.Dispose(); throw; }
    }
    private void ReleaseConfirmation(string purpose)
    {
        if (!confirmationSubscribed) return;
        portal.Confirmation -= Confirmation;
        confirmationSubscribed = false;
        Program.Progress("Helper Confirmation subscription", "unsubscribed", Program.D("scope", purpose));
    }
    private void RequireIdleConfirmationPolicy()
    {
        Program.Require(!confirmationSubscribed, "Do not emit a response or wait on stdin while Confirmation is subscribed.");
    }
    private sealed class ConfirmationScope : IDisposable
    {
        private NativeServer owner;
        private readonly string purpose;
        internal ConfirmationScope(NativeServer owner, string purpose) { this.owner = owner; this.purpose = purpose; }
        public void Dispose()
        {
            var current = owner;
            if (current == null) return;
            owner = null;
            current.ReleaseConfirmation(purpose);
        }
    }
    internal int Loop()
    {
        object initialInventory;
        using (OwnConfirmationScope("ready-inventory")) initialInventory = Inventory();
        RequireIdleConfirmationPolicy();
        Program.Emit(Program.D("event", "ready", "stage", "matrix", "portalPid", options.Pid, "projectPath", options.Project, "libraryPath", options.Library,
            "prefix", options.Prefix, "inventory", initialInventory, "confirmationPolicy", "owned-synchronous-work-only"));
        string line;
        while ((line = Console.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            bool exit = false;
            Dictionary<string, object> response = null;
            try
            {
                try
                {
                    using (OwnConfirmationScope("command"))
                    {
                        try
                        {
                            var command = Program.Json.Deserialize<Dictionary<string, object>>(line);
                            Program.Require(command != null && command.ContainsKey("id"), "Command requires an id.");
                            var id = Convert.ToString(command["id"], CultureInfo.InvariantCulture);
                            Program.Require(Regex.IsMatch(id ?? "", @"\A[A-Za-z0-9_.-]{1,120}\z") && ids.Add(id), "Command id is invalid or already consumed; no replay.");
                            Program.CommandId = command["id"]; Program.CurrentCase = Program.Text(command, "caseId");
                            var name = Program.Text(command, "command");
                            Verify();
                            object result;
                            switch (name)
                            {
                                case "inventory": result = Inventory(); break;
                                case "prepare": result = Prepare(command); break;
                                case "run": result = Run(Program.Text(command, "caseId")); break;
                                case "inspect": result = Inspect(Program.Text(command, "caseId")); break;
                                case "cleanup": result = Cleanup(Program.Text(command, "caseId")); break;
                                case "exit": result = Program.D("detaching", true, "projectSaved", false, "borrowedObjectsClosed", false); exit = true; break;
                                default: throw new ArgumentException("Unknown command.");
                            }
                            response = Program.D("event", "response", "id", Program.CommandId, "ok", true, "result", result, "error", null);
                        }
                        catch (Exception error)
                        {
                            if (error is NonRecoverableException) portalLost = true;
                            object partial = null;
                            if (Program.CurrentCase != null && cases.TryGetValue(Program.CurrentCase, out var failedCase))
                            {
                                try { SaveCase(failedCase); partial = CaseResult(failedCase, Program.D("after", Snapshot(failedCase), "nativeAttempted", failedCase.NativeAttempted, "mutationMayHaveOccurred", failedCase.MutationMayHaveOccurred)); }
                                catch (Exception observation) { partial = Program.D("readBackComplete", false, "error", Program.Error(observation)); }
                            }
                            response = Program.D("event", "response", "id", Program.CommandId, "ok", false, "result", partial, "error", Program.Error(error), "portalLost", portalLost);
                        }
                    }
                }
                catch (Exception subscriptionError)
                {
                    // Preserve a captured native outcome if callback release also fails; never emit normal response.
                    Program.Emit(Program.D("event", "confirmation-scope-failed", "nativeResponse", response, "error", Program.Error(subscriptionError), "portalLost", portalLost));
                    throw;
                }
                RequireIdleConfirmationPolicy();
                // All terminal native work finishes before the exit response; outer Dispose becomes a no-op.
                if (exit || portalLost || unexpectedConfirmation) Dispose();
                RequireIdleConfirmationPolicy();
                Program.Emit(response);
                if (portalLost) return 3;
                if (unexpectedConfirmation) return 2;
            }
            finally { Program.CommandId = null; Program.CurrentCase = null; }
            if (exit) break;
            RequireIdleConfirmationPolicy();
        }
        return 0;
    }
    private static IEnumerable<Device> Devices(Project project)
    {
        foreach (Device device in project.Devices) yield return device;
        foreach (DeviceUserGroup group in project.DeviceGroups)
            foreach (var device in Devices(group)) yield return device;
        foreach (Device device in project.UngroupedDevicesGroup.Devices) yield return device;
    }
    private static IEnumerable<Device> Devices(DeviceUserGroup group)
    {
        foreach (Device device in group.Devices) yield return device;
        foreach (DeviceUserGroup child in group.Groups)
            foreach (var device in Devices(child)) yield return device;
    }
    private static IEnumerable<PlcSoftware> Softwares(DeviceItemComposition items)
    {
        foreach (DeviceItem item in items)
        {
            var software = item.GetService<SoftwareContainer>()?.Software as PlcSoftware;
            if (software != null) yield return software;
            foreach (var child in Softwares(item.DeviceItems)) yield return child;
        }
    }
    private List<Tuple<string, PlcSoftware>> Plcs(bool refresh = false)
    {
        if (!refresh && plcCache != null) return plcCache;
        Program.Progress("Discover PLC software handles", "before");
        var result = new List<Tuple<string, PlcSoftware>>();
        foreach (var device in Devices(project))
            foreach (var software in Softwares(device.DeviceItems))
                if (!result.Any(p => object.Equals(p.Item2, software))) result.Add(Tuple.Create(device.Name, software));
        plcCache = result;
        Program.Progress("Discover PLC software handles", "after", Program.D("plcs", result.Select(p => p.Item2.Name).ToArray()));
        return result;
    }
    private PlcSoftware SelectedPlc()
    {
        var matches = Plcs().Where(p => p.Item2.Name == "PLC_1").ToArray();
        Program.Require(matches.Length == 1, "Exactly one canonical PLC software named PLC_1 is required.");
        return matches[0].Item2;
    }
    private static object BlockTree(PlcBlockGroup group, string path)
    {
        return Program.D("path", path, "blocks", group.Blocks.OrderBy(b => b.Name, StringComparer.Ordinal).Select(b => Program.D("name", b.Name, "kind", b.GetType().Name)).ToArray(),
            "groups", group.Groups.OrderBy(g => g.Name, StringComparer.Ordinal).Select(g => BlockTree(g, path + "/" + g.Name)).ToArray());
    }
    private static object TypeTree(PlcTypeGroup group, string path)
    {
        return Program.D("path", path, "types", group.Types.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t => t.Name).ToArray(),
            "groups", group.Groups.OrderBy(g => g.Name, StringComparer.Ordinal).Select(g => TypeTree(g, path + "/" + g.Name)).ToArray());
    }
    private static object LibraryTree(LibraryTypeFolder folder, string path)
    {
        return Program.D("path", path, "types", folder.Types.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t => Program.D("name", t.Name, "guid", t.Guid.ToString("D"),
            "versions", t.Versions.Select(v => Program.D("guid", v.Guid.ToString("D"), "number", v.VersionNumber.ToString(), "state", v.State.ToString(), "isDefault", v.IsDefault)).ToArray())).ToArray(),
            "folders", folder.Folders.OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => LibraryTree(f, path + "/" + f.Name)).ToArray());
    }
    private object TreeInventory()
    {
        Verify();
        var plcRows = new List<object>();
        foreach (var p in Plcs(true).OrderBy(p => p.Item2.Name, StringComparer.Ordinal))
        {
            Program.Progress("Inventory PLC tree", "before", Program.D("plc", p.Item2.Name));
            plcRows.Add(Program.D("device", p.Item1, "name", p.Item2.Name, "blocks", BlockTree(p.Item2.BlockGroup, p.Item2.Name + "/Blocks"),
                "types", TypeTree(p.Item2.TypeGroup, p.Item2.Name + "/Types"), "externalSources", p.Item2.ExternalSourceGroup.ExternalSources.Select(s => s.Name).OrderBy(s => s, StringComparer.Ordinal).ToArray()));
            Program.Progress("Inventory PLC tree", "after", Program.D("plc", p.Item2.Name));
        }
        var local = Program.Step("Inventory project library", () => LibraryTree(project.ProjectLibrary.TypeFolder, ""));
        var global = Program.Step("Inventory supplied read-only global library", () => LibraryTree(library.TypeFolder, ""));
        return Program.D("plcs", plcRows, "projectLibrary", local, "globalLibrary", global);
    }
    private object Inventory()
    {
        var current = TreeInventory();
        var owned = new List<string>();
        foreach (var p in Plcs())
        {
            CollectOwned(p.Item2.BlockGroup, p.Item2.Name + "/Blocks", owned);
            CollectOwned(p.Item2.TypeGroup, p.Item2.Name + "/Types", owned);
        }
        CollectOwned(project.ProjectLibrary.TypeFolder, "ProjectLibrary", owned);
        return Program.D("complete", true, "portalPid", options.Pid, "projectPath", project.Path.FullName, "projectIsModified", project.IsModified,
            "library", Program.D("path", library.Path.FullName, "isReadOnly", library.IsReadOnly, "isModified", library.IsModified, "openedByHelper", openedLibrary),
            "baseline", current, "originalBaselineMatches", Program.Json.Serialize(current) == Program.Json.Serialize(originalBaseline),
            "ownedRemaining", owned.OrderBy(s => s, StringComparer.Ordinal).ToArray());
    }
    private void CollectOwned(PlcBlockGroup group, string path, List<string> found)
    {
        foreach (var b in group.Blocks) if (b.Name.StartsWith(options.Prefix, StringComparison.Ordinal)) found.Add(path + "/" + b.Name);
        foreach (var g in group.Groups) { if (g.Name.StartsWith(options.Prefix, StringComparison.Ordinal)) found.Add(path + "/" + g.Name); CollectOwned(g, path + "/" + g.Name, found); }
    }
    private void CollectOwned(PlcTypeGroup group, string path, List<string> found)
    {
        foreach (var t in group.Types) if (t.Name.StartsWith(options.Prefix, StringComparison.Ordinal)) found.Add(path + "/" + t.Name);
        foreach (var g in group.Groups) { if (g.Name.StartsWith(options.Prefix, StringComparison.Ordinal)) found.Add(path + "/" + g.Name); CollectOwned(g, path + "/" + g.Name, found); }
    }
    private void CollectOwned(LibraryTypeFolder folder, string path, List<string> found)
    {
        foreach (var t in folder.Types) if (t.Name.StartsWith(options.Prefix, StringComparison.Ordinal)) found.Add(path + "/" + t.Name);
        foreach (var f in folder.Folders) { if (f.Name.StartsWith(options.Prefix, StringComparison.Ordinal)) found.Add(path + "/" + f.Name); CollectOwned(f, path + "/" + f.Name, found); }
    }

    private T Owned<T>(Case c, string step, Func<T> action)
    {
        Program.Require(c != null && cases.TryGetValue(c.Id, out var known) && object.ReferenceEquals(c, known)
            && c.GroupName.StartsWith(options.Prefix, StringComparison.Ordinal) && OwnedConfirmationSteps.Contains(step), "Unowned native mutation step.");
        Verify();
        var previous = ownedStep;
        ownedStep = step;
        try
        {
            var result = Program.Step(step, () =>
            {
                if (new[] { "candidate:xml-import", "candidate:source-generate", "candidate:simatic-import", "candidate:delete", "candidate:delete-group" }.Contains(step)) c.NativeAttempted = true;
                if (step.StartsWith("candidate:", StringComparison.Ordinal)) c.MutationMayHaveOccurred = true;
                return action();
            });
            if (new[] { "candidate:xml-import", "candidate:source-generate", "candidate:simatic-import", "candidate:delete", "candidate:delete-group" }.Contains(step))
                c.CandidateReturned = true;
            Program.Require(!unexpectedConfirmation, "An unexpected or declined confirmation makes this command unresolved.");
            return result;
        }
        finally { ownedStep = previous; }
    }
    private void Owned(Case c, string step, Action action) { Owned(c, step, () => { action(); return true; }); }
    private static string SourceText(Target target, string marker)
    {
        var member = marker == null ? "" : "    " + marker + " : Bool;\r\n";
        if (target.Kind == "UDT")
            return "TYPE \"" + target.Name + "\"\r\nVERSION : 0.1\r\n   STRUCT\r\n      ProbeOriginal : Bool;\r\n" + member + "   END_STRUCT;\r\nEND_TYPE\r\n";
        var end = target.Kind == "FB" ? "END_FUNCTION_BLOCK" : "END_FUNCTION";
        var start = target.Kind == "FB" ? "FUNCTION_BLOCK \"" + target.Name + "\"" : "FUNCTION \"" + target.Name + "\" : Void";
        return start + "\r\n{ S7_Optimized_Access := 'TRUE' }\r\nVERSION : 0.1\r\nVAR_OUTPUT\r\n    ProbeOriginal : Bool;\r\n"
            + member + "END_VAR\r\nBEGIN\r\n    #ProbeOriginal := FALSE;\r\n" + (marker == null ? "" : "    #" + marker + " := TRUE;\r\n") + end + "\r\n";
    }
    private static string LadXml(Target target) => LadFixture.Build(target.Kind, target.Name);
    private Case GetCase(string id)
    {
        if (id == null || !cases.TryGetValue(id, out var found)) throw new InvalidOperationException("Unknown case; prepare a new explicit case first.");
        return found;
    }
    private object Prepare(Dictionary<string, object> command)
    {
        var allowed = new HashSet<string>(new[] { "id", "command", "caseId", "kind", "state", "route", "operation", "inWorkSetup", "language", "groupPattern" }, StringComparer.Ordinal);
        Program.Require(command.Keys.All(allowed.Contains), "Unknown prepare field.");
        var id = Program.Text(command, "caseId");
        Program.Require(Regex.IsMatch(id ?? "", @"\A[A-Za-z0-9_-]{1,56}\z") && !cases.ContainsKey(id), "Fresh safe caseId required.");
        var c = new Case { Id = id, Kind = Program.Text(command, "kind", "FB"), State = Program.Text(command, "state", "plain"),
            Route = Program.Text(command, "route", "xml"), Operation = Program.Text(command, "operation", "content"),
            InWorkSetup = Program.Text(command, "inWorkSetup", "initial"), Language = Program.Text(command, "language", "SCL"),
            GroupPattern = Program.Text(command, "groupPattern", "plain") };
        Program.Require(new[] { "FB", "FC", "UDT" }.Contains(c.Kind) && new[] { "plain", "InWork", "Committed" }.Contains(c.State)
            && new[] { "xml", "source", "simaticSD" }.Contains(c.Route) && new[] { "content", "delete", "delete_group" }.Contains(c.Operation)
            && new[] { "initial", "edited" }.Contains(c.InWorkSetup) && new[] { "SCL", "LAD" }.Contains(c.Language), "Unsupported case dimensions.");
        Program.Require(c.State == "InWork" || c.InWorkSetup == "initial", "Edited preparation is only an InWork variant.");
        Program.Require(c.Language != "LAD" || c.Kind != "UDT" && c.Route == "xml", "LAD is optional block XML only.");
        Program.Require(c.Route != "simaticSD" || c.Kind != "UDT" && c.Operation == "content", "SimaticSD route is block content only.");
        Program.Require(c.Operation != "delete" || c.Kind != "UDT", "UDT delete is not a public PLC route.");
        Program.Require(c.Operation != "delete_group" || new[] { "plain", "committed", "inWorkFB", "inWorkFC" }.Contains(c.GroupPattern), "Unknown group pattern.");
        var token = Program.Hash(id).Substring(0, 10);
        c.GroupName = options.Prefix + "G" + token;
        c.Directory = Path.Combine(options.Output, "cases", id);
        c.Marker = "ProbeAdded_" + token;
        c.Plc = SelectedPlc();
        c.PlcName = c.Plc.Name;
        Program.Require(!cases.Values.Any(x => x.GroupName == c.GroupName) && !Directory.Exists(c.Directory), "Case namespace was already used.");
        Program.Require(c.Plc.BlockGroup.Groups.Find(c.GroupName) == null && c.Plc.TypeGroup.Groups.Find(c.GroupName) == null, "Fresh case group already exists.");
        cases.Add(id, c);
        Directory.CreateDirectory(c.Directory);
        Program.CurrentCase = c.Id;
        SaveCase(c);
        try
        {
            if (c.Kind == "UDT" && c.Operation != "delete_group")
                c.TypeGroup = Owned(c, "fixture:import", () => c.Plc.TypeGroup.Groups.Create(c.GroupName));
            else
                c.BlockGroup = Owned(c, "fixture:import", () => c.Plc.BlockGroup.Groups.Create(c.GroupName));
            if (c.Operation == "delete_group")
            {
                c.NestedName = options.Prefix + "N" + token;
                c.NestedGroup = Owned(c, "fixture:import", () => c.BlockGroup.Groups.Create(c.NestedName));
                if (c.GroupPattern == "plain" || c.GroupPattern == "committed")
                {
                    AddTarget(c, "FB", c.GroupPattern == "plain" ? "plain" : "Committed", false, "A");
                    AddTarget(c, "FC", c.GroupPattern == "plain" ? "plain" : "Committed", true, "B");
                }
                else
                {
                    AddTarget(c, c.GroupPattern == "inWorkFB" ? "FB" : "FC", "plain", false, "A");
                    AddTarget(c, c.GroupPattern == "inWorkFB" ? "FC" : "FB", "Committed", false, "B");
                    AddTarget(c, c.GroupPattern == "inWorkFB" ? "FB" : "FC", "InWork", true, "C");
                }
            }
            else AddTarget(c, c.Kind, c.State, false, "A");
            c.PreparationPath = c.InWorkSetup == "edited" ? "fresh-source->compile->project-type-conversion->compile->release-0.0.1->Edit(instance)->compile"
                : c.State == "plain" && c.Operation != "delete_group" ? "fresh-source-or-LAD-XML->compile"
                : "fresh-source->compile->project-type-conversion->compile" + (c.State == "Committed" ? "->release-0.0.1->compile" : "");
            if (c.Operation == "content") PrepareContent(c);
            c.Before = Snapshot(c);
            Program.Require(IsComplete(c.Before), "Prepared fixture readback is incomplete.");
            foreach (var target in c.Targets)
            {
                var observed = SnapshotLeaf(c, target, "prepared");
                Program.Require((bool)observed["exists"] && (bool)observed["complete"] && !(bool)observed["markerPresent"], "Fresh fixture is not exportable or already has the marker.");
                Program.Require(target.State == "plain" ? observed["linked"] is bool linked && !linked
                    : observed["linked"] is bool isLinked && isLinked && (string)observed["versionState"] == target.State, "Actual prepared linkage/state differs from case metadata.");
            }
            c.Prepared = true;
            SaveCase(c);
            return CaseResult(c, Program.D("prepared", true, "supported", true, "before", c.Before, "after", c.Before, "readBackComplete", true,
                "nativeAttempted", false, "mutationMayHaveOccurred", false, "preparationMutationOccurred", true,
                "compileReceipts", c.CompileReceipts, "tempSourceCleanup", c.SourceCleanup));
        }
        catch (Exception error)
        {
            if (error is NonRecoverableException) portalLost = true;
            c.PreparationError = Program.Error(error);
            SaveCase(c);
            Program.Progress("Preparation failed; candidate was not called", "observed", c.PreparationError);
            throw;
        }
    }
    private void AddTarget(Case c, string kind, string state, bool nested, string suffix)
    {
        var target = new Target { Kind = kind, State = state, Nested = nested, Name = options.Prefix + "O" + Program.Hash(c.Id).Substring(0, 10) + suffix + kind };
        c.Targets.Add(target);
        Program.Require(FindAnywhere(target.Name).Count == 0, "Target name already exists anywhere in the project.");
        SaveCase(c);
        if (c.Language == "LAD")
        {
            var xml = Path.Combine(c.Directory, target.Name + "-initial.xml");
            File.WriteAllText(xml, LadXml(target), new UTF8Encoding(false));
            Owned(c, "fixture:import", () => BlockGroup(c, target).Blocks.Import(new FileInfo(xml), ImportOptions.None));
        }
        else GenerateSource(c, target, SourceText(target, null), false);
        var obj = Resolve(c, target);
        Program.Require(obj != null && CorrectKind(obj, kind), "Initial generation did not create the exact target kind.");
        Compile(c, obj, "prepare-before-conversion");
        if (state != "plain")
        {
            ConvertType(c, target);
            Compile(c, Resolve(c, target), "prepare-linked");
            if (state == "Committed" || c.InWorkSetup == "edited")
            {
                Release(c, target, "fixture:release");
                Compile(c, Resolve(c, target), "prepare-released");
            }
            if (state == "InWork" && c.InWorkSetup == "edited")
            {
                var info = Resolve(c, target).GetService<LibraryTypeInstanceInfo>();
                Program.Require(info != null, "Released fixture linkage is missing before Edit.");
                Owned(c, "fixture:edit", () => info.LibraryTypeVersion.Edit(info));
                Compile(c, Resolve(c, target), "prepare-edited");
            }
        }
        target.PreparedLink = Link(Resolve(c, target));
    }
    private PlcBlockUserGroup BlockGroup(Case c, Target t)
    {
        var root = c.Plc.BlockGroup.Groups.Find(c.GroupName);
        Program.Require(root != null && object.Equals(root, c.BlockGroup), "Owned block-group identity changed.");
        if (!t.Nested) return root;
        return root.Groups.Find(c.NestedName) ?? throw new InvalidOperationException("Owned nested group is missing.");
    }
    private PlcTypeUserGroup TypeGroup(Case c)
    {
        var group = c.Plc.TypeGroup.Groups.Find(c.GroupName);
        Program.Require(group != null && object.Equals(group, c.TypeGroup), "Owned type-group identity changed.");
        return group;
    }
    private IEngineeringServiceProvider Resolve(Case c, Target target)
    {
        Verify();
        Program.Require(object.Equals(SelectedPlc(), c.Plc), "Selected PLC identity changed.");
        return target.Kind == "UDT" ? (IEngineeringServiceProvider)TypeGroup(c).Types.Find(target.Name) : BlockGroup(c, target).Blocks.Find(target.Name);
    }
    private static bool CorrectKind(IEngineeringServiceProvider obj, string kind) =>
        kind == "FB" ? obj is FB : kind == "FC" ? obj is FC : obj is PlcType;
    private object GenerateSource(Case c, Target target, string text, bool candidate)
    {
        var label = (candidate ? "candidate" : "prepare") + "-" + target.Name;
        var file = Path.Combine(c.Directory, label + (target.Kind == "UDT" ? ".udt" : ".scl"));
        File.WriteAllText(file, text, new UTF8Encoding(false));
        var sourceName = options.Prefix + "S" + Program.Hash(c.Id + target.Name + label).Substring(0, 12);
        Program.Require(c.Plc.ExternalSourceGroup.ExternalSources.Find(sourceName) == null, "Temporary source name already exists.");
        c.SourceNames.Add(sourceName);
        SaveCase(c);
        PlcExternalSource source = null;
        object result = null;
        Exception failure = null;
        try
        {
            source = Owned(c, candidate ? "candidate:source-create" : "fixture:create-source",
                () => c.Plc.ExternalSourceGroup.ExternalSources.CreateFromFile(sourceName, file));
            var group = target.Kind == "UDT" ? (object)TypeGroup(c) : BlockGroup(c, target);
            var parameter = target.Kind == "UDT" ? typeof(PlcTypeUserGroup) : typeof(PlcBlockUserGroup);
            var method = typeof(PlcExternalSource).GetMethod("GenerateBlocksFromSource", new[] { parameter, typeof(GenerateBlockOption) });
            Program.Require(method != null, "Installed source generation overload is unavailable.");
            result = Owned(c, candidate ? "candidate:source-generate" : "fixture:generate", () =>
            {
                try { return method.Invoke(source, new[] { group, (object)GenerateBlockOption.None }); }
                catch (TargetInvocationException error) when (error.InnerException != null)
                { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
            });
            return result;
        }
        catch (Exception error) { failure = error; if (error is NonRecoverableException) portalLost = true; throw; }
        finally
        {
            if (source != null && !portalLost)
            {
                object cleanupError = null;
                try
                {
                    var current = c.Plc.ExternalSourceGroup.ExternalSources.Find(sourceName);
                    Program.Require(current != null && object.Equals(current, source), "Temporary source identity changed; no deletion attempted.");
                    Owned(c, "cleanup:delete-source", () => current.Delete());
                    Program.Require(c.Plc.ExternalSourceGroup.ExternalSources.Find(sourceName) == null, "Native source deletion returned but the node remains.");
                }
                catch (Exception error) { cleanupError = Program.Error(error); if (failure == null && !candidate) throw; }
                finally
                {
                    c.SourceCleanup.Add(Program.D("name", sourceName, "requestFile", file,
                        "deleted", cleanupError == null, "error", cleanupError, "candidate", candidate, "transaction", "none (production source cleanup parity)"));
                }
            }
            else if (source == null || portalLost)
                c.SourceCleanup.Add(Program.D("name", sourceName, "requestFile", file, "deleted", (bool?)null,
                    "error", portalLost ? "Portal lost; no source cleanup calls attempted." : "Create did not return an identity; cleanup requires explicit inspection.",
                    "candidate", candidate, "transaction", "none"));
        }
    }
    private Dictionary<string, object> Compile(Case c, IEngineeringServiceProvider target, string stage, bool diagnostic = false, Action entered = null)
    {
        var compilable = target?.GetService<ICompilable>();
        if (compilable == null && !diagnostic) compilable = c.Plc.GetService<ICompilable>();
        Program.Require(compilable != null, diagnostic ? "The exact owned target has no ICompilable service; PLC fallback is disabled."
            : "No compilable service exists for the owned target/PLC.");
        var result = diagnostic
            ? Owned(c, "diagnostic:compile", () => { entered?.Invoke(); return compilable.Compile(); })
            : Program.Step("Compile owned fixture: " + stage, () => compilable.Compile());
        var receipt = Program.D("stage", stage, "state", result.State.ToString(), "errors", result.ErrorCount, "warnings", result.WarningCount, "exactTargetOnly", diagnostic);
        c.CompileReceipts.Add(receipt);
        if (!diagnostic) Program.Require(result.ErrorCount == 0, "Fixture compile has errors; not a valid prepared candidate.");
        return receipt;
    }
    private void ConvertType(Case c, Target target)
    {
        if (typeFolder == null)
        {
            var name = options.Prefix + "Types";
            Program.Require(project.ProjectLibrary.TypeFolder.Folders.Find(name) == null, "Owned library folder already exists.");
            typeFolder = Owned(c, "fixture:import", () => project.ProjectLibrary.TypeFolder.Folders.Create(name));
        }
        Program.Require(typeFolder.Types.Find(target.Name) == null, "Owned library type already exists.");
        var dir = new DirectoryInfo(Path.Combine(c.Directory, "conversion-" + target.Name)); dir.Create();
        var original = Resolve(c, target);
        Export(original, new FileInfo(Path.Combine(dir.FullName, target.Name + ".xml")));
        using (var access = Program.Step("Fixture conversion ExclusiveAccess", () => portal.ExclusiveAccess("Prepare independent owned native probe fixture")))
        using (var transaction = Program.Step("Fixture conversion Transaction begin", () => access.Transaction(project, "Convert owned probe type")))
        {
            var current = Resolve(c, target);
            Program.Require(object.Equals(original, current), "Fixture source identity changed before conversion.");
            Owned(c, "fixture:convert-delete", () => DeleteObject(current));
            var transfer = Owned(c, "fixture:convert-create", () => typeFolder.Types.CreateFromDocuments(dir, target.Name,
                target.Kind == "UDT" ? (IEngineeringObject)TypeGroup(c) : BlockGroup(c, target), LibraryImportOptions.None));
            var made = transfer.CreatedType;
            Program.Require(made != null && made.Name == target.Name, "Native conversion did not create the exact owned type.");
            target.TypeGuid = made.Guid.ToString("D");
            SaveCase(c);
            var linked = Resolve(c, target)?.GetService<LibraryTypeInstanceInfo>()?.LibraryTypeVersion;
            Program.Require(linked != null && linked.TypeObject.Guid == made.Guid, "Native conversion did not link the exact owned source.");
            Program.Require(transaction.CanCommit, "Fixture conversion cannot commit.");
            transaction.CommitOnDispose();
            Program.Progress("Fixture conversion commit requested", "after", Program.D("transaction", "CommitOnDispose"));
        }
        Program.Progress("Fixture conversion Transaction disposed", "after");
    }
    private void Release(Case c, Target target, string step)
    {
        var type = OwnedType(target);
        var version = type.Versions.Single(v => v.State == LibraryTypeVersionState.InWork);
        var committed = type.Versions.Where(v => v.State == LibraryTypeVersionState.Committed).Select(v => v.VersionNumber).ToArray();
        var number = committed.Length == 0 ? new Version(0, 0, 1) : new Version(0, 0, committed.Max(v => v.Build) + 1);
        Owned(c, step, () => version.Release(CreateOrReleaseDependenciesMode.DoNotAutomaticallyCreateOrReleaseDependencies, number, "native probe", "owned fixture preparation or cleanup"));
    }
    private LibraryType OwnedType(Target target)
    {
        var type = typeFolder?.Types.Find(target.Name);
        Program.Require(type != null && type.Guid.ToString("D") == target.TypeGuid, "Owned library type identity is unavailable or changed.");
        return type;
    }
    private static void DeleteObject(IEngineeringServiceProvider obj)
    {
        if (obj is PlcType type) type.Delete();
        else if (obj is PlcBlock block) block.Delete();
        else throw new InvalidOperationException("Only owned PLC block/type objects may be deleted.");
    }
    private static void Export(IEngineeringServiceProvider obj, FileInfo file)
    {
        Program.Step("Export exact owned object XML", () =>
        {
            if (obj is PlcType type) type.Export(file, ExportOptions.None);
            else if (obj is PlcBlock block) block.Export(file, ExportOptions.None);
            else throw new InvalidOperationException("Unsupported export target.");
        });
    }
    private void PrepareContent(Case c)
    {
        var target = c.Targets.Single();
        if (c.Route == "source")
        {
            c.Payload = Path.Combine(c.Directory, "candidate-request" + (target.Kind == "UDT" ? ".udt" : ".scl"));
            File.WriteAllText(c.Payload, SourceText(target, c.Marker), new UTF8Encoding(false));
            return;
        }
        if (c.Route == "simaticSD")
        {
            c.Documents = Path.Combine(c.Directory, "candidate-documents"); Directory.CreateDirectory(c.Documents);
            var block = (PlcBlock)Resolve(c, target);
            var result = Program.Step("ExportAsDocuments conditional SimaticSD fixture", () => block.ExportAsDocuments(new DirectoryInfo(c.Documents), target.Name));
            Program.Require(result.State.ToString() == "Success" && Directory.EnumerateFiles(c.Documents).Any(), "Native SimaticSD document export is not supported by this fixture.");
            c.DocumentBase = target.Name;
            c.IntendedChangeKind = "unchangedRoundTrip";
            return;
        }
        c.Payload = Path.Combine(c.Directory, "candidate-request.xml");
        Export(Resolve(c, target), new FileInfo(c.Payload));
        XDocument doc;
        using (var reader = XmlReader.Create(c.Payload, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        foreach (var info in doc.Descendants().Where(e => e.Name.LocalName == "DocumentInfo").ToArray()) info.Remove();
        var sections = doc.Descendants().Single(e => e.Name.LocalName == "Sections" && e.Ancestors().Any(a => a.Name.LocalName == "Interface"));
        var sectionName = target.Kind == "UDT" ? "None" : "Output";
        var section = sections.Elements().Single(e => e.Name.LocalName == "Section" && (string)e.Attribute("Name") == sectionName);
        Program.Require(!sections.Descendants().Any(e => e.Name.LocalName == "Member" && (string)e.Attribute("Name") == c.Marker), "Marker already present.");
        section.Add(new XElement(sections.Name.Namespace + "Member", new XAttribute("Name", c.Marker), new XAttribute("Datatype", "Bool")));
        using (var writer = new StreamWriter(c.Payload, false, new UTF8Encoding(false))) writer.Write(doc.ToString(SaveOptions.DisableFormatting));
    }
    private object Run(string caseId)
    {
        var c = GetCase(caseId);
        Program.Require(c.Prepared && !c.Attempted && !c.Cleaned, "Only one native candidate attempt on a prepared fresh case is allowed.");
        Program.CurrentCase = c.Id;
        var before = Program.Step("Read fresh pre-candidate state", () => Snapshot(c));
        Program.Require(IsComplete(before), "Fresh pre-candidate readback is incomplete.");
        var ownedBefore = Program.Step("Read pre-candidate owned inventory", () => OwnedInventory());
        foreach (var target in c.Targets)
        {
            var leaf = SnapshotLeaf(c, target, "adjacent-before");
            Program.Require((bool)leaf["complete"] && (bool)leaf["exists"] && (string)leaf["actualKind"] == target.Kind
                && !(bool)leaf["markerPresent"], "Target is no longer the exact kind/marker-free prepared object.");
            Program.Require(target.State == "plain" ? leaf["linked"] is bool plain && !plain
                : leaf["linked"] is bool linked && linked && (string)leaf["versionState"] == target.State
                    && SameLink(target.PreparedLink, leaf), "Fresh target library identity/state changed before candidate.");
        }
        c.Attempted = true; SaveCase(c);
        object error = null, nativeResult = null;
        var postProcessingErrors = new List<object>();
        var returned = false;
        var confirmationStart = confirmations.Count;
        try
        {
            if (c.Operation == "delete_group")
            {
                var group = c.Plc.BlockGroup.Groups.Find(c.GroupName);
                Program.Require(group != null && object.Equals(group, c.BlockGroup), "Candidate group owner changed.");
                Owned(c, "candidate:delete-group", () => group.Delete());
            }
            else
            {
                var target = c.Targets.Single();
                var obj = Resolve(c, target);
                if (c.Operation == "delete") Owned(c, "candidate:delete", () => DeleteObject(obj));
                else if (c.Route == "source")
                {
                    nativeResult = GenerateSource(c, target, File.ReadAllText(c.Payload), true);
                }
                else if (c.Route == "simaticSD")
                    nativeResult = Owned(c, "candidate:simatic-import", () => BlockGroup(c, target).Blocks.ImportFromDocuments(new DirectoryInfo(c.Documents), c.DocumentBase, ImportDocumentOptions.Override));
                else if (target.Kind == "UDT")
                    nativeResult = Owned(c, "candidate:xml-import", () => TypeGroup(c).Types.Import(new FileInfo(c.Payload), ImportOptions.Override));
                else
                    nativeResult = Owned(c, "candidate:xml-import", () => BlockGroup(c, target).Blocks.Import(new FileInfo(c.Payload), ImportOptions.Override));
            }
            returned = true;
        }
        catch (Exception failure)
        {
            returned = c.CandidateReturned;
            if (returned) postProcessingErrors.Add(Program.Error(failure)); else error = Program.Error(failure);
            if (failure is NonRecoverableException) portalLost = true;
        }
        object nativeSummary = null, nativeMessages = null;
        string nativeState = null;
        if (!portalLost && returned)
        {
            try
            {
                Program.Step("Read returned native result evidence", () =>
                { nativeSummary = DescribeResult(nativeResult); nativeState = NativeState(nativeResult); nativeMessages = NativeMessages(nativeResult); });
            }
            catch (Exception failure) { postProcessingErrors.Add(Program.Error(failure)); if (failure is NonRecoverableException) portalLost = true; }
        }
        if (c.Operation == "content" && c.Route == "source" && returned && !portalLost)
        {
            try
            {
                var generated = FindAnywhere(c.Targets.Single().Name);
                if (generated.Count == 1) Compile(c, generated[0].Object, "candidate-source-after-generation");
            }
            catch (Exception failure) { postProcessingErrors.Add(Program.Error(failure)); if (failure is NonRecoverableException) portalLost = true; }
        }
        var afterImmediate = Program.Step("Read immediate post-candidate state", () => Snapshot(c));
        object afterDiagnostic = null;
        object diagnosticCompile = null;
        if (c.Operation == "content" && Program.NeedsDiagnosticCompile(c.Operation, c.Route, c.Targets.Single().Kind, afterImmediate, portalLost))
        {
            var target = c.Targets.Single();
            var diagnostic = Program.D("requested", true, "attempted", false, "exactTargetOnly", true, "scopeVerified", false, "receipt", null, "error", null);
            diagnosticCompile = diagnostic;
            try
            {
                // Resolve only the original owned composition and exact object;
                // never compile a different placement or fall back to the PLC.
                var obj = Resolve(c, target);
                Program.Require(obj != null && CorrectKind(obj, target.Kind), "Exact owned target is unavailable for diagnostic compile.");
                var matches = FindAnywhere(target.Name);
                Program.Require(matches.Count == 1 && object.Equals(matches[0].Object, obj)
                    && Equals(((Dictionary<string, object>)afterImmediate)["path"], matches[0].Path), "Diagnostic target identity/path changed after immediate readback.");
                diagnostic["scopeVerified"] = true;
                var receipt = Compile(c, obj, "diagnostic-post-native-readback", true, () => diagnostic["attempted"] = true);
                diagnostic["receipt"] = receipt;
                if (Convert.ToInt32(receipt["errors"], CultureInfo.InvariantCulture) != 0)
                    postProcessingErrors.Add(Program.D("stage", "diagnosticCompile", "kind", "compile-reported-errors", "receipt", receipt));
            }
            catch (Exception failure)
            {
                diagnostic["error"] = Program.Error(failure);
                postProcessingErrors.Add(Program.D("stage", "diagnosticCompile", "error", Program.Error(failure)));
                if (failure is NonRecoverableException) portalLost = true;
            }
            afterDiagnostic = diagnostic["scopeVerified"].Equals(true)
                ? Program.Step("Read fresh state after separate diagnostic compile", () => Snapshot(c))
                : Program.D("complete", false, "scopeVerified", false, "error", diagnostic["error"]);
        }
        var after = Program.SelectReadback(afterImmediate, afterDiagnostic, out var readBackStage);
        if (readBackStage == "diagnosticCompile" && diagnosticCompile is Dictionary<string, object> diagnosticResult && diagnosticResult["attempted"].Equals(false))
            readBackStage = "diagnosticReadback";
        if (readBackStage == "immediate" && c.Operation == "content" && c.Route == "source") readBackStage = "sourcePostCompile";
        object ownedAfter;
        try { ownedAfter = Program.Step("Read post-candidate owned inventory", () => OwnedInventory()); }
        catch (Exception failure) { if (failure is NonRecoverableException) portalLost = true; ownedAfter = Program.D("complete", false, "error", Program.Error(failure)); }
        if (IsComplete(ownedAfter))
        {
            var beforeNames = new HashSet<string>(ObjectRows(ownedBefore).Select(row => (string)row["name"]), StringComparer.Ordinal);
            foreach (var row in ObjectRows(ownedAfter))
                if (!beforeNames.Contains((string)row["name"])) c.CollateralNames.Add((string)row["name"]);
        }
        c.After = after;
        var complete = IsComplete(after) && IsComplete(ownedBefore) && IsComplete(ownedAfter);
        bool? applied = null;
        if (complete)
        {
            var snapshot = (Dictionary<string, object>)after;
            if (c.Operation == "content" && c.IntendedChangeKind != "unchangedRoundTrip") applied = (bool)snapshot["exists"] && (bool)snapshot["markerPresent"];
            else if (c.Operation == "delete") applied = !(bool)snapshot["exists"];
            else if (c.Operation == "delete_group")
                applied = !(bool)snapshot["exists"] && ((List<object>)snapshot["children"]).All(x => !((Dictionary<string, object>)x)["exists"].Equals(true));
        }
        var events = confirmations.Skip(confirmationStart).ToArray();
        var result = CaseResult(c, Program.D("nativeAttempted", c.NativeAttempted, "nativeReturned", returned, "nativeError", error, "portalLost", portalLost,
            "mutationMayHaveOccurred", c.MutationMayHaveOccurred, "candidateTransaction", "none (production mutation parity)", "before", before, "after", after,
            "afterImmediate", afterImmediate, "afterDiagnostic", afterDiagnostic, "diagnosticCompile", diagnosticCompile, "readBackStage", readBackStage,
            "ownedBefore", ownedBefore, "ownedAfter", ownedAfter, "readBackComplete", complete, "intendedChangeApplied", applied,
            "nativeResult", nativeSummary, "nativeResultState", nativeState, "nativeReportedFailure", nativeState == null ? (bool?)null : nativeState == "Failure" ? true : nativeState == "Success" ? false : (bool?)null,
            "nativeMessages", nativeMessages, "generatedObjects", nativeSummary, "collateralNames", c.CollateralNames.OrderBy(s => s, StringComparer.Ordinal).ToArray(),
            "ownedInventoryChanged", Program.Json.Serialize(ownedBefore) != Program.Json.Serialize(ownedAfter), "postProcessingErrors", postProcessingErrors,
            "compileReceipts", c.CompileReceipts, "tempSourceCleanup", c.SourceCleanup,
            "confirmationEvents", events, "helperDeclinedConfirmation", events.OfType<Dictionary<string, object>>().Any(e => e["helperDeclined"].Equals(true)),
            "unexpectedConfirmation", unexpectedConfirmation));
        Program.WriteJson(Path.Combine(c.Directory, "run-result.json"), result); SaveCase(c);
        return result;
    }
    private static bool SameLink(Dictionary<string, object> expected, Dictionary<string, object> actual) =>
        new[] { "linked", "typeGuid", "versionGuid", "versionState" }.All(key => Equals(expected[key], actual[key]));
    private static bool IsComplete(object value) => value is Dictionary<string, object> d && d.TryGetValue("complete", out var complete) && complete.Equals(true);
    private Dictionary<string, object> Link(IEngineeringServiceProvider target)
    {
        var info = target.GetService<LibraryTypeInstanceInfo>();
        if (info == null) return Program.D("linked", false, "typeGuid", null, "versionGuid", null, "versionState", null, "isDefault", null);
        var version = info.LibraryTypeVersion ?? throw new InvalidOperationException("Library version evidence is unavailable.");
        return Program.D("linked", true, "typeGuid", version.TypeObject.Guid.ToString("D"), "versionGuid", version.Guid.ToString("D"),
            "versionState", version.State.ToString(), "isDefault", version.IsDefault);
    }
    private Dictionary<string, object> SnapshotLeaf(Case c, Target target, string label)
    {
        Dictionary<string, object> observed = null;
        try
        {
            if (portalLost) throw new InvalidOperationException("Portal attachment lost; readback was not attempted.");
            Verify();
            var matches = FindAnywhere(target.Name);
            Program.Require(matches.Count <= 1, "Owned object name is ambiguous across PLCs.");
            if (matches.Count == 0) return Program.D("complete", true, "exists", false, "markerPresent", false, "linked", null, "typeGuid", null,
                "versionGuid", null, "versionState", null, "isDefault", null, "contentSha256", null, "members", new string[0], "children", new object[0], "error", null,
                "name", target.Name, "kind", target.Kind, "actualKind", null, "path", null, "siblings", Siblings(c, target), "siblingsComplete", true, "contentReadBackComplete", true);
            var found = matches[0];
            var actualKind = found.Object is FB ? "FB" : found.Object is FC ? "FC" : found.Object is PlcType ? "UDT" : found.Object.GetType().Name;
            observed = Program.D("complete", false, "exists", true, "markerPresent", null, "linked", null, "typeGuid", null,
                "versionGuid", null, "versionState", null, "isDefault", null, "contentSha256", null, "members", new string[0], "children", new object[0],
                "error", null, "name", target.Name, "kind", target.Kind, "actualKind", actualKind, "path", found.Path,
                "siblings", new object[0], "siblingsComplete", false, "contentReadBackComplete", false);
            foreach (var pair in Link(found.Object)) observed[pair.Key] = pair.Value;
            observed["siblings"] = Siblings(c, target); observed["siblingsComplete"] = true;
            var file = new FileInfo(Path.Combine(c.Directory, "observe-" + (++observations).ToString("D5", CultureInfo.InvariantCulture) + "-" + target.Name + ".xml"));
            Export(found.Object, file);
            var text = File.ReadAllText(file.FullName);
            var doc = XDocument.Parse(text);
            var members = doc.Descendants().Where(e => e.Name.LocalName == "Member").Select(e => (string)e.Attribute("Name")).ToArray();
            var result = observed;
            result["contentReadBackComplete"] = true;
            result["complete"] = actualKind == target.Kind; result["markerPresent"] = members.Contains(c.Marker);
            result["contentSha256"] = Program.Hash(text); result["members"] = members; result["children"] = new object[0]; result["error"] = null;
            result["path"] = found.Path; result["name"] = target.Name; result["kind"] = target.Kind; result["exportFile"] = file.FullName;
            if (actualKind != target.Kind) result["error"] = "Fresh runtime kind differs from the prepared target kind.";
            return result;
        }
        catch (Exception error)
        {
            if (error is NonRecoverableException) portalLost = true;
            if (observed != null)
            {
                observed["complete"] = false; observed["error"] = Program.Error(error);
                return observed;
            }
            return Program.D("complete", false, "exists", null, "markerPresent", null, "linked", null, "typeGuid", null, "versionGuid", null,
                "versionState", null, "isDefault", null, "contentSha256", null, "members", new string[0], "children", new object[0], "error", Program.Error(error),
                "name", target.Name, "kind", target.Kind, "actualKind", null, "path", null, "contentReadBackComplete", false);
        }
    }
    private object Snapshot(Case c)
    {
        if (portalLost) return Program.D("complete", false, "exists", null, "children", new object[0], "error", "Portal attachment lost; no native readback calls were made.");
        if (c.Operation != "delete_group") return SnapshotLeaf(c, c.Targets.Single(), "inspect");
        var children = new List<object>();
        try
        {
            Verify();
            var group = c.Plc.BlockGroup.Groups.Find(c.GroupName);
            var targets = c.Targets.ToList();
            if (group != null)
                foreach (var found in AllObjects(group, c.Plc.Name + "/Blocks/" + c.GroupName))
                    if (!targets.Any(t => t.Name == found.Name))
                        targets.Add(new Target { Name = found.Name, Kind = found.Object is FB ? "FB" : found.Object is FC ? "FC" : "unknown" });
            children.AddRange(targets.Select(t => (object)SnapshotLeaf(c, t, "inspect-group")));
            return Program.D("complete", children.All(IsComplete), "exists", group != null, "markerPresent", false, "linked", null, "typeGuid", null,
                "versionGuid", null, "versionState", null, "isDefault", null, "contentSha256", null, "members", children.Select(x => ((Dictionary<string, object>)x)["name"]).ToArray(),
                "children", children, "error", null, "groupTree", group == null ? null : BlockTree(group, c.Plc.Name + "/Blocks/" + c.GroupName));
        }
        catch (Exception error)
        {
            if (error is NonRecoverableException) portalLost = true;
            return Program.D("complete", false, "exists", null, "children", children, "error", Program.Error(error));
        }
    }
    private object Siblings(Case c, Target target)
    {
        if (target.Kind == "UDT")
        {
            var group = c.Plc.TypeGroup.Groups.Find(c.GroupName);
            return group == null ? new object[0] : group.Types.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t => Program.D("name", t.Name, "kind", "UDT")).ToArray();
        }
        var root = c.Plc.BlockGroup.Groups.Find(c.GroupName);
        var parent = target.Nested ? root?.Groups.Find(c.NestedName) : root;
        return parent == null ? new object[0] : parent.Blocks.OrderBy(b => b.Name, StringComparer.Ordinal).Select(b => Program.D("name", b.Name, "kind", b.GetType().Name)).ToArray();
    }
    private static string NativeState(object result)
    {
        if (result == null) return null;
        try { return result.GetType().GetProperty("State")?.GetValue(result, null)?.ToString(); }
        catch { return "unreadable"; }
    }
    private static object NativeMessages(object result)
    {
        if (result == null) return null;
        try { return DescribeResult(result.GetType().GetProperty("Messages")?.GetValue(result, null)); }
        catch (Exception error) { return Program.D("error", Program.Error(error)); }
    }
    private object Inspect(string caseId)
    {
        var c = GetCase(caseId);
        return CaseResult(c, Program.D("after", Snapshot(c), "ownedInventory", OwnedInventory(), "preparationError", c.PreparationError, "candidateAttempted", c.Attempted));
    }
    private object OwnedInventory()
    {
        Program.Require(!portalLost, "Portal lost; owned inventory was not attempted.");
        var found = new List<object>();
        foreach (var p in Plcs())
        {
            foreach (var item in AllObjects(p.Item2.BlockGroup, p.Item2.Name + "/Blocks").Concat(AllObjects(p.Item2.TypeGroup, p.Item2.Name + "/Types")))
                if (item.Name.StartsWith(options.Prefix, StringComparison.Ordinal))
                {
                    var row = Link(item.Object); row["name"] = item.Name; row["path"] = item.Path; row["kind"] = item.Object.GetType().Name;
                    found.Add(row);
                }
        }
        return Program.D("complete", true, "objects", found.OrderBy(x => (string)((Dictionary<string, object>)x)["path"], StringComparer.Ordinal).ToArray(),
            "sources", Plcs().SelectMany(p => p.Item2.ExternalSourceGroup.ExternalSources.Where(s => s.Name.StartsWith(options.Prefix, StringComparison.Ordinal))
                .Select(s => p.Item2.Name + "/Sources/" + s.Name)).OrderBy(s => s, StringComparer.Ordinal).ToArray(),
            "projectTypes", typeFolder == null ? null : LibraryTree(typeFolder, "ProjectLibrary/" + typeFolder.Name));
    }
    private static IEnumerable<Dictionary<string, object>> ObjectRows(object inventory) =>
        ((object[])((Dictionary<string, object>)inventory)["objects"]).Cast<Dictionary<string, object>>();
    private List<Found> FindAnywhere(string name) => Plcs().SelectMany(p => AllObjects(p.Item2.BlockGroup, p.Item2.Name + "/Blocks")
        .Concat(AllObjects(p.Item2.TypeGroup, p.Item2.Name + "/Types"))).Where(x => x.Name == name).ToList();
    private static IEnumerable<Found> AllObjects(PlcBlockGroup group, string path)
    {
        foreach (var block in group.Blocks) yield return new Found { Name = block.Name, Path = path + "/" + block.Name, Object = block };
        foreach (var child in group.Groups)
            foreach (var block in AllObjects(child, path + "/" + child.Name)) yield return block;
    }
    private static IEnumerable<Found> AllObjects(PlcTypeGroup group, string path)
    {
        foreach (var type in group.Types) yield return new Found { Name = type.Name, Path = path + "/" + type.Name, Object = type };
        foreach (var child in group.Groups)
            foreach (var type in AllObjects(child, path + "/" + child.Name)) yield return type;
    }
    private object Cleanup(string caseId)
    {
        var selected = caseId == null ? cases.Values.Reverse().ToArray() : new[] { GetCase(caseId) };
        var receipts = new List<object>();
        foreach (var c in selected)
        {
            Program.CurrentCase = c.Id;
            try
            {
            if (c.Cleaned) { receipts.Add(CaseResult(c, Program.D("cleaned", true, "alreadyCleaned", true))); continue; }
            foreach (var name in c.SourceNames)
            {
                var source = c.Plc.ExternalSourceGroup.ExternalSources.Find(name);
                if (source != null) Owned(c, "cleanup:delete-source", () => source.Delete());
                Program.Require(c.Plc.ExternalSourceGroup.ExternalSources.Find(name) == null, "Owned source remains after cleanup; no retry attempted.");
            }
            foreach (var target in c.Targets.Where(t => t.TypeGuid != null && !t.TypeDeleted))
            {
                var type = typeFolder?.Types.Find(target.Name);
                if (type == null) { target.TypeDeleted = true; receipts.Add(Program.D("typeAlreadyAbsent", target.Name, "expectedTypeGuid", target.TypeGuid)); SaveCase(c); continue; }
                Program.Require(type.Guid.ToString("D") == target.TypeGuid, "Owned type GUID changed; cleanup refuses the replacement identity.");
                if (type.Versions.Any(v => v.State == LibraryTypeVersionState.InWork && Plcs().Any(p => v.FindInstances(p.Item2).Count != 0)))
                {
                    foreach (var version in type.Versions.Where(v => v.State == LibraryTypeVersionState.InWork))
                        foreach (var plc in Plcs())
                            foreach (var instance in version.FindInstances(plc.Item2))
                            {
                                var obj = instance.LibraryTypeInstance as IEngineeringServiceProvider;
                                var name = obj is PlcBlock block ? block.Name : obj is PlcType dataType ? dataType.Name : null;
                                Program.Require(name != null && (c.Targets.Any(t => t.Name == name) || c.CollateralNames.Contains(name)),
                                    "Cleanup refuses an unrecorded library instance.");
                                Compile(c, obj, "cleanup-before-release");
                            }
                    Release(c, target, "fixture:release");
                }
            }
            foreach (var name in c.Targets.Select(t => t.Name).Concat(c.CollateralNames).Distinct(StringComparer.Ordinal))
            {
                foreach (var found in FindAnywhere(name))
                {
                    Program.Require(found.Name.StartsWith(options.Prefix, StringComparison.Ordinal), "Cleanup refuses a borrowed target.");
                    using (var access = portal.ExclusiveAccess("Delete only owned native-probe fixture"))
                    using (var transaction = access.Transaction(project, "Cleanup owned native-probe object"))
                    {
                        Owned(c, "cleanup:delete-object", () => DeleteObject(found.Object));
                        Program.Require(transaction.CanCommit, "Cleanup transaction cannot commit.");
                        transaction.CommitOnDispose();
                    }
                    SaveCase(c);
                }
            }
            foreach (var target in c.Targets.Where(t => t.TypeGuid != null && !t.TypeDeleted))
            {
                var type = typeFolder?.Types.Find(target.Name);
                if (type == null) { target.TypeDeleted = true; SaveCase(c); continue; }
                Program.Require(type.Guid.ToString("D") == target.TypeGuid, "Owned library type GUID changed before cleanup.");
                foreach (var version in type.Versions)
                    foreach (var plc in Plcs())
                        Program.Require(version.FindInstances(plc.Item2).Count == 0, "Owned type still has native instances; cleanup stops.");
                using (var access = portal.ExclusiveAccess("Delete owned native-probe project type"))
                using (var transaction = access.Transaction(project, "Cleanup owned native-probe library type"))
                {
                    Owned(c, "cleanup:delete-type", () => type.Delete());
                    Program.Require(transaction.CanCommit, "Library cleanup transaction cannot commit.");
                    transaction.CommitOnDispose();
                }
                target.TypeDeleted = true;
                SaveCase(c);
            }
            var blockGroup = c.Plc.BlockGroup.Groups.Find(c.GroupName);
            if (blockGroup != null)
            {
                Program.Require(object.Equals(blockGroup, c.BlockGroup), "Cleanup block-group identity changed; no group deletion attempted.");
                foreach (var child in blockGroup.Groups)
                {
                    Program.Require(c.NestedGroup != null && child.Name == c.NestedName && object.Equals(child, c.NestedGroup),
                        "Cleanup refuses an unrecorded child group, including an empty one.");
                    Program.Require(child.Groups.Count == 0, "Cleanup refuses unrecorded descendants of the owned nested group.");
                }
                Program.Require(AllObjects(blockGroup, c.GroupName).All(o => c.Targets.Any(t => t.Name == o.Name)), "Group contains an unowned descendant.");
                using (var access = portal.ExclusiveAccess("Delete owned native-probe group"))
                using (var transaction = access.Transaction(project, "Cleanup owned native-probe group"))
                { Owned(c, "cleanup:delete-group", () => blockGroup.Delete()); Program.Require(transaction.CanCommit, "Cleanup cannot commit."); transaction.CommitOnDispose(); }
            }
            var typeGroup = c.Plc.TypeGroup.Groups.Find(c.GroupName);
            if (typeGroup != null)
            {
                Program.Require(object.Equals(typeGroup, c.TypeGroup), "Cleanup type-group identity changed; no group deletion attempted.");
                Program.Require(typeGroup.Groups.Count == 0, "Cleanup refuses unrecorded child type groups, including empty ones.");
                Program.Require(!AllObjects(typeGroup, c.GroupName).Any(), "Owned type group is not empty.");
                using (var access = portal.ExclusiveAccess("Delete owned native-probe type group"))
                using (var transaction = access.Transaction(project, "Cleanup owned native-probe type group"))
                { Owned(c, "cleanup:delete-group", () => typeGroup.Delete()); Program.Require(transaction.CanCommit, "Cleanup cannot commit."); transaction.CommitOnDispose(); }
            }
            c.Cleaned = true; SaveCase(c);
            receipts.Add(CaseResult(c, Program.D("cleaned", true, "after", Snapshot(c))));
            }
            finally { SaveCase(c); }
        }
        if (cases.Values.All(c => c.Cleaned) && typeFolder != null)
        {
            Program.Require(typeFolder.Types.Count == 0 && typeFolder.Folders.Count == 0, "Owned library folder is not empty.");
            var owner = selected.LastOrDefault() ?? cases.Values.First();
            Program.CurrentCase = owner.Id;
            using (var access = portal.ExclusiveAccess("Delete empty owned native-probe library folder"))
            using (var transaction = access.Transaction(project, "Cleanup owned native-probe library folder"))
            { Owned(owner, "cleanup:delete-group", () => typeFolder.Delete()); Program.Require(transaction.CanCommit, "Cleanup cannot commit."); transaction.CommitOnDispose(); }
            typeFolder = null;
        }
        return Program.D("cases", receipts, "inventory", Inventory(), "projectSaved", false, "globalLibraryChanged", false);
    }
    private static object DescribeResult(object result)
    {
        if (result == null || result is string || result.GetType().IsPrimitive) return result;
        if (result is IEngineeringServiceProvider provider)
        {
            if (provider is PlcBlock block) return Program.D("name", block.Name, "kind", block.GetType().Name);
            if (provider is PlcType type) return Program.D("name", type.Name, "kind", type.GetType().Name);
        }
        if (result is System.Collections.IEnumerable values)
        {
            var items = new List<object>();
            foreach (var value in values) items.Add(DescribeResult(value));
            return items;
        }
        var summary = Program.D("returnType", result.GetType().FullName);
        foreach (var name in new[] { "State", "ErrorCount", "WarningCount", "Messages", "ExportedDocuments", "ImportedObjects", "ImportedBlocks", "GeneratedBlocks" })
        {
            var property = result.GetType().GetProperty(name);
            if (property == null) continue;
            try { summary[name] = DescribeResult(property.GetValue(result, null)); }
            catch (Exception error) { summary[name + "Error"] = Program.Error(error); }
        }
        if (summary.Count == 1) summary["text"] = result.ToString();
        return summary;
    }
    private object CaseResult(Case c, Dictionary<string, object> extra)
    {
        var result = Program.D("caseId", c.Id, "kind", c.Kind, "state", c.State, "route", c.Route, "operation", c.Operation,
            "language", c.Language, "inWorkSetup", c.InWorkSetup, "preparationPath", c.PreparationPath, "groupPattern", c.GroupPattern,
            "attemptedMarker", c.Marker, "intendedChangeKind", c.IntendedChangeKind, "plc", c.PlcName, "group", c.GroupName, "nestedGroup", c.NestedName,
            "targets", c.Targets.Select(t => Program.D("name", t.Name, "kind", t.Kind, "state", t.State, "nested", t.Nested, "typeGuid", t.TypeGuid, "typeDeleted", t.TypeDeleted)).ToArray(),
            "knownSources", c.SourceNames.OrderBy(s => s, StringComparer.Ordinal).ToArray(), "collateralNames", c.CollateralNames.OrderBy(s => s, StringComparer.Ordinal).ToArray(),
            "payload", c.Payload, "documents", c.Documents, "candidateAttempted", c.Attempted, "prepared", c.Prepared, "cleaned", c.Cleaned);
        foreach (var pair in extra) result[pair.Key] = pair.Value;
        return result;
    }
    private void SaveCase(Case c)
    {
        var path = Path.Combine(c.Directory, "case-state.json");
        File.WriteAllText(path, Program.Json.Serialize(CaseResult(c, Program.D("preparationError", c.PreparationError, "compileReceipts", c.CompileReceipts,
            "tempSourceCleanup", c.SourceCleanup))), new UTF8Encoding(false));
    }

    public void Dispose()
    {
        if (portal == null) return;
        try
        {
            if (!portalLost)
            {
                using (OwnConfirmationScope("dispose-owned-library"))
                {
                    if (openedLibrary && library != null)
                    {
                        Program.Require(library.IsReadOnly && !library.IsModified, "Helper-owned library cannot close after unexpected modification.");
                        Program.Step("Close only helper-owned read-only global library", () => library.Close());
                    }
                }
            }
        }
        finally
        {
            // Event removal and terminal attachment disposal are the final native boundary.
            ReleaseConfirmation("terminal-detach");
            portal.Disposed -= PortalDisposed;
            try { portal.Dispose(); } finally { portal = null; }
        }
    }
    private sealed class Case
    {
        internal string Id, Kind, State, Route, Operation, InWorkSetup, Language, GroupPattern, GroupName, NestedName, Marker, Directory, Payload, Documents, DocumentBase, PreparationPath, PlcName;
        internal string IntendedChangeKind = "memberAdded";
        internal PlcSoftware Plc;
        internal PlcBlockUserGroup BlockGroup;
        internal PlcBlockUserGroup NestedGroup;
        internal PlcTypeUserGroup TypeGroup;
        internal bool Prepared, Attempted, Cleaned, CandidateReturned, NativeAttempted, MutationMayHaveOccurred;
        internal object Before, After, PreparationError;
        internal readonly List<Target> Targets = new List<Target>();
        internal readonly List<object> CompileReceipts = new List<object>();
        internal readonly List<object> SourceCleanup = new List<object>();
        internal readonly HashSet<string> SourceNames = new HashSet<string>(StringComparer.Ordinal);
        internal readonly HashSet<string> CollateralNames = new HashSet<string>(StringComparer.Ordinal);
    }
    private sealed class Target
    {
        internal string Name, Kind, State, TypeGuid;
        internal bool Nested, TypeDeleted;
        internal Dictionary<string, object> PreparedLink;
    }
    private sealed class Found
    {
        internal string Name, Path;
        internal IEngineeringServiceProvider Object;
    }
}
