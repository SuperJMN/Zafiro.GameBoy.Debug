namespace Zafiro.GameBoy.Debug.Core.RetroArch;

/// <summary>Content a RetroArch <c>GET_STATUS</c> reply describes.</summary>
/// <param name="SystemId">System identifier, for example <c>gameboy</c>.</param>
/// <param name="Title">Title of the loaded game.</param>
/// <param name="Crc32">CRC32 of the loaded content file.</param>
public sealed record RetroArchContent(string SystemId, string Title, uint Crc32);

/// <summary>
/// The emulated machine as seen by a <see cref="RetroArchCommandEndpoint"/>. Calls arrive only while the caller
/// holds the emulator exclusively, at a point where no instruction is half executed. Implementations must treat
/// them as host accesses: they must not trip breakpoints or watchpoints, nor be recorded as CPU writes.
/// </summary>
public interface IRetroArchCommandTarget
{
    /// <summary>The loaded content, or <c>null</c> when nothing is loaded.</summary>
    RetroArchContent? Content { get; }

    /// <summary>Reads <paramref name="count"/> bytes at a CPU bus address, or returns <c>null</c> when the range is not readable.</summary>
    byte[]? ReadMemory(int address, int count);

    /// <summary>Writes bytes at a CPU bus address. Ranges the target does not expose as writable are ignored.</summary>
    void WriteMemory(int address, IReadOnlyList<byte> bytes);
}
