"""Run selected real pytest/Dart/Flutter/TypeScript/Kotlin unit tests; retain native evidence beside the ledger."""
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
            # Two modules may define the same test name; the JUnit classname carries the module path.
            module = c["runnerSelector"].split("::")[0].removesuffix(".py").replace("/", ".")
            xml, = [x for x in xmlcases if x.attrib["name"] == name and x.attrib.get("classname", "").endswith(module)]
            xmlout = "Failed" if list(xml.findall("failure")) + list(xml.findall("error")) else (
                "NotExecuted" if xml.find("skipped") is not None else "Passed")
            assert xmlout == row["Outcome"], c["id"] + " JUnit outcome mismatch"
        combined.extend(rows)
    for framework in ("dart", "typescript", "kotlin"):
        selected = [c for c in cases if c.get("framework") == framework]
        if selected:
            rows = jsonl(run / (framework + ".native.jsonl"))
            assert {r["Name"] for r in rows} == {c["testName"] for c in selected}, framework + " missing/unexpected native result"
            assert len(rows) == len(selected), framework + " result count mismatch"
            if framework == "kotlin":
                verify_kotlin_junit(run, rows)
            combined.extend(rows)
    fluttercases = [c for c in cases if c.get("framework") == "flutter"]
    if fluttercases:
        rows = flutter_rows(jsonl(run / "flutter.native.jsonl"), (run / "flutter-started.txt").read_text("utf-8").strip())
        assert {r["Name"] for r in rows} == {c["testName"] for c in fluttercases}, "flutter missing/unexpected native result"
        assert len(rows) == len(fluttercases), "flutter result count mismatch"
        combined.extend(rows)
    return combined


def jsonl(path):
    return [json.loads(line) for line in path.read_text("utf-8").splitlines() if line.strip()]


def flutter_rows(events, started):
    """One result per test from the original `flutter test --reporter json` events; prints become Output, error events become Error.
    The reporter's `time` is milliseconds since the run started; EndTime is that offset added to the recorded start."""
    from datetime import timedelta
    start = datetime.fromisoformat(started)
    tests, prints, errors, rows = {}, {}, {}, []
    for e in events:
        kind = e.get("type")
        if kind == "testStart" and e["test"].get("url"):
            tests[e["test"]["id"]] = e["test"]["name"]
        elif kind == "print" and e["testID"] in tests:
            prints.setdefault(e["testID"], []).append(e["message"])
        elif kind == "error" and e["testID"] in tests:
            errors.setdefault(e["testID"], []).append(e["error"] + "\n" + e.get("stackTrace", ""))
        elif kind == "testDone" and e["testID"] in tests and not e.get("hidden"):
            outcome = "NotExecuted" if e.get("skipped") else "Passed" if e["result"] == "success" else "Failed"
            rows.append(dict(Name=tests[e["testID"]], Outcome=outcome, EndTime=(start + timedelta(milliseconds=e["time"])).isoformat(),
                             Output="\n".join(prints.get(e["testID"], [])), Error="\n".join(errors.get(e["testID"], []))))
    return rows


def verify_kotlin_junit(run, rows):
    """Gradle's JUnit XML for the harness class must agree with the per-case lines it wrote: failed XML exactly when a case failed."""
    xmls = sorted(run.glob("kotlin.TEST-*.xml"))
    assert xmls, "kotlin JUnit XML missing"
    failed = any(list(x.findall("failure")) + list(x.findall("error")) for f in xmls for x in ET.parse(f).findall(".//testcase"))
    assert failed == any(r["Outcome"] != "Passed" for r in rows), "kotlin JUnit outcome differs from case results"


def _harness_files(repo, cases, framework):
    files = sorted({c["sourceFile"] for c in cases})
    assert all(f.startswith("backend/FinMate.Tests/Unit/") for f in files), framework + " harness outside the unit-test folder"
    return [repo / f for f in files]


