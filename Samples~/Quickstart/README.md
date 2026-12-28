# Quickstart

The game that the [tutorial](https://github.com/fomoxa/unity-docs/blob/main/getting-started/tutorial/README.md) builds. Each connected player is a capsule. Its owner walks it with the arrow keys or WASD and clicks **Jump**. The server moves the capsule and counts the jumps, and every client sees both. A `NetworkStatsDisplay` in the top-right corner shows the connection, the tick and the traffic.

| Folder | Contents |
|---|---|
| `Scripts` | `Player.cs` (state, input and an RPC) and `Launcher.cs` (the Server, Host, Client and Stop buttons) |
| `Prefabs` | `Player.prefab`: a capsule with `NetworkObject`, `NetworkTransform` and `Player`. `Player.mat`: its unlit material, which works in the Built-in Render Pipeline and in URP |
| `Scenes` | `Game.unity`: a `Network Manager` with a UDP transport, the launcher and the stats display |

## Before you import

- The project needs a `FomoxaSettings` asset. Create it with **Tools > Fomoxa > Setup**. The sample brings no settings and no generated code, and the package generates the code for `Player.cs` into your generated folder.
- Set **Active Input Handling** in **Project Settings > Player > Other Settings** to **Input Manager (Old)** or **Both**. `Player.cs` reads the keys with `Input.GetAxisRaw`.
- The sample uses the tutorial's classes and model names: `MyGame.Network.Player`, `MyGame.Network.Launcher`, `PlayerStats`, `PlayerInput` and `PlayerJump`. If the project already contains the tutorial's `Player.cs` and `Launcher.cs`, delete them first. Otherwise Unity reports the classes twice and the package reports the models twice.

## Run it

1. Open `Scenes/Game.unity` and add it to the **Scene List** in **File > Build Profiles**.
2. In **Tools > Fomoxa > Setup**, click **Assign generated lists to the open scene**, then save the scene.
3. Enter Play Mode and click **Host**. Walk with the arrow keys and click **Jump**.

To see a second player, build a player, start it and click **Client** in it while the Editor runs the host. [Part 3 of the tutorial](https://github.com/fomoxa/unity-docs/blob/main/getting-started/tutorial/clients.md) walks through clients, a dedicated server and disconnecting.
