"""Unit report Function495: clauses.split_clauses — split a chat sentence into items only when both sides carry an amount."""

import pytest

from app.services.clauses import split_clauses

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Three items joined by comma and 'và'", "input": {"text": "ăn cơm 20k, uống nước 10k và đổ xăng 50k"}, "expected": {"clauses": "ăn cơm 20k | uống nước 10k | đổ xăng 50k"}},
    {"id": "UTCID02", "type": "N", "scenario": "One item stays whole", "input": {"text": "ăn sáng 30k"}, "expected": {"clauses": "ăn sáng 30k"}},
    {"id": "UTCID03", "type": "B", "scenario": "Side note without money stays with the item", "input": {"text": "ăn cơm 20k, 2 người"}, "expected": {"clauses": "ăn cơm 20k, 2 người"}},
    {"id": "UTCID04", "type": "B", "scenario": "Decimal comma is not a separator", "input": {"text": "1,5tr tiền nhà"}, "expected": {"clauses": "1,5tr tiền nhà"}},
    {"id": "UTCID05", "type": "B", "scenario": "Addition is one item", "input": {"text": "ăn 20k + 30k"}, "expected": {"clauses": "ăn 20k + 30k"}},
    {"id": "UTCID06", "type": "A", "scenario": "Empty text returns itself", "input": {"text": ""}, "expected": {"clauses": ""}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_split_clauses_report_case(case):
    result = split_clauses(case["input"]["text"])

    assert " | ".join(result) == case["expected"]["clauses"]
