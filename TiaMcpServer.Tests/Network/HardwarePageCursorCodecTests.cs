using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Cursors;
using TiaMcpServer.Json;
using TiaMcpServer.Network;
using Xunit;

namespace TiaMcpServer.Tests.Network;

public class HardwarePageCursorCodecTests
{
    private static readonly byte[] TestKey = Enumerable
        .Range(0, 32)
        .Select(value => (byte)value)
        .ToArray();
    private static readonly byte[] OtherKey = Enumerable
        .Range(1, 32)
        .Select(value => (byte)value)
        .ToArray();
    private static readonly string ProjectPath = ProjectPathNormalization.Canonicalize(
        @"C:\Projects\Sample.ap21"
    )!;

    [Fact]
    public void UnboundCapture_KeepsEpochAndRoundTrips()
    {
        var first = new ProjectBindingSnapshot(
            ProjectBindingSnapshot.UnboundState,
            "epoch-a",
            0,
            null,
            null,
            null,
            null,
            null
        );
        var later = new ProjectBindingSnapshot(
            ProjectBindingSnapshot.UnboundState,
            "epoch-b",
            2,
            null,
            null,
            null,
            null,
            null
        );
        var captured = ProjectBindingCursorState.FromSnapshot(first);
        Assert.Equal(new ProjectBindingCursorState(false, "epoch-a", 0, null), captured);
        Assert.True(captured.Matches(first));
        Assert.False(captured.Matches(later));
        var codec = Codec(TestKey);
        Assert.Equal(captured, codec.Decode(codec.Encode(State(binding: first))).HostBinding);
    }

    [Theory]
    [InlineData("epoch-b", 0)]
    [InlineData("epoch-a", 1)]
    public void UnboundEpochComparison_RejectsEitherIdentityOrRevisionChange(
        string id,
        long revision
    )
    {
        var first = new ProjectBindingSnapshot(
            ProjectBindingSnapshot.UnboundState,
            "epoch-a",
            0,
            null,
            null,
            null,
            null,
            null
        );
        var captured = ProjectBindingCursorState.FromSnapshot(first);
        Assert.True(captured.Matches(first));
        var later = new ProjectBindingSnapshot(
            ProjectBindingSnapshot.UnboundState,
            id,
            revision,
            null,
            null,
            null,
            null,
            null
        );
        Assert.False(captured.Matches(later));
    }

    [Fact]
    public void EncodeDecode_WithInjectedKey_IsDeterministicAndRoundTrips()
    {
        var codec = Codec(TestKey);
        var state = State();

        var first = codec.Encode(state);
        var second = codec.Encode(state);
        var decoded = codec.Decode(first);

        Assert.Equal(first, second);
        Assert.DoesNotContain("=", first);
        Assert.Equal(1, first.Count(character => character == '.'));
        AssertState(state, decoded);
    }

