using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CodeBoost.Logging;
using Nucleus.Connections;
using Nucleus.Packets;
using Nucleus.Transports;
using Nucleus.Transports.Sockets;
using Steamworks;
using ConnectionInfo = Steamworks.Data.ConnectionInfo;
using NetAddress = Steamworks.Data.NetAddress;
using NetIdentity = Steamworks.Data.NetIdentity;
using SteamConnection = Steamworks.Data.Connection;

namespace Nucleus.Integrations.Unity.Facepunch
{
    /// <summary>
    /// The client half of <see cref="FacepunchSockets"/>: dials the server the transport's <see cref="FacepunchSockets.Addressing"/> points
    /// at, or pairs in process with this peer's own running server.
    /// </summary>
    /// <remarks>Inbound packets are attributed to the server socket's Connection, which is what the engine expects of a client.</remarks>
    public class FacepunchClientSocket : CommonSocket, IConnectionManager
    {
        /// <inheritdoc/>
        public override bool IsServer { get; protected set; } = false;
        /// <inheritdoc/>
        public override bool IsEmulated { get; protected set; } = false;
        /// <summary>
        /// Whether the last connect was closed by the far end before it opened, rather than timing out or failing on this peer.
        /// </summary>
        /// <remarks>Set by a connect and kept after it fails, so whoever asked can tell a server that refused from one that never answered.</remarks>
        internal bool IsLastConnectRefused { get; private set; }
        /// <summary>
        /// The transport this socket belongs to, which holds the settings it reads.
        /// </summary>
        private FacepunchSockets _facepunchSockets;
        /// <summary>
        /// Cancels the wait on <see cref="FacepunchSockets.ConnectTimeoutMilliseconds"/> once the connect has ended, or <see langword="null"/> while none is running.
        /// </summary>
        private CancellationTokenSource _connectTimeoutCancellationTokenSource;
        /// <summary>
        /// Counts this socket's connects, so an expiry that belongs to an earlier one is recognised and ignored.
        /// </summary>
        private uint _connectNumber;
        /// <summary>
        /// The budget the running connect was given, in milliseconds, kept for its log since the setting may change while it runs.
        /// </summary>
        private uint _connectTimeoutMilliseconds;
        /// <summary>
        /// The client's link to a server, or <see langword="null"/> when the client is not linked over Steam.
        /// </summary>
        private ConnectionManager _connectionManager;
        /// <summary>
        /// The receive list of the pass under way, which message callbacks append to, or <see langword="null"/> outside one.
        /// </summary>
        private List<IncomingPacket> _currentReceivedPackets;
        /// <summary>
        /// True while the client is paired in process with this peer's own server.
        /// </summary>
        private bool _isLocallyPaired;
        /// <summary>
        /// True while the client is connecting but holds its dial until Steam's relay network status has settled.
        /// </summary>
        /// <remarks>A process that dials straight after Steam starts knows only Steam's built-in certificate authorities, so it can refuse a server whose certificate a newer one signed.</remarks>
        private bool _isDialHeld;
        /// <summary>
        /// The <see cref="Stopwatch"/> time after which a held dial is made whatever Steam reports.
        /// </summary>
        private long _dialHoldDeadlineTimestamp;
        /// <summary>
        /// True when Steam has closed the client's link and the drop is due on the next receive.
        /// </summary>
        /// <remarks>The drop waits a pass so the messages read in the pass that saw the close, a kick's reason among them, reach the game before it hears the link has gone.</remarks>
        private bool _isLinkDropDue;
        /// <summary>
        /// The pieces received so far of the server's split reliable packet, by the client's Steam link.
        /// </summary>
        private readonly Dictionary<SteamConnection, ArraySegment<byte>> _splitPackets = new();
        /// <summary>
        /// This socket's outbound messages.
        /// </summary>
        private readonly FacepunchSendQueue _sendQueue = new();
        /// <summary>
        /// Link changes Facepunch reported, applied by the next receive.
        /// </summary>
        private readonly ConcurrentQueue<FacepunchStateChange> _stateChanges = new();
        /// <summary>
        /// The numbers of connects whose <see cref="FacepunchSockets.ConnectTimeoutMilliseconds"/> ran out, applied by the next receive.
        /// </summary>
        private readonly ConcurrentQueue<uint> _expiredConnectNumbers = new();
        /// <summary>
        /// The longest a dial is held for Steam's relay network status, in seconds.
        /// </summary>
        private const long DialHoldTimeoutSeconds = 10;
        /// <summary>
        /// The Steam connection value of a client with no link.
        /// </summary>
        private static readonly SteamConnection UnsetSteamConnection = default;

