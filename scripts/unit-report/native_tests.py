"""Run selected real pytest/Dart unit tests; retain native evidence beside the ledger."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from datetime import datetime, timezone
import xml.etree.ElementTree as ET


def write(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")


class PytestEvidence:
    def __init__(self, cases):
        self.cases = {case["runnerSelector"]: case for case in cases}
        self.phases = {}

    def pytest_runtest_logreport(self, report):
        if report.nodeid not in self.cases:
            raise RuntimeError("Unselected pytest result: " + report.nodeid)
        self.phases.setdefault(report.nodeid, []).append({
            "phase": report.when, "outcome": report.outcome,
            "endTime": datetime.fromtimestamp(report.stop, timezone.utc).isoformat(),
            "output": report.capstdout, "error": str(report.longrepr) if report.longrepr else "",
        })

    def results(self):
        results = []
        for nodeid, phases in self.phases.items():
            failed = any(p["outcome"] == "failed" for p in phases)
            called = any(p["phase"] == "call" for p in phases)
            skipped = any(p["outcome"] == "skipped" for p in phases)
            outcome = "Failed" if failed else "Passed" if called and not skipped else "NotExecuted"
            results.append(dict(Name=self.cases[nodeid]["testName"], Outcome=outcome,
                                EndTime=phases[-1]["endTime"],
                                Output="\n".join(p["output"] for p in phases if p["output"]),
                                Error="\n".join(p["error"] for p in phases if p["error"])))
        return results


def pytest_worker(catalog, run, service, selected):
    sys.path.insert(0, os.getcwd())
    import pytest
    cases = [c for c in catalog["cases"] if c.get("framework") == "pytest"
             and c["sourceRepo"] == service and c["functionId"] in selected]
    plugin = PytestEvidence(cases)
    code = pytest.main([c["runnerSelector"] for c in cases] +
                       ["-q", "--tb=short", "--junitxml=" + str(run / (service + ".junit.xml"))],
                       plugins=[plugin])
    write(run / (service + ".phases.json"), plugin.phases)
    write(run / (service + ".results.json"), plugin.results())
    return int(code)


def verify_native(run, cases):
    """Independently reconcile normalized results with original phase events/JUnit/Dart."""
    combined = []
    for service in sorted({c["sourceRepo"] for c in cases if c.get("framework") == "pytest"}):
        selected = [c for c in cases if c.get("framework") == "pytest" and c["sourceRepo"] == service]
        phases = json.loads((run / (service + ".phases.json")).read_text("utf-8"))
        rows = json.loads((run / (service + ".results.json")).read_text("utf-8"))
        assert set(phases) == {c["runnerSelector"] for c in selected}, service + " missing/unexpected native node"
        xmlcases = ET.parse(run / (service + ".junit.xml")).findall(".//testcase")
        assert len(xmlcases) == len(selected), service + " JUnit count mismatch"
        for c in selected:
            row, = [r for r in rows if r["Name"] == c["testName"]]
            events = phases[c["runnerSelector"]]
            expected = "Failed" if any(p["outcome"] == "failed" for p in events) else (
                "Passed" if any(p["phase"] == "call" for p in events)
                and not any(p["outcome"] == "skipped" for p in events) else "NotExecuted")
            assert row["Outcome"] == expected and row["EndTime"] == events[-1]["endTime"]
            name = c["runnerSelector"].split("::")[-1]
            xml, = [x for x in xmlcases if x.attrib["name"] == name]
            xmlout = "Failed" if list(xml.findall("failure")) + list(xml.findall("error")) else (
                "NotExecuted" if xml.find("skipped") is not None else "Passed")
            assert xmlout == row["Outcome"], c["id"] + " JUnit outcome mismatch"
        combined.extend(rows)
    dartcases = [c for c in cases if c.get("framework") == "dart"]
    if dartcases:
        rows = [json.loads(line) for line in (run / "dart.native.jsonl").read_text("utf-8").splitlines() if line.strip()]
        assert {r["Name"] for r in rows} == {c["testName"] for c in dartcases}
        assert len(rows) == len(dartcases)
        combined.extend(rows)
    return combined


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--repo", type=Path, required=True)
    parser.add_argument("--run", type=Path, required=True)
    parser.add_argument("--service")
    parser.add_argument("--verify", action="store_true")
    args = parser.parse_args()
    repo, run = args.repo.resolve(), args.run.resolve()
    catalog = json.loads((run / "executed-case-catalog.json").read_text("utf-8-sig"))
    selected = json.loads((run / "selected-functions.json").read_text("utf-8-sig"))
    cases = [c for c in catalog["cases"] if c["functionId"] in selected]
    if args.service:
        return pytest_worker(catalog, run, args.service, selected)
    if args.verify:
        native = verify_native(run, cases)
        assert native == json.loads((run / "native-results.json").read_text("utf-8"))
        print("Native evidence reconciled: " + str(len(native)) + " results.")
        return 0
    code = 0
    for service in sorted({c["sourceRepo"] for c in cases if c.get("framework") == "pytest"}):
        print("Native pytest: " + service, flush=True)
        env = dict(os.environ, PYTHONUTF8="1", PYTHONIOENCODING="utf-8")
        command = [sys.executable, str(Path(__file__).resolve()), "--repo", str(repo), "--run", str(run), "--service", service]
        result = subprocess.run(command, cwd=repo / service, env=env, capture_output=True, text=True, encoding="utf-8")
        (run / (service + ".log")).write_text(result.stdout + result.stderr, encoding="utf-8")
        print(result.stdout, end="", flush=True)
        if result.returncode not in (0, 1):
            raise RuntimeError(service + " collection/setup error; see native log")
        code = max(code, result.returncode)
    dartcases = [c for c in cases if c.get("framework") == "dart"]
    if dartcases:
        dart = shutil.which("dart") or "D:/develop/flutter/bin/dart.bat"
        package = repo.parent / "FinMate_FE_Mobile/.dart_tool/package_config.json"
        write(run / "dart-selected.json", [c["id"] for c in dartcases])
        command = [dart, "--packages=" + str(package), str(repo / dartcases[0]["sourceFile"]),
                   str(run / "executed-case-catalog.json"), str(run / "dart-selected.json")]
        result = subprocess.run(command, cwd=repo, capture_output=True, text=True, encoding="utf-8")
        (run / "dart.native.jsonl").write_text(result.stdout, encoding="utf-8")
        (run / "dart.stderr.log").write_text(result.stderr, encoding="utf-8")
        if result.returncode not in (0, 1) or not result.stdout.strip():
            raise RuntimeError("Dart execution failed: " + result.stderr)
        code = max(code, result.returncode)
        version = subprocess.run([dart, "--version"], capture_output=True, text=True, encoding="utf-8")
        (run / "dart-environment.txt").write_text(version.stdout + version.stderr +
            "\nPackage configuration: " + str(package), encoding="utf-8")
        print("Native Dart: " + str(len(dartcases)) + " cases; exit " + str(result.returncode), flush=True)
    combined = verify_native(run, cases)
    write(run / "native-results.json", combined)
    # uv environments need not contain pip; distribution metadata works without it.
    from importlib.metadata import distributions
    (run / "python-environment.txt").write_text(sys.version + "\n" + "\n".join(sorted(
        d.metadata["Name"] + "==" + d.version for d in distributions())), encoding="utf-8")
    return code


if __name__ == "__main__":
    sys.exit(main())
