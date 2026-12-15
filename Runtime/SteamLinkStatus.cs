using System;

namespace Nucleus.Integrations.Unity.Facepunch
{
    /// <summary>
    /// The former name of <see cref="SteamConnectionStatus"/>.
    /// </summary>
    [Obsolete("SteamLinkStatus was renamed to SteamConnectionStatus; use SteamConnectionStatus instead.")]
    public readonly struct SteamLinkStatus
    {
        /// <summary>
        /// The former name of <see cref="SteamConnectionStatus.PingMilliseconds"/>.
        /// </summary>
        public int PingMilliseconds { get; }
        /// <summary>
        /// The former name of <see cref="SteamConnectionStatus.LocalQuality"/>.
        /// </summary>
        public float LocalQuality { get; }
        /// <summary>
        /// The former name of <see cref="SteamConnectionStatus.RemoteQuality"/>.
        /// </summary>
        public float RemoteQuality { get; }
        /// <summary>
        /// The former name of <see cref="SteamConnectionStatus.OutBytesPerSecond"/>.
        /// </summary>
        public float OutBytesPerSecond { get; }
        /// <summary>
        /// The former name of <see cref="SteamConnectionStatus.InBytesPerSecond"/>.
        /// </summary>
        public float InBytesPerSecond { get; }
        /// <summary>
        /// The former name of <see cref="SteamConnectionStatus.PendingReliableBytes"/>.
        /// </summary>
        public uint PendingReliableBytes { get; }
        /// <summary>
        /// The former name of <see cref="SteamConnectionStatus.PendingUnreliableBytes"/>.
        /// </summary>
        public uint PendingUnreliableBytes { get; }
        /// <summary>
        /// The former name of <see cref="SteamConnectionStatus.SentUnacknowledgedReliableBytes"/>.
        /// </summary>
        public uint SentUnacknowledgedReliableBytes { get; }

        /// <summary>
        /// Creates a new instance from the status under its current name.
        /// </summary>
        /// <param name="steamConnectionStatus">The status to copy.</param>
        internal SteamLinkStatus(in SteamConnectionStatus steamConnectionStatus)
        {
            PingMilliseconds = steamConnectionStatus.PingMilliseconds;
            LocalQuality = steamConnectionStatus.LocalQuality;
            RemoteQuality = steamConnectionStatus.RemoteQuality;
            OutBytesPerSecond = steamConnectionStatus.OutBytesPerSecond;
            InBytesPerSecond = steamConnectionStatus.InBytesPerSecond;
            PendingReliableBytes = steamConnectionStatus.PendingReliableBytes;
            PendingUnreliableBytes = steamConnectionStatus.PendingUnreliableBytes;
            SentUnacknowledgedReliableBytes = steamConnectionStatus.SentUnacknowledgedReliableBytes;
        }
    }
}
