# Citadel Mount

Citadel Mount lets you explore Hideout and Midtown in s&box with your own Sandbox tools, props and vehicles. It reads resources from your local Steam installation of Deadlock at runtime. You can wander the maps in free play or start a local practice round in Midtown.

This is [thehollowedone’s fork](https://github.com/thehollowedone/citadel-mount) of [cmg-divined’s Deadlock mount](https://github.com/cmg-divined/deadlock-sbox-mount). The fork adds practice encounters, lane progression, a shop, traversal and local engine tests.

## Build and install on Windows

You need Deadlock and s&box installed through Steam, the s&box shader compiler and the .NET 11 SDK. Close s&box before replacing the mount.

1. Clone this fork and open PowerShell in the checkout.
2. Run `.\Build\build-mount.cmd`. The script uses `FACEPUNCH_ENGINE` or the default Steam library. For a custom library, run `.\Build\build-mount.cmd "D:\SteamLibrary\steamapps\common\sbox"`.
3. Back up any previous `sbox\mounts\deadlock` folder outside `mounts`. Copy the entire `Build\mount\deadlock` folder into `sbox\mounts`. Check that `sbox\mounts\deadlock\package.local.deadlockmount.dll` exists.
4. Launch s&box and enable the Deadlock mount. Look for `dl_hideout` or `dl_midtown` in the map browser.

For editor development, move the installed copy out of `mounts` before opening `deadlockmount.sbproj`. Both copies register the same mount name. In a scene, add a **Deadlock Map** component and select the map to load.

## What you can do

| Area | Support in this fork |
| --- | --- |
| Hideout | Practice against trainees, try soul claims and denies, visit the shopkeeper, play basketball and explore seasonal interactions. |
| Midtown | Fight camp creatures, push lanes with troopers, damage objectives and contest the midboss. A practice round tracks waves, time and the winning side. |
| Economy | Start with 800 souls in Midtown free play and each new round. Hideout has its own balance. Browse item tiers, prices and upgrades. Only items with implemented effects for your current character can be purchased. |
| Movement | Use ropes and transit lines. The editor’s Deadlock Hero component also supports dashes, sliding, mantling and wall jumps. |
| Rendering | Load map geometry, collision, materials, lighting, model variants, animation graphs, sound and particle effects from installed resources. |

### Controls

- **Use + Reload** held for two seconds starts or ends a Midtown practice round on the host.
- **Use** talks to a nearby shopkeeper. **B** toggles the catalog at the counter. **Tab** changes categories, arrow keys browse, click or **Enter** selects, and **Esc** closes.
- **WASD**, **Space**, **Shift**, **Ctrl** and **Q** control movement, jump, dash, crouch and melee on the mounted hero controller. Sandbox players keep their own controls.

## Limits

Practice state stays in the local session. There is no Deadlock account progression or matchmaking. Hero abilities, item effects, AI and map rules have partial coverage. Expect differences in animation, particles, sound and lighting. Large maps can use considerable memory while loading. Local scene tests do not establish multiplayer or saved-game compatibility. Game updates can change resource formats and break the mount.

## Run focused checks

Install your build, close s&box and run the following from the checkout with Python 3. The runner starts a temporary Sandbox session through `sbox-cli`. It writes results, logs and captures under `Build/Tests` where Git ignores them.

```powershell
python Build/Tests/run.py health-hud store-check rewards-check lane-check io-check pit-check match-check portal-check
```

## Attribution and content

Keep game files in your own installation. Do not commit or distribute extracted assets, game archives, compiled game resources or captures with this project. When reporting a bug, include the map, steps and build versions. Remove personal paths and account details from logs.

This is an unofficial, noncommercial fan project. Valve and Facepunch do not sponsor or endorse it. Deadlock and Source belong to Valve. s&box belongs to Facepunch. The fork grants no rights to game content.

- [cmg-divined and contributors](https://github.com/cmg-divined/deadlock-sbox-mount) built the original mount.
- [ValveResourceFormat](https://github.com/ValveResourceFormat/ValveResourceFormat) (MIT). The file format readers follow its work, and the particle simulation and animation graph runtime in `Code/Deadlock/Particles` and `Code/Deadlock/Animation` are ported from it, with its licence kept next to them. The original mount also used its shader work as a reference.
- [Esoterica](https://github.com/BobbyAnguelov/Esoterica) by Bobby Anguelov (MIT), which the animation graph runtime comes from.
- [meshoptimizer](https://github.com/zeux/meshoptimizer) by Arseny Kapoulkine (MIT), for the vertex and index decoding, ported via ValveResourceFormat.
- [LZ4](https://github.com/lz4/lz4) and [Zstandard](https://github.com/facebook/zstd), whose compression formats the decoders are written from.