def run_typescript(repo, run, cases):
    """Node runs each harness .ts directly (type stripping); each prints one JSON result line per selected case."""
    selected = [c for c in cases if c.get("framework") == "typescript"]
    if not selected:
        return 0
    node = shutil.which("node") or "node"
    write(run / "typescript-selected.json", [c["id"] for c in selected])
    out, err, code = [], [], 0
    for harness in _harness_files(repo, selected, "typescript"):
        result = subprocess.run([node, str(harness), str(run / "executed-case-catalog.json"), str(run / "typescript-selected.json")],
                                cwd=repo, capture_output=True, text=True, encoding="utf-8")
        out.append(result.stdout); err.append(result.stderr)
        if result.returncode not in (0, 1) or not result.stdout.strip():
            raise RuntimeError("TypeScript execution failed: " + result.stderr)
        code = max(code, result.returncode)
    (run / "typescript.native.jsonl").write_text("".join(out), encoding="utf-8")
    (run / "typescript.stderr.log").write_text("".join(err), encoding="utf-8")
    version = subprocess.run([node, "--version"], capture_output=True, text=True, encoding="utf-8")
    (run / "typescript-environment.txt").write_text("node " + version.stdout + version.stderr, encoding="utf-8")
    print("Native TypeScript: " + str(len(selected)) + " cases; exit " + str(code), flush=True)
    return code


def run_flutter(repo, run, cases):
    """`flutter test --reporter json` inside the mobile package; the harness makes one test per selected case, named by its testName."""
    selected = [c for c in cases if c.get("framework") == "flutter"]
    if not selected:
        return 0
    flutter = shutil.which("flutter") or "D:/develop/flutter/bin/flutter.bat"
    mobile = repo.parent / "FinMate_FE_Mobile"
    write(run / "flutter-selected.json", [c["id"] for c in selected])
    env = dict(os.environ, REPORT_CATALOG=str(run / "executed-case-catalog.json"), REPORT_SELECTED=str(run / "flutter-selected.json"))
    (run / "flutter-started.txt").write_text(datetime.now(timezone.utc).isoformat(), encoding="utf-8")
    command = [flutter, "test", "--no-pub", "--reporter", "json"] + [str(h) for h in _harness_files(repo, selected, "flutter")]
    result = subprocess.run(command, cwd=mobile, env=env, capture_output=True, text=True, encoding="utf-8")
    (run / "flutter.native.jsonl").write_text(result.stdout, encoding="utf-8")
    (run / "flutter.stderr.log").write_text(result.stderr, encoding="utf-8")
    if result.returncode not in (0, 1) or not result.stdout.strip():
        raise RuntimeError("Flutter execution failed: " + result.stderr)
    version = subprocess.run([flutter, "--version"], capture_output=True, text=True, encoding="utf-8")
    (run / "flutter-environment.txt").write_text(version.stdout + version.stderr + "\nPackage: " + str(mobile), encoding="utf-8")
    print("Native Flutter: " + str(len(selected)) + " cases; exit " + str(result.returncode), flush=True)
    return result.returncode


