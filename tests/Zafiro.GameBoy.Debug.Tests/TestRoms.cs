namespace Zafiro.GameBoy.Debug.Tests;

internal static class TestRoms
{
    /// <summary>The instruction <see cref="CopyLoop"/> runs at 0x0103: <c>LD [0xC101], A</c>.</summary>
    public const ushort CopyLoopStore = 0x0103;

    /// <summary>A 32 KiB ROM titled HOSTTEST that copies [0xC100] to [0xC101] forever.</summary>
    public static byte[] CopyLoop()
    {
        var rom = new byte[0x8000];
        byte[] program =
        [
            0xFA, 0x00, 0xC1, // LD A, [0xC100]
            0xEA, 0x01, 0xC1, // LD [0xC101], A
            0x18, 0xF8,       // JR -8
        ];
        program.CopyTo(rom, 0x100);
        "HOSTTEST"u8.ToArray().CopyTo(rom, 0x134);
        return rom;
    }
}
