using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Block;

/// <summary>
/// Pins on the worker dispatch, which offline tests cannot run. The importer's own rules are
/// covered by behavior in <c>PlcLibraryInstanceImporterTests</c>.
/// </summary>
public class BlockImporterRouteSourceTests
{
    [Fact]
    public void DispatchPassesTheContentHashAndDeferredCompileFlagToTheImporter()
    {
        var dispatch = SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.PlcDispatch.cs");

        SourcePins.Contains(
            "request.ExpectedContentHash, request.DeferBlockCompilation)",
            dispatch
        );
    }
}
