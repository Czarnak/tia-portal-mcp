using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.SW.Types;
using Siemens.Engineering.SW.Units;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;
using SiemensProject = Siemens.Engineering.Project;

namespace TiaMcpServer.Tests.Worker;

public sealed class PlcTypeCreateTests
{
    private const string Source =
        "TYPE \"Widget\"\r\nSTRUCT\r\nField : Bool;\r\nEND_STRUCT;\r\nEND_TYPE";
    private const string Xml =
        "<Document><SW.Types.PlcStruct><AttributeList><Name>Widget</Name></AttributeList></SW.Types.PlcStruct></Document>";

    [Theory]
    [InlineData("Widget", false)]
    [InlineData("Widget", true)]
    [InlineData("wiDGet", true)]
    public void SourceCollision_IsRefusedBeforeRegistration(string existingName, bool anotherFolder)
    {
        var fixture = new Fixture();
        var group = anotherFolder ? fixture.Folder : fixture.Plc.TypeGroup;
        group.Types.Items.Add(new PlcType { Name = existingName });
        using var scope = new PlcWriteExecutionScope("create_type");

        var failure = Assert.Throws<WorkerOperationException>(() => fixture.Create());

        Assert.Equal(WorkerFailureCategories.ValidationError, failure.FailureCategory);
        var existingPath = anotherFolder
            ? $"PLC/Types/Folder/{existingName}"
            : $"PLC/Types/{existingName}";
        Assert.Contains(existingPath, failure.Message, StringComparison.Ordinal);
        Assert.Contains(
            existingPath,
            BlockUpdateOutcomeDecorator.Decorate(failure, "source", importerEntered: true).Error,
            StringComparison.Ordinal
        );
        Assert.Empty(fixture.Plc.ExternalSourceGroup.ExternalSources.CreateFromFileCalls);
        Assert.Equal("not_started", failure.BlockImportOutcome!.ImportStage);
        Assert.Equal(PlcWriteMutationStates.None, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void SourceCollision_EscapesEachSegmentOfExistingPathOnce()
    {
        var fixture = new Fixture();
        fixture.Plc.Name = "PLC/A";
        fixture.Folder.Name = "Folder%2F";
        fixture.Folder.Types.Items.Add(new PlcType { Name = "A/B" });

        var failure = Assert.Throws<WorkerOperationException>(() =>
            fixture.Create(
                "PLC%2FA/Types/A%2FB",
                content: Source.Replace("Widget", "A/B", StringComparison.Ordinal)
            )
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, failure.FailureCategory);
        Assert.Contains(
            "PLC%2FA/Types/Folder%252F/A%2FB",
            failure.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(fixture.Plc.ExternalSourceGroup.ExternalSources.CreateFromFileCalls);
    }

    [Fact]
    public void SourceCollision_BoundsAndEscapesExistingPathInDiagnostics()
    {
        var fixture = new Fixture();
        fixture.Folder.Name = "Folder\n\u202E\"" + new string('A', 1024);
        fixture.Folder.Types.Items.Add(new PlcType { Name = "Widget" });

        var failure = Assert.Throws<WorkerOperationException>(() => fixture.Create());

        Assert.Equal(WorkerFailureCategories.ValidationError, failure.FailureCategory);
        Assert.Contains("PLC/Types/Folder", failure.Message, StringComparison.Ordinal);
        Assert.Contains("/Widget", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', failure.Message);
        Assert.DoesNotContain('\u202E', failure.Message);
        Assert.True(failure.Message.Length < 1000);
    }

    [Fact]
    public void SourceCreate_LeavesCrossScopeCollisionToPortal()
    {
        var fixture = new Fixture();
        fixture.Plc.TypeGroup.Types.Items.Add(new PlcType { Name = "Widget" });
        var sources = fixture.Unit.ExternalSourceGroup.ExternalSources;
        sources.CreateFromFileAction = (_, _) =>
            new PlcExternalSource
            {
                GenerateAction = (_, _) =>
                    throw new EngineeringTargetInvocationException(
                        "Type belongs to another scope."
                    ),
            };

        var failure = Assert.Throws<WorkerOperationException>(() =>
            fixture.Create("PLC/Units/Unit/Types/Widget")
        );

        Assert.Equal(WorkerFailureCategories.EngineeringRejected, failure.FailureCategory);
        Assert.Single(sources.CreateFromFileCalls);
        Assert.Empty(sources.Items);
        Assert.Empty(fixture.Plc.ExternalSourceGroup.ExternalSources.CreateFromFileCalls);
    }

    [Fact]
    public void SourceCollision_AfterRegistration_RemovesSourceAndReportsPossibleMutation()
    {
        var fixture = new Fixture();
        var sources = fixture.Plc.ExternalSourceGroup.ExternalSources;
        var source = new PlcExternalSource();
        sources.CreateFromFileAction = (_, _) =>
        {
            fixture.Folder.Types.Items.Add(new PlcType { Name = "Widget" });
            return source;
        };
        using var scope = new PlcWriteExecutionScope("create_type");

        var failure = Assert.Throws<WorkerOperationException>(() => fixture.Create());

        Assert.Equal(WorkerFailureCategories.StateChanged, failure.FailureCategory);
        Assert.Single(sources.CreateFromFileCalls);
        Assert.Empty(sources.Items);
        Assert.Equal(1, source.DeleteCalls);
        Assert.Equal(0, source.GenerateCalls);
        Assert.Equal("removed", failure.BlockImportOutcome!.TemporarySourceState);
        Assert.Equal(PlcWriteMutationStates.Possible, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void XmlCreate_ExistingType_IsLeftForNativeImportToRefuse()
    {
        var fixture = new Fixture();
        var group = fixture.Plc.TypeGroup;
        group.Types.Items.Add(new PlcType { Name = "Widget" });
        group.Types.ImportAction = (_, _) =>
            throw new EngineeringTargetInvocationException("Existing type refused.");

        var failure = Assert.Throws<WorkerOperationException>(() => fixture.Create(format: "xml"));

        Assert.Equal(WorkerFailureCategories.EngineeringRejected, failure.FailureCategory);
        Assert.Equal(new[] { ImportOptions.None }, group.Types.ImportCalls);
        Assert.Equal("Widget", Assert.Single(group.Types.Items).Name);
        Assert.Empty(fixture.Plc.ExternalSourceGroup.ExternalSources.CreateFromFileCalls);
    }

    [Fact]
    public void XmlCreate_TwoTypeDeclarationsAreRefusedBeforeImport()
    {
        var fixture = new Fixture();
        var content = Xml.Replace(
            "</Document>",
            "<SW.Types.PlcStruct><AttributeList><Name>Other</Name></AttributeList></SW.Types.PlcStruct></Document>",
            StringComparison.Ordinal
        );

        var failure = Assert.Throws<WorkerOperationException>(() =>
            fixture.Create(format: "xml", content: content)
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, failure.FailureCategory);
        Assert.Empty(fixture.Plc.TypeGroup.Types.ImportCalls);
    }

    [Fact]
    public void XmlCreate_DeclarationNameTakesPrecedenceOverMetadata()
    {
        var fixture = new Fixture();
        fixture.Plc.TypeGroup.Types.ImportAction = (_, _) =>
            throw new EngineeringTargetInvocationException("Native import was reached.");
        var content = Xml.Replace(
            "<Document>",
            "<Document><DocumentInfo><Name>Metadata</Name></DocumentInfo>",
            StringComparison.Ordinal
        );

        var failure = Assert.Throws<WorkerOperationException>(() =>
            fixture.Create(format: "xml", content: content)
        );

        Assert.Equal(WorkerFailureCategories.EngineeringRejected, failure.FailureCategory);
        Assert.Equal(new[] { ImportOptions.None }, fixture.Plc.TypeGroup.Types.ImportCalls);
    }

    [Fact]
    public void XmlUpdate_StillUsesOverride()
    {
        var fixture = new Fixture();
        var group = fixture.Plc.TypeGroup;
        fixture.ConfigureImport(group, fixture.Plc.ExternalSourceGroup)();
        group.Types.ImportAction = (_, _) => group.Types.Items.ToList();

        var (info, _) = PlcTypeImporter.Import(
            fixture.Project,
            new PlcTypeImportRequest(
                "PLC/Types/Widget",
                Xml,
                "xml",
                ContentHashRules.Compute("xml", Xml),
                PlcTypeImportMode.Update
            )
        );

        Assert.Equal("update_type_content", info.Operation);
        Assert.Equal(new[] { ImportOptions.Override }, group.Types.ImportCalls);
    }

    [Theory]
    [InlineData("source")]
    [InlineData("xml")]
    public void Update_EscapesEvidenceAndStagesIndependentlyOfName(string format)
    {
        const string name = "A/B%2F";
        const string path = "PLC/Types/A%2FB%252F";
        var fixture = new Fixture();
        var group = fixture.Plc.TypeGroup;
        var sources = fixture.Plc.ExternalSourceGroup;
        var content = (format == "source" ? Source : Xml).Replace(
            "Widget",
            name,
            StringComparison.Ordinal
        );
        var type = new PlcType
        {
            Name = name,
            ExportAction = (file, _) => File.WriteAllText(file.FullName, content),
        };
        group.Types.Items.Add(type);
        sources.GenerateSourceAction = (_, file, _) => File.WriteAllText(file.FullName, content);
        group.Types.ImportAction = (file, _) =>
        {
            Assert.Equal("type.xml", file.Name);
            Assert.Equal(content, File.ReadAllText(file.FullName));
            return new[] { type };
        };
        sources.ExternalSources.CreateFromFileAction = (sourceName, sourcePath) =>
        {
            Assert.StartsWith("type_tiamcp_", sourceName, StringComparison.Ordinal);
            Assert.Equal("type.udt", Path.GetFileName(sourcePath));
            Assert.Equal(content, File.ReadAllText(sourcePath));
            return new PlcExternalSource
            {
                GenerateAction = (_, _) => new IEngineeringObject[] { type },
            };
        };
        using var scope = new PlcWriteExecutionScope("update_type_content");

        var (info, result) = PlcTypeImporter.Import(
            fixture.Project,
            new PlcTypeImportRequest(
                path,
                content,
                format,
                ContentHashRules.Compute(format, content),
                PlcTypeImportMode.Update
            )
        );

        Assert.True(result.Outcome.TargetMutationCommitted);
        Assert.Equal(name, info.TypeName);
        Assert.Equal(path, info.TypePath);
        Assert.Equal(name, scope.Snapshot()?.Target?.Name);
        Assert.Equal(path, scope.Snapshot()?.Target?.TypePath);
        Assert.Empty(sources.ExternalSources.Items);
    }

    [Theory]
    [InlineData("source", "PLC/Types/Widget")]
    [InlineData("source", "PLC/Types/Folder/Widget")]
    [InlineData("source", "PLC/Units/Unit/Types/Widget")]
    [InlineData("xml", "PLC/Types/Widget")]
    [InlineData("xml", "PLC/Types/Folder/Widget")]
    [InlineData("xml", "PLC/Units/Unit/Types/Widget")]
    public void Create_UsesRequestedFolderAndSourceGroup(string format, string path)
    {
        var fixture = new Fixture();
        var group = path switch
        {
            "PLC/Types/Folder/Widget" => fixture.Folder,
            "PLC/Units/Unit/Types/Widget" => fixture.Unit.TypeGroup,
            _ => fixture.Plc.TypeGroup,
        };
        var unit = group == fixture.Unit.TypeGroup;
        var sources = unit ? fixture.Unit.ExternalSourceGroup : fixture.Plc.ExternalSourceGroup;
        fixture.ConfigureImport(group, sources);
        using var scope = new PlcWriteExecutionScope("create_type");

        var (info, result) = fixture.Create(path, format);

        Assert.Equal("create_type", info.Operation);
        Assert.Equal(path, info.TypePath);
        Assert.Equal("Widget", info.TypeName);
        Assert.Equal(format, info.Format);
        Assert.True(info.ProjectNodeRemoved);
        Assert.Equal(1, info.GeneratedObjectCount);
        Assert.True(result.Outcome.TargetMutationCommitted);
        Assert.Equal("Widget", Assert.Single(group.Types.Items).Name);
        var target = Assert.IsType<PlcWriteExecutionTargetInfo>(scope.Snapshot()!.Target);
        Assert.Equal("Type", target.Kind);
        Assert.Equal(path, target.TypePath);
        Assert.Empty(sources.ExternalSources.Items);
        Assert.Empty(
            (unit ? fixture.Plc.ExternalSourceGroup : fixture.Unit.ExternalSourceGroup)
                .ExternalSources
                .CreateFromFileCalls
        );
        if (format == "source")
        {
            Assert.Single(sources.ExternalSources.CreateFromFileCalls);
            Assert.Empty(group.Types.ImportCalls);
        }
        else
        {
            Assert.Empty(sources.ExternalSources.CreateFromFileCalls);
            Assert.Equal(new[] { ImportOptions.None }, group.Types.ImportCalls);
        }
    }

    [Theory]
    [InlineData("Widget", WorkerFailureCategories.ValidationError)]
    [InlineData("PLC/Units/Types/Widget", WorkerFailureCategories.ValidationError)]
    [InlineData("PLC/Types/Missing/Widget", WorkerFailureCategories.TargetNotFound)]
    [InlineData("PLC/Types/DifferentName", WorkerFailureCategories.ValidationError)]
    [InlineData("PLC/Types/WIDGET", WorkerFailureCategories.ValidationError)]
    public void InvalidAddressOrDeclaration_IsRefusedBeforeRegistration(
        string path,
        string category
    )
    {
        var fixture = new Fixture();

        var failure = Assert.Throws<WorkerOperationException>(() => fixture.Create(path));

        Assert.Equal(category, failure.FailureCategory);
        Assert.Equal("not_started", failure.BlockImportOutcome!.ImportStage);
        Assert.Empty(fixture.Plc.ExternalSourceGroup.ExternalSources.CreateFromFileCalls);
    }

    private sealed class SuccessCompiler : ICompilable
    {
        public CompilerResult Compile() => new() { State = CompilerResultState.Success };
    }

    private sealed class Fixture
    {
        public SiemensProject Project { get; } = new();
        public PlcSoftware Plc { get; } =
            new() { Name = "PLC", CompilerService = new SuccessCompiler() };
        public PlcUnit Unit { get; } = new() { Name = "Unit" };
        public PlcTypeUserGroup Folder { get; } = new() { Name = "Folder" };

        public Fixture()
        {
            var device = new Device { Name = "Station" };
            device.DeviceItems.Items.Add(
                new DeviceItem { Container = new SoftwareContainer { Software = Plc } }
            );
            Project.Devices.Items.Add(device);
            Plc.TypeGroup.Groups.Items.Add(Folder);
            Plc.UnitProvider = new PlcUnitProvider();
            Plc.UnitProvider.UnitGroup.Units.Items.Add(Unit);
        }

        public (PlcTypeImportResultInfo Info, BlockImportResult Result) Create(
            string path = "PLC/Types/Widget",
            string format = "source",
            string? content = null
        ) =>
            PlcTypeImporter.Import(
                Project,
                new PlcTypeImportRequest(
                    path,
                    content ?? (format == "xml" ? Xml : Source),
                    format,
                    "ignored-on-create",
                    PlcTypeImportMode.Create
                )
            );

        public Func<PlcType> ConfigureImport(
            PlcTypeGroup group,
            PlcExternalSourceSystemGroup sources
        )
        {
            PlcType CreateType()
            {
                var type = new PlcType
                {
                    Name = "Widget",
                    ExportAction = (file, _) => File.WriteAllText(file.FullName, Xml),
                };
                group.Types.Items.Add(type);
                return type;
            }

            group.Types.ImportAction = (file, _) =>
            {
                Assert.Equal("type.xml", file.Name);
                Assert.Equal(Xml, File.ReadAllText(file.FullName));
                return new[] { CreateType() };
            };
            sources.ExternalSources.CreateFromFileAction = (sourceName, sourcePath) =>
            {
                Assert.StartsWith("type_tiamcp_", sourceName, StringComparison.Ordinal);
                Assert.Equal("type.udt", Path.GetFileName(sourcePath));
                Assert.Equal(Source, File.ReadAllText(sourcePath));
                return new PlcExternalSource
                {
                    GenerateAction = (target, option) =>
                    {
                        Assert.Same(group as PlcTypeUserGroup, target);
                        Assert.Equal(GenerateBlockOption.None, option);
                        return new IEngineeringObject[] { CreateType() };
                    },
                };
            };
            sources.GenerateSourceAction = (_, file, _) => File.WriteAllText(file.FullName, Source);
            return CreateType;
        }
    }
}
