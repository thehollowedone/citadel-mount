"""Check local Sandbox results against the installed December archive."""
from pathlib import Path
import json
import math
import shutil
import subprocess
import sys

base = Path(__file__).parent

def read(name):
    return json.loads((base / (name + "-data.json")).read_text(encoding="utf-8"))

spawn = read("spawn-test")
orbs = read("lane-souls")
assert all(orbs[k] for k in ("Passed","practice","isolated","burst","lateral","spectator","denied","flight","secured","missed","shared","restored","perspective"))
push = read("match-push")
march = read("match-march")
assert march["Passed"] and [r["Winner"] for r in march["rows"]] == [2,3]
assert all(r["exposed"] and r["ticks"] > 0 for r in march["rows"])
motion = read("patron-motion")
assert all(motion[k] for k in ("Passed","reset","off","outdoor","inert")) and motion["votes"] == 2
assert len(motion["rows"]) == 4 and all(r["motion"] > 0 and r["valid"] for r in motion["rows"])
assert sum(f["IsPlaying"] for b in motion["bases"] for f in b["effects"]) == 10
snow = read("snow-check")
assert snow["powder"] and snow["persisted"] and snow["carved"] and read("bridge-check")["Passed"]
print("Passed both unopposed marches, base animation and effects, terminal removal, snow clearing and bridge claims.")
assert push["Passed"] and push["cleared"] and push["refilled"]
assert len(push["health"]) == 3 and all(t["DamageTaken"] > 0 for t in push["health"])
match = read("match-check")
pit = read("pit-check")
assert pit["Passed"] and pit["claimed"] and not pit["errors"] and pit["drops"] == 3, pit
assert [r["payout"] for r in match["rows"]] == [1375,0]
veil = read("veil-check")
assert veil["Passed"] and veil["ordered"] and veil["restored"]
assert len(veil["faces"]) == 2 and all(face["changed"] > .01 for face in veil["faces"])
store = read("store-check")
assert store["Passed"] and {r["name"] for r in store["rows"]} == {"dl_hideout","dl_midtown"}
for r in store["rows"]:
    assert r["allowance"] and r["opening"] == (800 if r["name"] == "dl_midtown" else 0)
    assert r["inputPass"] and r["inputBlocked"] and r["inputRestored"]
    assert r["labels"] and r["icons"] and r["menu"] and min(r["wells"]) > 20
    assert next(i["Title"] for i in r["catalog"] if i["Key"] == "upgrade_clip_size") == "Extended Magazine"
    assert all(r[k] for k in ("purchased","isolated","restored","clean","noHeal","mounted","cleared","rejected"))
    assert len(r["catalog"]) == 4 and all(i["Price"] == 800 for i in r["catalog"])
    assert {i["Key"]: (i["Category"], i["ShowDescription"]) for i in r["catalog"]} == {
        "upgrade_health": ("Vitality", False),
        "upgrade_sprint_booster": ("Vitality", True),
        "upgrade_improved_stamina": ("Vitality", True),
        "upgrade_clip_size": ("Weapon", False),
    }
