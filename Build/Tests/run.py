import json
import os
import shutil
import subprocess
import sys
from pathlib import Path

root = Path(__file__).resolve().parent
engine = Path(os.environ.get("FACEPUNCH_ENGINE", "C:/Program Files (x86)/Steam/steamapps/common/sbox"))
project = engine / "addons/sandbox/sandbox.sbproj"
cases = ("load-check", "region-check", "neutral-check", "camp-timing", "flashlight-check", "souls-check", "health-check", "bridge-check", "zipline-check", "tunnel-check", "winter-check", "snow-check", "vent-check", "orient-check", "burst-check", "rewards-check", "cooldown-check", "regen-check", "headline-check", "objective-check", "drill-check", "medic-check", "lane-check", "rays-check",
         "escort-check", "traversal-check", "contest-check", "shrine-check", "seat-check", "projection-check", "shop-check", "io-check", "ball-check", "surface-check", "smoke-check", "glass-check", "hotel-check", "grab-check", "wall-check", "portal-check", "label-check",
         "storm-check", "court-check", "surface-diag", "lighting-check", "radius-check", "sound-start", "flame-curves",
         "lane-souls", "match-check", "match-push", "match-march", "patron-motion", "store-check", "pit-check", "book-check", "veil-check",
         "material-frame", "grid-check", "clock-check", "team-check", "companion-check", "loadout-check", "player-fit", "selector-check", "interaction-parity", "sound-parity",
         "ability-test", "radial-check", "bone-check", "inherit-check", "model-point", "blob-check", "train-check", "train-audio", "bloom-check",
         "fireplace-check", "candle-check", "particle-ramp", "street-glow", "opacity-mask", "lifetime-check", "sandbox-fx",
         "interaction-probe", "respawn-probe", "camp-probe", "spawn-test", "spawn-actions",
         "spawn-encounter", "vehicle-motion", "vehicle-driver", "deadlock-christmas", "map-play", "camp-defense", "hideout-light", "midtown-view")
if len(sys.argv) == 1:
    # Avoid retaining the previous scenes' rendering resources during Midtown capture.
    main = subprocess.run([sys.executable, __file__, *(case for case in cases if case != "midtown-view")])
    if main.returncode not in (0, 2):
        sys.exit(main.returncode)
    capture = subprocess.run([sys.executable, __file__, "midtown-view"])
    sys.exit(capture.returncode or main.returncode)
selected = sys.argv[1:]
if selected == ["--smoke"]:
    selected = ["health-hud", "portal-check", "store-check", "rewards-check", "lane-check", "io-check", "pit-check", "match-check"]
if not set(selected).issubset((*cases, "empty-session", "window-diag", "slope-diag", "veil-diag", "orb-view", "health-hud")):
    sys.exit("Select tests from " + ", ".join(cases))
snippets = {name: (root / f"{name}.csx").read_text(encoding="utf-8") for name in selected}
for case in ("load-check", "region-check", "midtown-view"):
    if case in snippets:
        snippets[case] = snippets[case].replace("// WORLD_SIGNATURE", (root / "world-signature.csx").read_text(encoding="utf-8"))
for view in ("hideout-light", "midtown-view", "glass-check", "window-diag", "label-check", "veil-check", "store-check", "io-check", "veil-diag", "orb-view", "health-hud"):
    if view in snippets:
        controls = (root / "view-controls.csx").read_text(encoding="utf-8")
        snippets[view] = snippets[view].replace("// VIEW_CONTROLS", controls).replace("__CAPTURE_DIR__", json.dumps(root.as_posix()))
log = root / f"{selected[0]}-cli.log"

with log.open("w", encoding="utf-8") as stderr:
    proc = subprocess.Popen(
        [str(engine / "bin/managed/sbox-cli.exe"), "--project", str(project), "--startup-timeout", "480", "--request-timeout", "360"],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=stderr, text=True, encoding="utf-8",
    )
    try:
        def call(method, params, num=None):
            message = {"jsonrpc": "2.0", "method": method, "params": params}
            if num is not None:
                message["id"] = num
            proc.stdin.write(json.dumps(message) + "\n")
            proc.stdin.flush()
            if num is None:
                return
            for line in proc.stdout:
                try:
                    reply = json.loads(line)
                except ValueError:
                    continue
                if reply.get("id") == num:
                    return reply
            raise RuntimeError("sbox-cli closed its connection")

        hello = call("initialize", {"protocolVersion": "2024-11-05", "capabilities": {}, "clientInfo": {"name": "deadlock-mount-audit", "version": "1.0"}}, 1)
        if "error" in hello:
            raise RuntimeError(hello["error"])
        call("notifications/initialized", {})
        def engine_tool(name, args, num):
            reply = call("tools/call", {"name": name, "arguments": args}, num)
            return reply.get("result", {}).get("content", [{}])[0].get("text", "")
        state = engine_tool("editor_status", {}, 1001)
        print("Editor", "Sandbox" if "sandbox" in state.lower() else "unknown", flush=True)
        if "run_csharp" not in engine_tool("search_tools", {"query": "run_csharp"}, 1002):
            raise RuntimeError("The editor did not offer its C# test tool.")
        failed = False
        for i, (name, snippet) in enumerate(snippets.items(), 2):
            reply = call("tools/call", {"name": "run_csharp", "arguments": {"code": snippet}}, i)
            data = reply.get("result", {}).get("content", [{}])[0].get("text", "")
            try:
                data = json.loads(data)
            except ValueError:
                data = reply
                print(name, "returned an invalid test response", flush=True)
                failed = True
            (root / f"{name}-data.json").write_text(json.dumps(data, indent=2), encoding="utf-8")
            print(name, "returned", len(str(data)), "characters", flush=True)
            failed |= bool("error" in reply or reply.get("result", {}).get("isError"))
            if isinstance(data, dict) and (data.get("Passed") is False or data.get("Ready") is False):
                print(name, "failed its in-engine checks", flush=True)
                failed = True
            warnings = engine_tool("read_console", {"minimumLevel": "Warn", "filter": "AnimGraph", "limit": 100}, 1100+i)
            print(name, "selector warnings in console history", warnings.count("Failed to select a valid option"), flush=True)
        if len(selected) <= 3 and set(selected).intersection(("grab-check", "team-check", "bone-check",
                                                            "traversal-check", "shrine-check", "contest-check",
                                                            "match-check", "match-push", "pit-check")):
            # Simulated ticks run synchronously. Allow outstanding resource loads
            # to complete on real editor frames before closing a standalone run.
            result = engine_tool("run_csharp", {"code": "await System.Threading.Tasks.Task.Delay(8000); return 8000;"}, 2001)
            print("Drain result", result[:100], flush=True)
            failed |= "8000" not in result
        if failed:
            sys.exit(2)
    finally:
        proc.stdin.close()
        proc.wait(timeout=20)

# A successful capture only means the camera returned pixels. Check the actual
# markings after releasing the editor, including for standalone cold starts.
if "midtown-view" in selected:
    version = json.loads((root / "midtown-view-data.json").read_text(encoding="utf-8"))["version"]
    for tag in ("crosswalk", "short-crossing", "full-crossing"):
        subprocess.run([shutil.which("pwsh") or "powershell.exe", "-NoProfile", "-NonInteractive",
                        "-File", str(root / "verify-bridge.ps1"), "-Image", str(root / f"{tag}-{version}.png")],
                       check=True)
