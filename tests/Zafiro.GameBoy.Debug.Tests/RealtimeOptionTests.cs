using Zafiro.GameBoy.Debug.Mcp;

namespace Zafiro.GameBoy.Debug.Tests;

public sealed class RealtimeOptionTests
{
    [Fact]
    public void Realtime_is_off_when_the_flag_is_absent()
    {
        var parsed = RealtimeOption.Parse(["--command-port", "55355"]);

        Assert.False(parsed.Enabled);
        Assert.Equal(["--command-port", "55355"], parsed.RemainingArgs);
    }

    [Fact]
    public void The_flag_turns_realtime_on_and_leaves_other_options_intact()
    {
        var parsed = RealtimeOption.Parse(["--realtime", "--command-port", "55355"]);

        Assert.True(parsed.Enabled);
        Assert.Equal(["--command-port", "55355"], parsed.RemainingArgs);
    }
}
