import json
import os
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

root = Path(__file__).resolve().parent
engine = Path(os.environ.get("FACEPUNCH_ENGINE", "C:/Program Files (x86)/Steam/steamapps/common/sbox"))
project = engine / "addons/sandbox/sandbox.sbproj"
cases = ("load-check", "region-check", "neutral-check", "camp-timing", "flashlight-check", "souls-check", "health-check", "bridge-check", "zipline-check", "tunnel-check", "winter-check", "snow-check", "vent-check", "orient-check", "burst-check", "rewards-check", "cooldown-check", "regen-check", "headline-check", "objective-check", "drill-check", "medic-check", "lane-check", "rays-check",
         "escort-check", "traversal-check", "contest-check", "shrine-check", "seat-check", "projection-check", "shop-check", "io-check", "ball-check", "surface-check", "smoke-check", "glass-check", "hotel-check", "grab-check", "wall-check", "portal-check", "label-check",
         "storm-check", "court-check", "surface-diag", "lighting-check", "radius-check", "sound-start", "flame-curves",
         "lane-souls", "match-check", "match-push", "match-march", "match-contested", "patron-motion", "store-check", "pit-check", "book-check", "veil-check",
         "cast-check", "gear-check", "wave-check", "postgame-check",
         "material-frame", "grid-check", "clock-check", "team-check", "companion-check", "loadout-check", "player-fit", "selector-check", "interaction-parity", "sound-parity",
         "ability-test", "radial-check", "bone-check", "inherit-check", "model-point", "blob-check", "train-check", "train-audio", "bloom-check",
         "fireplace-check", "candle-check", "particle-ramp", "street-glow", "opacity-mask", "lifetime-check", "sandbox-fx",
         "interaction-probe", "respawn-probe", "camp-probe", "spawn-test", "spawn-actions",
         "spawn-encounter", "spawn-menu", "vehicle-motion", "vehicle-driver", "deadlock-christmas", "map-play", "camp-defense", "hideout-light", "midtown-view", "bot-check", "navmesh-timing-check", "sprite-probe", "health-probe")
cases += ("pcm-check",)
if len(sys.argv) == 1:
    # Avoid retaining the previous scenes' rendering resources during Midtown capture.
    main = subprocess.run([sys.executable, __file__, *(case for case in cases if case != "midtown-view")])
    if main.returncode not in (0, 2):
        sys.exit(main.returncode)
    capture = subprocess.run([sys.executable, __file__, "midtown-view"])
    sys.exit(capture.returncode or main.returncode)
smoke = ["health-hud", "portal-check", "store-check", "rewards-check", "lane-check", "io-check", "pit-check", "match-check"]
integration_groups = (
    ["team-check", "companion-check", "ball-check"],
    ["pcm-check", "glass-check", "shop-check", "sound-start", "sound-parity"],
    ["region-check", "escort-check", "objective-check"],
    ["snow-check", "winter-check"],
    ["tunnel-check", "vent-check", "cooldown-check"],
    ["match-push", "match-march"],
    ["match-contested", "bridge-check"],
    ["cast-check", "gear-check"],
    ["wave-check", "postgame-check"],
    smoke,
)
integration = {case for group in integration_groups for case in group}
requires_verdict = integration | {"neutral-check", "traversal-check", "empty-session"}
selected = sys.argv[1:]
if selected == ["--smoke"]:
    selected = smoke
elif selected == ["--integration"]:
    # Release the editor's map resources between groups.
    for group in integration_groups:
        result = subprocess.run([sys.executable, __file__, *group])
        if result.returncode:
            sys.exit(result.returncode)
    sys.exit(0)
if not set(selected).issubset((*cases, "empty-session", "window-diag", "slope-diag", "veil-diag", "orb-view", "health-hud")):
    sys.exit("Select tests from " + ", ".join(cases))
snippets = {name: (root / f"{name}.csx").read_text(encoding="utf-8") for name in selected}
for case in ("load-check", "region-check", "midtown-view"):
    if case in snippets:
        snippets[case] = snippets[case].replace("// WORLD_SIGNATURE", (root / "world-signature.csx").read_text(encoding="utf-8"))
