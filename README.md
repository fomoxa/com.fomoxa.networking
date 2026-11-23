# Fomoxa for Unity

`com.fomoxa.networking` is a server-authoritative networking package for Unity, built on the Fomoxa protocol and its C# runtime, Fomoxa.Net. You declare network messages as plain C# classes and the package generates their codecs. Components such as `NetworkManager`, `NetworkObject` and `NetworkBehaviour` handle connections, spawning, RPCs, state, transforms and client-side prediction.

| | |
|---|---|
| Version | 0.3.5 |
| Unity | 6000.5 or later |
| Code generation | Windows x64, Linux x64 and macOS Editors |
| License | Apache-2.0 |

## Features

- UDP, TCP and WebSocket transports, and one server listening on several of them at once.
- Encrypted UDP with connect grants, the same encrypted datagrams over WebSocket for WebGL, and client TLS on TCP and WebSocket.
- Authentication before a peer starts, kicks with a reason, and transfers of a client to another server.
- Host mode over an in-process connection.
- Network objects from prefabs or placed in scenes, with ownership and per-client visibility.
- RPCs from client to server and from server to clients, declared with attributes.
- Per-behaviour state with delta encoding, synchronized lists, dictionaries and sets, `NetworkTransform` with interpolation and teleport, `NetworkAnimator`.
- Network scenes, loaded for every client or for chosen clients.
- Client-side prediction with reconciliation and replay, including rollback of Unity 3D and 2D physics.
- Physics with forces and torques, continuous collision, rays, shape casts, overlaps, contact points and several bodies per network object.
- WebGL clients through the browser's WebSocket.
- Debug tools: traffic counters by message, an on-screen statistics display, a simulator for latency and packet loss, and reports of how far prediction corrections move objects.
- A choice to keep a client connected after its message made a server handler throw, and a warning in Development builds when a state change is not sent because `SetStateDirty()` was not called.

## Installation

In Unity, open Window > Package Manager, click +, choose Install package from git URL and enter:

```
https://github.com/fomoxa/com.fomoxa.networking.git
```

To work from a local copy, choose Install package from disk and select `package.json`.

Then create the settings asset with Assets > Create > Fomoxa > Settings and set its Models Folder and Generated Folder. The package generates code after every script compilation, or when you choose Tools > Fomoxa > Generate.

## A first look

A model:

```csharp
using Fomoxa;
using Fomoxa.Networking;

[Network]
[Codec("net")]
[NetworkChannel("net", Channel.ReliableOrdered)]
public class PlayerStats
{
    [Network("u32")]
    [Codec("net")]
    public uint Jumps { get; set; }
}
```

A behaviour that replicates it and accepts an RPC from its owner:

```csharp
using Fomoxa.Networking;
using Fomoxa.Unity;
using Generated;
using UnityEngine;

public sealed partial class Player : NetworkBehaviour
{
    private readonly PlayerStats stats = new PlayerStats();

    protected override void OnRegisterState(NetworkState state)
    {
        state.Use(PlayerStatsNetAdapter.Instance, stats, previous => Debug.Log($"jumps: {stats.Jumps}"));
    }

    public void RequestJump() => SendServerRpc(nameof(Jump));

    [ServerRpc]
    private void Jump()
    {
        transform.position += Vector3.up;
        stats.Jumps++;
    }
}
```

Starting a server, a client or a host:

```csharp
manager.ServerManager.StartConnection(7777);
manager.ClientManager.StartConnection("127.0.0.1", 7777);
```

The [tutorial](https://github.com/fomoxa/unity-docs/blob/main/getting-started/tutorial/README.md) builds this into a complete game.

## Documentation

The documentation is in [fomoxa/unity-docs](https://github.com/fomoxa/unity-docs) and is published with GitBook through Git Sync; `gitbook-docs.yaml` in that repository describes the site.

- [Introduction](https://github.com/fomoxa/unity-docs/blob/main/getting-started/introduction.md)
- [Installation](https://github.com/fomoxa/unity-docs/blob/main/getting-started/installation.md)
- [Concepts](https://github.com/fomoxa/unity-docs/blob/main/concepts/architecture.md)
- [Example: Red Runner offline to online](https://github.com/fomoxa/unity-docs/blob/main/examples/redrunner/README.md)
- [API reference](https://github.com/fomoxa/unity-docs/blob/main/reference/api.md)
- [Troubleshooting](https://github.com/fomoxa/unity-docs/blob/main/getting-started/troubleshooting.md)

## Physics and console servers

`RigidbodyPhysics` runs prediction on Unity's PhysX and Box2D. Exact rollback, and the same physics on a server that runs without Unity, come from the Rapier backend in the separate package [`com.fomoxa.networking.rapier`](https://github.com/fomoxa/networking-rapier), which also simulates Unity's joint components, a character controller and the 2D effectors.

The console backend for a server without Unity ships as source in `Standalone~`, a folder Unity ignores. A console project compiles it together with the Core.

## Not included

The package has no lockstep mode, match recording, matchmaking or relay. Running many servers behind a directory and a gateway takes the separate [`com.fomoxa.rpc`](https://github.com/fomoxa/com.fomoxa.rpc) package and the [Fomoxa gateway](https://github.com/fomoxa/gateway).

## License

Apache-2.0. See [LICENSE.md](LICENSE.md).
