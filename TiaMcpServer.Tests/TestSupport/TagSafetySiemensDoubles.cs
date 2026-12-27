// Offline boundary doubles for source-linked readers and the project snapshot walker.
// These model object access only; no Openness assemblies or processes are loaded.
using System.Collections;

namespace Siemens.Engineering
{
    public abstract class NamedObject : IEngineeringServiceProvider, IEngineeringObject
    {
        private IEngineeringObject? parent;
        public Exception? ParentFailure { get; set; }
        public IEngineeringObject? Parent
        {
            get => ParentFailure is null ? parent : throw ParentFailure;
            set => parent = value;
        }

        public virtual object GetAttribute(string attributeName) =>
            attributeName == "Name"
                ? Name
                : throw new EngineeringException($"Attribute '{attributeName}' is not modeled.");

        public virtual void SetAttribute(string attributeName, object value) =>
            throw new EngineeringException($"Attribute '{attributeName}' is not modeled.");

        private string name = string.Empty;
        public Exception? NameFailure { get; set; }

        /// <summary>Models Portal silently keeping the old name (a colliding rename does not throw).</summary>
        public bool IgnoreNameWrites { get; set; }

        /// <summary>Models an interruption after a name setter has already had its effect.</summary>
        public Action? AfterNameWrite { get; set; }
        public string Name
        {
            get => NameFailure is null ? name : throw NameFailure;
            set
            {
                if (!IgnoreNameWrites)
                    name = value;
                AfterNameWrite?.Invoke();
            }
        }
        public CrossReference.CrossReferenceService? CrossReferenceService { get; set; }
        public Library.Types.LibraryTypeInstanceInfo? LibraryTypeInstanceInfo { get; set; }
        public Exception? LibraryTypeInstanceInfoFailure { get; set; }
        public Func<Library.Types.LibraryTypeInstanceInfo?>? ReadLibraryTypeInstanceInfo { get; set; }
        public int LibraryTypeInstanceInfoRequests { get; private set; }
        public Exception? CrossReferenceServiceFailure { get; set; }
        public int CrossReferenceServiceRequests { get; private set; }

        public virtual T? GetService<T>()
            where T : class
        {
            if (typeof(T) == typeof(Library.Types.LibraryTypeInstanceInfo))
            {
                LibraryTypeInstanceInfoRequests++;
                if (LibraryTypeInstanceInfoFailure is not null)
                    throw LibraryTypeInstanceInfoFailure;
                return (
                        ReadLibraryTypeInstanceInfo is null
                            ? LibraryTypeInstanceInfo
                            : ReadLibraryTypeInstanceInfo()
                    ) as T;
            }
            if (typeof(T) != typeof(CrossReference.CrossReferenceService))
                return null;
            CrossReferenceServiceRequests++;
            if (CrossReferenceServiceFailure is not null)
                throw CrossReferenceServiceFailure;
            return CrossReferenceService as T;
        }
    }

    public class Composition<T> : IEnumerable<T>
        where T : NamedObject
    {
        public IEngineeringObject? Parent { get; set; }
        public List<T> Items { get; } = new();
        public Exception? EnumerationFailure { get; set; }
        public int YieldedItemCount { get; private set; }
        public int Count => Items.Count;

        public T? Find(string name) =>
            this.FirstOrDefault(x =>
                string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)
            );