for view in ("hideout-light", "midtown-view", "glass-check", "window-diag", "label-check", "veil-check", "store-check", "io-check", "veil-diag", "orb-view", "health-hud", "match-check"):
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
            result = reply.get("result") or {}
            content = result.get("content") or []
            if "error" in reply or result.get("isError") or not content or "text" not in content[0]:
                raise RuntimeError(f"{name} failed or returned no text. Check {log.name}.")
            return content[0]["text"]
        state = engine_tool("editor_status", {}, 1001)
        print("Editor", "Sandbox" if "sandbox" in state.lower() else "unknown", flush=True)
        if "run_csharp" not in engine_tool("search_tools", {"query": "run_csharp"}, 1002):
            raise RuntimeError("The editor did not offer its C# test tool.")
        if any(name != "empty-session" for name in selected):
            expected = ET.parse(root.parent / "MountPackage/deadlock.csproj").findtext(".//AssemblyVersion")
            probe = 'var mount = await Sandbox.Mounting.Directory.Mount("citadel"); return new { version = mount?.IsMounted == true ? mount.GetType().Assembly.GetName().Version?.ToString() : null };'
            loaded = json.loads(engine_tool("run_csharp", {"code": probe}, 1003))
            actual = loaded.get("version") if isinstance(loaded, dict) else None
            if not expected or actual != expected:
                sys.exit(f"Sandbox loaded mount {actual}, expected {expected}. Rebuild and reinstall the mount.")
            print("Loaded mount", actual, flush=True)
        failed = False
        for i, (name, snippet) in enumerate(snippets.items(), 2):
            reply = call("tools/call", {"name": "run_csharp", "arguments": {"code": snippet}}, i)
            result = reply.get("result") or {}
            content = result.get("content") or []
            tool_error = "error" in reply or result.get("isError") or not content
            data = content[0].get("text", "") if content else ""
            try:
                data = json.loads(data) if not tool_error else {"Passed": False, "error": reply}
            except (ValueError, TypeError):
                data = {"Passed": False, "error": reply}
                print(name, "returned an invalid test response", flush=True)
                failed = True
            (root / f"{name}-data.json").write_text(json.dumps(data, indent=2), encoding="utf-8")
            if name in requires_verdict:
                valid = isinstance(data, dict) and data.get("Ready") is True and data.get("Passed") is True
            else:
                valid = isinstance(data, list) or (isinstance(data, dict) and data.get("Passed") is not False and data.get("Ready") is not False)
            if tool_error or not valid:
                print(name, "failed its in-engine checks", flush=True)
                failed = True
            else:
                print(name, "passed" if isinstance(data, dict) and data.get("Passed") is True else "captured", flush=True)
            warnings = engine_tool("read_console", {"minimumLevel": "Warn", "filter": "AnimGraph", "limit": 100}, 1100+i)
            print(name, "selector warnings in console history", warnings.count("Failed to select a valid option"), flush=True)
        if len(selected) <= 3 and set(selected).intersection(("grab-check", "team-check", "bone-check", "escort-check",
                                                            "traversal-check", "shrine-check", "contest-check",
                                                            "match-check", "match-push", "match-march", "match-contested", "pit-check",
                                                            "wave-check", "postgame-check")):
            # Simulated ticks run synchronously. Allow outstanding resource loads
            # to complete on real editor frames before closing a standalone run.
            result = engine_tool("run_csharp", {"code": "await System.Threading.Tasks.Task.Delay(8000); return 8000;"}, 2001)
            print("Drain result", result[:100], flush=True)
            failed |= "8000" not in result
        if failed:
            sys.exit(2)
    finally:
        proc.stdin.close()
        status = proc.wait(timeout=20)
        if status and sys.exc_info()[0] is None:
            raise RuntimeError(f"sbox-cli exited with status {status}")

# A successful capture only means the camera returned pixels. Check the actual
# markings after releasing the editor, including for standalone cold starts.
if "midtown-view" in selected:
    version = json.loads((root / "midtown-view-data.json").read_text(encoding="utf-8"))["version"]
    for tag in ("crosswalk", "short-crossing", "full-crossing"):
        subprocess.run([shutil.which("pwsh") or "powershell.exe", "-NoProfile", "-NonInteractive",
                        "-File", str(root / "verify-bridge.ps1"), "-Image", str(root / f"{tag}-{version}.png")],
                       check=True)
