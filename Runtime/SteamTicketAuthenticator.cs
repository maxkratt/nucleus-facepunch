using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using CodeBoost.Logging;
using CodeBoost.Performance;
using Nucleus.Connections;
using Nucleus.Managers.Core;
using Nucleus.Managers.Messages;
using Nucleus.Managers.NetworkLoop;
using Nucleus.Transports;
using Steamworks;
using NetIdentity = Steamworks.Data.NetIdentity;

namespace Nucleus.Integrations.Unity.Facepunch
{
    /// <summary>
    /// An <see cref="Nucleus.Managers.Server.IClientAuthenticator"/> that admits a client only once Steam has confirmed its auth session ticket
    /// belongs to the SteamID its <see cref="FacepunchSockets"/> connection was authenticated as, and that it owns the game.
    /// </summary>
    /// <remarks>
    /// Both sides run it. The client asks Steam for a ticket as soon as it connects and sends it once Steam reports it ready; the
    /// server begins an auth session bound to the connection's SteamID and approves the client once Steam answers. The host's own client,
    /// paired in process, is approved at once. Sessions open on the same interface Facepunch's networking uses: the user's when it is
    /// up, otherwise the game server's.
    /// </remarks>
    public class SteamTicketAuthenticator : Nucleus.Managers.Server.IClientAuthenticator, INetworkLoopStepCallback
    {
        /// <summary>
        /// Decides whether a connecting client may continue to the ticket check.
        /// </summary>
        /// <param name="connection">The client, which may be refused with a reason through <c>ServerManager.DenyClient(connection, notice)</c>.</param>
        /// <param name="steamId">The SteamID its connection was authenticated as. This is the player, not the game's owner under Family Sharing.</param>
        /// <returns><see langword="true"/> to continue, or <see langword="false"/> to refuse the client.</returns>
        public delegate bool ClientAdmissionFilterHandler(Connection connection, ulong steamId);
        /// <summary>
        /// Consulted on the network loop thread for each connecting client before it waits for a ticket, so a refused client costs no
        /// auth session, or <see langword="null"/> to admit every client to the ticket check. The host's own client skips it.
        /// </summary>
        /// <remarks>Asked after <see cref="FacepunchSockets.ConnectingClientValidator"/> has let the client on, once the engine has heard of it.</remarks>
        public ClientAdmissionFilterHandler ClientAdmissionFilter;
        /// <summary>
        /// The engine this authenticator is registered with, or <see langword="null"/> while it is not.
        /// </summary>
        private CoreManager _coreManager;
        /// <summary>
        /// The transport whose connections this authenticator vouches for.
        /// </summary>
        private FacepunchSockets _facepunchSockets;
        /// <summary>
        /// The ticket this peer's client last sent, or <see langword="null"/> while it has none outstanding.
        /// </summary>
        private AuthTicket _ownTicket;
        /// <summary>
        /// Counts this peer's ticket requests and cancellations, so a ticket that readies after its request was cancelled or replaced is
        /// recognised and cancelled rather than sent.
        /// </summary>
        private uint _ownTicketRequestNumber;
        /// <summary>
        /// Connecting clients whose ticket has not arrived yet, with the SteamID their connection was authenticated as.
        /// </summary>
        private readonly Dictionary<Connection, ulong> _awaitingTicketSteamIdsByConnection = new();
        /// <summary>
        /// Clients with an open auth session, awaiting Steam's verdict or already approved, by Connection.
        /// </summary>
        private readonly Dictionary<Connection, ulong> _sessionSteamIdsByConnection = new();
        /// <summary>
        /// Clients with an open auth session, by SteamID, which is all a verdict names.
        /// </summary>
        private readonly Dictionary<ulong, Connection> _sessionConnectionsBySteamId = new();
        /// <summary>
        /// Steam's verdicts, applied on the loop thread.
        /// </summary>
        private readonly ConcurrentQueue<TicketResponse> _ticketResponses = new();
        /// <summary>
        /// This peer's own tickets once Steam has answered for them, applied on the loop thread.
        /// </summary>
        private readonly ConcurrentQueue<OwnTicketResult> _ownTicketResults = new();
        /// <summary>
        /// Guards <see cref="_ownTicketRequestNumber"/>, so an answer that arrives off the loop thread is never queued after a cancel.
        /// </summary>
        private readonly object _ownTicketRequestLock = new();