        public IEnumerator<T> GetEnumerator()
        {
            foreach (var item in Items)
            {
                if (Parent is not null && item.Parent is null)
                    item.Parent = Parent;
                YieldedItemCount++;
                yield return item;
            }
            if (EnumerationFailure is not null)
                throw EnumerationFailure;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public abstract partial class ProjectBase
    {
        public Composition<HW.Device> Devices { get; } = new();
        public Composition<HW.DeviceUserGroup> DeviceGroups { get; } = new();
    }

    public sealed partial class Project : ProjectBase
    {
        private HW.DeviceSystemGroup ungroupedDevicesGroup = new();
        public Exception? UngroupedDevicesGroupFailure { get; set; }
        public HW.DeviceSystemGroup UngroupedDevicesGroup
        {
            get =>
                UngroupedDevicesGroupFailure is null
                    ? ungroupedDevicesGroup
                    : throw UngroupedDevicesGroupFailure;
            set => ungroupedDevicesGroup = value;
        }
    }

    public enum ExportOptions
    {
        None,
    }

    public enum ImportOptions
    {
        None = 0,
        Override = 1,
    }

    public enum DocumentInfoOptions
    {
        None,
    }

    public class EngineeringException : Exception
    {
        public EngineeringException() { }

        public EngineeringException(string message)
            : base(message) { }

        public EngineeringException(string message, Exception inner)
            : base(message, inner) { }
    }

    // Match the Openness hierarchy: Portal loss is not an ordinary EngineeringException.
    public sealed class NonRecoverableException : Exception
    {
        public NonRecoverableException(string message)
            : base(message) { }
    }

    // Openness throws this (not System.NotSupportedException) for an attribute the object does not have.
    public sealed class EngineeringNotSupportedException : EngineeringException
    {
        public EngineeringNotSupportedException(string message)
            : base(message) { }
    }

    public interface IEngineeringServiceProvider
    {
        T? GetService<T>()
            where T : class;
    }

    public interface IEngineeringObject
    {
        IEngineeringObject? Parent { get; }
        object GetAttribute(string name);
        void SetAttribute(string name, object value);
    }
}

namespace Siemens.Engineering.CrossReference
{
    public enum CrossReferenceFilter
    {
        AllObjects,
        ObjectsWithReferences,
        ObjectsWithoutReferences,
        UnusedObjects,
    }

    public sealed class CrossReferenceService
    {
        public CrossReferenceResult Result { get; set; } = new();
        public Exception? Failure { get; set; }
        public List<CrossReferenceFilter> Queries { get; } = new();

        public CrossReferenceResult GetCrossReferences(CrossReferenceFilter filter)
        {
            Queries.Add(filter);
            if (Failure is not null)
                throw Failure;
            return Result;
        }
    }

    public sealed class CrossReferenceResult
    {
        public Composition<SourceObject> Sources { get; } = new();
    }

    public class CrossReferenceObject : NamedObject
    {
        private string typeName = string.Empty;
        public Exception? TypeNameFailure { get; set; }
        public string TypeName
        {
            get => TypeNameFailure is null ? typeName : throw TypeNameFailure;
            set => typeName = value;
        }
        public string Path { get; set; } = string.Empty;
        public string Device { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
    }

    public sealed class SourceObject : CrossReferenceObject
    {
        public Composition<ReferenceObject> References { get; } = new();
        public Composition<SourceObject> Children { get; } = new();
    }

    public sealed class ReferenceObject : CrossReferenceObject
    {
        public Composition<Location> Locations { get; } = new();
    }

    public sealed class Location : CrossReferenceObject
    {
        public Access Access { get; set; }
        public ReferenceType ReferenceType { get; set; }
        public string ReferenceLocation { get; set; } = string.Empty;
        public IEngineeringObject? ReferencedAs { get; set; }
        public string ReferencedAsName { get; set; } = string.Empty;
    }

    // Members and values match the V21 metadata and the reference stub.
    public enum Access
    {
        Undefined,
        Read,
        Write,
        RW,
        Unknown,
        Definition,
        Declaration,
        Interface,
        Jump,
        Monitor,
        Modify,
        Force,
        Call,
        UC,
        CC,
        Multiinstance,
        InstanceDB,
        Open,
        Interlock,
        Supervision,
        Actions,
        Transition,
        ReadAndSymbol,
        WriteAndSymbol,
        ReadWriteAndSymbol,
        InstanceAndSymbol,
        MultiinstanceAndSymbol,
        ProDiagSupervision,
        DefaultValue,
        ArrayBoundary,
        StringLength,
        TypeAlarm,
        InstanceAlarm,
        Parameterinstance,
        ParameterinstanceAndSymbol,
        CreateReference,
        CreateReferenceAndSymbol,
    }

    public enum ReferenceType
    {
        Uses,
        UsedBy,
        Undefined,
        TypeInstance,
        InstanceType,
        Assigns,
        MemberGroup,
        GroupMember,
        Defines,
        DefinedBy,
        OverlapsWith,
        Scope,
        Unknown,
    }
}

namespace Siemens.Engineering.Compiler
{
    public interface ICompilable
    {
        CompilerResult Compile();
    }

    public enum CompilerResultState
    {
        Success,
        Warning,
        Error,
    }