assert match["Passed"] and match["restored"] and [r["Winner"] for r in match["rows"]] == [2, 3]
assert all(r["count"] == 24 and r["patron"] == 24000 for r in match["rows"])
print("Passed lane rewards, wave replacement, three guardian approaches, both round outcomes and practice restoration.")
assert read("material-frame")["Passed"]
model_point = read("model-point")
assert all(model_point[k] for k in ("Passed","bound","moved","offset","attached","released"))
assert model_point["bodies"] == model_point["models"] == 1 and model_point["boxes"] == 6
assert len(model_point["errors"]) == 4 and all(0 <= e < .05 for e in model_point["errors"])
print("Passed model particle control point, animated hitbox attachment and release.")
inherit = read("inherit-check")
assert inherit["Passed"] and inherit["compact"] and inherit["detached"] and inherit["colors"] > 4
assert set(inherit["tags"]) == {"smoke","erode","ray","sparks","hot_flek"}
assert len(inherit["errors"]) == len(inherit["samples"]) == 5 and min(inherit["samples"]) > 0
assert all(0 <= x < .0001 for x in inherit["errors"])
print("Passed neutral death gradient, parent compaction and detachment.")
assert read("grid-check")["Passed"]
assert read("load-check")["Passed"]
assert all(read("load-check")[k] for k in ("solidCount","scaleCount","closed","readable","independent"))
cycles = read("load-check")["cycles"]
assert len(cycles) == 3 and all(len(c) == 5 and min(c) > 0 and c == cycles[0] for c in cycles)
print("Passed mount cache isolation and archive lock ordering.")
assert all(read("load-check")[k] for k in ("preserved","full","reclaimed")) and read("souls-check")["isolated"]
print("Passed loader ownership, immediate pickup capacity recovery and scene isolation.")
portal = read("portal-check")
assert portal["paid"] and portal["carried"], portal
assert portal["Passed"] and all(portal[k] for k in ("cancelled","busy","arrival","stable","restored","single","clean")), portal
assert portal["spawned"] and portal["down"] and portal["recovered"] and read("lane-check")["groups"] == 6
print("Passed training portal cancellation, two-way travel, knockout recovery, team spawns and cleanup.")
assert read("clock-check")["Passed"]
assert read("team-check")["Passed"]
assert read("companion-check")["Passed"]
loadout = read("loadout-check")
assert loadout["Passed"] and loadout["count"] == loadout["profiles"] > 0
midtown, = (r for r in read("interaction-parity")["results"] if r["name"] == "dl_midtown")
routes = midtown["journeys"]
sweeps = read("interaction-parity")["sweeps"]
assert [s["phase"] for s in sweeps] == ["start","end"] and all(s["count"] == 32 and s["maxError"] < .05 for s in sweeps)
assert midtown["teleport"] and midtown["Exits"] == len(routes) == 4
assert any(r["delay"] == 4 and r["held"] for r in routes)
assert len({route["target"] for route in routes}) == 4 and all(route["ok"] for route in routes)
assert all(r["chargingParticles"] > 0 and r["arrivalParticles"] > 0 and r["cleared"] and
           r["replayed"] and r["atExit"] and r["reused"] and r["released"] for r in routes)
assert spawn["Version"] == sys.argv[1]
selectors = read("selector-check")
assert selectors["Version"] == spawn["Version"] and selectors["Passed"]
assert {row["slug"] for row in selectors["Rows"] if row["ok"]} == {"bookmoth", "underhand", "lantern", "jungle_plant"}
if len(sys.argv) > 2:
    logs = [Path(path).read_text(encoding="utf-8-sig", errors="replace") for path in sys.argv[2:]]
    assert all(f"Deadlock mount {spawn['Version']}:" in session for session in logs), "Log and test build differ"
    log = "\n".join(logs)
    assert 'Couldn\'t find Input Action called "Melee"' not in log, "Mounted controller requested an unbound melee action"
    assert all(f"[ResourceLoader] {m}:" in log for m in ("dl_midtown", "dl_hideout")), "Missing map session"
    warnings = [line for line in log.splitlines() if "[AnimGraph]" in line and "Failed to select a valid option" in line]
    assert not warnings, warnings
    print("Both maps loaded without animation selector warnings in the supplied engine log.")