        /// <inheritdoc/>
        public override void Initialize(Transport transport)
        {
            base.Initialize(transport);

            InitializeConnection();

            _facepunchSockets = (FacepunchSockets)transport;
        }

        /// <summary>
        /// Hands queued reliable messages to Steam, and closes the link if Steam refused reliable data on it.
        /// </summary>
        internal void FlushQueuedMessages()
        {
            _sendQueue.Flush();

            List<FacepunchSendQueue.RefusedSend> refusedSends = _sendQueue.RefusedReliableSends;

            if (refusedSends.Count == 0)
                return;

            bool isLinkRefused = false;

            foreach (FacepunchSendQueue.RefusedSend refusedSend in refusedSends)
            {
                // A link this socket closed, or Steam closed and is due to drop, refuses its leftovers; that is not news.
                if (isLinkRefused || refusedSend.SteamConnection != GetSteamConnection() || _isLinkDropDue)
                    continue;

                isLinkRefused = true;

                Logger<FacepunchClientSocket>.LogError($"Steam refused a reliable message of [{refusedSend.MessageBytes}] bytes: [{refusedSend.Result}]. The link is closed, because the peers can no longer agree.");
                _facepunchSockets.NotifySendFailed(NetworkRole.Client, _facepunchSockets.ServerSocket.Connection, Channel.Reliable, refusedSend.Result);
            }

            refusedSends.Clear();

            // Closed only now, since a close flushes again.
            if (isLinkRefused)
                Stop();
        }

        /// <summary>
        /// Leaves the server, or unpairs from this peer's own, and walks the client's state down.
        /// </summary>
        /// <returns>The result of the stop.</returns>
        internal ConnectionStateChangeResult Stop()
        {
            if (!_isLocallyPaired && !_isDialHeld && _connectionManager is null && Connection.LocalState is LocalConnectionState.Disconnected)
                return ConnectionStateChangeResult.AlreadyInState;

            _isDialHeld = false;

            if (_isLocallyPaired)
                DisconnectLocallyPaired();
            else
                CloseSteamConnection();

            // Game code raised by the unpairing can remove the transport, which has then stopped this socket and returned it to its pool.
            if (_facepunchSockets is null)
                return ConnectionStateChangeResult.Success;

            FacepunchSockets.ChangeLocalStateToDisconnected(TransportManager, NetworkRole.Client, Connection);

            return ConnectionStateChangeResult.Success;
        }

        /// <summary>
        /// Ends the in-process pairing from the server's side, which has dropped this peer's own client or heard its link drop.
        /// </summary>
        /// <remarks>The link is dropped once the packets the server already handed over have dispatched; they stay queued for the next receive.</remarks>
        internal void NotifyLocalPairingStopped()
        {
            if (!_isLocallyPaired)
                return;

            _isLocallyPaired = false;

            if (State is LocalConnectionState.Connected)
                DeferLocalClientLinkDrop();
        }

        /// <summary>
        /// Takes a packet this peer's own server sent its paired client, for the next receive.
        /// </summary>
        /// <param name="incomingPacket">The packet, owning its payload.</param>
        internal void EnqueueLocalPacket(IncomingPacket incomingPacket) => IncomingPackets.Enqueue(incomingPacket);