    public sealed class CompilerResult
    {
        private readonly List<CompilerResultMessage> messages = new();
        public CompilerResultState State { get; set; }
        public int ErrorCount { get; set; }
        public int WarningCount { get; set; }
        public Exception? MessagesFailure { get; set; }
        public List<CompilerResultMessage> Messages =>
            MessagesFailure is null ? messages : throw MessagesFailure;
    }

    public class CompilerResultMessage
    {
        public string Description { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public CompilerResultState State { get; set; }
        public int ErrorCount { get; set; }
        public int WarningCount { get; set; }
        public List<CompilerResultMessage> Messages { get; } = new();
    }
}

namespace Siemens.Engineering.HW
{
    public sealed class Device : NamedObject
    {
        public Device() => DeviceItems.Parent = this;

        public DeviceItemComposition DeviceItems { get; } = new();
        public Exception? TypeIdentifierFailure { get; set; }
        private string? typeIdentifier;
        public string? TypeIdentifier
        {
            get => TypeIdentifierFailure is null ? typeIdentifier : throw TypeIdentifierFailure;
            set => typeIdentifier = value;
        }
    }

    public sealed class DeviceUserGroup : NamedObject
    {
        public Composition<Device> Devices { get; } = new();
        public Composition<DeviceUserGroup> Groups { get; } = new();
    }

    public sealed class DeviceSystemGroup : NamedObject
    {
        private Composition<Device> devices = new();
        public Exception? DevicesFailure { get; set; }
        public Composition<Device> Devices
        {
            get => DevicesFailure is null ? devices : throw DevicesFailure;
            set => devices = value;
        }
    }

    public sealed class DeviceItemComposition : Composition<DeviceItem> { }

    public sealed class DeviceItem : NamedObject
    {
        public DeviceItem() => DeviceItems.Parent = this;

        public int PositionNumber { get; set; }
        public DeviceItemComposition DeviceItems { get; } = new();
        public Features.SoftwareContainer? Container { get; set; }
        public Features.NetworkInterface? NetworkInterface { get; set; }
        public Exception? ServiceFailure { get; set; }
        public Exception? TypeIdentifierFailure { get; set; }
        private string? typeIdentifier;
        public string? TypeIdentifier
        {
            get => TypeIdentifierFailure is null ? typeIdentifier : throw TypeIdentifierFailure;
            set => typeIdentifier = value;
        }

        public override T? GetService<T>()
            where T : class
        {
            if (ServiceFailure is not null)
                throw ServiceFailure;
            return Container as T ?? NetworkInterface as T;
        }
    }
}

namespace Siemens.Engineering.HW.Features
{
    public sealed class SoftwareContainer
    {
        public object? Software { get; set; }
    }
}

namespace Siemens.Engineering.SW
{
    public sealed partial class PlcSoftware
        : NamedObject,
            IEngineeringServiceProvider,
            Library.Types.IInstanceSearchScope
    {
        public PlcSoftware()
        {
            blockGroup.Parent = this;
            tagTableGroup.Parent = this;
            TypeGroup.Parent = this;
            TechnologicalObjectGroup.Parent = this;
        }

        private readonly Blocks.PlcBlockSystemGroup blockGroup = new();
        private readonly Tags.PlcTagTableGroup tagTableGroup = new();
        public Exception? TagTableGroupFailure { get; set; }
        public Tags.PlcTagTableGroup TagTableGroup =>
            TagTableGroupFailure is null ? tagTableGroup : throw TagTableGroupFailure;
        public Exception? BlockGroupFailure { get; set; }
        public Blocks.PlcBlockSystemGroup BlockGroup =>
            BlockGroupFailure is null ? blockGroup : throw BlockGroupFailure;
        public Types.PlcTypeGroup TypeGroup { get; } = new();
        public Units.PlcUnitProvider? UnitProvider { get; set; }
        public Exception? UnitProviderFailure { get; set; }
        public ExternalSources.PlcExternalSourceSystemGroup ExternalSourceGroup { get; } = new();
        public Compiler.ICompilable? CompilerService { get; set; }

        public override T? GetService<T>()
            where T : class =>
            UnitProviderFailure is not null && typeof(T) == typeof(Units.PlcUnitProvider)
                ? throw UnitProviderFailure
                : UnitProvider as T ?? CompilerService as T ?? base.GetService<T>();
    }
}

namespace Siemens.Engineering.SW.Tags
{
    public sealed class PlcTagTableGroup : NamedObject
    {
        public PlcTagTableGroup()
        {
            TagTables.Parent = this;
            Groups.Parent = this;
        }

