# Citadel Mount

Play Deadlock's Hideout and Midtown in s&box. The mount reads Deadlock's maps, models, animations, materials, sounds and effects from your Steam installation and rebuilds them as s&box resources when it loads. On top of that content it runs a game: heroes you control, souls, an item shop with stat effects, trooper waves on the lanes, neutral camps, a midboss, and practice rounds. Your Sandbox tools, props and vehicles work alongside all of it.

## The official Deadlock mount

s&box also ships its own Deadlock mount ([Facepunch's sbox-mounts](https://github.com/Facepunch/sbox-mounts), ident `deadlock`). It converts Deadlock's maps, models, animations, sounds and materials for browsing and placing in Sandbox. It has no heroes, NPCs, weapons or rounds.

Citadel Mount registers separately as **Citadel Mount** (ident `citadel`) and reads your Deadlock installation itself. Both mounts can be enabled at the same time; s&box keeps them apart by ident.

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

The script builds the mount with .NET. It runs no shader compiler: the package ships nine compiled shaders staged in `Build\obj\mount-shaders`, and every general surface uses the shaders s&box itself ships, so a build takes seconds and never loads the machine. Wait for the `Built` message before copying any files.

### 2. Copy the mount into s&box

Open `Build\mount` in the repository. Copy the entire `citadel` folder into the `mounts` folder next to `sbox.exe`. Create `mounts` if it's missing. When updating, move the old folder outside `mounts` first.

Check that the DLL and shaders are in these locations relative to `sbox.exe`.

```text
mounts\citadel\package.local.deadlockmount.dll
mounts\citadel\Assets\shaders\
```

### 3. Enable Citadel Mount

Launch s&box and open [Mounted Games](https://sbox.game/news/update-26-06-17) on the main menu. Enable **Citadel Mount**, then open the Sandbox map picker and search for `dl_hideout` or `dl_midtown`. Citadel Mount finds your Deadlock installation through Steam.

## Hideout

Practice claiming and denying souls and spar with the two training bots. Build up a juggling streak and it shatters when the ball hits the floor.

Equip any item for free. The shop shows the total value of your equipped items. Upgrades replace their components, even when all 12 slots are full. Selling frees a slot without changing your soul balance.

Items marked **Stat bonuses** apply only the listed bonuses the mount supports. **Equip for item value** counts toward the total without changing your stats.

## Midtown

Start with 800 souls in free play or at the beginning of each practice round. The host can hold **Use + Reload** for two seconds to start or end a round.

Starting a round plays a short introduction: each side's patron, then the opening troopers mustering at the bases before they split onto the lanes. Push lanes with the troopers, clear camps and fight the midboss. Reinforcements arrive every 30 seconds, and troopers get tougher as a round runs. Each spawn point supports up to three living troopers at a time. Midtown's HUD adds a minimap in the bottom-right corner: the game's own overview image with live dots for troopers and heroes.

You can buy items with effects your character supports. Upgrades deduct a component you own from their price and reuse its slot.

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

Item actives fire while you possess a hero, on the `citadel_bind_item1`–`item4` binds — see Possessing a hero to set them.

## Movement and abilities

Sandbox players keep their usual controls and can ride ropes and transit lines. With **Deadlock Hero** in the editor you also get Deadlock movement: **WASD** to move, **Space** to jump, **Shift** to dash, **Ctrl** to crouch, **Q** for melee, plus wall jumps, mantles and stamina.

Keys **1–4** cast signature abilities where implemented: Abrams' Sinner's Sacrifice, Charge and Seismic Impact, and Kelvin's Ice Grenade and Ice Path use the game's own numbers, particles and stuns or slows. Heroes without implemented abilities do nothing on those keys yet. The ability row above the bottom edge draws the game's own art for each cast, with its cooldown and charges.

## Possessing a hero

Walk up to a **Deadlock Hero** pawn and press **Use** to possess it; hold **Use** to eject. Possessed heroes keep the Deadlock movement and abilities above, and item actives the hero owns fire from the possession binds below — they have no key until you set one, since the host games have no item-active action.

The mount reads a `citadel_bind_*` console variable per verb: `jump`, `dash`, `duck`, `attack`, `primary`, `melee`, `reload`, `use`, `zoom`, `ability1`–`ability4`, `item1`–`item4` and `eject`. A value is an input action name (whatever the game's rebind settings map it to) or keys joined by `+`, such as `mouse4`. Empty falls back to the host game's own action, so set one per verb, for example `citadel_bind_item1 z` to put the first item active on Z.

## Known issues

Twenty-one ability casts exist across nine heroes; the rest of the roster needs systems the mount doesn't reach yet (tethers, summons, transformations) or hold-to-charge input. The shop applies its stat keys, runs seven active items, eight conditional passives and eight on-hit procs; item effects that need hero cooperation (teleports, silences) are not implemented. General surfaces create against the official s&box Deadlock mount's compiled shaders, falling back to s&box's stock shaders when that mount isn't installed; lighting still reads flatter than the game's baked lightmaps, the toon shading on heroes is off, and the mount's bloom layer doesn't reach the native path. The specialised shaders (glass, cosmic veil, smoke) are ported. AI and map rules are incomplete. Animations and particles can differ from Deadlock. Large maps use a lot of memory while loading. Deadlock updates sometimes change file formats. Multiplayer is untested between separate machines.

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