        /// <summary>
        /// Reads Steam's live status of the client's link to the server.
        /// </summary>
        /// <param name="steamConnectionStatus">The status, when there is a Steam link to read.</param>
        /// <returns><see langword="true"/> when the client rides a Steam link; a client paired in process has none.</returns>
        internal bool TryGetSteamConnectionStatus(out SteamConnectionStatus steamConnectionStatus)
        {
            steamConnectionStatus = default;

            return _connectionManager is not null && FacepunchSockets.TryReadSteamConnectionStatus(_connectionManager.Connection, out steamConnectionStatus);
        }

        /// <summary>
        /// Gets the identity of the server this client is linked to over Steam.
        /// </summary>
        /// <param name="serverIdentity">The server's identity, as Steam authenticated it.</param>
        /// <returns><see langword="true"/> when the client has a Steam link to read it from.</returns>
        internal bool TryGetServerIdentity(out NetIdentity serverIdentity)
        {
            serverIdentity = default;

            if (_connectionManager is null)
                return false;

            serverIdentity = _connectionManager.ConnectionInfo.Identity;

            return true;
        }

        /// <inheritdoc/>
        protected override Task<ConnectionStateChangeResult> ConnectAsync() => GetResultTask(Start());

        /// <inheritdoc/>
        protected override Task<ConnectionStateChangeResult> DisconnectAsync() => GetResultTask(Stop());

        /// <inheritdoc/>
        protected override void SendPacket(OutgoingPacket outgoingPacket)
        {
            if (_isLocallyPaired)
            {
                if (State is LocalConnectionState.Connected && _facepunchSockets.ServerSocket.TryReceiveLocalPacket(outgoingPacket))
                    Nucleus.Managers.Transports.TransportManager.NotifyPacketOffloaded(outgoingPacket);
                else
                    Nucleus.Managers.Transports.TransportManager.NotifyPacketFailed(outgoingPacket);

                return;
            }

            if (_connectionManager is null || _isLinkDropDue || Connection.LocalState is not LocalConnectionState.Connected || FacepunchSockets.IsSteamShutDown())
            {
                Nucleus.Managers.Transports.TransportManager.NotifyPacketFailed(outgoingPacket);

                return;
            }

            // Read before the send, which hands the packet back to the engine.
            Channel channel = outgoingPacket.Channel;

            if (!_sendQueue.TrySend(_connectionManager.Connection, outgoingPacket, out Result result))
                _facepunchSockets.NotifySendFailed(NetworkRole.Client, _facepunchSockets.ServerSocket.Connection, channel, result);
        }

        /// <inheritdoc/>
        /// <remarks>Drops a link Steam closed during the previous pass, makes a held dial once Steam's relay status has settled, applies queued changes, then drains what the server sent.</remarks>
        protected override void ReceivePackets(ref List<IncomingPacket> receivedPackets)
        {
            if (_isLinkDropDue)
            {
                CloseSteamConnection();
                FacepunchSockets.TryChangeLocalState(TransportManager, NetworkRole.Client, LocalConnectionState.Disconnected, Connection);

                return;
            }

            while (_expiredConnectNumbers.TryDequeue(out uint expiredConnectNumber))
            {
                // An expiry that lost the race with the connect opening, or belongs to an earlier connect, changes nothing.
                if (expiredConnectNumber != _connectNumber || Connection.LocalState is not LocalConnectionState.Connecting)
                    continue;

                Logger<FacepunchClientSocket>.LogWarning($"Could not connect to [{DescribeTarget()}] within [{_connectTimeoutMilliseconds}] ms, so the client gave up.");
                Stop();

                return;
            }

            // Facepunch publishes no event for the relay status, so while a dial is held there is no edge to hear; only a held dial reads it.
            if (_isDialHeld && (IsRelayStatusSettled(SteamNetworkingUtils.Status) || Stopwatch.GetTimestamp() >= _dialHoldDeadlineTimestamp))
            {
                _isDialHeld = false;
                OpenSteamConnection();
            }

            while (_stateChanges.TryDequeue(out FacepunchStateChange stateChange))
                ApplyStateChange(stateChange);

            // Packets this peer's own server handed over in process, still delivered after it dropped the pairing.
            while (IncomingPackets.TryDequeue(out IncomingPacket incomingPacket))
                receivedPackets.Add(incomingPacket);

            if (_connectionManager is null)
                return;

            // As on the server, a Steam shut down under a live link has dropped it.
            if (FacepunchSockets.IsSteamShutDown())
            {
                Logger<FacepunchClientSocket>.LogWarning("Steam was shut down while the client was connected, so the client stopped.");
                Stop();

                return;
            }

            int previousPacketCount = receivedPackets.Count;

            _currentReceivedPackets = receivedPackets;
            _connectionManager.Receive(FacepunchMessages.MaximumMessagesPerReceive, receiveToEnd: true);
            _currentReceivedPackets = null;

            // A message proves the link is up even when Steam's Connected report has yet to be pumped; left Connecting, the client would drop the server's authentication.
            if (receivedPackets.Count > previousPacketCount && Connection.LocalState is LocalConnectionState.Connecting)
            {
                StopConnectTimeout();
                FacepunchSockets.TryChangeLocalState(TransportManager, NetworkRole.Client, LocalConnectionState.Connected, Connection);
            }
        }

