using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Plc;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

public sealed class PlcTagStateComparisonTests
{
    [Fact]
    public void FailedUpdateReportsAppliedAndRejectedTranslationsSeparately()
    {
        var request = new PlcOperationRequest
        {
            Comment = [new("en-US", ""), new("pl-PL", "Nowy")],
        };
        var before = State();
        before.Comment = [new("en-US", "Start"), new("pl-PL", "Stary"), new("fr-FR", "Ancien")];
        var observed = State();
        observed.Comment = [new("en-US", ""), new("pl-PL", "Stary"), new("fr-FR", "")];

        var (differences, unreadable) = PlcTagStateComparison.Compare(
            request,
            before,
            observed,
            includeApplied: true
        );

        Assert.Empty(unreadable);
        Assert.Equal(
            new[]
            {
                new PlcTagStateDifference("comment[en-US]", "applied", "", "Start", ""),
                new PlcTagStateDifference("comment[pl-PL]", "mismatch", "Nowy", "Stary", "Stary"),
                new PlcTagStateDifference(
                    "comment[fr-FR]",
                    "unrequestedChange",
                    null,
                    "Ancien",
                    ""
                ),
            },
            differences
        );
    }

    [Fact]
    public void NoDifferences_WhenEverythingRequestedWasKept()
    {
        var request = new PlcOperationRequest
        {
            NewName = "Renamed",
            DataType = "Word",
            LogicalAddress = "%MW2",
            ExternalAccessible = true,
            ExternalVisible = true,
            ExternalWritable = true,
        };
        var before = State();
        var observed = State("Renamed", "Word", "%MW2", true, true, true);

        var (differences, unreadable) = PlcTagStateComparison.Compare(request, before, observed);

        Assert.Empty(differences);
        Assert.Empty(unreadable);
    }

    [Fact]
    public void UnrequestedFlagChange_IsReported()
    {
        var request = new PlcOperationRequest { ExternalWritable = true };
        var before = State();
        var observed = State(accessible: true, writable: true);

        var (differences, _) = PlcTagStateComparison.Compare(request, before, observed);

        Assert.Equal(
            new PlcTagStateDifference(
                "externalAccessible",
                "unrequestedChange",
                null,
                "false",
                "true"
            ),
            Assert.Single(differences)
        );
    }

    [Fact]
    public void RequestedFlagNotKept_IsMismatch()
    {
        var request = new PlcOperationRequest { ExternalWritable = false };
        var before = State(writable: true);
        var observed = State(writable: true);

        var (differences, _) = PlcTagStateComparison.Compare(request, before, observed);

        Assert.Equal(
            new PlcTagStateDifference("externalWritable", "mismatch", "false", "true", "true"),
            Assert.Single(differences)
        );
    }

    [Fact]
    public void DataTypeCaseOnly_IsNotAMismatch()
    {
        var request = new PlcOperationRequest { DataType = "word" };

        var (differences, _) = PlcTagStateComparison.Compare(request, State(), State(type: "Word"));

        Assert.Empty(differences);
    }

    [Theory]
    [InlineData("motorstate", "\"MotorState\"")]
    [InlineData("\"MotorState\"", "MotorState")]
    [InlineData("Motor State", "\"Motor State\"")]
    public void DataTypeUdtQuotesOnly_IsNotAMismatch(string requested, string observed)
    {
        var request = new PlcOperationRequest { DataType = requested };

        var (differences, _) = PlcTagStateComparison.Compare(
            request,
            State(),
            State(type: observed)
        );

        Assert.Empty(differences);
    }

    [Fact]
    public void UnrequestedDataTypeUdtQuotesOnly_IsNotAChange()
    {
        var (differences, _) = PlcTagStateComparison.Compare(
            new PlcOperationRequest { ExternalVisible = true },
            State(type: "MotorState"),
            State(type: "\"MotorState\"", visible: true)
        );

        Assert.Empty(differences);
    }

