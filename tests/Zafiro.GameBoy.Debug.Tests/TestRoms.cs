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

    /// <summary>The instruction <see cref="EveryFourFrames"/> runs once every four frames, at 0x0114: <c>PUSH BC</c>.</summary>
    public const ushort EveryFourFramesPush = 0x0114;

    /// <summary>The two stack bytes <see cref="EveryFourFramesPush"/> writes, 0xFFFC and 0xFFFD.</summary>
    public const ushort EveryFourFramesStack = 0xFFFC;

    /// <summary>
    /// A 32 KiB ROM titled HOSTTEST that waits for the start of four vertical blanks and then runs <c>PUSH BC</c>,
    /// which writes two bytes to the stack, and <c>POP BC</c>, forever.
    /// </summary>
    public static byte[] EveryFourFrames()
    {
        var rom = new byte[0x8000];
        byte[] program =
        [
            0x31, 0xFE, 0xFF, // 0x0100 LD SP, 0xFFFE
            0x06, 0x04,       // 0x0103 LD B, 4
            0xF0, 0x44,       // 0x0105 LDH A, [LY]
            0xFE, 0x90,       // 0x0107 CP 144
            0x20, 0xFA,       // 0x0109 JR NZ, 0x0105
            0xF0, 0x44,       // 0x010B LDH A, [LY]
            0xFE, 0x90,       // 0x010D CP 144
            0x28, 0xFA,       // 0x010F JR Z, 0x010B
            0x05,             // 0x0111 DEC B
            0x20, 0xF1,       // 0x0112 JR NZ, 0x0105
            0xC5,             // 0x0114 PUSH BC
            0xC1,             // 0x0115 POP BC
            0x18, 0xEB,       // 0x0116 JR 0x0103
        ];
        program.CopyTo(rom, 0x100);
        "HOSTTEST"u8.ToArray().CopyTo(rom, 0x134);
        return rom;
    }

    /// <summary>The instruction <see cref="FrameEndDma"/> runs right after starting the OAM DMA, at 0x0113: <c>INC [HL]</c>.</summary>
    public const ushort FrameEndDmaAfterStart = 0x0113;

    /// <summary>The frame counter <see cref="FrameEndDma"/> increments once a frame.</summary>
    public const ushort FrameEndDmaCounter = 0xC200;

    /// <summary>
    /// A 32 KiB ROM titled HOSTTEST that, like a game, starts an OAM DMA from 0xC000 in every vertical blank, and then
    /// increments the frame counter at <see cref="FrameEndDmaCounter"/>. It starts it as the last line, 153, begins, so
    /// the DMA (about 1.4 lines long) is still running when the frame ends: with the LCD never turned off, frames end as
    /// line 0 begins.
    /// </summary>
    public static byte[] FrameEndDma()
    {
        var rom = new byte[0x8000];
        byte[] program =
        [
            0x21, 0x00, 0xC2, // 0x0100 LD HL, 0xC200
            0xF0, 0x44,       // 0x0103 LDH A, [LY]
            0xFE, 0x98,       // 0x0105 CP 152
            0x20, 0xFA,       // 0x0107 JR NZ, 0x0103
            0xF0, 0x44,       // 0x0109 LDH A, [LY]
            0xFE, 0x98,       // 0x010B CP 152
            0x28, 0xFA,       // 0x010D JR Z, 0x0109
            0x3E, 0xC0,       // 0x010F LD A, 0xC0
            0xE0, 0x46,       // 0x0111 LDH [DMA], A
            0x34,             // 0x0113 INC [HL]
            0x18, 0xED,       // 0x0114 JR 0x0103
        ];
        program.CopyTo(rom, 0x100);
        "HOSTTEST"u8.ToArray().CopyTo(rom, 0x134);
        return rom;
    }
}