    [Fact]
    public void Decode_RejectsAnyPayloadOrSignatureByteChange()
    {
        var codec = Codec(TestKey);
        var parts = codec.Encode(State()).Split('.');

        AssertCategory(
            WorkerFailureCategories.InvalidCursor,
            () => codec.Decode($"{ChangeByte(parts[0])}.{parts[1]}")
        );
        AssertCategory(
            WorkerFailureCategories.InvalidCursor,
            () => codec.Decode($"{parts[0]}.{ChangeByte(parts[1])}")
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("%%%.AAAA")]
    [InlineData("one-part")]
    [InlineData("one.two.three")]
    [InlineData(".signature")]
    [InlineData("payload.")]
    public void Decode_RejectsMalformedBase64UrlAndEnvelopeParts(string cursor) =>
        AssertCategory(WorkerFailureCategories.InvalidCursor, () => Codec(TestKey).Decode(cursor));

    [Fact]
    public void Decode_RejectsNonCanonicalBase64UrlPadBits()
    {
        var codec = Codec(TestKey);
        var parts = codec.Encode(State()).Split('.');
        var nonCanonicalSignature = ChangeUnusedPadBits(parts[1]);

        AssertCategory(
            WorkerFailureCategories.InvalidCursor,
            () => codec.Decode($"{parts[0]}.{nonCanonicalSignature}")
        );
    }

    [Fact]
    public void Decode_RejectsUnsupportedVersion()
    {
        var payload = ValidPayloadJson()
            .Replace("\"version\":1", "\"version\":2", StringComparison.Ordinal);

        AssertInvalidSignedPayload(payload);
    }

    [Fact]
    public void Decode_RejectsMissingMember()
    {
        var payload = ValidPayloadJson()
            .Replace(",\"offset\":3", string.Empty, StringComparison.Ordinal);

        AssertInvalidSignedPayload(payload);
    }

    [Fact]
    public void Decode_RejectsExtraMember()
    {
        var payload = ValidPayloadJson();
        payload = AppendStateMember(payload, "\"extra\":true");

        AssertInvalidSignedPayload(payload);
    }

    [Fact]
    public void Decode_RejectsDuplicateMember()
    {
        var payload = ValidPayloadJson();
        payload = AppendStateMember(payload, "\"version\":1");

        AssertInvalidSignedPayload(payload);
    }

    [Fact]
    public void Decode_RejectsWrongJsonType()
    {
        var payload = ValidPayloadJson()
            .Replace("\"offset\":3", "\"offset\":\"3\"", StringComparison.Ordinal);

        AssertInvalidSignedPayload(payload);
    }

    [Fact]
    public void Decode_RejectsTrailingJson() =>
        AssertInvalidSignedPayload(ValidPayloadJson() + "{}");

    [Fact]
    public void Decode_RejectsCorrectlySignedPayloadWithNoncanonicalPropertyOrder()
    {
        var canonical = ValidPayloadJson();
        using var canonicalDocument = JsonDocument.Parse(canonical);
        var state = canonicalDocument.RootElement.GetProperty("state");
        var remainingMembers = state
            .EnumerateObject()
            .Where(property => property.Name != "offset")
            .Select(property =>
                JsonSerializer.Serialize(property.Name) + ":" + property.Value.GetRawText()
            );
        var reorderedState = "{\"offset\":3," + string.Join(",", remainingMembers) + "}";
        var noncanonical = canonical.Replace(
            state.GetRawText(),
            reorderedState,
            StringComparison.Ordinal
        );

        using var document = JsonDocument.Parse(noncanonical);
        Assert.Single(
            document.RootElement.GetProperty("state").EnumerateObject(),
            property => property.Name == "offset"
        );
        Assert.NotEqual(canonical, noncanonical);
        Assert.Equal(canonical, CanonicalJson.Serialize(document.RootElement));
        AssertInvalidSignedPayload(noncanonical);
    }

    [Fact]
    public void Decode_RejectsCorrectlySignedPayloadWithNoncanonicalWhitespace()
    {
        var canonical = ValidPayloadJson();

        AssertInvalidSignedPayload("{ " + canonical[1..]);
    }

    [Fact]
    public void Decode_RejectsCorrectlySignedPayloadWithAlternateJsonEscape()
    {
        var canonical = ValidPayloadJson();
        var noncanonical = canonical.Replace(
            "worker-1",
            "\\u0077orker-1",
            StringComparison.Ordinal
        );

        AssertInvalidSignedPayload(noncanonical);
    }

    [Fact]
    public void Decode_RejectsBoundHostPathDifferentFromResolvedProject()
    {
        var state = State() with
        {
            HostBinding = new ProjectBindingCursorState(
                true,
                "binding-1",
                7,
                ProjectPathNormalization.Canonicalize(@"C:\Projects\Other.ap21")
            ),
        };

        AssertInvalidSignedPayload(AuthenticatedPayloadJson(state));
    }

    [Fact]
    public void Decode_RejectsCursorSignedByDifferentProcessKey()
    {
        var cursor = Codec(TestKey).Encode(State());

        AssertCategory(WorkerFailureCategories.InvalidCursor, () => Codec(OtherKey).Decode(cursor));
    }

    [Fact]
    public void Decode_ForeignProcessStillMapsToHardwareInvalidCursor()
    {
        using var issuer = new AuthenticatedCursorProtector(TestKey, "process-a");
        using var reader = new AuthenticatedCursorProtector(OtherKey, "process-b");
        var cursor = new HardwarePageCursorCodec(issuer).Encode(State());

        AssertCategory(
            WorkerFailureCategories.InvalidCursor,
            () => new HardwarePageCursorCodec(reader).Decode(cursor)
        );
    }

    [Fact]
    public void Encode_RejectsQueryHashWithTrailingNewline() =>
        AssertCategory(
            WorkerFailureCategories.InvalidCursor,
            () => Codec(TestKey).Encode(State() with { QueryHash = State().QueryHash + "\n" })
        );

    [Fact]
    public void Decode_RejectsSignedSnapshotHashWithTrailingNewline() =>
        AssertInvalidSignedPayload(
            AuthenticatedPayloadJson(State() with { SnapshotHash = new string('a', 64) + "\n" })
        );

    [Fact]
    public void InvalidCursor_KeepsDomainMessage()
    {
        const string message = "The supplied hardware page cursor is invalid.";
        using var issuer = new AuthenticatedCursorProtector(TestKey, "process-a");
        using var reader = new AuthenticatedCursorProtector(OtherKey, "process-b");
        var cursor = new HardwarePageCursorCodec(issuer).Encode(State());
        var parts = cursor.Split('.');

        Assert.Equal(
            message,
            Assert
                .ThrowsAny<Exception>(() =>
                    new HardwarePageCursorCodec(issuer).Decode($"{ChangeByte(parts[0])}.{parts[1]}")
                )
                .Message
        );
        Assert.Equal(
            message,
            Assert
                .ThrowsAny<Exception>(() => new HardwarePageCursorCodec(reader).Decode(cursor))
                .Message
        );
    }

    [Fact]
    public void Decode_WrongPurposeStillMapsToHardwareInvalidCursor()
    {
        using var protector = new AuthenticatedCursorProtector(TestKey, "process-a");
        var cursor = protector.Protect("project-tree", State());

        AssertCategory(
            WorkerFailureCategories.InvalidCursor,
            () => new HardwarePageCursorCodec(protector).Decode(cursor)
        );
    }

    [Fact]
    public void Validate_QueryMismatch_ReturnsFilterMismatchBeforeWorkerCall()
    {
        var state = State();
        var request = Request(deviceName: "Different");

        var category = HardwarePageCursorValidator.Validate(state, request, BoundSnapshot());

        Assert.Equal(WorkerFailureCategories.CursorFilterMismatch, category);
    }

    [Fact]
    public void Validate_HostBindingSnapshotMismatch_ReturnsBindingMismatchBeforeWorkerCall()
    {
        var state = State();
        var changedBinding = BoundSnapshot(bindingId: "binding-2", revision: 8);

        var category = HardwarePageCursorValidator.Validate(state, Request(), changedBinding);

        Assert.Equal(WorkerFailureCategories.CursorBindingMismatch, category);
    }

    [Fact]
    public void Validate_PageSizeChange_DoesNotInvalidateCursor()
    {
        var state = State();

        var smallerPage = HardwarePageCursorValidator.Validate(
            state,
            Request(pageSize: 1),
            BoundSnapshot()
        );
        var largerPage = HardwarePageCursorValidator.Validate(
            state,
            Request(pageSize: 200),
            BoundSnapshot()
        );

        Assert.Null(smallerPage);
        Assert.Null(largerPage);
    }

    [Fact]
    public void Validate_UnboundHostCursor_FromAnotherUnboundEpoch_IsBindingMismatch()
    {
        var state = State(UnboundSnapshot());

        var category = HardwarePageCursorValidator.Validate(
            state,
            Request(),
            UnboundSnapshot("new-unbound-id", 9)
        );

        Assert.Equal(WorkerFailureCategories.CursorBindingMismatch, category);
        Assert.False(state.HostBinding.IsBound);
    }

    [Fact]
    public void Validate_UnboundHostCursor_SameEpoch_IsValid()
    {
        var state = State(UnboundSnapshot());

        var category = HardwarePageCursorValidator.Validate(state, Request(), UnboundSnapshot());

        Assert.Null(category);
    }

    [Fact]
    public void Decode_RejectsSignedNullShapedUnboundBinding()
    {
        var state = State() with
        {
            HostBinding = new ProjectBindingCursorState(false, null, null, null),
        };

        AssertInvalidSignedPayload(AuthenticatedPayloadJson(state));
    }

    private static HardwarePageCursorState State(ProjectBindingSnapshot? binding = null) =>
        new(
            Version: 1,
            ResolvedProjectPath: ProjectPath,
            SessionIdentity: new WorkerSessionIdentity
            {
                WorkerSessionId = "worker-1",
                SessionGeneration = 4,
                PortalProcessId = 1234,
                ProjectPath = ProjectPath,
            },
            HostBinding: ProjectBindingCursorState.FromSnapshot(binding ?? BoundSnapshot()),
            QueryHash: HardwarePageEvidence.CreateQueryHash("PLC_1", "PLC_Main", true, true),
            OrderingVersion: 1,
            SnapshotHash: new string('a', 64),
            Offset: 3
        );

    private static NetworkOperationRequest Request(
        string? deviceName = "plc_1",
        int? pageSize = 25
    ) =>
        new()
        {
            OperationId = "read-page",
            Operation = "read_hardware_config",
            DeviceName = deviceName,
            PlcName = "PLC_Main",
            IncludeIoDetails = true,
            IncludeTagMatches = true,
            PageSize = pageSize,
        };

    private static ProjectBindingSnapshot BoundSnapshot(
        string bindingId = "binding-1",
        long revision = 7,
        string? projectPath = null
    ) =>
        new(
            ProjectBindingSnapshot.VerifiedState,
            bindingId,
            revision,
            projectPath ?? ProjectPath,
            "worker-1",
            4,
            1234,
            null
        );

    private static ProjectBindingSnapshot UnboundSnapshot(
        string bindingId = "unbound-id",
        long revision = 0
    ) =>
        new(ProjectBindingSnapshot.UnboundState, bindingId, revision, null, null, null, null, null);

    private static string ValidPayloadJson() => AuthenticatedPayloadJson(State());

    private static string AuthenticatedPayloadJson(HardwarePageCursorState state)
    {
        using var protector = new AuthenticatedCursorProtector(TestKey, "process-a");
        var cursor = protector.Protect("hardware-page", state);
        return Encoding.UTF8.GetString(DecodeBase64Url(cursor.Split('.')[0]));
    }

    private static string AppendStateMember(string payload, string member) =>
        payload[..^2] + "," + member + "}}";

    private static void AssertInvalidSignedPayload(string payload) =>
        AssertCategory(
            WorkerFailureCategories.InvalidCursor,
            () => Codec(TestKey).Decode(Sign(payload, TestKey))
        );

    private static HardwarePageCursorCodec Codec(byte[] key) =>
        new(new AuthenticatedCursorProtector(key, "process-a"));

    private static string Sign(string payload, byte[] key)
    {
        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        using var hmac = new HMACSHA256(key);
        return $"{EncodeBase64Url(payloadBytes)}.{EncodeBase64Url(hmac.ComputeHash(payloadBytes))}";
    }

    private static string ChangeByte(string value) => (value[0] == 'A' ? "B" : "A") + value[1..];

    private static string ChangeUnusedPadBits(string value)
    {
        const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        var index = Alphabet.IndexOf(value[^1], StringComparison.Ordinal);
        if (index < 0 || index % 4 != 0 || index == Alphabet.Length - 1)
        {
            throw new InvalidOperationException(
                "A 32-byte value must end in canonical base64 data with two zero pad bits."
            );
        }

        return value[..^1] + Alphabet[index + 1];
    }

    private static string EncodeBase64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] DecodeBase64Url(string value)
    {
        var normalized = value.Replace('-', '+').Replace('_', '/');
        normalized = normalized.PadRight(
            normalized.Length + ((4 - normalized.Length % 4) % 4),
            '='
        );
        return Convert.FromBase64String(normalized);
    }