        public PlcTagTableComposition TagTables { get; } = new();
        public Composition<PlcTagTableGroup> Groups { get; } = new();
    }

    public sealed class PlcTagTableComposition : Composition<PlcTagTable>
    {
        public Func<
            Library.MasterCopies.MasterCopy,
            Library.MasterCopies.MasterCopyMode,
            PlcTagTable
        >? CreateFromAction { get; set; }

        public PlcTagTable CreateFrom(
            Library.MasterCopies.MasterCopy copy,
            Library.MasterCopies.MasterCopyMode mode
        ) =>
            (
                CreateFromAction
                ?? throw new InvalidOperationException("Unconfigured tag-table CreateFrom.")
            )(copy, mode);

        public PlcTagTable Create(string name)
        {
            var table = new PlcTagTable { Name = name, Owner = this };
            Items.Add(table);
            return table;
        }
    }

    public sealed class PlcTagComposition : Composition<PlcTag>
    {
        public Action<PlcTag>? Created { get; set; }

        public PlcTag Create(string name, string dataTypeName, string logicalAddress)
        {
            var tag = new PlcTag
            {
                Name = name,
                DataTypeName = dataTypeName,
                LogicalAddress = logicalAddress,
                Owner = this,
            };
            Items.Add(tag);
            Created?.Invoke(tag);
            return tag;
        }
    }

    public sealed class PlcUserConstantComposition : Composition<PlcUserConstant>
    {
        public Action<PlcUserConstant>? Created { get; set; }

        public PlcUserConstant Create(string name)
        {
            var constant = new PlcUserConstant { Name = name, Owner = this };
            Items.Add(constant);
            Created?.Invoke(constant);
            return constant;
        }
    }

    public sealed class PlcTagTable : NamedObject, Library.MasterCopies.IMasterCopySource
    {
        public PlcTagComposition Tags { get; } = new();
        public PlcUserConstantComposition UserConstants { get; } = new();
        internal PlcTagTableComposition? Owner { get; set; }

        public void Delete() => Owner?.Items.Remove(this);

        public Composition<PlcSystemConstant> SystemConstants { get; } = new();
        public bool IsDefault { get; set; }

        public void Export(
            FileInfo path,
            ExportOptions options,
            DocumentInfoOptions documentInfo
        ) => throw new NotSupportedException("Export is outside this offline collision fixture.");
    }

    public sealed class PlcTag : NamedObject
    {
        internal PlcTagComposition? Owner { get; set; }
        public MultilingualText Comment { get; } = new();

        public void Delete() => Owner?.Items.Remove(this);

        private string dataTypeName = "Bool";
        private string logicalAddress = "%I0.0";
        internal Func<Exception?>? ReadDataTypeFailure { get; set; }
        internal Action? AfterPropertyWrite { get; set; }
        internal bool EnableAccessWhenWritable { get; set; }

        public new string Name
        {
            get => base.Name;
            set
            {
                base.Name = value;
                AfterPropertyWrite?.Invoke();
            }
        }
        public string DataTypeName
        {
            get => ReadDataTypeFailure?.Invoke() is { } failure ? throw failure : dataTypeName;
            set
            {
                dataTypeName = value;
                AfterPropertyWrite?.Invoke();
            }
        }
        public string LogicalAddress
        {
            get => logicalAddress;
            set
            {
                logicalAddress = value;
                AfterPropertyWrite?.Invoke();
            }
        }
        private bool externalAccessible,
            externalVisible,
            externalWritable;
        public Exception? ExternalAccessibleFailure { get; set; }