    [Theory]
    [InlineData("MotorState", "\"ConveyorState\"")]
    [InlineData("MotorState", "\"MotorState \"")]
    [InlineData("MotorState", "\"\"MotorState\"\"")]
    [InlineData("\"Word\"", "Word")]
    [InlineData("time_of_day", "\"Time_Of_Day\"")]
    [InlineData("Cell.MotorState", "\"Cell.MotorState\"")]
    [InlineData("Array[0..1] of MotorState", "Array[0..1] of \"MotorState\"")]
    [InlineData("Array[0..1] of Word", "Array [0..1] of Word")]
    [InlineData("Array[0..1] of Word", "\"Array[0..1] of Word\"")]
    public void DataTypeSpellingDifference_IsReported(string requested, string observed)
    {
        var request = new PlcOperationRequest { DataType = requested };

        var (differences, _) = PlcTagStateComparison.Compare(
            request,
            State(),
            State(type: observed)
        );

        Assert.Equal(
            new PlcTagStateDifference("dataType", "mismatch", requested, "Byte", observed),
            Assert.Single(differences)
        );
    }

    [Fact]
    public void AddressCaseAndWhitespace_IsNotAMismatch()
    {
        var request = new PlcOperationRequest { LogicalAddress = " % mW\t2 " };

        var (differences, _) = PlcTagStateComparison.Compare(
            request,
            State(),
            State(address: "%MW2")
        );

        Assert.Empty(differences);
    }

    [Fact]
    public void EmptyLogicalAddressRequest_IsRequested()
    {
        var request = new PlcOperationRequest { LogicalAddress = "" };

        var (differences, _) = PlcTagStateComparison.Compare(request, State(), State());

        Assert.Equal(
            new PlcTagStateDifference("logicalAddress", "mismatch", "", "%MB2", "%MB2"),
            Assert.Single(differences)
        );
    }

    [Fact]
    public void RenameIsComparedOrdinally()
    {
        var request = new PlcOperationRequest { NewName = "renamed" };

        var (differences, _) = PlcTagStateComparison.Compare(
            request,
            State(),
            State(name: "Renamed")
        );

        Assert.Equal(
            new PlcTagStateDifference("newName", "mismatch", "renamed", "Original", "Renamed"),
            Assert.Single(differences)
        );
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(false, null)]
    [InlineData(null, null)]
    public void UnreadableFlag_IsSkippedAndCounted(bool? beforeFlag, bool? observedFlag)
    {
        var request = new PlcOperationRequest { ExternalWritable = true };

        var (differences, unreadable) = PlcTagStateComparison.Compare(
            request,
            State(writable: beforeFlag),
            State(writable: observedFlag)
        );

        Assert.Empty(differences);
        Assert.Equal(["externalWritable"], unreadable);
    }

    [Fact]
    public void IncludeApplied_ListsOnlyRequestedPropertiesThatChanged()
    {
        var request = new PlcOperationRequest
        {
            NewName = "Renamed",
            DataType = "byte",
            LogicalAddress = "%MW2",
            ExternalWritable = true,
        };
        var before = State(address: "%I0.0");
        var observed = State("Renamed", address: "%I0.0", accessible: true);

        var (differences, _) = PlcTagStateComparison.Compare(
            request,
            before,
            observed,
            includeApplied: true
        );

        Assert.Equal(
            [
                ("newName", "applied"),
                ("logicalAddress", "mismatch"),
                ("externalAccessible", "unrequestedChange"),
                ("externalWritable", "mismatch"),
            ],
            differences.Select(row => (row.Property, row.Kind))
        );
    }

    [Fact]
    public void DifferencesFollowFixedPropertyOrder()
    {
        var request = new PlcOperationRequest
        {
            NewName = " ",
            DataType = "",
            LogicalAddress = " % mw 10 ",
        };
        var before = State();
        var observed = State("Changed", "Word", "%MW12", true, true, true);

        var (differences, _) = PlcTagStateComparison.Compare(request, before, observed);

        Assert.Equal(
            new PlcTagStateDifference[]
            {
                new("newName", "unrequestedChange", null, "Original", "Changed"),
                new("dataType", "unrequestedChange", null, "Byte", "Word"),
                new("logicalAddress", "mismatch", " % mw 10 ", "%MB2", "%MW12"),
                new("externalAccessible", "unrequestedChange", null, "false", "true"),
                new("externalVisible", "unrequestedChange", null, "false", "true"),
                new("externalWritable", "unrequestedChange", null, "false", "true"),
            },
            differences
        );
    }

    private static PlcTagStateInfo State(
        string name = "Original",
        string type = "Byte",
        string address = "%MB2",
        bool? accessible = false,
        bool? visible = false,
        bool? writable = false
    ) =>
        new()
        {
            Name = name,
            DataTypeName = type,
            LogicalAddress = address,
            ExternalAccessible = accessible,
            ExternalVisible = visible,
            ExternalWritable = writable,
        };
}
