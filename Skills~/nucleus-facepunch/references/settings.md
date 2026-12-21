# Facepunch transport settings

## FacepunchTransport component (Unity, `Nucleus.Integrations.Unity.Facepunch`)

Values are copied into the engine `FacepunchSockets` when it is added. The `RemoteSteamId`, `RemoteAddress`, `ConnectingClientValidator` and `ClientAdmissionFilter` script properties also write through to that engine transport once it exists, applied at the next client start; `BindAddress` does the same, applied at the next server start. Zero in a send setting or timeout leaves Steam's value alone. Timeouts and send settings are process wide, since Facepunch has no per-connection options.

| Serialized field | Default | Engine target |
|---|---|---|
| `_addressing` | `FacepunchAddressing.SteamId` | `FacepunchSockets.Addressing` (`SteamId`, `IpAddress`, `FakeIp`) |
| `_remoteSteamId` | `0` (join own server) | `FacepunchSockets.RemoteSteamId`, a SteamID64 (`76561198012345678`) |
| `_remoteAddress` | empty (join own server) | `FacepunchSockets.RemoteAddress`: `"ip"`, `"ip:port"`, `"[ipv6]:port"` or `localhost` (the IPv4 loopback); without a port, `_port` is used; host names are not looked up; a fake IP is always IPv4 |
| `_port` | `27015` | `FacepunchSockets.SetPort`, so both `VirtualPort` (`SteamId`) and `Configuration.ServerPort` (the UDP port an `IpAddress` server listens on); server and clients must agree; `FakeIp` ignores it |
| `_bindAddress` | empty (every interface) | `Transport.TrySetBindAddress`, the local IPv4 or IPv6 address (or `localhost`) an `IpAddress` server listens on; scoped link-local addresses are refused |
| `_connectingTimeoutSeconds` | `10` | `Configuration.ConnectingTimeoutSeconds`, enforced by Steam |
| `_idleTimeoutSeconds` | `15` | `Configuration.ConnectedTimeoutSeconds`, enforced by Steam |
| `_maximumConnections` | `250` (at least 1) | `Transport.SetMaximumConnections`; a full server refuses at accept, and a host's own client takes one place. The engine's `0` (any number) is reachable only from code |
| `_maximumClientPacketBytes` | `8388608` (8 MiB) | `FacepunchSockets.MaximumClientPacketBytes`; a client whose packet (a split reliable one included) would pass it is disconnected; `0` (`UnsetMaximumClientPacketBytes`) sets no limit. Never applied to what a client receives |
| `_perConnectionReceiveEnabled` | `false` | `FacepunchSockets.PerConnectionReceiveEnabled`; the server receives each client through its own `ConnectionManager.Receive` instead of `SocketManager.Receive`, which allocates 232 bytes per message under IL2CPP. Recommended for IL2CPP servers. Read at the next server start |
| `_minimumSendRateKilobytesPerSecond` | `256` (KB/s) | `FacepunchSockets.MinimumSendRateKilobytesPerSecond`; a `SteamId` server sends each client at this rate, so it sets how fast large messages reach clients there |
| `_maximumSendRateKilobytesPerSecond` | `4096` (KB/s) | `FacepunchSockets.MaximumSendRateKilobytesPerSecond` (Steam's default is 256 KB/s) |
| `_sendBufferBytes` | `2097152` (2 MiB) | `FacepunchSockets.SendBufferBytes`; reliable messages past it wait in the transport, and only one piece larger than it is refused and closes the link. Keep it at 512 KB or more |
| `_ticketAuthenticationEnabled` | `false` | Installs a `SteamTicketAuthenticator`; server and clients both need it on |
| `_shareSteamIdsEnabled` | `false` | `FacepunchSockets.ShareSteamIdsEnabled`; the server tells every client each other client's SteamID. Only the server's value counts |

## FacepunchSockets (engine)

Engine-only members: `ConnectingClientValidator` (`bool (ulong steamId)`, `null` admits anyone while there is room), `ConnectTimeoutMilliseconds` (a client-side connect deadline held by the transport, `UnsetConnectTimeoutMilliseconds` `0` leaves it to Steam's connecting timeout; `Configuration.ConnectingTimeoutSeconds` bounds the same connect through Steam's process-wide timeout, and the shorter applies), `SendFailed` (`(NetworkRole, Connection, Channel, Result)`, raised for each refusal the refused counts record; `NoConnection` is neither), `SteamIdChanged`, `HostedSteamId` (read only, this peer's listening server's SteamID, `0` otherwise), `HostedFakeAddress` (read only, `null` until Steam grants a `FakeIp` server its address, and again once the server stops), `TryGetSteamConnectionStatus`, `TryGetSteamId`, `TryGetConnection`, `ServerReceiveMicroseconds`, `FailedReliableSendCount`, `FailedUnreliableSendCount`, `LargestReliablePacketBytes`, `LargestUnreliablePacketBytes`, `UnsetSteamId` (`0`), `UnsetSendSetting` (`0`). `DatagramOverheadBytes` is `1`: Facepunch's receive callbacks report neither flags nor lane, so each message carries its channel in a header byte. Reliable messages past 512 KB are split into pieces of 512 KB less the header and rejoined. `SetNetworkConditions` applies `LatencyMilliseconds` and `PacketLossChance` on the send side, through `SteamNetworkingUtils.FakeSendPacketLag` and `FakeSendPacketLoss`, and clears them when the transport shuts down; the other fields are ignored with a warning. `TryGetSteamConnectionStatus` takes a server's remote client, or a client's own or server Connection.

## FacepunchHostMigration component (Nucleus Pro)

| Field | Default | Notes |
|---|---|---|
| `_directoryAddress` | `newfarm.nucleus-networking.com` | `DirectoryAddress`; read when the transport is added |
| `_directoryPort` | `47778` | `DirectoryPort` |
| `_hostedAddress` | empty | `HostedAddress`; `IpAddress` only. Empty uses the Bind Address, else the machine's first IPv4. With the Port, at most 64 characters |

`FacepunchSessionHost`: `AdapterTag` (`SteamIdAdapterTag` `"facepunch-steam-id"`, or `IpAddressAdapterTag` `"facepunch-steam-ip"` for IP and fake IP), `HostedCredential`, `HostedAddress`, `IsHosting`, `IsJoined`, `StartHostingAsync`, `JoinAsync`, `StopHostingAsync`, `LeaveAsync`.

## Launch arguments

| Flag | Constant | Sets |
|---|---|---|
| `port` | `Transport.PortArgument` | `Configuration.ServerPort` and `VirtualPort` |
| `address` | `FacepunchSockets.AddressArgument` | `RemoteAddress` |
| `steamid` | `FacepunchSockets.SteamIdArgument` | `RemoteSteamId` |

Nothing calls `ApplyCommandLineArguments()` for you; see **nucleus-transports-and-connections**. Steam's own `+connect_lobby <id>` names a lobby, not a host, so the game reads it (as the Lobbies sample's `LobbiesPanel` does).