    private static void AssertCategory(string expected, Action action)
    {
        var exception = Assert.Throws<CursorException>(action);
        Assert.Equal(expected, exception.Category);
        Assert.DoesNotContain("worker-1", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ProjectPath, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertState(
        HardwarePageCursorState expected,
        HardwarePageCursorState actual
    )
    {
        Assert.Equal(expected.Version, actual.Version);
        Assert.Equal(expected.ResolvedProjectPath, actual.ResolvedProjectPath);
        Assert.Equal(
            expected.SessionIdentity.WorkerSessionId,
            actual.SessionIdentity.WorkerSessionId
        );
        Assert.Equal(
            expected.SessionIdentity.SessionGeneration,
            actual.SessionIdentity.SessionGeneration
        );
        Assert.Equal(
            expected.SessionIdentity.PortalProcessId,
            actual.SessionIdentity.PortalProcessId
        );
        Assert.Equal(expected.SessionIdentity.ProjectPath, actual.SessionIdentity.ProjectPath);
        Assert.Equal(expected.HostBinding, actual.HostBinding);
        Assert.Equal(expected.QueryHash, actual.QueryHash);
        Assert.Equal(expected.OrderingVersion, actual.OrderingVersion);
        Assert.Equal(expected.SnapshotHash, actual.SnapshotHash);
        Assert.Equal(expected.Offset, actual.Offset);
    }
}
