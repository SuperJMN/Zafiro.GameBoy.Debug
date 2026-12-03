using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Zafiro.GameBoy.Debug.Core.RetroArch;

/// <summary>
/// UDP endpoint, bound to loopback only, that serves RetroArch Network Command Interface commands against an
/// <see cref="IRetroArchCommandTarget"/>: one datagram per command and per reply, like RetroArch.
/// </summary>
/// <remarks>
/// Commands are served from two places, always while the emulator is held exclusively, so the socket is read by
/// one thread at a time:
/// <list type="bullet">
/// <item>A background thread waits for datagrams and serves them through <c>runExclusive</c>. When the emulator is
/// paused that is immediate; while a tool runs it waits until the tool releases the emulator.</item>
/// <item>The emulator calls <see cref="ServePending"/> at each frame boundary of a run, from the thread running it,
/// so that a host keeps reaching the game during long runs.</item>
/// </list>
/// </remarks>
public sealed class RetroArchCommandEndpoint : IDisposable
{
    private const int MaxDatagramSize = 65507;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    private readonly IRetroArchCommandTarget target;
    private readonly Action<Action> runExclusive;
    private readonly Socket socket;
    private readonly Thread listener;
    private readonly byte[] buffer = new byte[MaxDatagramSize];
    private volatile bool disposed;

    private RetroArchCommandEndpoint(int port, IRetroArchCommandTarget target, Action<Action> runExclusive)
    {
        this.target = target;
        this.runExclusive = runExclusive;
        socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // Without this, a reply to a client that already closed its socket makes the next receive fail (WSAECONNRESET).
                const int SioUdpConnReset = -1744830452;
                socket.IOControl(SioUdpConnReset, [0, 0, 0, 0], null);
            }

            socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        LocalEndPoint = (IPEndPoint)socket.LocalEndPoint!;
        listener = new Thread(Listen) { IsBackground = true, Name = "RetroArch command endpoint" };
    }

    /// <summary>The loopback address and port the endpoint listens on.</summary>
    public IPEndPoint LocalEndPoint { get; }

    /// <summary>
    /// Binds <c>127.0.0.1:<paramref name="port"/></c> (0 picks a free port) and starts serving.
    /// <paramref name="runExclusive"/> must run its action while holding the same lock the emulator's tools hold.
    /// </summary>
    public static RetroArchCommandEndpoint Start(int port, IRetroArchCommandTarget target, Action<Action> runExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(runExclusive);

        var endpoint = new RetroArchCommandEndpoint(port, target, runExclusive);
        endpoint.listener.Start();
        return endpoint;
    }

    /// <summary>
    /// Serves every datagram already received, without waiting for more. The caller must hold the emulator
    /// exclusively and be at a point where no instruction is half executed.
    /// </summary>
    public void ServePending()
    {
        if (disposed)
        {
            return;
        }

        try
        {
            // Poll, not Available: an empty datagram reports Available == 0 yet must still be received to leave the queue.
            while (socket.Poll(TimeSpan.Zero, SelectMode.SelectRead))
            {
                EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                var received = socket.ReceiveFrom(buffer, ref sender);
                var datagram = Encoding.ASCII.GetString(buffer, 0, received);
                foreach (var reply in HandleSafely(datagram))
                {
                    socket.SendTo(Encoding.ASCII.GetBytes(reply), sender);
                }
            }
        }
        catch (SocketException)
        {
            // A client that went away must not break the emulator; its datagram is simply lost, as with RetroArch.
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private IEnumerable<string> HandleSafely(string datagram)
    {
        var replies = new List<string>();
        foreach (var line in datagram.Split('\n'))
        {
            try
            {
                if (RetroArchCommandProcessor.HandleCommand(line, target) is { } reply)
                {
                    replies.Add(reply);
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // A target failure must neither kill the listener thread nor abort the tool run serving this
                // frame boundary; only the failing command is lost.
            }
        }

        return replies;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        if (Thread.CurrentThread != listener)
        {
            // Never call this while holding the emulator lock: the listener may be waiting for it.
            listener.Join();
        }

        socket.Dispose();
    }

    private void Listen()
    {
        while (!disposed)
        {
            try
            {
                if (socket.Poll(PollInterval, SelectMode.SelectRead))
                {
                    runExclusive(ServePending);
                }
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }
}
