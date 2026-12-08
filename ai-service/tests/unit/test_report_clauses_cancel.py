"""Unit report Function496: clauses.apply_cancellations — drop cancelled items and apply amount corrections."""

import pytest

from app.services.clauses import apply_cancellations

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Cancel word removes the previous item", "input": {"text": "ăn cơm 20k, uống nước 10k, hủy"}, "expected": {"text": "ăn cơm 20k", "changed": True}},
    {"id": "UTCID02", "type": "N", "scenario": "Correction replaces the amount of the previous item", "input": {"text": "ăn cơm 20k, nhầm, 25k"}, "expected": {"text": "ăn cơm 25k", "changed": True}},
    {"id": "UTCID03", "type": "N", "scenario": "Nothing to cancel", "input": {"text": "ăn cơm 20k"}, "expected": {"text": "ăn cơm 20k", "changed": False}},
    {"id": "UTCID04", "type": "B", "scenario": "Correction applies to the last of two items", "input": {"text": "ăn cơm 20k, uống nước 10k, nhầm, 15k"}, "expected": {"text": "ăn cơm 20k, uống nước 15k", "changed": True}},
    {"id": "UTCID05", "type": "B", "scenario": "Full stop before the cancel word acts as a separator", "input": {"text": "ăn cơm 20k. Hủy"}, "expected": {"text": "", "changed": True}},
    {"id": "UTCID06", "type": "B", "scenario": "Side note between item and cancel is skipped", "input": {"text": "ăn cơm 20k, 2 người, hủy"}, "expected": {"text": "", "changed": True}},
    {"id": "UTCID07", "type": "A", "scenario": "Only a cancel word with nothing before it", "input": {"text": "hủy"}, "expected": {"text": "", "changed": True}},
    {"id": "UTCID08", "type": "A", "scenario": "Empty text", "input": {"text": ""}, "expected": {"text": "", "changed": False}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_apply_cancellations_report_case(case):
    e = case["expected"]

    text, changed = apply_cancellations(case["input"]["text"])

    assert (text, changed) == (e["text"], e["changed"])
