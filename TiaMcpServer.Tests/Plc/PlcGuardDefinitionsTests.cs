using TiaMcpServer.Plc;
using TiaMcpServer.Safety.Pipeline;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

public class PlcGuardDefinitionsTests
{
    [Fact]
    public void OnlyBlockAndInfoSeverities()
    {
        var byId = PlcGuardDefinitions.Definitions.ToDictionary(
            guard => guard.Id,
            guard => guard.Severity
        );

        Assert.Equal(
            new Dictionary<string, string>
            {
                [PlcGuardDefinitions.StateUnverifiable] = WriteGuardSeverities.Block,
                [PlcGuardDefinitions.DeletesBlock] = WriteGuardSeverities.Info,
                ["plc_deletes_type"] = WriteGuardSeverities.Info,
                [PlcGuardDefinitions.DeletesGroupContents] = WriteGuardSeverities.Info,
                [PlcGuardDefinitions.DeletesTableContents] = WriteGuardSeverities.Info,
                [PlcGuardDefinitions.AddressOverlap] = WriteGuardSeverities.Info,
                [PlcGuardDefinitions.ObSingletonNumberHeld] = WriteGuardSeverities.Info,
            },
            byId
        );
        Assert.Equal("plc_ob_singleton_number_held", PlcGuardDefinitions.ObSingletonNumberHeld);
        Assert.Equal("plc_state_unverifiable", PlcGuardDefinitions.StateUnverifiable);
        Assert.Equal("plc_address_overlap", PlcGuardDefinitions.AddressOverlap);
        Assert.DoesNotContain("plc_ob_singleton_exists", byId.Keys);
        _ = new WriteGuardCatalog(PlcGuardDefinitions.Definitions);
    }
}