        /// <summary>Makes the setter throw without applying the value.</summary>
        internal Exception? ExternalAccessibleWriteFailure { get; set; }
        public Exception? ExternalVisibleFailure { get; set; }
        public Exception? ExternalWritableFailure { get; set; }
        public bool ExternalAccessible
        {
            get =>
                ExternalAccessibleFailure is null
                    ? externalAccessible
                    : throw ExternalAccessibleFailure;
            set
            {
                if (ExternalAccessibleWriteFailure is not null)
                    throw ExternalAccessibleWriteFailure;
                externalAccessible = value;
                AfterPropertyWrite?.Invoke();
            }
        }
        public bool ExternalVisible
        {
            get => ExternalVisibleFailure is null ? externalVisible : throw ExternalVisibleFailure;
            set
            {
                externalVisible = value;
                AfterPropertyWrite?.Invoke();
            }
        }
        public bool ExternalWritable
        {
            get =>
                ExternalWritableFailure is null ? externalWritable : throw ExternalWritableFailure;
            set
            {
                externalWritable = value;
                if (value && EnableAccessWhenWritable)
                    externalAccessible = true;
                AfterPropertyWrite?.Invoke();
            }
        }
    }

    public sealed class PlcSystemConstant : NamedObject { }

    public sealed class PlcUserConstant : NamedObject
    {
        internal PlcUserConstantComposition? Owner { get; set; }
        public MultilingualText Comment { get; } = new();

        public void Delete() => Owner?.Items.Remove(this);

        public string DataTypeName { get; set; } = "Int";
        private object value = "25";
        public Exception? ValueFailure { get; set; }
        public object Value
        {
            get => ValueFailure is null ? value : throw ValueFailure;
            set => this.value = value;
        }
    }
}

namespace Siemens.Engineering.SW.Blocks
{
    public class PlcBlock
        : NamedObject,
            IEngineeringServiceProvider,
            ExternalSources.IGenerateSource
    {
        public Compiler.ICompilable? CompilerService { get; set; }

        public override T? GetService<T>()
            where T : class => CompilerService as T ?? base.GetService<T>();

        public int Number { get; set; }
        public bool Deleted { get; private set; }
        public Action? DeleteAction { get; set; }

        public void Delete()
        {
            if (DeleteAction is not null)
            {
                DeleteAction();
                return;
            }
            Deleted = true;
            if (Parent is PlcBlockGroup group)
                group.Blocks.Items.Remove(this);
        }

        public Action<FileInfo, ExportOptions>? ExportAction { get; set; }
        public Func<
            DirectoryInfo,
            string,
            DocumentExportResult
        >? ExportAsDocumentsAction { get; set; }

        public DocumentExportResult ExportAsDocuments(DirectoryInfo directory, string name) =>
            (
                ExportAsDocumentsAction
                ?? throw new InvalidOperationException("Unconfigured block ExportAsDocuments.")
            )(directory, name);

        public void Export(FileInfo path, ExportOptions options) =>
            (ExportAction ?? throw new InvalidOperationException("Unconfigured block Export."))(
                path,
                options
            );

        public string ProgrammingLanguage { get; set; } = "SCL";
        public string? HeaderAuthor { get; set; }
        public string? HeaderFamily { get; set; }
        public string? HeaderName { get; set; }
        public System.Version? HeaderVersion { get; set; }

        // Change state; a configured failure makes the getter throw as Openness does.
        private DateTime modifiedDate;
        private bool isConsistent = true;
        private bool isKnowHowProtected;
        public Exception? ModifiedDateFailure { get; set; }
        public Exception? IsConsistentFailure { get; set; }
        public Exception? IsKnowHowProtectedFailure { get; set; }
        public DateTime ModifiedDate
        {
            get => ModifiedDateFailure is null ? modifiedDate : throw ModifiedDateFailure;
            set => modifiedDate = value;
        }
        public bool IsConsistent
        {
            get => IsConsistentFailure is null ? isConsistent : throw IsConsistentFailure;
            set => isConsistent = value;
        }
        public bool IsKnowHowProtected
        {
            get =>
                IsKnowHowProtectedFailure is null
                    ? isKnowHowProtected
                    : throw IsKnowHowProtectedFailure;
            set => isKnowHowProtected = value;
        }
    }

    public class CodeBlock : PlcBlock, Library.MasterCopies.IMasterCopySource { }

    public sealed class CodeBlockLibraryTypeVersion : Library.Types.LibraryTypeVersion { }

    public class DataBlock : PlcBlock, Library.MasterCopies.IMasterCopySource { }

    public sealed class OB : CodeBlock
    {
        public string? SecondaryType { get; set; }
    }