cabinet = read("io-check")
assert read("cooldown-check")["souls"] == 1
assert read("drill-check")["switched"] and read("vent-check")["retried"]
fish, = (row for row in read("burst-check")["rows"] if row["name"] == "fish")
assert fish["checkedSteps"] >= 8 * 58 and fish["maxError"] < .001
assert cabinet["bound"] and cabinet["won"] and cabinet["payout"] and cabinet["reopened"]
assert all(cabinet[k] for k in ("feedback", "window", "impact", "jackpot", "cleared"))
assert len(cabinet["sounds"]) == 19 and min(cabinet["sounds"]) > 0
assert [cabinet["balance"], *cabinet["shares"]] == [cabinet["Reward"] * step // 7 for step in range(1, 8)]
assert cabinet["total"] == cabinet["Reward"] * 3 // 2
zones = [row for row in read("regen-check")["rows"] if "bounds" in row]
assert sorted(row["name"] for row in zones) == ["dl_hideout", "dl_midtown", "dl_midtown"]
assert all(row["mountedRate"] and row["mountedDead"] for row in zones)
for test, key, field in (("player-fit", "rows", "level"), ("sound-parity", "rows", "name"), ("interaction-parity", "results", "name")):
    result = read(test)
    assert result["Ready"] and (test == "interaction-parity" or result["Passed"])
    assert {row[field] for row in result[key]} == {"dl_hideout", "dl_midtown"}
print("Checked graph selection, player height, sound layers and map triggers.")
for case in ("region-check", "neutral-check", "camp-timing", "flashlight-check", "souls-check", "health-check", "bridge-check", "zipline-check", "tunnel-check", "winter-check", "snow-check", "vent-check", "orient-check", "burst-check", "rewards-check", "cooldown-check", "regen-check", "headline-check", "objective-check", "drill-check", "medic-check", "lane-check", "rays-check", "spawn-encounter", "seat-check", "projection-check", "shop-check", "io-check", "ball-check", "surface-check", "smoke-check", "glass-check", "hotel-check", "wall-check",
             "grab-check", "storm-check", "court-check", "surface-diag", "lighting-check", "radius-check", "sound-start", "flame-curves"):
    sample = read(case)
    assert sample["Ready"] and sample["Passed"], (case, sample)
    print(case, "passed.")
entries = spawn["Entries"]
assert len(entries) == len({x["path"] for x in entries}) == 43
assert all(x["enabled"] and x["model"] and x["size"] != "0,0,0" for x in entries)
assert sorted(spawn["Picker"]) == ["Ember Lantern", "Oracle Pulse"]
print("Spawned 43 distinct menu entries and resolved both equipment picker items.")

actions = read("spawn-actions")["Results"]
assert len(actions) == 38 and all("error" not in x for x in actions)
props = [x for x in actions if "/breakables/" in x["path"]]
items = [x for x in actions if "/weapons/" in x["path"]]
npcs = [x for x in actions if "/npcs/" in x["path"]]
assert len(props) == 8 and all(x["broken"] and x["destroyed"] and x["pieces"] > 0 for x in props)
assert len(items) == 2 and all(x["held"] and x["pickup"] and x["active"] and x["after"] != x["before"] for x in items)
assert len(npcs) == 28 and all(x["active"] for x in npcs)
duel = read("spawn-encounter")["Timeline"]
assert any(t["ally"] and t["foe"] and t["ally"]["Health"] < 300 and t["foe"]["Health"] < 400 for t in duel)
assert any(t["ally"] is None or t["foe"] is None for t in duel)
print("Passed 28 NPC activation, two inventory, eight damage and opposing trooper checks.")

abilities = read("ability-test")
assert abilities["Ready"] and abilities["Version"] == spawn["Version"]
assert {x["name"] for x in abilities["Rows"]} == {"bellkeeper", "bellkeeper_rival", "stormweaver", "stormweaver_rival"}
for row in abilities["Rows"]:
    support = row["name"].startswith("bellkeeper")
    expected = (25, 53, 80, 53, 81, 10) if support else (300, 276, 288, 276, 252, 300)
    assert tuple(row[k] for k in ("blocked", "first", "second", "cooling", "later", "far")) == expected, row
print("Passed cover, range, priority, chaining and cooldown checks for both practice roles and factions.")

for case in ("radial-check", "bone-check", "candle-check", "fireplace-check", "particle-ramp", "street-glow", "opacity-mask", "train-check", "train-audio", "lifetime-check"):
    sample = read(case)
    assert sample.get("Passed"), (case, sample)
    print(case, "passed.")
beam = read("street-glow")
assert len(beam["coordinates"]) == 2 and beam["peak"] > .005 and beam["variation"] < 6 * beam["peak"]
assert all(len(uv) == 3 and all(abs(v - i / 2) < .001 for i, v in enumerate(uv)) for uv in beam["coordinates"])
assert read("train-audio")["handlesStillPlaying"] == 0
assert read("candle-check")["Tests"] == 8
wax = read("blob-check")
assert all(wax[k] for k in ("Ready", "valid", "uploaded", "hidden", "released"))
assert 0 < wax["peakVertices"] <= 4096 and 0 < wax["peakTriangles"] <= 8192
print("Wax mesh created, uploaded, hidden and released.")

bloom = read("bloom-check")
assert bloom["Ready"] and bloom["visible"]
off, low, high = bloom["samples"]
assert [x["strength"] for x in bloom["samples"]] == [0, .03, .5]
assert abs(low["core"] - off["core"]) < .02 and low["far"] < low["halo"] < high["halo"]
assert off["halo"] <= .01 and low["halo"] < .25 and low["far"] < .05
print("Bloom check passed at the core, halo and edge of the frame.")
fx = read("sandbox-fx")
assert fx["Passed"] and {r["name"] for r in fx["rows"]} == {"beam-end", "freeze"}
assert all(r["ok"] and r["high"] > r["low"] and r["peak"] > .15 for r in fx["rows"])
print("Sandbox beam-end and freeze prefabs both rendered with less halo at the new strength.")

defense = read("camp-defense")
assert defense["Version"] == spawn["Version"] and len(defense["Results"]) == 17
assert all(x["Key"] and x["hp"] in (142,354,1246) and x["close"] < 300 and x["far"] == x["close"] and x["changed"] and x["parameters"] > 0
           for x in defense["Results"])
print("Passed close-range response, disengagement and animated pose checks for all 17 camp creatures.")

for mode in ("vehicle-motion", "vehicle-driver"):
    results = read(mode)["Results"]
    assert len(results) == 6 and all(x["drove"] and x["released"] for x in results)
    if mode == "vehicle-motion":
        assert all(x["seatLinked"] and x["chase"] and x["suspension"] and abs(x["steer"]) > 0 for x in results[1:])
    print(mode, "passed for five cars and the stock control.")

respawn = read("respawn-probe")
assert [respawn[k] for k in ("before","immediately","early","restored","final")] == [1,0,0,1,1]
camp = read("camp-probe")
assert camp["mixed"] and camp["unloaded"] and camp["reward"], camp
assert all(read("objective-check")[key] for key in ("lighting","shields","capture","path"))
souls = read("souls-check")
assert souls["reserved"] and souls["released"] and (souls["first"], souls["second"]) == (26, 7)
rewards = read("rewards-check")["rows"]
assert [(r["text"], r["restored"]) for r in rewards if r.get("sign")] == [("1 present ready", True)]
assert {r["name"] for r in rewards if all(r.get(k) for k in
    ("wired", "visible", "rise", "pending", "queued", "immune", "traced", "blocked", "paid", "replay", "missed", "clean"))} == {"dl_hideout", "dl_midtown"}
assert {r["level"]: r["hiddenDrafts"] for r in read("seat-check")["results"]} == {"dl_hideout": 0, "dl_midtown": 2}
assert {r["name"] for r in rewards if r.get("unloaded")} == {"dl_hideout", "dl_midtown"}
assert [(r["filled"], r["crates"], r["retries"], r["live"]) for r in rewards if r.get("pressure")] == [(64, 2, 2, 63)]
print("Passed shrine lighting, pickup reservations, queued crate drops and map cleanup.")
ball = read("ball-check")
assert all(ball[k] for k in ("bounds", "persisted", "recovered", "continuous", "restored"))
assert read("grab-check")["persisted"] and read("grab-check")["travel"] > 30
print("Passed Hideout ball travel, landing, release and world boundary recovery.")
glass = read("glass-check")
assert glass["oblique"] and glass["edge"] - glass["plainEdge"] > .15
assert max(abs(glass[key] - glass["edge"]) for key in ("sideEdge", "resumedEdge")) < .05
assert glass["center"] > .8 * glass["plainCenter"] and max(glass["cyan"], glass["sideCyan"]) < 830
smoke = read("smoke-check")
assert smoke["cameras"] and smoke["excluded"] == smoke["filtered"] == 0
assert all(smoke[k] > 0 for k in ("normal", "secondary", "included", "remaining"))
print("Passed angled frost, secondary camera restart and smoke visibility filters.")
traversal = read("escort-check")
assert traversal["Passed"] and len(traversal["journeys"]) == 4
assert {(j["pin"], j["team"]) for j in traversal["journeys"]} == {(0,2), (0,3), (11,2), (11,3)}
assert all(j["reached"] and j["hits"] >= 2 and j["maxStep"] < 40 and j["drop"] < 35 for j in traversal["journeys"])
escorts = read("objective-check")["checks"]
assert len(escorts) == 2 and all(x["deployed"] and x["recovered"] and x["route"] >= 0 and x["movement"] > 1
    and x["heldBack"] and x["selective"] and x["retired"] for x in escorts)
assert read("lane-check")["bugs"] == 60 and read("lane-check")["overrides"] == 9
assert [read("lane-check")[k] for k in ("pack","attached","afterDash")] == [5,4,2]
assert read("lane-check")["blocked"] and read("lane-check")["interrupted"]
contest = read("contest-check")
assert contest["Passed"] and contest["dead"] == contest["arrived"] > 0
assert {(r["Team"], r["TrackIndex"]) for r in contest["rows"]} == {(t, i) for t in (2, 3) for i in range(12)}
assert all(r["sent"] != r["live"] for r in contest["rows"])
for team in (2, 3):
    members = [r for r in contest["rows"] if r["Team"] == team]
    assert any(r["pulses"] for r in members) and any(r["hurt"] for r in members)
assert any(r["healed"] for r in contest["rows"])
wave = read("lane-check")
travel = read("traversal-check")
assert travel["Passed"] and travel["success"] == len(travel["rows"]) == 24
assert {(row["team"],row["i"]) for row in travel["rows"]} == {(team,i) for team in (2,3) for i in range(12)}
for row in travel["rows"]:
    assert row["LaneIndex"] == row["i"] and 0 < row["entered"] < row["arrival"] <= 3900
    assert 0 < row["step"] < 40 and 0 <= row["drop"] < 35
shrines = read("shrine-check")
assert shrines["Passed"] and shrines["linked"] == 24 and shrines["blocked"] == shrines["resumed"] == 4
assert len(shrines["checks"]) == 4 and all(0 < row["peak"] <= 205 for row in shrines["checks"])
assert sorted(row["Team"] for row in shrines["checks"]) == [2,2,3,3]
assert len(shrines["states"]) == 4 and all(row["can"] for row in shrines["states"])
assert wave["launched"] == wave["landed"] == wave["marching"] == 24 and wave["released"] and wave["cancelled"]
assert {(d["Team"], d["TrackIndex"]) for d in wave["deployments"] if d["active"] and d["index"] == d["TrackIndex"]} == {
    (team, track) for team in (2, 3) for track in range(12)
}
assert camp["preserved"], "Streaming reset a wounded camp creature"
assert [camp[k] for k in ("active","far","near","after")] == [6,0,6,0]
assert not camp["down"]["body"] and not camp["down"]["hull"] and camp["down"]["gifts"] == 1
assert camp["up"]["body"] and camp["up"]["hull"] and camp["up"]["gifts"] == 0
print("Passed timed replacement, camp population, unload and vault reset checks.")

controls = read("interaction-probe")
assert controls["blocked"] > controls["open"] == controls["disabled"]
assert controls["pressed"] and controls["training"] == controls["restored"] == 1 and controls["cleared"] == 0
assert controls["opened"] and not controls["duplicate"] and controls["count"] == 1
print("Passed obstruction, defense shutdown, training reset and repeated gift press checks.")

maps = read("deadlock-christmas")
rocks = maps["Rocks"]
assert rocks["Spawned"] and rocks["DisposedOnStop"] and len(rocks["variants"]) == 4, rocks
assert 4 <= rocks["instances"] <= 24, rocks
for name,slots,props,targets in (("Hideout",2,8,4),("Midtown",146,677,54)):
    result = maps[name]["Result"]
    assert result["Version"] == spawn["Version"]
    assert result["Bloom"] and all(math.isclose(b["BloomStrength"], .03, abs_tol=1e-6) and b["BloomThreshold"] == 1 and b["BloomEffectsScale"] == 1 for b in result["Bloom"])
    practice = result["Practice"]
    assert practice["SpawnSlots"] == practice["ResolvedSlots"] == slots
    assert practice["Props"] == practice["Pieces"] == props
    assert practice["Targets"] == practice["TargetModels"] == targets
    assert result["CameraBakedFog"] and result["LightingTextures"] and result["PlaybackHandles"]
    if name == "Hideout":
        assert practice["Timed"] == 5 and len(practice["Buttons"]) == 4
        assert all(b["Active"] and b["collides"] and (b["gift"] != b["reset"]) for b in practice["Buttons"])
    else:
        assert practice["Defences"] == 34 and practice["Linked"] == 18
    print(name, "passed for", props, "props,", slots, "NPC positions and", targets, "interactive targets.")

play = read("map-play")["Results"]
assert {x["name"] for x in play} == {"dl_hideout", "dl_midtown"}
for scene in play:
    assert scene["version"] == spawn["Version"] and not scene["IsEditor"]
    assert scene["active"] == len(scene["spawned"]) > 0
    view = scene["viewpoints"]
    assert (view["count"], view["vertical"]) == ((3, 0) if scene["name"] == "dl_hideout" else (20, 2))
    assert all(view[k] for k in ("lazy", "optics", "isolated", "released", "clean")), view
    assert view["high"] - view["low"] > .05, view
    if scene["name"] == "dl_hideout":
        assert sorted(scene["spawned"]) == ["Bellkeeper (Rival)", "Stormweaver (Ally)"]
        assert scene["practice"]["ok"]
    else:
        assert scene["role"] == "npc_boss_tier3" and scene["outsideRejected"] and scene["disabled"]
    assert scene["removed"] and scene["expectedResponse"] and scene["applied"]
    assert scene["machines"] == (1 if scene["name"] == "dl_hideout" else 15)
    assert scene["giftsWithEffects"] == (3 if scene["name"] == "dl_hideout" else 0)
    assert scene["handles"] > 0 and scene["fx"] > 0
    assert scene["remainingActors"] == scene["remainingAudio"] == 0
    print(scene["name"], "passed live simulation and unload.")

midtown = read("midtown-view")
assert midtown["Ready"] and midtown["version"] == spawn["Version"]
loader = read("load-check")
assert loader["pending"] and loader["joined"] and loader["restarted"] and loader["released"]
assert midtown["deferred"] and midtown["joined"]
sync_worlds = read("region-check")["worlds"]
for level, sample in (("dl_hideout", loader), ("dl_midtown", midtown)):
    world = sample["world"]
    assert all(world[k] > 0 for k in ("cells", "placements", "passes", "groups", "outputs")), world
    assert world["entities"] == {"dl_hideout":530, "dl_midtown":6140}[level], world
    assert world == sync_worlds[level], (level, world, sync_worlds[level])
    print(level, "matched synchronous and asynchronous geometry summaries", world)
assert {v["tag"] for v in midtown["views"]} == {"subway", "crosswalk"}
assert all(.01 < v["mean"] < .99 for v in midtown["views"])
assert [v["tag"] for v in midtown["controls"]] == ["short-crossing", "full-crossing"]
for tag in ("crosswalk", "short-crossing", "full-crossing"):
    image = base / f"{tag}-{spawn['Version']}.png"
    subprocess.run([shutil.which("pwsh") or "powershell.exe", "-NoProfile", "-NonInteractive",
                    "-File", str(base / "verify-bridge.ps1"), "-Image", str(image)], check=True)
print("Midtown crossing stripes passed at both draw distances.")
labels = read("label-check")
assert read("book-check")["Passed"]
assert labels["Passed"] and labels["released"] and len(labels["rows"]) == 9
assert all(r["placed"] and r["pixels"] > 100 for r in labels["rows"])
assert all(abs(r["lift"] - (51 if r["key"] == "playLabel" else 0)) < .01 for r in labels["rows"])
assert {r["key"]: (r["caption"], r["billboard"]) for r in labels["rows"]} == {
    "playLabel": ("Play", "Always"), "learnLabel": ("Learn", "Always"),
    "watchLabel": ("Watch", "Always"), "newsLabel": ("News", "Always"),
    "rankedLabel": ("Ranked", "Always"), "voiceLabel": ("Voice Acting", "Always"),
    "shopLabel": ("Shop", "None"), "tpLabel": ("Training", "None"),
    "seasonalLabel": ("Gifts from Santa 2026", "YOnly"),
}
captures = read("hideout-light")
assert captures["Ready"] and captures["version"] == spawn["Version"]
for view in (midtown, captures):
    lamp = view["flashlight"]
    assert lamp["brighter"] > 500 and lamp["gain"] > 10 and lamp["peak"] > .03, lamp
plume = captures["smoke"]
assert plume and plume["brighter"] > 100 and plume["gain"] > 1 and plume["peak"] < .7, plume
print("Both cameras show local flashlight gain and Hideout shows a translucent smoke plume.")
assert captures["original"] and all(math.isclose(s, .03, abs_tol=1e-6) for s in captures["original"])
for view in ("hearth", "bar"):
    pair = {row["tag"]:row for row in captures["results"]}
    reference, actual = pair[view+"-high"], pair[view+"-map"]
    assert actual["playing"] > 0 and 0 < actual["mean"] < reference["mean"]
    assert actual["dark"] < 768 * 432 * .75 and actual["white"] < 768 * 432 * .1
    assert (base / (actual["tag"] + "-" + spawn["Version"] + ".png")).stat().st_size > 1000
print("Rendered the Hideout fireplace and bar with active effects and checked the installed profile.")