        /// <summary>
        /// How long this peer waits for Steam to ready its own ticket, in seconds.
        /// </summary>
        private const double OwnTicketTimeoutSeconds = 10d;

        /// <summary>
        /// Registers this as the server's authenticator, and starts sending this peer's own ticket whenever its client connects.
        /// </summary>
        /// <param name="coreManager">The engine to register with.</param>
        /// <param name="facepunchSockets">The transport whose connections are vouched for.</param>
        public void Initialize(CoreManager coreManager, FacepunchSockets facepunchSockets)
        {
            _coreManager = coreManager;
            _facepunchSockets = facepunchSockets;

            coreManager.ServerManager.SetAuthenticator(this);
            coreManager.ServerManager.ClientDisconnecting += OnClientDisconnecting;
            coreManager.TransportManager.ConnectionLocalStateChanged += OnConnectionLocalStateChanged;
            coreManager.MessageManager.RegisterMessageHandler<SteamAuthTicketMessage>(OnTicketReceived);
            coreManager.MessageManager.RegisterMessageHandler<SteamAuthRevokedNotice>(OnRevokedNoticeReceived);
            coreManager.NetworkLoopManager.RegisterNetworkLoopStepCallbacks(this);

            SteamUser.OnValidateAuthTicketResponse += OnTicketResponse;
            SteamServer.OnValidateAuthTicketResponse += OnTicketResponse;
        }

        /// <inheritdoc/>
        public void OnClientConnecting(Connection connection)
        {
            if (_facepunchSockets.IsLocalClientConnection(connection))
            {
                _coreManager.ServerManager.ApproveClient(connection, connection.RemoteAddress);

                return;
            }

            if (!ulong.TryParse(connection.RemoteAddress, out ulong steamId) || steamId == FacepunchSockets.UnsetSteamId)
            {
                Logger<SteamTicketAuthenticator>.LogWarning($"A client with no SteamID [{connection.RemoteAddress}] was refused.");
                _coreManager.ServerManager.DenyClient(connection);

                return;
            }

            if (ClientAdmissionFilter is not null && !ClientAdmissionFilter(connection, steamId))
            {
                // A filter that already refused the client with a notice leaves nothing for this call to do.
                _coreManager.ServerManager.DenyClient(connection);

                return;
            }

            _awaitingTicketSteamIdsByConnection[connection] = steamId;
        }

        /// <summary>
        /// Ends every auth session, cancels this peer's ticket, and restores the engine's default authenticator.
        /// </summary>
        public void Deinitialize()
        {
            if (_coreManager is null)
                return;

            List<Connection> sessionConnections = new(_sessionSteamIdsByConnection.Keys);

            foreach (Connection sessionConnection in sessionConnections)
                StopSession(sessionConnection);

            _awaitingTicketSteamIdsByConnection.Clear();
            CancelOwnTicket();

            while (_ownTicketResults.TryDequeue(out OwnTicketResult ownTicketResult))
            {
                if (SteamClient.IsValid)
                    ownTicketResult.AuthTicket?.Cancel();
            }

            _coreManager.ServerManager.SetAuthenticator(clientAuthenticator: null);
            _coreManager.ServerManager.ClientDisconnecting -= OnClientDisconnecting;
            _coreManager.TransportManager.ConnectionLocalStateChanged -= OnConnectionLocalStateChanged;
            _coreManager.MessageManager.UnregisterMessageHandler<SteamAuthTicketMessage>(OnTicketReceived);
            _coreManager.MessageManager.UnregisterMessageHandler<SteamAuthRevokedNotice>(OnRevokedNoticeReceived);
            _coreManager.NetworkLoopManager.UnregisterNetworkLoopStepCallbacks(this);

            SteamUser.OnValidateAuthTicketResponse -= OnTicketResponse;
            SteamServer.OnValidateAuthTicketResponse -= OnTicketResponse;

            _coreManager = null;
            _facepunchSockets = null;
        }

        /// <inheritdoc/>
        NetworkLoopSteps INetworkLoopStepCallback.GetNetworkLoopSteps() => NetworkLoopSteps.LateVariableUpdate;