        /// <summary>
        /// Starts connecting to the server <see cref="FacepunchSockets.Addressing"/> points at, or pairs in process with this peer's own server.
        /// </summary>
        /// <returns>The result of the start. A Steam link is still connecting when this returns.</returns>
        private ConnectionStateChangeResult Start()
        {
            if (_isLocallyPaired || _isDialHeld || _connectionManager is not null)
                return ConnectionStateChangeResult.AlreadyInState;

            IsLastConnectRefused = false;

            if (!_facepunchSockets.TryPrepareSteam())
                return ConnectionStateChangeResult.UnspecifiedError;

            // Fresh Connections, so a new link carries none of the last one's ticks or authentication.
            RecycleConnection();

            FacepunchServerSocket serverSocket = _facepunchSockets.ServerSocket;
            serverSocket.RecycleStandInUnlessHosting();

            ReturnPackets(IncomingPackets);

            // A peer running its own server only ever joins that server, so a target left over from an earlier join is ignored rather than dialled.
            if (serverSocket.IsListening)
            {
                if (!IsOwnServerTargeted())
                    Logger<FacepunchClientSocket>.LogWarning($"Ignoring the target [{DescribeTarget()}] because this peer is running a server, whose client joins it. Stop the server first to join another.");

                return ConnectLocallyPaired(serverSocket);
            }

            if (IsOwnServerTargeted())
                return ConnectLocallyPaired(serverSocket);

            if (!FacepunchSockets.TryChangeLocalState(TransportManager, NetworkRole.Client, LocalConnectionState.Connecting, Connection))
                return ConnectionStateChangeResult.UnspecifiedError;

            StartConnectTimeout();

            if (IsRelayStatusSettled(SteamNetworkingUtils.Status))
                return OpenSteamConnection();

            _isDialHeld = true;
            _dialHoldDeadlineTimestamp = Stopwatch.GetTimestamp() + DialHoldTimeoutSeconds * Stopwatch.Frequency;
            Logger<FacepunchClientSocket>.LogInformation($"Waiting for Steam's relay network before connecting to [{DescribeTarget()}].");

            return ConnectionStateChangeResult.Success;
        }

