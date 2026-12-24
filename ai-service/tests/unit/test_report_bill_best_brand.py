"""Unit report Function472: best_brand — the longer (more specific) name wins; on a tie the name found earlier in the line wins."""

import pytest

from app.bill.classifier import best_brand

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "A single match is returned", "input": {"matches": "highlands coffee", "norm": "highlands coffee q1"}, "expected": {"outcome": "Success", "brand": "highlands coffee"}},
    {"id": "UTCID02", "type": "N", "scenario": "The longer name wins over the mall name", "input": {"matches": "aeon|aeon mall", "norm": "aeon mall tan phu"}, "expected": {"outcome": "Success", "brand": "aeon mall"}},
    {"id": "UTCID03", "type": "N", "scenario": "On a tie the name found earlier wins", "input": {"matches": "muji|aeon", "norm": "muji aeon"}, "expected": {"outcome": "Success", "brand": "muji"}},
    {"id": "UTCID04", "type": "B", "scenario": "On a tie the list order does not matter", "input": {"matches": "aeon|muji", "norm": "muji aeon"}, "expected": {"outcome": "Success", "brand": "muji"}},
    {"id": "UTCID05", "type": "B", "scenario": "Length counts letters and digits only", "input": {"matches": "co.op.|coopx", "norm": "co.op. coopx"}, "expected": {"outcome": "Success", "brand": "coopx"}},
    {"id": "UTCID06", "type": "B", "scenario": "A name found in the line beats a same-length fuzzy match", "input": {"matches": "abcdef|ghijkl", "norm": "x ghijkl"}, "expected": {"outcome": "Success", "brand": "ghijkl"}},
    {"id": "UTCID07", "type": "A", "scenario": "An empty match list raises ValueError", "input": {"matches": "", "norm": "abc"}, "expected": {"outcome": "ValueError", "brand": "none"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_best_brand_report_case(case):
    matches = [m for m in case["input"]["matches"].split("|") if m]
    if case["expected"]["outcome"] == "ValueError":
        with pytest.raises(ValueError):
            best_brand(matches, case["input"]["norm"])
        return

    assert best_brand(matches, case["input"]["norm"]) == case["expected"]["brand"]