        /// <summary>
        /// Applies Steam's queued verdicts and sends this peer's own ticket once it is ready.
        /// </summary>
        /// <param name="networkLoopStep">The step being performed.</param>
        /// <param name="stepDelta">Delta information about the step.</param>
        void INetworkLoopStepCallback.OnNetworkLoopStep(NetworkLoopSteps networkLoopStep, StepDelta stepDelta)
        {
            while (_ticketResponses.TryDequeue(out TicketResponse ticketResponse))
                ApplyTicketResponse(ticketResponse);

            while (_ownTicketResults.TryDequeue(out OwnTicketResult ownTicketResult))
                ApplyOwnTicketResult(ownTicketResult);
        }

        /// <summary>
        /// Checks a connecting client's ticket against the SteamID its connection was authenticated as, then returns its pooled array.
        /// </summary>
        /// <param name="messageContext">The context the ticket arrived in.</param>
        /// <param name="steamAuthTicketMessage">The ticket.</param>
        private void OnTicketReceived(in MessageContext messageContext, SteamAuthTicketMessage steamAuthTicketMessage)
        {
            ArraySegment<byte> ticketSegment = steamAuthTicketMessage.Ticket;
            Connection connection = messageContext.SenderConnection;

            // A ticket from a client already past this step, or from one this authenticator never saw connect, is ignored.
            if (connection is not null && _awaitingTicketSteamIdsByConnection.Remove(connection, out ulong steamId))
                StartSession(connection, steamId, ticketSegment);

            // Steam copies the ticket when the session begins, so the pooled array can go back now.
            if (messageContext.IsDeserialized && ticketSegment.Array is not null)
                TrackedArrayPool<byte>.Return(ticketSegment.Array);
        }

        /// <summary>
        /// Begins an auth session for a connecting client's ticket, bound to the SteamID its connection was authenticated as.
        /// </summary>
        /// <param name="connection">The client.</param>
        /// <param name="steamId">The SteamID its connection was authenticated as.</param>
        /// <param name="ticketSegment">The ticket it sent, valid only for this call.</param>
        /// <remarks>Facepunch reads the whole array it is given, so the ticket is copied to its exact length.</remarks>
        private void StartSession(Connection connection, ulong steamId, ArraySegment<byte> ticketSegment)
        {
            if (ticketSegment.Array is null || ticketSegment.Count == 0)
            {
                Deny(connection, steamId, "sent an empty ticket");

                return;
            }

            byte[] ticket = ticketSegment.ToArray();

            if (SteamClient.IsValid)
            {
                BeginAuthResult beginAuthResult = SteamUser.BeginAuthSession(ticket, steamId);

                if (beginAuthResult is not BeginAuthResult.OK)
                {
                    Deny(connection, steamId, $"sent a ticket Steam refused: [{beginAuthResult}]");

                    return;
                }
            }
            else if (!SteamServer.BeginAuthSession(ticket, steamId))
            {
                Deny(connection, steamId, "sent a ticket Steam refused");

                return;
            }

            _sessionSteamIdsByConnection[connection] = steamId;
            _sessionConnectionsBySteamId[steamId] = connection;
        }

        /// <summary>
        /// Logs the reason a server gave for kicking this client after Steam withdrew its approval.
        /// </summary>
        /// <param name="messageContext">The context the notice arrived in.</param>
        /// <param name="steamAuthRevokedNotice">The notice.</param>
        private void OnRevokedNoticeReceived(in MessageContext messageContext, SteamAuthRevokedNotice steamAuthRevokedNotice) =>
            Logger<SteamTicketAuthenticator>.LogWarning($"The server kicked this client because Steam withdrew its approval: [{steamAuthRevokedNotice.Response}].");