        /// <summary>
        /// Opens the client's Steam link, or walks the client back down when Steam refuses.
        /// </summary>
        /// <returns>The result of the open. The link is still connecting when this returns.</returns>
        private ConnectionStateChangeResult OpenSteamConnection()
        {
            _sendQueue.SendBufferBytes = _facepunchSockets.GetSendBufferBytes();
            _connectionManager = CreateConnectionManager();

            if (_connectionManager is not null)
            {
                FacepunchSockets.ConfigureLanes(_connectionManager.Connection);

                return ConnectionStateChangeResult.Success;
            }

            Logger<FacepunchClientSocket>.LogError($"Steam refused to connect to [{DescribeTarget()}].");

            StopConnectTimeout();
            FacepunchSockets.TryChangeLocalState(TransportManager, NetworkRole.Client, LocalConnectionState.Disconnected, Connection);

            return ConnectionStateChangeResult.UnspecifiedError;
        }

        /// <summary>
        /// Checks whether the client's target is this peer's own server.
        /// </summary>
        /// <returns><see langword="true"/> when the client should join this peer's own server.</returns>
        private bool IsOwnServerTargeted()
        {
            if (_facepunchSockets.Addressing is FacepunchAddressing.SteamId)
                return _facepunchSockets.RemoteSteamId is FacepunchSockets.UnsetSteamId || _facepunchSockets.RemoteSteamId == FacepunchSockets.GetOwnSteamId();

            return string.IsNullOrWhiteSpace(_facepunchSockets.RemoteAddress);
        }

