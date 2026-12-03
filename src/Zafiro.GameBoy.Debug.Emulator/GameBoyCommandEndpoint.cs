using System;
using Zafiro.GameBoy.Debug.Core;
using Zafiro.GameBoy.Debug.Core.RetroArch;

namespace Zafiro.GameBoy.Debug.Emulator
{
    /// <summary>Starts a <see cref="RetroArchCommandEndpoint"/> wired to a managed session.</summary>
    public static class GameBoyCommandEndpoint
    {
        /// <summary>
        /// Binds <c>127.0.0.1:<paramref name="port"/></c> and serves commands against <paramref name="session"/>, both while
        /// it is paused (through <paramref name="synchronized"/>'s lock) and at each frame boundary of a run.
        /// <paramref name="synchronized"/> must wrap <paramref name="session"/>, and every tool must reach the session through it.
        /// </summary>
        public static RetroArchCommandEndpoint Start(int port, ManagedGameBoyDebugSession session, SynchronizedGameBoyDebugSession synchronized)
        {
            ArgumentNullException.ThrowIfNull(session);
            ArgumentNullException.ThrowIfNull(synchronized);

            var endpoint = RetroArchCommandEndpoint.Start(port, session, synchronized.RunExclusive);
            synchronized.RunExclusive(() => session.FrameBoundaryReached = endpoint.ServePending);
            return endpoint;
        }
    }
}
