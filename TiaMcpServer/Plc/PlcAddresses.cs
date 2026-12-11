namespace TiaMcpServer.Plc;

internal static class PlcAddresses
{
    public static string Normalize(string? address) =>
        string.Concat((address ?? string.Empty).Where(c => !char.IsWhiteSpace(c)))
            .ToUpperInvariant();
}
