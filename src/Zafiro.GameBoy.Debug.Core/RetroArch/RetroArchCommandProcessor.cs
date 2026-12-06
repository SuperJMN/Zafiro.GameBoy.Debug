using System.Globalization;
using System.Text;

namespace Zafiro.GameBoy.Debug.Core.RetroArch;

/// <summary>
/// Handles the subset of RetroArch's Network Command Interface that an AI game host uses
/// (<c>VERSION</c>, <c>GET_STATUS</c>, <c>READ_CORE_RAM</c>, <c>READ_CORE_MEMORY</c>, <c>WRITE_CORE_RAM</c>), with replies
/// formatted as RetroArch 1.22 sends them. Unknown or malformed commands are ignored, as RetroArch does; a read with an
/// address and a count it cannot serve answers <c>-1</c>.
/// </summary>
public static class RetroArchCommandProcessor
{
    /// <summary>The RetroArch version whose command replies the processor reproduces.</summary>
    public const string Version = "1.22.0";

    /// <summary>
    /// Largest number of bytes a read serves, so that a reply always fits in one UDP datagram: <c>READ_CORE_RAM</c>
    /// answers <c>-1</c> above it and <c>READ_CORE_MEMORY</c> answers this many bytes.
    /// </summary>
    public const int MaxReadLength = 8192;

    private const int AddressSpaceSize = 0x10000;

    /// <summary>Handles every newline-separated command of a datagram, in order, and returns one reply per command that has one.</summary>
    public static IReadOnlyList<string> Handle(string datagram, IRetroArchCommandTarget target)
    {
        ArgumentNullException.ThrowIfNull(datagram);
        ArgumentNullException.ThrowIfNull(target);

        var replies = new List<string>();
        foreach (var line in datagram.Split('\n'))
        {
            var reply = HandleCommand(line, target);
            if (reply is not null)
            {
                replies.Add(reply);
            }
        }

        return replies;
    }

    /// <summary>Handles a single command line; returns its reply, or <c>null</c> when it has none.</summary>
    public static string? HandleCommand(string line, IRetroArchCommandTarget target)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(target);

        var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            return null;
        }

        return tokens[0] switch
        {
            "VERSION" => Version + "\n",
            "GET_STATUS" => Status(target.Content),
            "READ_CORE_RAM" => Read(tokens, target),
            "READ_CORE_MEMORY" => ReadMemory(tokens, target),
            "WRITE_CORE_RAM" => Write(tokens, target),
            _ => null,
        };
    }

    private static string Status(RetroArchContent? content) => content is null
        ? "GET_STATUS CONTENTLESS" // RetroArch sends this one without a trailing newline.
        : string.Create(CultureInfo.InvariantCulture, $"GET_STATUS PLAYING {content.SystemId},{content.Title},crc32={content.Crc32:x}\n");

    private static string? Read(string[] tokens, IRetroArchCommandTarget target)
    {
        if (!TryParseRead(tokens, out var address, out var count))
        {
            return null;
        }

        var failure = string.Create(CultureInfo.InvariantCulture, $"READ_CORE_RAM {address:x} -1\n");
        if (count is <= 0 or > MaxReadLength
            || address + count > AddressSpaceSize)
        {
            return failure;
        }

        var bytes = target.ReadMemory((int)address, (int)count);
        if (bytes is null || bytes.Length != count)
        {
            return failure;
        }

        return BytesReply("READ_CORE_RAM", address, bytes);
    }

    /// <summary>
    /// <c>READ_CORE_MEMORY</c> as RetroArch answers it from a core's memory map, here the whole CPU bus as one region:
    /// a count past the end of the bus, or above <see cref="MaxReadLength"/>, is cut short instead of refused, and a
    /// failure gives a reason after <c>-1</c>.
    /// </summary>
    private static string? ReadMemory(string[] tokens, IRetroArchCommandTarget target)
    {
        if (!TryParseRead(tokens, out var address, out var count))
        {
            return null;
        }

        string Failure(string reason) => string.Create(CultureInfo.InvariantCulture, $"READ_CORE_MEMORY {address:x} -1 {reason}\n");

        if (target.Content is null)
        {
            return Failure("no memory map defined");
        }

        if (address >= AddressSpaceSize)
        {
            return Failure("no descriptor for address");
        }

        // RetroArch's "%u" takes "-1" as a huge count, which it then cuts to what the region holds.
        var length = (int)Math.Min(count < 0 ? long.MaxValue : count, Math.Min(AddressSpaceSize - address, MaxReadLength));
        if (length == 0)
        {
            return BytesReply("READ_CORE_MEMORY", address, []);
        }

        var bytes = target.ReadMemory((int)address, length);
        return bytes is null || bytes.Length != length
            ? Failure("no data for descriptor")
            : BytesReply("READ_CORE_MEMORY", address, bytes);
    }

    /// <summary>Like RetroArch's <c>sscanf("%x %u")</c>: without an address and a count there is no reply.</summary>
    private static bool TryParseRead(string[] tokens, out long address, out long count)
    {
        count = 0;
        return TryParseHex(tokens.Length > 1 ? tokens[1] : "", out address)
            && tokens.Length > 2
            && long.TryParse(tokens[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out count);
    }

    private static string BytesReply(string command, long address, byte[] bytes)
    {
        var reply = new StringBuilder(32 + (bytes.Length * 3));
        reply.Append(CultureInfo.InvariantCulture, $"{command} {address:x}");
        foreach (var b in bytes)
        {
            reply.Append(CultureInfo.InvariantCulture, $" {b:X2}");
        }

        return reply.Append('\n').ToString();
    }

    private static string? Write(string[] tokens, IRetroArchCommandTarget target)
    {
        if (tokens.Length < 3 || !TryParseHex(tokens[1], out var address))
        {
            return null;
        }

        var bytes = new byte[tokens.Length - 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            if (!TryParseHex(tokens[i + 2], out var value) || value > 0xFF)
            {
                return null;
            }

            bytes[i] = (byte)value;
        }

        if (address + bytes.Length > AddressSpaceSize)
        {
            return null;
        }

        target.WriteMemory((int)address, bytes);
        return null;
    }

    private static bool TryParseHex(string token, out long value)
    {
        var digits = token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? token[2..] : token;
        return long.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)
            && value >= 0
            && digits.Length <= 8;
    }
}
