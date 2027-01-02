using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace TiaMcpServer.Setup;

/// <summary>The Windows group whose members may use TIA Openness.</summary>
internal static class OpennessGroup
{
    public const string Name = "Siemens TIA Openness";

    private const int CancelledByUser = 1223;

    /// <summary>Adds the account and returns what the user has to know about it.</summary>
    public static async Task<ActionResult> AddAsync(string sid)
    {
        try
        {
            using var process = Process.Start(BuildAddCommand(sid))!;
            await Task.Run(process.WaitForExit);
            return DescribeAdd(process.ExitCode);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == CancelledByUser)
        {
            return DescribeAdd(CancelledByUser);
        }
    }

    internal static ActionResult DescribeAdd(int exitCode) =>
        exitCode switch
        {
            0 => new(
                $"Your account was added to the {Name} group. Sign out of Windows and sign in again, so that it takes effect.",
                "add to group: done"
            ),
            CancelledByUser => new(
                $"Your account was not added, because administrator rights were not given. An administrator can also add it to the local group \"{Name}\".",
                "add to group: no administrator rights"
            ),
            _ => new(
                $"Windows did not add your account. Ask your administrator to add it to the local group \"{Name}\".",
                "add to group: refused by Windows"
            ),
        };

    /// <summary>
    /// Runs a command of Windows with administrator rights, and not this program: its folder can be
    /// changed without those rights. The account is passed along because the user may have to enter
    /// the password of another account.
    /// </summary>
    internal static ProcessStartInfo BuildAddCommand(string sid)
    {
        if (!Regex.IsMatch(sid, @"^S-1-[0-9-]+\z"))
        {
            throw new ArgumentException("The account ID is not valid.", nameof(sid));
        }

        // Without the last "exit 0", Windows PowerShell also reports an error that was handled.
        var script =
            $"try {{ Add-LocalGroupMember -Group '{Name}' -Member '{sid}' -ErrorAction Stop }} "
            + "catch { if ($_.FullyQualifiedErrorId -notlike 'MemberExists*') { exit 1 } } exit 0";
        return new ProcessStartInfo
        {
            FileName = Path.Combine(
                Environment.SystemDirectory,
                "WindowsPowerShell",
                "v1.0",
                "powershell.exe"
            ),
            Arguments = $"-NoProfile -NonInteractive -Command \"{script}\"",
            Verb = "runas",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
    }
}