        /// <summary>
        /// Creates the connection manager that opens the client's Steam link to the target <see cref="FacepunchSockets.Addressing"/> names.
        /// </summary>
        /// <returns>The link, or <see langword="null"/> when Steam refused or the address could not be read.</returns>
        /// <remarks>Facepunch throws <see cref="ArgumentException"/> when Steam returns an invalid connection.</remarks>
        private ConnectionManager CreateConnectionManager()
        {
            try
            {
                if (_facepunchSockets.Addressing is FacepunchAddressing.SteamId)
                    return SteamNetworkingSockets.ConnectRelay(_facepunchSockets.RemoteSteamId, _facepunchSockets.VirtualPort, this);

                string serverAddress = _facepunchSockets.RemoteAddress;

                if (FacepunchSockets.TryParseIpAddress(serverAddress.Trim(), _facepunchSockets.Configuration.ServerPort, out NetAddress netAddress, isPortForced: false))
                    return SteamNetworkingSockets.ConnectNormal(netAddress, this);

                Logger<FacepunchClientSocket>.LogError($"[{serverAddress}] is not an IP address, such as 203.0.113.7:27015 or [2001:db8::7]:27015. Host names are not looked up.");

                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// Describes where the client is connecting, for a log.
        /// </summary>
        /// <returns>The target.</returns>
        private string DescribeTarget() => _facepunchSockets.Addressing is FacepunchAddressing.SteamId ? $"SteamID {_facepunchSockets.RemoteSteamId} on virtual port {_facepunchSockets.VirtualPort}" : $"{_facepunchSockets.Addressing} {_facepunchSockets.RemoteAddress}";

        /// <summary>
        /// Pairs the client with this peer's own running server.
        /// </summary>
        /// <param name="serverSocket">This peer's server socket.</param>
        /// <returns>The result of the connect.</returns>
        /// <remarks>The pairing is recorded before the server admits the client, because admitting it runs its authentication synchronously.</remarks>
        private ConnectionStateChangeResult ConnectLocallyPaired(FacepunchServerSocket serverSocket)
        {
            if (!serverSocket.IsListening)
            {
                Logger<FacepunchClientSocket>.LogError($"No server to join. Set [{nameof(FacepunchSockets)}.{nameof(FacepunchSockets.RemoteSteamId)}] or [{nameof(FacepunchSockets)}.{nameof(FacepunchSockets.RemoteAddress)}] to the server, or start this peer's server first.");

                return ConnectionStateChangeResult.UnspecifiedError;
            }

            if (!TryDriveLocalStateTo(NetworkRole.Client, LocalConnectionState.Connected))
            {
                // Game code raised by the walk can remove the transport, which stops this socket and returns it to its pool.
                if (_facepunchSockets is null)
                    return ConnectionStateChangeResult.UnspecifiedError;

                FacepunchSockets.TryChangeLocalState(TransportManager, NetworkRole.Client, LocalConnectionState.Disconnected, Connection);

                return ConnectionStateChangeResult.UnspecifiedError;
            }

            _isLocallyPaired = true;

            if (serverSocket.TryPairLocalClient(FacepunchSockets.GetOwnSteamId()))
                return ConnectionStateChangeResult.Success;

            // Game code raised by the admission can remove the transport, which stops this socket and returns it to its pool.
            if (_facepunchSockets is null)
                return ConnectionStateChangeResult.UnspecifiedError;

            Stop();

            return ConnectionStateChangeResult.UnspecifiedError;
        }

        /// <summary>
        /// Walks the client up or down as Facepunch reported its link.
        /// </summary>
        /// <param name="stateChange">The change.</param>
        private void ApplyStateChange(FacepunchStateChange stateChange)
        {
            // A change for a link this client has since closed or replaced.
            if (stateChange.SteamConnection != GetSteamConnection())
                return;

            switch (stateChange.State)
            {
                case ConnectionState.Connected:
                    StopConnectTimeout();
                    FacepunchSockets.TryChangeLocalState(TransportManager, NetworkRole.Client, LocalConnectionState.Connected, Connection);

                    break;
                case ConnectionState.ClosedByPeer:
                case ConnectionState.ProblemDetectedLocally:
                    Logger<FacepunchClientSocket>.LogInformation($"The link to the server closed: [{stateChange.EndReason}].");

                    // Steam reports a server that closed the link before it opened as closed by its peer, and one that never answered as a local problem.
                    if (Connection.LocalState is LocalConnectionState.Connecting)
                        IsLastConnectRefused = stateChange.State is ConnectionState.ClosedByPeer;

                    _isLinkDropDue = true;

                    break;
            }
        }

        /// <summary>
        /// Ends the in-process pairing, telling the server its own client left while the client's Connection still names its roster entry.
        /// </summary>
        /// <remarks>Only the pairing ends here; <see cref="Stop"/> walks the client's state down.</remarks>
        private void DisconnectLocallyPaired()
        {
            _isLocallyPaired = false;
            ReturnPackets(IncomingPackets);

            _facepunchSockets.ServerSocket.UnpairLocalClient();
        }

        /// <summary>
        /// Closes the client's Steam link, if it has one, after handing Steam whatever was queued for it.
        /// </summary>
        private void CloseSteamConnection()
        {
            SteamConnection steamConnection = GetSteamConnection();

            if (_connectionManager is not null)
            {
                _connectionManager.Interface = null;

                if (!FacepunchSockets.IsSteamShutDown())
                {
                    FlushQueuedMessages();

                    // A flush that was refused has closed the link already.
                    _connectionManager?.Close(linger: false, FacepunchMessages.ApplicationCloseReason, "Disconnected by the client.");
                }
            }

            _sendQueue.Discard(steamConnection);
            FacepunchMessages.DiscardSplitPacket(_splitPackets, steamConnection);
            StopConnectTimeout();

            _connectionManager = null;
            _isLinkDropDue = false;
        }

        /// <summary>
        /// Starts waiting on <see cref="FacepunchSockets.ConnectTimeoutMilliseconds"/> for the connect just begun, unless it is unset.
        /// </summary>
        /// <remarks>
        /// The wait is a deadline on this side rather than Steam's connecting timeout, which is process wide and read by every link already
        /// open, so it is awaited off the loop thread and its expiry queued for the next receive.
        /// </remarks>
        private void StartConnectTimeout()
        {
            StopConnectTimeout();

            _connectNumber++;

            _connectTimeoutMilliseconds = _facepunchSockets.ConnectTimeoutMilliseconds;

            if (_connectTimeoutMilliseconds is FacepunchSockets.UnsetConnectTimeoutMilliseconds)
                return;

            _connectTimeoutCancellationTokenSource = new();
            _ = ExpireConnectAsync(_connectNumber, (int)Math.Min(_connectTimeoutMilliseconds, int.MaxValue), _connectTimeoutCancellationTokenSource.Token);
        }

        /// <summary>
        /// Ends the wait on <see cref="FacepunchSockets.ConnectTimeoutMilliseconds"/>, if one is running.
        /// </summary>
        private void StopConnectTimeout()
        {
            if (_connectTimeoutCancellationTokenSource is null)
                return;

            _connectTimeoutCancellationTokenSource.Cancel();
            _connectTimeoutCancellationTokenSource.Dispose();
            _connectTimeoutCancellationTokenSource = null;
        }

        /// <summary>
        /// Waits out a connect's budget and queues its expiry, unless the wait is cancelled first.
        /// </summary>
        /// <param name="connectNumber">The connect the budget belongs to.</param>
        /// <param name="connectTimeoutMilliseconds">The budget, in milliseconds.</param>
        /// <param name="cancellationToken">Cancelled once the connect has ended.</param>
        /// <returns>The wait.</returns>
        private async Task ExpireConnectAsync(uint connectNumber, int connectTimeoutMilliseconds, CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(connectTimeoutMilliseconds, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _expiredConnectNumbers.Enqueue(connectNumber);
        }

        /// <summary>
        /// Gets the client's Steam connection.
        /// </summary>
        /// <returns>The connection, or <see cref="UnsetSteamConnection"/> without a link.</returns>
        private SteamConnection GetSteamConnection() => _connectionManager?.Connection ?? UnsetSteamConnection;

        /// <summary>
        /// Checks whether Steam has finished trying to reach its relay network, whether or not it succeeded.
        /// </summary>
        /// <param name="availability">The relay network's availability.</param>
        /// <returns><see langword="true"/> when a dial no longer gains anything by waiting.</returns>
        private static bool IsRelayStatusSettled(SteamNetworkingAvailability availability)
        {
            return availability is SteamNetworkingAvailability.Current or SteamNetworkingAvailability.Failed or SteamNetworkingAvailability.CannotTry or SteamNetworkingAvailability.Previously;
        }

        /// <inheritdoc/>
        void IConnectionManager.OnConnecting(ConnectionInfo info) { }

        /// <inheritdoc/>
        void IConnectionManager.OnConnected(ConnectionInfo info) => _stateChanges.Enqueue(new(GetSteamConnection(), info));

        /// <inheritdoc/>
        void IConnectionManager.OnDisconnected(ConnectionInfo info) => _stateChanges.Enqueue(new(GetSteamConnection(), info));

        /// <inheritdoc/>
        void IConnectionManager.OnMessage(IntPtr data, int size, long messageNum, long recvTime, int channel)
        {
            if (_currentReceivedPackets is null)
                return;

            // The server is trusted with what it sends, so its packets are never limited.
            if (FacepunchMessages.TryCreatePacket(data, size, _facepunchSockets.ServerSocket.Connection, GetSteamConnection(), _splitPackets, FacepunchSockets.UnsetMaximumClientPacketBytes, out IncomingPacket incomingPacket, out _))
                _currentReceivedPackets.Add(incomingPacket);
        }

        /// <inheritdoc/>
        /// <remarks>The socket is returned only after it has stopped, so its link is already closed.</remarks>
        public override void OnReturn()
        {
            FacepunchMessages.DiscardSplitPackets(_splitPackets);
            _sendQueue.Clear();
            StopConnectTimeout();
            _stateChanges.Clear();
            _expiredConnectNumbers.Clear();
            ReturnPackets(IncomingPackets);

            _connectionManager = null;
            _currentReceivedPackets = null;
            _isLocallyPaired = false;
            _isDialHeld = false;
            _isLinkDropDue = false;
            _connectTimeoutMilliseconds = FacepunchSockets.UnsetConnectTimeoutMilliseconds;
            IsLastConnectRefused = false;
            _facepunchSockets = null;

            base.OnReturn();
        }
    }
}