    public sealed class FB : CodeBlock { }

    public sealed class FC : CodeBlock { }

    public sealed class GlobalDB : DataBlock { }

    public class InstanceDB : DataBlock { }

    public sealed class ArrayDB : DataBlock { }

    public sealed class PlcBlockComposition : Composition<PlcBlock>
    {
        public List<(
            CodeBlockLibraryTypeVersion Version,
            Library.Types.UpdatePathsMode Mode
        )> CreateFromVersionCalls { get; } = new();
        public Func<
            CodeBlockLibraryTypeVersion,
            Library.Types.UpdatePathsMode,
            PlcBlock
        >? CreateFromVersionAction { get; set; }

        public PlcBlock CreateFrom(
            CodeBlockLibraryTypeVersion version,
            Library.Types.UpdatePathsMode mode
        )
        {
            CreateFromVersionCalls.Add((version, mode));
            return (
                CreateFromVersionAction
                ?? throw new InvalidOperationException("Unconfigured block version CreateFrom.")
            )(version, mode);
        }

        public Func<
            Library.MasterCopies.MasterCopy,
            Library.MasterCopies.MasterCopyMode,
            PlcBlock
        >? CreateFromAction { get; set; }

        public PlcBlock CreateFrom(
            Library.MasterCopies.MasterCopy copy,
            Library.MasterCopies.MasterCopyMode mode
        ) =>
            (
                CreateFromAction
                ?? throw new InvalidOperationException("Unconfigured block CreateFrom.")
            )(copy, mode);

        public List<ImportOptions> ImportCalls { get; } = new();
        public List<(
            DirectoryInfo Directory,
            string Name,
            SW.ImportDocumentOptions Options
        )> ImportFromDocumentsCalls { get; } = new();
        public Func<
            DirectoryInfo,
            string,
            SW.ImportDocumentOptions,
            SW.DocumentImportResultForBlocks
        >? ImportFromDocumentsAction { get; set; }

        public SW.DocumentImportResultForBlocks ImportFromDocuments(
            DirectoryInfo directory,
            string name,
            SW.ImportDocumentOptions options
        )
        {
            ImportFromDocumentsCalls.Add((directory, name, options));
            return ImportFromDocumentsAction is null
                ? new() { State = SW.DocumentResultState.Success }
                : ImportFromDocumentsAction(directory, name, options);
        }

        public List<string> ImportedDocuments { get; } = new();

        // Blocks the next import yields; they are also added to this composition, as TIA would.
        public List<PlcBlock> ImportResult { get; } = new();
        public Func<FileInfo, ImportOptions, IList<PlcBlock>>? ImportAction { get; set; }

        public IList<PlcBlock> Import(FileInfo path, ImportOptions importOptions)
        {
            ImportCalls.Add(importOptions);
            if (path.Exists)
                ImportedDocuments.Add(File.ReadAllText(path.FullName));
            if (ImportAction is not null)
                return ImportAction(path, importOptions);
            Items.AddRange(ImportResult);
            return ImportResult.ToList();
        }
    }

    public sealed class PlcBlockUserGroupComposition : Composition<PlcBlockGroup>
    {
        public PlcBlockUserGroup Create(string name)
        {
            var group = new PlcBlockUserGroup { Name = name };
            Items.Add(group);
            return group;
        }
    }

    public class PlcBlockGroup : NamedObject
    {
        public PlcBlockGroup()
        {
            Blocks.Parent = this;
            Groups.Parent = this;
        }

        public PlcBlockComposition Blocks { get; } = new();
        public PlcBlockUserGroupComposition Groups { get; } = new();
    }

    public sealed class PlcBlockSystemGroup : PlcBlockGroup
    {
        public Composition<PlcSystemBlockGroup> SystemBlockGroups { get; } = new();
    }

    public sealed class PlcBlockUserGroup : PlcBlockGroup
    {
        public bool Deleted { get; private set; }
        public int DeleteCalls { get; private set; }
        public Action? DeleteAction { get; set; }

        public void Delete()
        {
            DeleteCalls++;
            DeleteAction?.Invoke();
            Deleted = true;
        }
    }

    public sealed class PlcSystemBlockGroup : NamedObject
    {
        public PlcSystemBlockGroup()
        {
            Blocks.Parent = this;
            Groups.Parent = this;
        }

