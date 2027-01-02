namespace TiaMcpServer.Setup;

/// <summary>How something ended that the user started in the window.</summary>
/// <param name="message">For the window. It can contain a path or the name of a project.</param>
/// <param name="status">For the public report: only fixed words and numbers, never a message.</param>
internal sealed class ActionResult(string message, string status)
{
    public string Message => message;
    public string Status => status;
}
