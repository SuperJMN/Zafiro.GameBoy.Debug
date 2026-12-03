using Zafiro.GameBoy.Debug.Core.RetroArch;

namespace Zafiro.GameBoy.Debug.Tests;

public sealed class RetroArchCommandProcessorTests
{
    [Fact]
    public void Version_replies_with_a_version_string()
    {
        var replies = RetroArchCommandProcessor.Handle("VERSION\n", new FakeTarget());

        Assert.Equal(["1.22.0\n"], replies);
    }

    [Fact]
    public void Status_without_content_is_contentless()
    {
        var replies = RetroArchCommandProcessor.Handle("GET_STATUS\n", new FakeTarget());

        Assert.Equal(["GET_STATUS CONTENTLESS"], replies);
    }

    [Fact]
    public void Status_with_content_reports_system_title_and_crc()
    {
        var target = new FakeTarget { Content = new RetroArchContent("gameboy", "EMBERWICK", 0x0012ABCD) };

        var replies = RetroArchCommandProcessor.Handle("GET_STATUS", target);

        Assert.Equal(["GET_STATUS PLAYING gameboy,EMBERWICK,crc32=12abcd\n"], replies);
    }

    [Fact]
    public void Read_core_ram_echoes_the_address_and_lists_bytes()
    {
        var target = new FakeTarget();
        target.Memory[0xC000] = 0xA1;
        target.Memory[0xC001] = 0x01;
        target.Memory[0xC002] = 0xB9;

        var replies = RetroArchCommandProcessor.Handle("READ_CORE_RAM C000 3\n", target);

        Assert.Equal(["READ_CORE_RAM c000 A1 01 B9\n"], replies);
    }

    [Fact]
    public void Read_core_ram_accepts_a_0x_prefix()
    {
        var replies = RetroArchCommandProcessor.Handle("READ_CORE_RAM 0xC000 1", new FakeTarget());

        Assert.Equal(["READ_CORE_RAM c000 00\n"], replies);
    }

    [Theory]
    [InlineData("READ_CORE_RAM FFFF 2", "READ_CORE_RAM ffff -1\n")]
    [InlineData("READ_CORE_RAM 10000 1", "READ_CORE_RAM 10000 -1\n")]
    [InlineData("READ_CORE_RAM C000 0", "READ_CORE_RAM c000 -1\n")]
    [InlineData("READ_CORE_RAM C000 -4", "READ_CORE_RAM c000 -1\n")]
    [InlineData("READ_CORE_RAM C000 8193", "READ_CORE_RAM c000 -1\n")]
    public void Unreadable_ranges_answer_minus_one(string command, string expected)
    {
        var replies = RetroArchCommandProcessor.Handle(command, new FakeTarget());

        Assert.Equal([expected], replies);
    }

    [Theory]
    [InlineData("READ_CORE_RAM C000")]
    [InlineData("READ_CORE_RAM C000 zz")]
    [InlineData("READ_CORE_RAM zz 1")]
    public void Reads_without_an_address_and_a_count_get_no_reply(string command)
    {
        var replies = RetroArchCommandProcessor.Handle(command, new FakeTarget());

        Assert.Empty(replies);
    }

    [Fact]
    public void Read_refused_by_the_target_answers_minus_one()
    {
        var replies = RetroArchCommandProcessor.Handle("READ_CORE_RAM C000 4", new FakeTarget { Readable = false });

        Assert.Equal(["READ_CORE_RAM c000 -1\n"], replies);
    }

    [Fact]
    public void Write_core_ram_writes_bytes_and_does_not_reply()
    {
        var target = new FakeTarget();

        var replies = RetroArchCommandProcessor.Handle("WRITE_CORE_RAM C010 5A 0F ff\n", target);

        Assert.Empty(replies);
        Assert.Equal(new byte[] { 0x5A, 0x0F, 0xFF }, target.Memory[0xC010..0xC013]);
    }

    [Theory]
    [InlineData("WRITE_CORE_RAM C010")]
    [InlineData("WRITE_CORE_RAM C010 5A 100")]
    [InlineData("WRITE_CORE_RAM C010 5A zz")]
    [InlineData("WRITE_CORE_RAM FFFF 01 02")]
    [InlineData("WRITE_CORE_RAM zz 01")]
    public void Malformed_writes_are_ignored(string command)
    {
        var target = new FakeTarget();

        var replies = RetroArchCommandProcessor.Handle(command, target);

        Assert.Empty(replies);
        Assert.Equal(0, target.Writes);
    }

    [Fact]
    public void Unknown_commands_are_ignored()
    {
        var replies = RetroArchCommandProcessor.Handle("PAUSE_TOGGLE\n", new FakeTarget());

        Assert.Empty(replies);
    }

    [Fact]
    public void Several_commands_in_one_datagram_are_handled_in_order()
    {
        var target = new FakeTarget();

        var replies = RetroArchCommandProcessor.Handle("WRITE_CORE_RAM C000 07\nREAD_CORE_RAM C000 1\n", target);

        Assert.Equal(["READ_CORE_RAM c000 07\n"], replies);
    }

    [Fact]
    public void Crc32_matches_the_standard_check_value()
    {
        Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8));
    }

    private sealed class FakeTarget : IRetroArchCommandTarget
    {
        public byte[] Memory { get; } = new byte[0x10000];

        public RetroArchContent? Content { get; init; }

        public bool Readable { get; init; } = true;

        public int Writes { get; private set; }

        public byte[]? ReadMemory(int address, int count) => Readable ? Memory[address..(address + count)] : null;

        public void WriteMemory(int address, IReadOnlyList<byte> bytes)
        {
            Writes++;
            for (var i = 0; i < bytes.Count; i++)
            {
                Memory[address + i] = bytes[i];
            }
        }
    }
}