        public Composition<PlcBlock> Blocks { get; } = new();
        public Composition<PlcSystemBlockGroup> Groups { get; } = new();
    }
}

namespace Siemens.Engineering.SW.Types
{
    public sealed class PlcTypeLibraryTypeVersion : Library.Types.LibraryTypeVersion { }

    public sealed class PlcType
        : NamedObject,
            Library.MasterCopies.IMasterCopySource,
            ExternalSources.IGenerateSource
    {
        public bool Deleted { get; private set; }
        public Action? DeleteAction { get; set; }

        public void Delete()
        {
            if (DeleteAction is not null)
            {
                DeleteAction();
                return;
            }
            Deleted = true;
            if (Parent is PlcTypeGroup group)
                group.Types.Items.Remove(this);
        }

        // Change state; a configured failure makes the getter throw as Openness does.
        private DateTime modifiedDate;
        private DateTime interfaceModifiedDate;
        private bool isConsistent = true;
        private bool isKnowHowProtected;
        public Exception? ModifiedDateFailure { get; set; }
        public Exception? InterfaceModifiedDateFailure { get; set; }
        public Exception? IsConsistentFailure { get; set; }
        public Exception? IsKnowHowProtectedFailure { get; set; }
        public DateTime ModifiedDate
        {
            get => ModifiedDateFailure is null ? modifiedDate : throw ModifiedDateFailure;
            set => modifiedDate = value;
        }
        public DateTime InterfaceModifiedDate
        {
            get =>
                InterfaceModifiedDateFailure is null
                    ? interfaceModifiedDate
                    : throw InterfaceModifiedDateFailure;
            set => interfaceModifiedDate = value;
        }
        public bool IsConsistent
        {
            get => IsConsistentFailure is null ? isConsistent : throw IsConsistentFailure;
            set => isConsistent = value;
        }
        public bool IsKnowHowProtected
        {
            get =>
                IsKnowHowProtectedFailure is null
                    ? isKnowHowProtected
                    : throw IsKnowHowProtectedFailure;
            set => isKnowHowProtected = value;
        }

        public Action<FileInfo, ExportOptions>? ExportAction { get; set; }

        public void Export(FileInfo path, ExportOptions options) =>
            (ExportAction ?? throw new InvalidOperationException("Unconfigured type Export."))(
                path,
                options
            );
    }

    public sealed class PlcTypeComposition : Composition<PlcType>
    {
        public List<ImportOptions> ImportCalls { get; } = new();
        public Func<FileInfo, ImportOptions, IList<PlcType>>? ImportAction { get; set; }

        public IList<PlcType> Import(FileInfo path, ImportOptions importOptions)
        {
            ImportCalls.Add(importOptions);
            if (ImportAction is not null)
                return ImportAction(path, importOptions);
            return Items.ToList();
        }

        public List<(
            PlcTypeLibraryTypeVersion Version,
            Library.Types.UpdatePathsMode Mode
        )> CreateFromVersionCalls { get; } = new();
        public Func<
            PlcTypeLibraryTypeVersion,
            Library.Types.UpdatePathsMode,
            PlcType
        >? CreateFromVersionAction { get; set; }

        public PlcType CreateFrom(
            PlcTypeLibraryTypeVersion version,
            Library.Types.UpdatePathsMode mode
        )
        {
            CreateFromVersionCalls.Add((version, mode));
            return (
                CreateFromVersionAction
                ?? throw new InvalidOperationException("Unconfigured type version CreateFrom.")
            )(version, mode);
        }

        public Func<
            Library.MasterCopies.MasterCopy,
            Library.MasterCopies.MasterCopyMode,
            PlcType
        >? CreateFromAction { get; set; }

        public PlcType CreateFrom(
            Library.MasterCopies.MasterCopy copy,
            Library.MasterCopies.MasterCopyMode mode
        ) =>
            (
                CreateFromAction
                ?? throw new InvalidOperationException("Unconfigured type CreateFrom.")
            )(copy, mode);
    }

    public class PlcTypeGroup : NamedObject
    {
        public PlcTypeGroup()
        {
            Types.Parent = this;
            Groups.Parent = this;
        }

