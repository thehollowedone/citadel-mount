# Citadel Mount

Play Deadlock's Hideout and Midtown in s&box with your Sandbox tools, props and vehicles. The mount reads maps, models, animations, materials, sounds and effects from your local copy of Deadlock.

## Installation

You need both games installed through Steam on Windows. Close s&box and open **Manage → Browse local files** on its Steam page. If you're updating, move the old `mounts/deadlock` folder outside `mounts` first.

- If you have a **packaged ZIP**, extract it and drag its `mounts` folder next to `sbox.exe`. Merge the folders if Windows asks. The shaders are already compiled.
- If you downloaded the **source from GitHub**, [build the mount](#building-from-source) and copy `Build/mount/deadlock` into the s&box `mounts` folder.

You should now have `mounts/deadlock/package.local.deadlockmount.dll` under your s&box folder. Launch s&box, enable the Deadlock mount and search for `dl_hideout` or `dl_midtown` in the map browser.

## Hideout

Practice claiming and denying souls, spar with the two training bots or shoot hoops. The juggling ball is separate from the basketball. Build up a streak and it shatters when it hits the floor.

You can try any shop item for free. The shop shows the total value of your 12 inventory slots. Selling an item frees its slot and leaves your soul balance alone. Some items only have a preview.

## Midtown

Start with 800 souls in free play or at the beginning of each practice round. The host can hold **Use + Reload** for two seconds to start or end a round.

Push lanes with the troopers, clear camps and fight the midboss. The round tracks the clock, waves and winner. You can only buy items with effects your character supports.

## Shop controls

| Key | Action |
| --- | --- |
| Use | Talk to the shopkeeper |
| B | Open or close the catalog at the counter |
| Tab | Switch categories |
| Arrow keys | Browse items |
| Click or Enter | Select an item |
| Click a filled slot or press Enter on an equipped card | Sell in Hideout |
| Esc | Close the shop |

## Movement

Sandbox players keep their usual controls and can ride ropes and transit lines. With **Deadlock Hero** in the editor, you can also slide, mantle ledges and jump off walls. Use **WASD** to move, **Space** to jump, **Shift** to dash, **Ctrl** to crouch and **Q** for melee.

## Known issues

Hero abilities, item effects, AI and map rules are incomplete. Animations, particles, sound and lighting can differ from Deadlock. Large maps can use a lot of memory while loading. Deadlock updates sometimes change file formats. Multiplayer and saved games are unverified.

## Building from source

Install the .NET 11 SDK and the s&box shader compiler. Run this command in PowerShell from the repository folder.

```powershell
.\Build\build-mount.cmd
```

The script checks `FACEPUNCH_ENGINE` and falls back to Steam's default library. For a different library, pass the s&box folder directly.

```powershell
.\Build\build-mount.cmd "D:\SteamLibrary\steamapps\common\sbox"
```

The build script writes the mount to `Build/mount/deadlock`. To create a versioned ZIP in `Build/mount`, run `.\Build\package-mount.ps1`.

### Editor

Move the installed copy outside `mounts` before opening `deadlockmount.sbproj`. Both copies register the same name. Add a **Deadlock Map** component to your scene and choose a map.

### Tests

With the build installed and s&box closed, run the smoke tests from the repository folder with Python 3.

```powershell
python Build/Tests/run.py --smoke
```

The tests start a temporary Sandbox session through `sbox-cli`. Logs, results and screenshots stay in `Build/Tests` and Git ignores them.

For bug reports, include the map, build versions and steps to reproduce the problem. Remove personal paths and account details from logs.

## Credits

[thehollowedone's fork](https://github.com/thehollowedone/citadel-mount) builds on [cmg-divined's original mount](https://github.com/cmg-divined/deadlock-sbox-mount) and its contributors' work.

- [ValveResourceFormat](https://github.com/ValveResourceFormat/ValveResourceFormat) (MIT). The file format readers follow its work, and the particle simulation and animation graph runtime in `Code/Deadlock/Particles` and `Code/Deadlock/Animation` are ported from it, with its licence kept next to them. The original mount also used its shader work as a reference.
- [Esoterica](https://github.com/BobbyAnguelov/Esoterica) by Bobby Anguelov (MIT), the basis for the animation graph runtime.
- [meshoptimizer](https://github.com/zeux/meshoptimizer) by Arseny Kapoulkine (MIT), for the vertex and index decoding, ported via ValveResourceFormat.
- [LZ4](https://github.com/lz4/lz4) and [Zstandard](https://github.com/facebook/zstd), the compression formats the mount decodes.

This unofficial, noncommercial project has no affiliation with Valve or Facepunch. Valve owns Deadlock and Source, and Facepunch owns s&box. The mount grants no rights to game content. Keep extracted assets, game archives, compiled game resources and captures out of the repository and packages.
