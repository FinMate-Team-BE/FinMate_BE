"""Unit report Function504: intent_cues.apply — swap the running vocabulary and notify every subscriber in order."""

import pytest

from app.services import intent_cues

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "One subscriber receives the new version", "input": {"listeners": 1, "failAt": 0}, "expected": {"current": "new", "calls": "L1", "outcome": "Success"}},
    {"id": "UTCID02", "type": "N", "scenario": "Two subscribers are called in order", "input": {"listeners": 2, "failAt": 0}, "expected": {"current": "new", "calls": "L1,L2", "outcome": "Success"}},
    {"id": "UTCID03", "type": "B", "scenario": "No subscribers", "input": {"listeners": 0, "failAt": 0}, "expected": {"current": "new", "calls": "", "outcome": "Success"}},
    {"id": "UTCID04", "type": "A", "scenario": "A failing subscriber stops later ones but the version is already swapped", "input": {"listeners": 2, "failAt": 2}, "expected": {"current": "new", "calls": "L1", "outcome": "Error", "errorCode": "RuntimeError"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_apply_report_case(case, monkeypatch):
    i, e = case["input"], case["expected"]
    calls = []
    new = object()

    def listener(n):
        def callback(cues):
            assert cues is new
            if n == i["failAt"]:
                raise RuntimeError("listener failed")
            calls.append(f"L{n}")
        return callback

    monkeypatch.setattr(intent_cues, "_listeners", [listener(n) for n in range(1, i["listeners"] + 1)])
    monkeypatch.setattr(intent_cues, "_current", intent_cues.current())

    if e["outcome"] == "Error":
        with pytest.raises(RuntimeError):
            intent_cues.apply(new)
    else:
        intent_cues.apply(new)

    assert intent_cues.current() is new
    assert ",".join(calls) == e["calls"]
