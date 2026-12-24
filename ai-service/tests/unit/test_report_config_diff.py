"""Unit report Function497: config_documents.diff — first-level keys added, removed and changed."""

import pytest

from app.services.config_documents import diff

DOCS = {
    "ab": {"a": 1, "b": 2},
    "ab_changed": {"a": 1, "b": 3},
    "ac": {"a": 1, "c": 3},
    "empty": {},
    "nested": {"a": {"x": 1}},
    "nested_changed": {"a": {"x": 2}},
    "list": [1, 2],
    "none": None,
}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "One key changed", "input": {"old": "ab", "new": "ab_changed"}, "expected": {"added": "", "removed": "", "changed": "b"}},
    {"id": "UTCID02", "type": "N", "scenario": "One key added and one removed", "input": {"old": "ab", "new": "ac"}, "expected": {"added": "c", "removed": "b", "changed": ""}},
    {"id": "UTCID03", "type": "N", "scenario": "Same document", "input": {"old": "ab", "new": "ab"}, "expected": {"added": "", "removed": "", "changed": ""}},
    {"id": "UTCID04", "type": "B", "scenario": "From an empty document every key is added", "input": {"old": "empty", "new": "ab"}, "expected": {"added": "a,b", "removed": "", "changed": ""}},
    {"id": "UTCID05", "type": "B", "scenario": "A nested change shows only the top key", "input": {"old": "nested", "new": "nested_changed"}, "expected": {"added": "", "removed": "", "changed": "a"}},
    {"id": "UTCID06", "type": "B", "scenario": "More than 50 added keys are capped", "input": {"old": "empty", "new": "many"}, "expected": {"added": "50 keys", "removed": "", "changed": ""}},
    {"id": "UTCID07", "type": "A", "scenario": "Old value is a list", "input": {"old": "list", "new": "ab"}, "expected": {"added": "", "removed": "", "changed": ""}},
    {"id": "UTCID08", "type": "A", "scenario": "New value is None", "input": {"old": "ab", "new": "none"}, "expected": {"added": "", "removed": "", "changed": ""}},
]


def doc(key):
    return {f"k{n:03d}": n for n in range(60)} if key == "many" else DOCS[key]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_diff_report_case(case):
    i, e = case["input"], case["expected"]

    result = diff(doc(i["old"]), doc(i["new"]))

    for part in ("added", "removed", "changed"):
        if e[part] == "50 keys":
            assert result[part] == [f"k{n:03d}" for n in range(50)]
        else:
            assert ",".join(result[part]) == e[part]
