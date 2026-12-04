namespace Zafiro.GameBoy.Debug.Mcp;

/// <summary>The <c>--realtime</c> flag: run the emulator in the background at real speed from startup.</summary>
public static class RealtimeOption
{
    public const string Flag = "--realtime";

    /// <summary>
    /// Finds the flag and returns the other arguments. The flag takes no value, so it is removed before the
    /// command line reaches the configuration binder, which would otherwise read the next argument as its value.
    /// </summary>
    public static (bool Enabled, string[] RemainingArgs) Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var remaining = args.Where(arg => !string.Equals(arg, Flag, StringComparison.Ordinal)).ToArray();
        return (remaining.Length != args.Length, remaining);
    }
}
