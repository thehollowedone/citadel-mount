# Citadel Mount

**Deadlock Overhaul** for s&box. Play Deadlock's Hideout and Midtown in s&box as a game, not a museum: controllable heroes, souls, an item shop, trooper lanes, camps, midboss and practice rounds, with your Sandbox tools, props and vehicles alongside. The mount reads maps, models, animations, materials, sounds and effects from your local copy of Deadlock and rebuilds them in s&box through its own pipeline.

## With the official mount

s&box ships its own Deadlock mount (in [Facepunch's sbox-mounts](https://github.com/Facepunch/sbox-mounts), ident `deadlock`). It converts Deadlock's maps, models, animations, sounds and materials so you can browse and place them in Sandbox. It has no game in it: no NPCs, no weapons, no heroes, no rounds.

This project is the overhaul. It registers as **Deadlock Overhaul** (ident `citadel`), reads the same Steam installation itself with its own deeper pipeline, and adds everything game-shaped on top of the content.

The two can stay enabled side by side. s&box tells mounts apart by ident, they claim different ones, and both appear in Mounted Games. The overhaul doesn't need the official mount; it reads your Deadlock installation directly.

## Install on Windows

Install Deadlock and s&box through Steam, then install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). Close s&box. In your Steam library, right-click s&box and select **Manage → Browse local files**. Keep that folder open.

### 1. Compile the mount and shaders

Open PowerShell in the folder where you want to keep the source. If you already have the repository, open PowerShell at its root and run just the last command.

```powershell
git clone https://github.com/thehollowedone/citadel-mount.git
cd citadel-mount
.\Build\build-mount.cmd
```

The script looks for s&box in `FACEPUNCH_ENGINE` or the default Steam library. If you installed it elsewhere, pass the folder containing `sbox.exe` to the build command.

```powershell
.\Build\build-mount.cmd "D:\SteamLibrary\steamapps\common\sbox"
```

The script runs the shader compiler that ships with s&box, then builds the mount with .NET. Wait for the `Built` message before copying any files.

### 2. Copy the mount into s&box

Open `Build\mount` in the repository. Copy the entire `deadlock` folder into the `mounts` folder next to `sbox.exe`, renaming the copy to `citadel`. Create `mounts` if it's missing. When updating, move the old folder outside `mounts` first.

Check that the DLL and shaders are in these locations relative to `sbox.exe`.

```text
mounts\citadel\package.local.deadlockmount.dll
mounts\citadel\Assets\shaders\
```

### 3. Enable Deadlock Overhaul

Launch s&box and open [Mounted Games](https://sbox.game/news/update-26-06-17) on the main menu. Enable **Deadlock Overhaul**, then open the Sandbox map picker and search for `dl_hideout` or `dl_midtown`. The mount finds your Deadlock installation through Steam.

## Upgrading from the old release

Releases before December 2026 installed as `mounts\deadlock` and registered a mount titled **Deadlock**. That ident now belongs to s&box's official Deadlock mount, so an old copy left in `mounts` collides with it and s&box drops one of the two. Delete the old `mounts\deadlock` folder while s&box is closed, install the current build as `mounts\citadel`, and enable **Deadlock Overhaul**. The old **Deadlock** entry in the mount settings is orphaned: whatever you had set there now applies to the official mount.

## Hideout

Practice claiming and denying souls, spar with the two training bots or shoot hoops. The juggling ball is separate from the basketball. Build up a streak and it shatters when it hits the floor.

Equip any item for free. The shop shows the total value of your equipped items. Upgrades replace their components, even when all 12 slots are full. Selling frees a slot without changing your soul balance.

Items marked **Stat bonuses** apply only the listed bonuses the mount supports. **Equip for item value** counts toward the total without changing your stats.

## Midtown

Start with 800 souls in free play or at the beginning of each practice round. The host can hold **Use + Reload** for two seconds to start or end a round.

Push lanes with the troopers, clear camps and fight the midboss. Reinforcements arrive every 30 seconds. Each spawn point supports up to three living troopers at a time.

You can buy items with effects your character supports. If you own a component, the shop deducts its price from the upgrade and reuses its slot.

Sell before leaving the shop to get back the souls you just spent. After you leave, items sell for half price. If you upgrade an older item and sell it immediately, you get back the upgrade cost plus the older item's resale value.

## Shop controls

| Key | Action |
| --- | --- |
| Use | Talk to the shopkeeper |
| B | Open or close the catalog at the counter |
| Tab | Switch categories |
| Arrow keys | Browse items |
| Click or Enter | Select an item |
| Click a filled slot or press Enter on an equipped card | Sell an item |
| Esc | Close the shop |

## Movement

Sandbox players keep their usual controls and can ride ropes and transit lines. With **Deadlock Hero** in the editor, you can also slide, mantle ledges and jump off walls. Use **WASD** to move, **Space** to jump, **Shift** to dash, **Ctrl** to crouch and **Q** for melee.

## Known issues

Hero abilities and most item effects are not implemented: the shop applies only the stat bonuses the mount supports. AI and map rules are incomplete. Animations, particles, sound and lighting can differ from Deadlock. Large maps can use a lot of memory while loading. Deadlock updates sometimes change file formats. Multiplayer is untested between separate machines.

## Development

### Editor

Move the installed copy outside `mounts` before opening `deadlockmount.sbproj`. Both copies register the same mount (ident `citadel`), the installed one loads first and the project's copy, with your latest changes, is refused. Add a **Deadlock Map** component to your scene and choose a map.

### Tests

With the build installed and s&box closed, run the smoke tests from the repository folder with Python 3.

```powershell
python Build/Tests/run.py --smoke
```

Run `python Build/Tests/run.py --integration` for the full suite. It also checks Hideout practice targets, the cat, the juggling ball, glass, shop audio, soundscapes, Midtown objectives, snow, tunnels and vents. The wave tests check reinforcements and let each team push unopposed against structures with reduced health. The editor closes between groups to release map resources.

The tests start a temporary Sandbox session through `sbox-cli`. Logs, results and screenshots stay in `Build/Tests` and Git ignores them.

For bug reports, include the map, build versions and steps to reproduce the problem. Remove personal paths and account details from logs.

## Credits

[thehollowedone's fork](https://github.com/thehollowedone/citadel-mount) builds on [cmg-divined's original mount](https://github.com/cmg-divined/deadlock-sbox-mount) and its contributors' work.

- [ValveResourceFormat](https://github.com/ValveResourceFormat/ValveResourceFormat) (MIT). The file format readers follow its work, and the particle simulation and animation graph runtime in `Code/Deadlock/Particles` and `Code/Deadlock/Animation` are ported from it, with its licence kept next to them. The original mount also used its shader work as a reference.
- [Esoterica](https://github.com/BobbyAnguelov/Esoterica) by Bobby Anguelov and Kirill Bazhenov, with contributions from Nikita Krupitskas ([MIT](Build/Esoterica-LICENSE.txt)), the basis for the animation graph runtime.
- [meshoptimizer](https://github.com/zeux/meshoptimizer) by Arseny Kapoulkine (MIT), for the vertex and index decoding, ported via ValveResourceFormat.
- [LZ4](https://github.com/lz4/lz4) and [Zstandard](https://github.com/facebook/zstd), the compression formats the mount decodes.

This unofficial, noncommercial project has no affiliation with Valve or Facepunch. Valve owns Deadlock and Source, and Facepunch owns s&box. The mount grants no rights to game content.