        public PlcTypeComposition Types { get; } = new();
        public PlcTypeUserGroupComposition Groups { get; } = new();
    }

    public sealed class PlcTypeUserGroupComposition : Composition<PlcTypeGroup>
    {
        public PlcTypeUserGroup Create(string name)
        {
            var group = new PlcTypeUserGroup { Name = name };
            Items.Add(group);
            return group;
        }
    }

    public sealed class PlcTypeUserGroup : PlcTypeGroup
    {
        public int DeleteCalls { get; private set; }
        public Action? DeleteAction { get; set; }

        public void Delete()
        {
            DeleteCalls++;
            DeleteAction?.Invoke();
            if (Parent is PlcTypeGroup group)
                group.Groups.Items.Remove(this);
        }
    }
}

namespace Siemens.Engineering.SW.ExternalSources
{
    public interface IGenerateSource { }

    public enum GenerateOptions
    {
        None = 0,
        WithDependencies = 1,
    }

    public enum GenerateBlockOption
    {
        None = 0,
    }

    public sealed class PlcExternalSource : NamedObject
    {
        public int GenerateCalls { get; private set; }
        public int DeleteCalls { get; private set; }
        public Action? DeleteAction { get; set; }
        public Func<
            IEngineeringObject?,
            GenerateBlockOption,
            IList<IEngineeringObject>
        >? GenerateAction { get; set; }

        public IList<IEngineeringObject> GenerateBlocksFromSource(GenerateBlockOption option) =>
            Generate(null, option);

        public IList<IEngineeringObject> GenerateBlocksFromSource(
            Blocks.PlcBlockUserGroup group,
            GenerateBlockOption option
        ) => Generate(group, option);

        public IList<IEngineeringObject> GenerateBlocksFromSource(
            Types.PlcTypeUserGroup group,
            GenerateBlockOption option
        ) => Generate(group, option);

        private IList<IEngineeringObject> Generate(
            IEngineeringObject? group,
            GenerateBlockOption option
        )
        {
            GenerateCalls++;
            return (
                GenerateAction
                ?? throw new InvalidOperationException("Unconfigured GenerateBlocksFromSource.")
            )(group, option);
        }

        public void Delete()
        {
            DeleteCalls++;
            if (DeleteAction is not null)
            {
                DeleteAction();
                return;
            }
            if (Parent is PlcExternalSourceComposition owner)
                owner.Items.Remove(this);
        }
    }

    public sealed class PlcExternalSourceComposition : NamedObject
    {
        public List<PlcExternalSource> Items { get; } = new();
        public List<(string Name, string Path)> CreateFromFileCalls { get; } = new();
        public Func<string, string, PlcExternalSource>? CreateFromFileAction { get; set; }

        public PlcExternalSource CreateFromFile(string name, string path)
        {
            CreateFromFileCalls.Add((name, path));
            var source = (
                CreateFromFileAction
                ?? throw new InvalidOperationException("Unconfigured source CreateFromFile.")
            )(name, path);
            source.Parent = this;
            Items.Add(source);
            return source;
        }
    }

    public sealed class PlcExternalSourceSystemGroup
    {
        public PlcExternalSourceComposition ExternalSources { get; } = new();
        public Action<
            IEnumerable<IGenerateSource>,
            FileInfo,
            GenerateOptions
        >? GenerateSourceAction { get; set; }

        public void GenerateSource(
            IEnumerable<IGenerateSource> sources,
            FileInfo file,
            GenerateOptions options
        ) =>
            (
                GenerateSourceAction
                ?? throw new InvalidOperationException("Unconfigured GenerateSource.")
            )(sources, file, options);
    }
}

namespace Siemens.Engineering.SW.Units
{
    public sealed class PlcUnitProvider
    {
        public PlcUnitGroup UnitGroup { get; } = new();
    }

    public sealed class PlcUnitGroup
    {
        public Composition<PlcUnit> Units { get; } = new();
    }

    public sealed class PlcUnit : NamedObject
    {
        public Blocks.PlcBlockSystemGroup BlockGroup { get; } = new();
        public Tags.PlcTagTableGroup TagTableGroup { get; } = new();
        public Types.PlcTypeGroup TypeGroup { get; } = new();
        public ExternalSources.PlcExternalSourceSystemGroup ExternalSourceGroup { get; } = new();
    }
}
