"""Exercise the CLI protocol without starting s&box."""

import contextlib
import io
import json
import runpy
import shutil
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path
from unittest.mock import MagicMock, patch


def reply(number, text, error=False):
    result = {"content": [{"text": text}], "isError": error}
    return json.dumps({"id": number, "result": result}) + "\n"


class RunnerTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name) / "Tests"
        self.root.mkdir()
        source = Path(__file__).resolve().parent
        for name in ("run.py", "ball-check.csx", "neutral-check.csx", "empty-session.csx"):
            shutil.copy(source / name, self.root)
        package = self.root.parent / "MountPackage"
        package.mkdir()
        project = package / "deadlock.csproj"
        shutil.copy(source.parent / "MountPackage" / project.name, project)
        self.version = ET.parse(project).findtext(".//AssemblyVersion")

    def run_case(self, case="ball-check", *, version=None, probe_error=False, result=None, status=0):
        proc = MagicMock()
        proc.stdin = io.StringIO()
        proc.wait.return_value = status
        handshake = reply(1, "") + reply(1001, "Sandbox") + reply(1002, "run_csharp")
        if case != "empty-session":
            handshake += reply(1003, json.dumps({"version": version or self.version}), probe_error)
        proc.stdout = io.StringIO(handshake + (result or reply(2, '{"Ready":true,"Passed":true}')) + reply(1102, ""))
        with patch.object(sys, "argv", [str(self.root / "run.py"), case]), patch("subprocess.Popen", return_value=proc), contextlib.redirect_stdout(io.StringIO()):
            try:
                runpy.run_path(sys.argv[0])
            finally:
                proc.wait.assert_called_once()

    def test_matching_build(self):
        self.run_case()

    def test_standalone_check_requires_an_explicit_verdict(self):
        self.run_case("neutral-check")
        for data in ('{"Ready":true}', '{"Ready":true,"Passed":"false"}', '[]'):
            with self.subTest(data=data):
                with self.assertRaises(SystemExit) as status:
                    self.run_case("neutral-check", result=reply(2, data))
                self.assertEqual(status.exception.code, 2)

    def test_integration_includes_defense_and_team_checks_once(self):
        with patch.object(sys, "argv", [str(self.root / "run.py"), "--integration"]), patch("subprocess.run") as run:
            run.return_value.returncode = 0
            with self.assertRaises(SystemExit) as exit_status:
                runpy.run_path(sys.argv[0])
            self.assertEqual(exit_status.exception.code, 0)
            cases = [case for batch in run.call_args_list for case in batch.args[0][2:]]
            for name in ("match-check", "match-push", "match-march", "match-contested", "bridge-check",
                         "region-check", "escort-check", "objective-check", "health-hud",
                         "snow-check", "winter-check", "tunnel-check", "vent-check", "team-check", "pcm-check"):
                self.assertEqual(cases.count(name), 1, name)

    def test_empty_scene_does_not_mount(self):
        self.run_case("empty-session")

    def test_stale_build_stops_before_test(self):
        for case in ("ball-check", "neutral-check"):
            with self.subTest(case=case), self.assertRaisesRegex(SystemExit, "Rebuild"):
                self.run_case(case, version="0.0.0.1")
            self.assertFalse((self.root / f"{case}-data.json").exists())

    def test_probe_error_overrides_matching_version(self):
        with self.assertRaisesRegex(RuntimeError, "run_csharp"):
            self.run_case(probe_error=True)

    def test_failed_or_incomplete_result(self):
        for response in (reply(2, '{"Ready":true}'), reply(2, '{"Ready":false,"Passed":true}'),
                         reply(2, '{"Ready":true,"Passed":true}', True), reply(2, "bad json"),
                         '{"id":2,"result":{"content":[]}}\n', '{"id":2,"error":{"code":-1}}\n'):
            with self.subTest(response=response), self.assertRaises(SystemExit):
                self.run_case(result=response)
            saved = json.loads((self.root / "ball-check-data.json").read_text(encoding="utf-8"))
            self.assertFalse(saved.get("Ready") and saved.get("Passed"))

    def test_nonzero_process_exit(self):
        with self.assertRaisesRegex(RuntimeError, "status 1"):
            self.run_case(status=1)


if __name__ == "__main__":
    unittest.main()
