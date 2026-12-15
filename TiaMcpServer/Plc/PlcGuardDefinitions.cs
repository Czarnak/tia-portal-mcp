using TiaMcpServer.Safety.Pipeline;

namespace TiaMcpServer.Plc;

/// <summary>Descriptive PLC preview guards. Actual apply uses current execution checks instead.</summary>
public static class PlcGuardDefinitions
{
    public const string StateUnverifiable = "plc_state_unverifiable";
    public const string DeletesBlock = "plc_deletes_block";
    public const string DeletesType = "plc_deletes_type";
    public const string DeletesGroupContents = "plc_deletes_group_contents";
    public const string DeletesTableContents = "plc_deletes_table_contents";
    public const string AddressOverlap = "plc_address_overlap";
    public const string ObSingletonNumberHeld = "plc_ob_singleton_number_held";

    public static IReadOnlyList<WriteGuardDefinition> Definitions { get; } =
        WriteGuardCatalog.NonInteractive(
            new[]
            {
                new WriteGuardDefinition(
                    StateUnverifiable,
                    WriteGuardSeverities.Block,
                    "The preview inventory, old values, deletion consequences or current content cannot be described completely; unreadable evidence is never treated as empty."
                ),
                new WriteGuardDefinition(
                    ObSingletonNumberHeld,
                    WriteGuardSeverities.Info,
                    "create_block targets a singleton OB event class whose number an existing or in-call OB already holds. Portal accepts the creation; only a whole-PLC compile_check reports the multiplicity error."
                ),
                new WriteGuardDefinition(
                    DeletesBlock,
                    WriteGuardSeverities.Info,
                    "Deleting the block removes it and its content."
                ),
                new WriteGuardDefinition(
                    DeletesType,
                    WriteGuardSeverities.Info,
                    "Deleting the type removes it and leaves objects that directly reference it inconsistent."
                ),
                new WriteGuardDefinition(
                    DeletesGroupContents,
                    WriteGuardSeverities.Info,
                    "Deleting the block or type group removes every block or type and group inside it."
                ),
                new WriteGuardDefinition(
                    DeletesTableContents,
                    WriteGuardSeverities.Info,
                    "Deleting the tag table removes its tags and user constants."
                ),
                new WriteGuardDefinition(
                    AddressOverlap,
                    WriteGuardSeverities.Info,
                    "The requested logical address is already used by another tag; TIA Portal allows the overlap."
                ),
            },
            "PLC"
        );
}
