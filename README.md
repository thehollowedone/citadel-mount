# Citadel Mount

Play Deadlock's Hideout and Midtown in s&box. The mount reads Deadlock's maps, models, animations, materials and effects from your Steam installation, plus every sound event the VPKs hold and the sounds they name, and rebuilds them as s&box resources when it loads. On top of that content it runs a game: heroes you control, souls, an item shop with stat effects, trooper waves on the lanes, neutral camps, a midboss, and practice rounds. Your Sandbox tools, props and vehicles work alongside all of it.

## The official Deadlock mount

s&box also ships its own Deadlock mount ([Facepunch's sbox-mounts](https://github.com/Facepunch/sbox-mounts), ident `deadlock`), which mounts the game's content for use in Sandbox.

Citadel Mount registers separately as **Citadel Mount** (ident `citadel`) and reads your Deadlock installation itself. Both mounts can be enabled at the same time; s&box keeps them apart by ident.

## Install on Windows

Install Deadlock and s&box through Steam, then install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). Close s&box. In your Steam library, right-click s&box and select **Manage → Browse local files**. Keep that folder open.

### 1. Build the mount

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

If you are changing the code, run `.\Build\gate.cmd` instead of the build on its own. It type-checks every file the package compiles, then builds the package, prints `check: 0 errors` and `package: built`, and exits non-zero at whichever stage breaks. The check reads no shader artifacts, so it runs on a checkout that has never seen a ShaderCompiler.

The script builds the mount with .NET and runs no shader compiler: the compiled shaders are committed in `Build\ShadersCompiled` and staged into `Build\obj\mount-shaders`, so a build compiles the C# and nothing else. General surfaces draw through the mount's own pbr and hero shaders, each split by how its surface is drawn — pbr into an opaque and a see-through half, hero into four (opaque, cut out, see-through, and see-through with depth) — and the specialised looks, environment, parallax, overlay, glass, cosmic veil, smoke, particle, bloom and post-process, have their own ports. The official Deadlock mount is not needed for any surface. The script also compiles the map thumbnails: the PNGs in `Build\MountPackage\thumbs` become the compiled textures the map picker shows, named by a hash of each map's path. Wait for the `Built` message before copying any files.

### 2. Copy the mount into s&box

Open `Build\mount` in the repository. Copy the entire `citadel` folder into the `mounts` folder next to `sbox.exe`. Create `mounts` if it's missing. When updating, move the old folder outside `mounts` first.

Check that the DLL, shaders and map picker thumbnails are in these locations relative to `sbox.exe`.

```text
mounts\citadel\package.local.deadlockmount.dll
mounts\citadel\Assets\shaders\
mounts\citadel\Mounts\citadel\thumbs\
```

### 3. Enable Citadel Mount

Launch s&box and open [Mounted Games](https://sbox.game/news/update-26-06-17) on the main menu. Enable **Citadel Mount**, then open the Sandbox map picker. Every playable map in Deadlock's `game/citadel/maps` is listed: **Hideout**, **Midtown**, **Sandbox Mode** and **Basics Tutorial** carry the game's names, the rest their file names. Citadel Mount finds your Deadlock installation through Steam.

## Hideout

Practice claiming and denying souls and spar with the two training bots. Build up a juggling streak and it shatters when the ball hits the floor.

Equip any item for free. The shop shows the total value of your equipped items. Upgrades replace their components, even when all 12 slots are full. Selling frees a slot without changing your soul balance.

Items marked **Stat bonuses** apply only the listed bonuses the mount supports. **Equip for item value** counts toward the total without changing your stats.

## Midtown

Start with 600 souls in free play or at the beginning of each practice round. The host can hold **Use + Reload** for two seconds to start or end a round.

Starting a round plays a short introduction: your side's patron, then the opening troopers mustering at the bases before they split onto the lanes. Push lanes with the troopers, clear camps and fight the midboss. Reinforcements follow the game's cadence: the first wave 16 seconds in, then every 30 seconds. From twenty minutes the gap is 25, and from thirty-five it is 20. Trooper health stays where the unit data puts it and only the medic's damage grows with the clock; a team that loses a shrine fields larger, tougher, harder-hitting troopers. The game ships its per-lane trooper cap disabled, so a lane holds as many troopers as its waves deliver. Midtown's HUD adds a minimap in the bottom-right corner: the game's own overview image with live dots for troopers and heroes.

You can buy items with effects your character supports. Upgrades deduct a component you own from their price and reuse its slot. The shop keeps the game's three rows: each enemy walker your team kills opens one more purchase in the row you buy from, up to six, and the first extra slot is open from the whistle.

Sell before leaving the shop to get back the souls you just spent. After you leave, items sell for half price. If you upgrade an older item and sell it immediately, you get back the upgrade cost plus the older item's resale value.

A death offers a replay. Press **R** on the death screen and the last twelve seconds of your own view play back through the camera, then two seconds on the death view. It replays your eye point and eye angles sampled while you were alive, not a recording of the fight: the mount has no demo recorder, so nobody else's body appears in it.

Crates and other breakables pay what their own entry rolls when they break: a small or a big soul pickup, a turkey's regeneration, or, from an item container, one permanent stat card dealt from the band the match minute has reached, which never repeats a card until the deck runs out. A roll that comes up empty plays the prop's own failure cue.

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

Item actives fire while you possess a hero on **Z X C V**, the game's own item keys.

## Movement and abilities

Sandbox players keep their usual controls and can ride ropes and transit lines. With **Deadlock Hero** in the editor you also get Deadlock movement: **WASD** to move, **Space** to jump, **Shift** to dash, **Ctrl** to crouch, **Q** for melee, plus wall jumps, mantles and stamina.

Keys **1–4** cast the hero's own signature abilities, with the game's numbers, particles and stuns or slows. Every one of the 176 signature slots on the 44 released heroes is implemented: 167 start their cast and the other nine are the game's own passives, each with its proc. **Alt+1–4** trains a slot, or buys its next rank once trained, on the points the level curve pays. The ability row above the bottom edge draws the game's own art for each cast, with its cooldown and charges, its rank's frame and a pip per rank; a slot a resource pool pays for draws that pool's bar under the row instead of a charge count.

## Possessing a hero

Walk up to a **Deadlock Hero** pawn and press **Use** to possess it; hold **Use** to eject. While you possess a hero, its keys are Deadlock's own: **1–4** cast the signature abilities above, **Alt+1–4** train the key's ability or buy its next rank, **Z X C V** fire the item actives the hero owns, **mouse 1** fires, **mouse 2** aims down sights, **R** reloads, **Q** is melee (hold it for heavy), **F** parries and throws a carried urn, **Shift** dashes, **Ctrl** crouches and slides, **Space** jumps and mantles. The sandbox's binds on those same keys — the 1–4 weapon and tool hotbar, the spawn menu on Q, the tool menu on mouse 3, noclip on V — are switched off for as long as the hero has the keys. Possessing a hero is Deadlock mode, and there is no other: eject to get your pawn's weapons, tools and spawn menu back.

The mount reads a `citadel_bind_*` console variable per verb: `jump`, `dash`, `duck`, `attack`, `primary`, `melee`, `parry`, `reload`, `use`, `zoom`, `ability1`–`ability4`, `item1`–`item4`, `upgrade1`–`upgrade4` and `eject`. The ping wheel keeps the tool-menu button for itself and has no convar. A value is an input action name (whatever the game's rebind settings map it to) or keys joined by `+`, such as `mouse4`. Empty falls back to the game's own key — Deadlock's defaults, from its `cfg/citadel_keys.lst` — so a verb only needs setting where you want it elsewhere, for example `citadel_bind_item1 mouse4`.

## Known issues

`docs/known-issues.md` records the game-data questions the mount has settled, with the evidence behind each, so a
settled answer is not re-litigated.

Coverage is complete for the released roster: all 176 signature slots across the 44 released heroes are
implemented — 167 casts and nine passives (Afterburn, Beefy, Stacking Damage, Crackshot, Snake Dash, Love Bites,
Hunger, Revive, Fear), each with the proc its own data describes. `GetHeroes` lists every `hero_*` entry that is
not marked `_not_pickable` and whose model and animation graph the install ships
([DeadlockMount.Heroes.cs:81](Editor/DeadlockMount/DeadlockMount.Heroes.cs:81)), which is the 44 released and
pre-release heroes. The VData holds 68 `hero_*` entries: those 44, 22 unreleased heroes, the practice dummy
(`hero_targetdummy`) and the `hero_base` template.

The shop applies each item's stat keys and reads the item's own ability entry for the rest. An active runs when
its effect is a barrier, a heal, a blast, an area, a root, a resist, a targeted status, a chain, a reflect, a
control immunity, a cooldown reset, split shots, flight, invisibility, a timed buff, a refresh, a toggle or a gold
payout, each with the numbers its own entry carries. What stays partial is the targeting, not the shapes: an
active that imbues a named ability has no imbue target here, so its cooldown reset lands on every signature slot,
and an active whose entry names none of those shapes does nothing and keeps its cooldown. Conditional passives
gate on health thresholds, the low-health burst and the no-damage regen window; on-hit procs fire from the rifle
and from the melee strike.

Rendering differs from the game and the gap is not measured: lighting reads flatter than the game's baked
lightmaps, and whether the toon path matches needs a capture. Bloom written into s&box's bloom layer is
composited by the Deadlock Post Processing component, not by s&box's stock post-processing. Animations and
particles can differ from Deadlock.

AI and map rules still differ from Deadlock here: the urn's spawn clock (its net-worth gate is in), the post-laning
bounty rules, the comeback gold's redirect route (the whole share is paid rather than split between the player and
tick gold), the shrine's 450-unit player invulnerability radius, the camps' strafe angle and squad priority, and
the absent lobby behind the match start.

Loading a large map holds its decoded content in memory: the loader frees each cell's meshes as its model is
built and logs the load memory in MiB at each stage, but no measurement of the ceiling on this machine is
recorded. Deadlock updates sometimes change file formats. Multiplayer is untested between separate machines.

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
