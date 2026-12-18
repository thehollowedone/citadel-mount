Deadlock Overhaul for s&box
===========================

This is the citadel-mount overhaul: it reads Deadlock's files from your Steam install and adds
the game on top - heroes, souls, an item shop, trooper lanes, camps and rounds. s&box also ships
a simpler official Deadlock mount; the two can stay enabled side by side.

Install: copy this folder into s&box's mounts folder as "citadel", so it reads
    sbox/mounts/citadel/package.local.deadlockmount.dll
    sbox/mounts/citadel/Assets/shaders/...
then start s&box (or the Sandbox game) and enable "Deadlock Overhaul" under Mounted Games.
Deadlock must be installed through Steam.

What's in it: the mount (models, materials, textures, maps, particle systems, animation graphs from Deadlock's
VPKs) and the components its maps and heroes use (Deadlock Map Lighting, Deadlock Particle Effect, Deadlock
Animator, Deadlock Entity...), plus the shaders its materials use.

Don't keep it installed while working on the deadlockmount project in the editor: both register the ident
"citadel", the installed one loads first and the project's (with your latest changes) is refused. Remove the
folder from sbox/mounts before opening the project.

In Hideout, use the winter presents and tap the practice ball with a melee hit to pop it up.
At a sacrifice machine, use melee hits and watch for the green bonus window after seven hits.
Soul balances last for the scene. These practice rewards have no connection to a Deadlock account.

Midtown camps start immediately by default. In the editor, enable Use Camp Start Times before
loading the Deadlock Map component to use the initial delays from the installed game.

Mounted surfaces respond to nearby Sandbox point lights, spotlights and stock flash effects.
The additional lights approximate falloff and do not cast shadows on mounted surfaces.

Rebuild with Build/build-mount.cmd. It compiles the shader sources with the installed s&box shader compiler.