        /// <summary>
        /// Approves or refuses a client as Steam judged its ticket.
        /// </summary>
        /// <param name="ticketResponse">Steam's verdict.</param>
        private void ApplyTicketResponse(TicketResponse ticketResponse)
        {
            ulong steamId = ticketResponse.SteamId;

            if (!_sessionConnectionsBySteamId.TryGetValue(steamId, out Connection connection))
                return;

            AuthResponse authResponse = ticketResponse.Response;

            if (authResponse is AuthResponse.OK)
            {
                if (!connection.IsAuthenticated)
                    _coreManager.ServerManager.ApproveClient(connection, steamId.ToString());

                return;
            }

            // A verdict withdrawn after approval, such as a VAC ban mid-session, kicks the client and tells it why.
            if (connection.IsAuthenticated)
            {
                Logger<SteamTicketAuthenticator>.LogWarning($"Steam withdrew its approval of client [{steamId}]: [{authResponse}], so it was kicked.");
                connection.Kick(new SteamAuthRevokedNotice { Response = authResponse.ToString() });

                return;
            }

            StopSession(connection);
            Deny(connection, steamId, $"was refused by Steam: [{authResponse}]");
        }

        /// <summary>
        /// Requests this peer's ticket when its client connects to another peer's server, and cancels it when that connection drops.
        /// </summary>
        /// <param name="connectionStateChange">The state change that was raised.</param>
        private void OnConnectionLocalStateChanged(ConnectionStateChange connectionStateChange)
        {
            if (connectionStateChange.IsRemoteStateChange || connectionStateChange.NetworkRole is not NetworkRole.Client)
                return;

            LocalConnectionState localConnectionState = connectionStateChange.Connection.LocalState;

            if (localConnectionState is LocalConnectionState.Disconnected)
                CancelOwnTicket();
            else if (localConnectionState is LocalConnectionState.Connected && !_coreManager.TransportManager.IsServerStarted)
                RequestOwnTicket();
        }

        /// <summary>
        /// Ends a departing client's auth session, which Steam would otherwise keep open.
        /// </summary>
        /// <param name="connection">The departing client.</param>
        private void OnClientDisconnecting(Connection connection)
        {
            _awaitingTicketSteamIdsByConnection.Remove(connection);
            StopSession(connection);
        }

        /// <summary>
        /// Asks Steam for this peer's ticket, bound to the server it is connected to; <see cref="ApplyOwnTicketResult"/> sends it once Steam reports it ready.
        /// </summary>
        /// <remarks>
        /// Facepunch keeps Steam's ticket-ready callback internal, so this waits through <see cref="SteamUser.GetAuthSessionTicketAsync"/>,
        /// which answers with <see langword="null"/> when Steam refuses the ticket or does not ready it in time. The answer is queued, since
        /// the wait may resume off the loop thread.
        /// </remarks>
        private async void RequestOwnTicket()
        {
            CancelOwnTicket();

            uint ownTicketRequestNumber;

            lock (_ownTicketRequestLock)
                ownTicketRequestNumber = _ownTicketRequestNumber;

            // The ticket is bound to the server's identity, so a server that is handed it cannot replay it to another.
            _facepunchSockets.TryGetServerIdentity(out NetIdentity serverIdentity);

            AuthTicket authTicket;

            try
            {
                authTicket = await SteamUser.GetAuthSessionTicketAsync(serverIdentity, OwnTicketTimeoutSeconds);
            }
            catch (Exception exception)
            {
                Logger<SteamTicketAuthenticator>.LogError($"Steam failed while readying an auth session ticket: [{exception.Message}], so the server will refuse this client.");

                return;
            }

            lock (_ownTicketRequestLock)
            {
                // A request cancelled, replaced or deinitialized while Steam was answering is cancelled here, since after a deinitialize nothing drains the queue.
                if (ownTicketRequestNumber == _ownTicketRequestNumber)
                {
                    _ownTicketResults.Enqueue(new(ownTicketRequestNumber, authTicket));

                    return;
                }
            }

            if (SteamClient.IsValid)
                authTicket?.Cancel();
        }