def run_kotlin(repo, run, cases):
    """The mobile app's own Gradle runs its Android unit tests with the report harness folder added by an init script (the app build is not edited)."""
    selected = [c for c in cases if c.get("framework") == "kotlin"]
    if not selected:
        return 0
    android = repo.parent / "FinMate_FE_Mobile/android"
    harnesses = _harness_files(repo, selected, "kotlin")
    folders = {h.parent for h in harnesses}
    assert len(folders) == 1, "kotlin harnesses must share one source folder"
    classes = []
    for h in harnesses:
        text = h.read_text("utf-8")
        package = text.split("package ", 1)[1].split()[0]
        classes.append(package + "." + h.stem)
    write(run / "kotlin-selected.json", [c["id"] for c in selected])
    output = run / "kotlin.native.jsonl"
    output.write_text("", encoding="utf-8")
    env = dict(os.environ, REPORT_KOTLIN_DIR=str(folders.pop()), REPORT_CATALOG=str(run / "executed-case-catalog.json"),
               REPORT_SELECTED=str(run / "kotlin-selected.json"), REPORT_OUTPUT=str(output))
    # Flutter moves the Android build folder to <mobile>/build/<module>; plain Android keeps it under the module.
    result_dirs = [android.parent / "build/app/test-results/testDebugUnitTest", android / "app/build/test-results/testDebugUnitTest"]
    for folder in result_dirs:
        for k in classes:
            (folder / ("TEST-" + k + ".xml")).unlink(missing_ok=True)
    gradlew = android / ("gradlew.bat" if os.name == "nt" else "gradlew")
    command = [str(gradlew), "--offline", "--console=plain", "--init-script", str(Path(__file__).resolve().parent / "kotlin-report.init.gradle"),
               ":app:testDebugUnitTest"] + [arg for k in classes for arg in ("--tests", k)]
    result = subprocess.run(command, cwd=android, env=env, capture_output=True, text=True, encoding="utf-8")
    (run / "kotlin.gradle.log").write_text(result.stdout + result.stderr, encoding="utf-8")
    for folder in result_dirs:
        for k in classes:
            xml = folder / ("TEST-" + k + ".xml")
            if xml.exists():
                shutil.copyfile(xml, run / ("kotlin." + xml.name))
    if not output.read_text("utf-8").strip():
        raise RuntimeError("Kotlin execution failed; see kotlin.gradle.log")
    code = 0 if result.returncode == 0 else 1
    version = subprocess.run([str(gradlew), "--offline", "--version"], cwd=android, capture_output=True, text=True, encoding="utf-8")
    (run / "kotlin-environment.txt").write_text(version.stdout + version.stderr, encoding="utf-8")
    print("Native Kotlin: " + str(len(selected)) + " cases; exit " + str(result.returncode), flush=True)
    return code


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
        # Each harness runs once with only its own cases, so harnesses never execute another function's fixtures.
        stdout, stderr, dart_code = "", "", 0
        for index, harness in enumerate(sorted({c["sourceFile"] for c in dartcases})):
            mine = [c["id"] for c in dartcases if c["sourceFile"] == harness]
            selected_file = run / ("dart-selected.json" if index == 0 else "dart-selected-" + str(index) + ".json")
            write(selected_file, mine)
            command = [dart, "--packages=" + str(package), str(repo / harness), str(run / "executed-case-catalog.json"), str(selected_file)]
            result = subprocess.run(command, cwd=repo, capture_output=True, text=True, encoding="utf-8")
            if result.returncode not in (0, 1) or not result.stdout.strip():
                raise RuntimeError("Dart execution failed: " + harness + ": " + result.stderr)
            stdout += result.stdout if result.stdout.endswith(chr(10)) else result.stdout + chr(10)
            stderr += result.stderr
            dart_code = max(dart_code, result.returncode)
        (run / "dart.native.jsonl").write_text(stdout, encoding="utf-8")
        (run / "dart.stderr.log").write_text(stderr, encoding="utf-8")
        code = max(code, dart_code)
        version = subprocess.run([dart, "--version"], capture_output=True, text=True, encoding="utf-8")
        (run / "dart-environment.txt").write_text(version.stdout + version.stderr +
            "\nPackage configuration: " + str(package), encoding="utf-8")
        print("Native Dart: " + str(len(dartcases)) + " cases; exit " + str(dart_code), flush=True)
    code = max(code, run_typescript(repo, run, cases), run_flutter(repo, run, cases), run_kotlin(repo, run, cases))
    combined = verify_native(run, cases)
    write(run / "native-results.json", combined)
    # uv environments need not contain pip; distribution metadata works without it.
    from importlib.metadata import distributions
    (run / "python-environment.txt").write_text(sys.version + "\n" + "\n".join(sorted(
        d.metadata["Name"] + "==" + d.version for d in distributions())), encoding="utf-8")
    return code


if __name__ == "__main__":
    sys.exit(main())
