using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.Library.Types;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.SW.Types;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;
using SiemensProject = Siemens.Engineering.Project;

namespace TiaMcpServer.Tests.Worker;

public sealed class PlcLibraryInstanceImporterTests
{
    public static TheoryData<string, string> Routes => new()
    {
        { "FB", "xml" }, { "FC", "xml" }, { "FB", "simaticSd" }, { "FC", "simaticSd" },
        { "FB", "source" }, { "FC", "source" }, { "UDT", "xml" }, { "UDT", "source" }
    };

    public static IEnumerable<object[]> LinkedRoutes =>
        from route in Routes
        from state in new[] { LibraryTypeVersionState.InWork, LibraryTypeVersionState.Committed }
        from nativeRefuses in new[] { false, true }
        select new object[] { route[0], route[1], state, nativeRefuses };

    public static IEnumerable<object[]> XmlIdentityCases =>
        from kind in new[] { "FB", "FC" }
        from route in new[] { "xmlOnly", "xml", "simaticSd" }
        from drift in new[] { "target", "group", "owner" }
        select new object[] { kind, route, drift };

    [Theory]
    [MemberData(nameof(Routes))]
    public void PlainControlsReachRealImportOrGeneration(string kind, string route)
    {
        var fixture = new Fixture(kind, route);

        var error = Record.Exception(fixture.Import);

        Assert.Null(error);
        Assert.Equal(1, fixture.NativeMutationCalls);
        Assert.Equal(route == "source" ? 1 : 0, fixture.SourceCreateCalls);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [MemberData(nameof(LinkedRoutes))]
    public void LinkedInWorkAndCommittedDeferAcceptanceToRealNativeMutation(
        string kind, string route, LibraryTypeVersionState state, bool nativeRefuses)
    {
        var fixture = new Fixture(kind, route);
        fixture.Link(state);
        var nativeFailure = new EngineeringException("Native mutation refused this library instance.");
        if (nativeRefuses) fixture.AtNativeMutation = () => throw nativeFailure;

        var error = Record.Exception(fixture.Import);

        Assert.Equal(1, fixture.NativeMutationCalls);
        Assert.Equal(route == "source" ? 1 : 0, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.Target.LibraryTypeInstanceInfoRequests);
        if (nativeRefuses) fixture.AssertNativeFailure(error, nativeFailure);
        else Assert.Null(error);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void LinkAppearingDuringFreshExportDoesNotPreventNativeDispatch(string kind, string route)
    {
        var fixture = new Fixture(kind, route);
        fixture.AfterExport = () => fixture.Link(LibraryTypeVersionState.InWork);

        var error = Record.Exception(fixture.Import);

        Assert.Null(error);
        Assert.Equal(1, fixture.NativeMutationCalls);
        Assert.Equal(0, fixture.Target.LibraryTypeInstanceInfoRequests);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void MissingAfterFreshExportNeverCreatesThroughImportOrGeneration(string kind, string route)
    {
        var fixture = new Fixture(kind, route);
        fixture.AfterExport = fixture.RemoveTarget;

        var error = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
        fixture.AssertPreMutationFailure(error, WorkerFailureCategories.TargetNotFound);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [MemberData(nameof(XmlIdentityCases))]
    public void XmlTargetOrOwnerDriftAfterExportRefusesBothNativeImportRoutes(string kind, string route, string drift)
    {
        var fixture = new Fixture(kind, route, nested: true);
        fixture.AssertXmlRouteShape();
        fixture.AfterExport = drift switch
        {
            "target" => fixture.ReplaceTarget,
            "group" => fixture.ReplaceBlockGroup,
            _ => fixture.ReplaceOwner
        };

        var error = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.NativeMutationCalls);
        Assert.Equal(0, fixture.SourceCreateCalls);
        fixture.AssertPreMutationFailure(error, WorkerFailureCategories.StateChanged);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [InlineData("FB", "source", false)]
    [InlineData("FC", "source", true)]
    [InlineData("UDT", "xml", false)]
    [InlineData("UDT", "source", true)]
    public void ReplacementAfterFreshExportIsRefusedBeforeStaging(string kind, string route, bool nested)
    {
        var fixture = new Fixture(kind, route, nested);
        fixture.AfterExport = fixture.ReplaceTarget;

        var error = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
        fixture.AssertPreMutationFailure(error, WorkerFailureCategories.StateChanged);
    }

    [Theory]
    [InlineData("FB", "source", false)]
    [InlineData("FC", "source", true)]
    [InlineData("UDT", "xml", false)]
    [InlineData("UDT", "source", true)]
    public void OwnerDriftAfterFreshExportIsRefusedBeforeStaging(string kind, string route, bool nested)
    {
        var fixture = new Fixture(kind, route, nested);
        fixture.AfterExport = fixture.ReplaceOwner;

        var error = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
        fixture.AssertPreMutationFailure(error, WorkerFailureCategories.StateChanged);
    }

    [Theory]
    [InlineData("FB", false, "missing")]
    [InlineData("FC", true, "replacement")]
    [InlineData("UDT", false, "missing")]
    [InlineData("UDT", true, "replacement")]
    [InlineData("FB", true, "owner")]
    [InlineData("UDT", true, "owner")]
    public void DriftAfterSourceRegistrationRefusesGenerationAndCleansUp(string kind, bool nested, string drift)
    {
        var fixture = new Fixture(kind, "source", nested);
        fixture.AfterSourceCreated = drift switch
        {
            "missing" => fixture.RemoveTarget,
            "replacement" => fixture.ReplaceTarget,
            _ => fixture.ReplaceOwner
        };

        var error = Record.Exception(fixture.Import);

        Assert.Equal(1, fixture.SourceCreateCalls);
        Assert.Equal(0, fixture.NativeMutationCalls);
        fixture.AssertPreMutationFailure(error, drift == "missing"
            ? WorkerFailureCategories.TargetNotFound : WorkerFailureCategories.StateChanged);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [InlineData("FB", "missing")]
    [InlineData("FB", "replacement")]
    [InlineData("UDT", "missing")]
    [InlineData("UDT", "replacement")]
    public void LateRefusalWithFailedSourceCleanupIsNotReportedAsUnmutated(string kind, string drift)
    {
        // A precondition refusal tells the host this item changed nothing. A temporary source
        // node that could not be removed is a change, so the refusal must not keep that category.
        var fixture = new Fixture(kind, "source");
        fixture.AfterSourceCreated = drift == "missing" ? fixture.RemoveTarget : fixture.ReplaceTarget;
        fixture.SourceDeleteFailure = new EngineeringException("Source cleanup refused.");

        var error = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.NativeMutationCalls);
        var failure = Assert.IsType<WorkerOperationException>(error);
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, failure.FailureCategory);
        Assert.Contains(BlockImportDiagnosticSanitizer.SourceNodeCleanupWarning(), failure.Warnings);
        if (!fixture.IsType)
        {
            Assert.Equal("not_started", failure.BlockImportOutcome!.ImportStage);
            Assert.False(failure.BlockImportOutcome.TargetMutationCommitted);
            Assert.Equal("residue_possible", failure.BlockImportOutcome.TemporarySourceState);
        }
        Assert.Single(fixture.Plc.ExternalSourceGroup.ExternalSources.Items);
        Assert.Equal(1, Assert.Single(fixture.Sources).DeleteCalls);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void NativeThrowAfterRequestedMarkerBecomesExportableRemainsFailed(string kind, string route)
    {
        var fixture = new Fixture(kind, route);
        fixture.RequestMarker();
        var nativeFailure = new EngineeringException("Native mutation threw after an observable change.");
        fixture.AtNativeMutation = () =>
        {
            fixture.CommitRequestedMarker();
            throw nativeFailure;
        };

        var error = Record.Exception(fixture.Import);

        Assert.Equal(1, fixture.NativeMutationCalls);
        var failure = fixture.AssertNativeFailure(error, nativeFailure);
        if (!fixture.IsType)
        {
            Assert.True(fixture.FinalExportReads > 0);
            Assert.Equal("unknown", failure!.BlockImportOutcome!.ImportStage);
            Assert.Equal("succeeded", failure.BlockImportOutcome.FinalReadStage);
            Assert.True(failure.BlockImportOutcome.TargetPresent);
            Assert.Null(failure.BlockImportOutcome.TargetMutationCommitted);
        }
        Assert.Contains("ProbeAdded", fixture.FreshExport(), StringComparison.Ordinal);
        fixture.AssertSourcesRemoved();
    }

    [Theory]
    [InlineData("FB", "xml", false)]
    [InlineData("FB", "source", false)]
    [InlineData("UDT", "xml", false)]
    [InlineData("UDT", "source", false)]
    [InlineData("FB", "xml", true)]
    [InlineData("FB", "source", true)]
    [InlineData("UDT", "xml", true)]
    [InlineData("UDT", "source", true)]
    public void InitialTargetReadFatalLossEscapesOriginalBeforeMutation(string kind, string route, bool wrapped)
    {
        var fixture = new Fixture(kind, route);
        var failure = Fatal(wrapped);
        fixture.Target.NameFailure = failure;

        var actual = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.NativeMutationCalls);
        Assert.Equal(0, fixture.SourceCreateCalls);
        Assert.Same(failure, actual);
    }

    [Theory]
    [InlineData("FB", false)]
    [InlineData("UDT", false)]
    [InlineData("FB", true)]
    [InlineData("UDT", true)]
    public void AdjacentSourceTargetReadFatalLossEscapesOriginalAfterCleanup(string kind, bool wrapped)
    {
        var fixture = new Fixture(kind, "source");
        var failure = Fatal(wrapped);
        fixture.AfterSourceCreated = () => fixture.Target.NameFailure = failure;

        var actual = Record.Exception(fixture.Import);

        Assert.Equal(0, fixture.NativeMutationCalls);
        Assert.Equal(1, fixture.SourceCreateCalls);
        fixture.AssertSourcesRemoved();
        Assert.Same(failure, actual);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AdjacentFatalTargetFailureCleansXmlStagingAndEscapesOriginal(bool wrapped)
    {
        var failure = Fatal(wrapped);
        string? staging = null;

        var actual = Record.Exception(() => BlockImportCoordinator.Execute("Object.xml", "<Document />",
            (_, _, _) => throw failure,
            _ => throw new InvalidOperationException("A refused import must not verify."),
            createStagingDirectory: path => { staging = path; Directory.CreateDirectory(path); }));

        Assert.NotNull(staging);
        Assert.False(Directory.Exists(staging));
        Assert.Same(failure, actual);
    }

    private static Exception Fatal(bool wrapped) => wrapped
        ? new WorkerOperationException(WorkerFailureCategories.PortalLost, "Portal lost during target access.")
        : new NonRecoverableException("Portal lost during target access.");

    private sealed class SuccessCompiler : ICompilable
    {
        public CompilerResult Compile() => new() { State = CompilerResultState.Success };
    }

    private sealed class Fixture
    {
        private readonly string kind;
        private readonly string route;
        private string content;
        private readonly string expectedHash;
        private readonly string path;
        private string xml;
        private string sourceText;
        private readonly PlcBlockGroup blockGroup;
        private readonly PlcTypeGroup typeGroup;
        private readonly DeviceItem ownerItem;
        private readonly bool nested;
        private readonly List<PlcBlockGroup> blockGroups = new();
        private readonly List<PlcTypeGroup> typeGroups = new();
        private readonly List<PlcExternalSourceSystemGroup> sourceGroups = new();
        public SiemensProject Project { get; } = new() { Path = new FileInfo(@"C:\fixture\fixture.ap21") };
        public PlcSoftware Plc { get; } = new() { Name = "PLC", CompilerService = new SuccessCompiler() };
        public NamedObject Target { get; }
        public bool IsType => kind == "UDT";
        public Action? AfterExport { get; set; }
        public Action? AfterSourceCreated { get; set; }
        public Action? AtNativeMutation { get; set; }
        public Exception? SourceDeleteFailure { get; set; }
        public List<PlcExternalSource> Sources { get; } = new();
        public int FinalExportReads { get; private set; }
        public int SourceCreateCalls => sourceGroups.Sum(group => group.ExternalSources.CreateFromFileCalls.Count);
        public int NativeMutationCalls => blockGroups.Sum(group => group.Blocks.ImportCalls.Count + group.Blocks.ImportFromDocumentsCalls.Count)
            + typeGroups.Sum(group => group.Types.ImportCalls.Count) + Sources.Sum(source => source.GenerateCalls);

        public Fixture(string kind, string route, bool nested = false)
        {
            this.kind = kind;
            this.route = route;
            this.nested = nested;
            Target = CreateTarget();
            var device = new Device { Name = "Station" };
            ownerItem = new DeviceItem { Container = new SoftwareContainer { Software = Plc } };
            device.DeviceItems.Items.Add(ownerItem);
            Project.Devices.Items.Add(device);
            blockGroup = nested ? Plc.BlockGroup.Groups.Create("Nested") : Plc.BlockGroup;
            var typeChild = new PlcTypeUserGroup { Name = "Nested" };
            if (nested) Plc.TypeGroup.Groups.Items.Add(typeChild);
            typeGroup = nested ? typeChild : Plc.TypeGroup;
            RegisterGroups(blockGroup, typeGroup, Plc.ExternalSourceGroup);
            path = "PLC/" + (IsType ? "Types/" : "Blocks/") + (nested ? "Nested/" : "") + "Object";
            var xmlKind = IsType ? "SW.Types.PlcStruct" : "SW.Blocks." + kind;
            xml = $"<Document><{xmlKind}><AttributeList><Name>Object</Name></AttributeList></{xmlKind}></Document>";
            sourceText = kind switch
            {
                "FB" => "FUNCTION_BLOCK \"Object\"\nBEGIN\nEND_FUNCTION_BLOCK",
                "FC" => "FUNCTION \"Object\" : Void\nBEGIN\nEND_FUNCTION",
                _ => "TYPE \"Object\"\nSTRUCT\nField : Bool;\nEND_STRUCT;\nEND_TYPE"
            };
            ConfigureExports(Target, Plc.ExternalSourceGroup);
            if (IsType) typeGroup.Types.Items.Add((PlcType)Target);
            else blockGroup.Blocks.Items.Add((PlcBlock)Target);
            content = FreshExport();
            expectedHash = ContentHashRules.Compute(route == "source" ? "source" : "xml", content);
        }

        private NamedObject CreateTarget()
            => kind switch { "FB" => new FB { Name = "Object" }, "FC" => new FC { Name = "Object" }, _ => new PlcType { Name = "Object" } };

        private void RegisterGroups(PlcBlockGroup blocks, PlcTypeGroup types, PlcExternalSourceSystemGroup sources)
        {
            blockGroups.Add(blocks);
            typeGroups.Add(types);
            sourceGroups.Add(sources);
            blocks.Blocks.ImportAction = (_, _) => { AtNativeMutation?.Invoke(); return blocks.Blocks.Items.ToList(); };
            blocks.Blocks.ImportFromDocumentsAction = (_, _, _) =>
            {
                AtNativeMutation?.Invoke();
                return new() { State = DocumentResultState.Success };
            };
            types.Types.ImportAction = (_, _) => { AtNativeMutation?.Invoke(); return types.Types.Items.ToList(); };
            sources.ExternalSources.CreateFromFileAction = (_, _) =>
            {
                var source = new PlcExternalSource { GenerateAction = (_, _) =>
                {
                    AtNativeMutation?.Invoke();
                    return new List<IEngineeringObject> { Target };
                } };
                source.DeleteAction = () =>
                {
                    if (SourceDeleteFailure is not null) throw SourceDeleteFailure;
                    sources.ExternalSources.Items.Remove(source);
                };
                Sources.Add(source);
                AfterSourceCreated?.Invoke();
                return source;
            };
        }

        private void ConfigureExports(NamedObject target, PlcExternalSourceSystemGroup sources)
        {
            sources.GenerateSourceAction = (_, file, _) => { File.WriteAllText(file.FullName, sourceText); OnExport(); };
            if (target is PlcType type)
            {
                type.ExportAction = (file, _) => { File.WriteAllText(file.FullName, xml); OnExport(); };
                return;
            }
            var block = (PlcBlock)target;
            block.CompilerService = new SuccessCompiler();
            block.ExportAction = (file, _) =>
            {
                if (route == "simaticSd") throw new EngineeringNotSupportedException("Companion-only export.");
                File.WriteAllText(file.FullName, xml);
                OnExport();
            };
            block.ExportAsDocumentsAction = (directory, name) =>
            {
                if (route == "xmlOnly")
                    return new() { State = DocumentResultState.Success, ExportedDocuments = new List<FileInfo>() };
                var document = new FileInfo(Path.Combine(directory.FullName, name + ".s7dcl"));
                File.WriteAllText(document.FullName, sourceText);
                OnExport();
                return new() { State = DocumentResultState.Success, ExportedDocuments = new List<FileInfo> { document } };
            };
        }

        private void OnExport()
        {
            if (NativeMutationCalls > 0) FinalExportReads++;
            var action = AfterExport;
            AfterExport = null;
            action?.Invoke();
        }

        public void RemoveTarget()
        {
            blockGroup.Blocks.Items.Clear();
            typeGroup.Types.Items.Clear();
        }

        public void ReplaceTarget()
        {
            RemoveTarget();
            var replacement = CreateTarget();
            ConfigureExports(replacement, Plc.ExternalSourceGroup);
            if (IsType) typeGroup.Types.Items.Add((PlcType)replacement);
            else blockGroup.Blocks.Items.Add((PlcBlock)replacement);
        }

        public void ReplaceOwner()
        {
            var replacement = new PlcSoftware { Name = "PLC", CompilerService = new SuccessCompiler() };
            PlcBlockGroup blocks = nested ? replacement.BlockGroup.Groups.Create("Nested") : replacement.BlockGroup;
            var types = (PlcTypeGroup)replacement.TypeGroup;
            if (nested)
            {
                types = new PlcTypeUserGroup { Name = "Nested" };
                replacement.TypeGroup.Groups.Items.Add(types);
            }
            RegisterGroups(blocks, types, replacement.ExternalSourceGroup);
            ConfigureExports(Target, replacement.ExternalSourceGroup);
            if (IsType) types.Types.Items.Add((PlcType)Target);
            else blocks.Blocks.Items.Add((PlcBlock)Target);
            ownerItem.Container!.Software = replacement;
        }

        public void ReplaceBlockGroup()
        {
            if (!nested || IsType) throw new InvalidOperationException("A block group replacement requires a nested block fixture.");
            Plc.BlockGroup.Groups.Items.Remove(blockGroup);
            var replacement = Plc.BlockGroup.Groups.Create("Nested");
            RegisterGroups(replacement, typeGroup, Plc.ExternalSourceGroup);
            replacement.Blocks.Items.Add((PlcBlock)Target);
        }

        public void AssertXmlRouteShape()
        {
            var bundle = BlockImportBundleParser.Parse("Object.xml", content);
            Assert.Equal(route == "simaticSd" ? BlockImportRoute.SimaticSd : BlockImportRoute.SimaticMl,
                BlockImportRouting.SelectRoute(bundle));
            Assert.Equal(route == "xml" ? 2 : 1, bundle.Documents.Count);
        }

        public void RequestMarker()
        {
            content = route == "source"
                ? content + "\n// ProbeAdded"
                : route == "simaticSd"
                    ? content.Replace(sourceText, sourceText + "\n// ProbeAdded", StringComparison.Ordinal)
                    : content.Replace(xml, xml.Replace("</Document>", "<!-- ProbeAdded --></Document>", StringComparison.Ordinal), StringComparison.Ordinal);
        }

        public void CommitRequestedMarker()
        {
            xml = xml.Replace("</Document>", "<!-- ProbeAdded --></Document>", StringComparison.Ordinal);
            sourceText += "\n// ProbeAdded";
        }

        public void Link(LibraryTypeVersionState state)
            => Target.LibraryTypeInstanceInfo = new LibraryTypeInstanceInfo { LibraryTypeVersion = new LibraryTypeVersion { State = state } };

        public string FreshExport() => IsType
            ? PlcTypeExporter.Export(Project, path, route == "source" ? "source" : "xml")
            : BlockExporter.Export(Project, path, route == "source" ? "source" : "xml");

        public void Import()
        {
            if (IsType) PlcTypeImporter.Import(Project, path, content, route == "source" ? "source" : "xml", expectedHash);
            else BlockImporter.Import(Project, path, content, route == "source" ? "source" : "xml", expectedHash);
        }

        public WorkerOperationException AssertPreMutationFailure(Exception? error, string category)
        {
            var failure = Assert.IsType<WorkerOperationException>(error);
            Assert.Equal(category, failure.FailureCategory);
            if (!IsType)
            {
                Assert.Equal("not_started", failure.BlockImportOutcome!.ImportStage);
                Assert.False(failure.BlockImportOutcome.TargetMutationCommitted);
            }
            return failure;
        }

        public WorkerOperationException? AssertNativeFailure(Exception? error, Exception nativeFailure)
        {
            if (IsType)
            {
                Assert.Same(nativeFailure, error);
                return null;
            }
            var failure = Assert.IsType<WorkerOperationException>(error);
            Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, failure.FailureCategory);
            Assert.Equal("unknown", failure.BlockImportOutcome!.ImportStage);
            Assert.Null(failure.BlockImportOutcome.TargetMutationCommitted);
            return failure;
        }

        public void AssertSourcesRemoved()
        {
            Assert.All(Sources, source => Assert.Equal(1, source.DeleteCalls));
            Assert.All(sourceGroups, group => Assert.Empty(group.ExternalSources.Items));
            Assert.All(sourceGroups.SelectMany(group => group.ExternalSources.CreateFromFileCalls), call => Assert.False(File.Exists(call.Path)));
        }
    }
}