        /// <summary>
        /// Sends this peer's ticket to the server once Steam reports it ready, or cancels it when its request was cancelled or replaced
        /// in the meantime.
        /// </summary>
        /// <param name="ownTicketResult">Steam's answer to one request.</param>
        private void ApplyOwnTicketResult(OwnTicketResult ownTicketResult)
        {
            AuthTicket authTicket = ownTicketResult.AuthTicket;

            if (ownTicketResult.RequestNumber != _ownTicketRequestNumber)
            {
                if (SteamClient.IsValid)
                    authTicket?.Cancel();

                return;
            }

            if (authTicket?.Data is null)
            {
                if (SteamClient.IsValid)
                    authTicket?.Cancel();

                Logger<SteamTicketAuthenticator>.LogError("Steam did not ready an auth session ticket, so the server will refuse this client.");

                return;
            }

            _ownTicket = authTicket;

            if (_coreManager.TransportManager.TryGetServerConnection(out Connection serverConnection))
                serverConnection.SendMessage(Channel.Reliable, new SteamAuthTicketMessage { Ticket = new(authTicket.Data) });
        }

        /// <summary>
        /// Cancels this peer's outstanding ticket, so it can no longer be used, along with any request Steam has not answered yet.
        /// </summary>
        private void CancelOwnTicket()
        {
            lock (_ownTicketRequestLock)
                _ownTicketRequestNumber++;

            if (_ownTicket is null)
                return;

            if (SteamClient.IsValid)
                _ownTicket.Cancel();

            _ownTicket = null;
        }

        /// <summary>
        /// Ends a client's auth session, if it has one.
        /// </summary>
        /// <param name="connection">The client.</param>
        private void StopSession(Connection connection)
        {
            if (!_sessionSteamIdsByConnection.Remove(connection, out ulong steamId))
                return;

            _sessionConnectionsBySteamId.Remove(steamId);

            if (SteamClient.IsValid)
                SteamUser.EndAuthSession(steamId);
            else if (SteamServer.IsValid)
                SteamServer.EndSession(steamId);
        }

        /// <summary>
        /// Refuses a connecting client and logs why.
        /// </summary>
        /// <param name="connection">The client.</param>
        /// <param name="steamId">Its SteamID.</param>
        /// <param name="reason">Why, as the end of a sentence.</param>
        private void Deny(Connection connection, ulong steamId, string reason)
        {
            Logger<SteamTicketAuthenticator>.LogWarning($"Client [{steamId}] {reason}, so it was refused.");
            _coreManager.ServerManager.DenyClient(connection);
        }

        /// <summary>
        /// Queues one of Steam's verdicts.
        /// </summary>
        /// <param name="steamId">The account the ticket belongs to.</param>
        /// <param name="licenseOwnerSteamId">The account that owns the game.</param>
        /// <param name="authResponse">Steam's verdict.</param>
        private void OnTicketResponse(SteamId steamId, SteamId licenseOwnerSteamId, AuthResponse authResponse) => _ticketResponses.Enqueue(new(steamId.Value, authResponse));

        /// <summary>
        /// One of Steam's verdicts on a ticket.
        /// </summary>
        private readonly struct TicketResponse
        {
            /// <summary>
            /// The account the ticket belongs to.
            /// </summary>
            public readonly ulong SteamId;
            /// <summary>
            /// Steam's verdict.
            /// </summary>
            public readonly AuthResponse Response;

            /// <summary>
            /// Creates a new instance.
            /// </summary>
            /// <param name="steamId">The account the ticket belongs to.</param>
            /// <param name="response">Steam's verdict.</param>
            public TicketResponse(ulong steamId, AuthResponse response)
            {
                SteamId = steamId;
                Response = response;
            }
        }

        /// <summary>
        /// Steam's answer to one request for this peer's own ticket.
        /// </summary>
        private readonly struct OwnTicketResult
        {
            /// <summary>
            /// The ticket, ready to send, or <see langword="null"/> when Steam did not ready one.
            /// </summary>
            public readonly AuthTicket AuthTicket;
            /// <summary>
            /// The value <see cref="_ownTicketRequestNumber"/> held when the ticket was requested.
            /// </summary>
            public readonly uint RequestNumber;

            /// <summary>
            /// Creates a new instance.
            /// </summary>
            /// <param name="requestNumber">The value <see cref="_ownTicketRequestNumber"/> held when the ticket was requested.</param>
            /// <param name="authTicket">The ticket, or <see langword="null"/> when Steam did not ready one.</param>
            public OwnTicketResult(uint requestNumber, AuthTicket authTicket)
            {
                RequestNumber = requestNumber;
                AuthTicket = authTicket;
            }
        }
    }
}
