using Zafiro.GameBoy.Debug.Mcp;

namespace Zafiro.GameBoy.Debug.Tests;

public sealed class CommandPortOptionTests
{
    [Fact]
    public void Endpoint_is_off_when_the_option_is_absent()
    {
        var parsed = CommandPortOption.Parse(null);

        Assert.True(parsed.IsSuccess);
        Assert.Null(parsed.Value);
    }

    [Fact]
    public void Valid_port_is_accepted()
    {
        var parsed = CommandPortOption.Parse("55355");

        Assert.True(parsed.IsSuccess);
        Assert.Equal(55355, parsed.Value);
    }

    [Fact]
    public void Port_zero_asks_for_a_free_port()
    {
        var parsed = CommandPortOption.Parse("0");

        Assert.True(parsed.IsSuccess);
        Assert.Equal(0, parsed.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("65536")]
    [InlineData("-1")]
    public void Invalid_ports_are_rejected(string raw)
    {
        var parsed = CommandPortOption.Parse(raw);

        Assert.False(parsed.IsSuccess);
    }
}
