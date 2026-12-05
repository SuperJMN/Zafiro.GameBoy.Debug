using System.Globalization;
using Zafiro.GameBoy.Debug.Core;

namespace Zafiro.GameBoy.Debug.Mcp;

/// <summary>The <c>--command-port</c> option: the loopback UDP port of the RetroArch-compatible command endpoint.</summary>
public static class CommandPortOption
{
    public const string Name = "command-port";

    /// <summary>
    /// Parses the raw option value; <c>null</c> (option absent) means the endpoint stays off, and 0 means a free port
    /// chosen by the OS, which the <c>get_command_endpoint</c> tool reports.
    /// </summary>
    public static DebugResult<int?> Parse(string? raw)
    {
        if (raw is null)
        {
            return DebugResult<int?>.Success(null);
        }

        return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is >= 0 and <= 65535
            ? DebugResult<int?>.Success(port)
            : DebugResult<int?>.Failure("invalid_command_port", $"--{Name} must be a port number between 1 and 65535, or 0 for a free port chosen by the OS, got '{raw}'.");
    }
}
