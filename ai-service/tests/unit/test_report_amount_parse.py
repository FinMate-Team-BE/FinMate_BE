"""Unit report Function492: amount_normalizer.parse_amount — the last amount in a sentence, or None."""

import pytest

from app.services.amount_normalizer import parse_amount

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Single amount", "input": {"text": "ăn phở 45k"}, "expected": {"value": "45000", "start": 7, "end": 10}},
    {"id": "UTCID02", "type": "N", "scenario": "Two amounts return the last one", "input": {"text": "ăn cơm 20k, uống nước 10k"}, "expected": {"value": "10000", "start": 22, "end": 25}},
    {"id": "UTCID03", "type": "N", "scenario": "Amount with the word unit", "input": {"text": "300 nghìn đồng"}, "expected": {"value": "300000", "start": 0, "end": 9}},
    {"id": "UTCID04", "type": "B", "scenario": "Addition keeps the last term", "input": {"text": "ăn 20k + 30k"}, "expected": {"value": "30000", "start": 9, "end": 12}},
    {"id": "UTCID05", "type": "B", "scenario": "Amount at the start of the text", "input": {"text": "1,5tr tiền nhà"}, "expected": {"value": "1500000", "start": 0, "end": 5}},
    {"id": "UTCID06", "type": "A", "scenario": "A percentage gives no amount", "input": {"text": "giảm năm mươi phần trăm"}, "expected": {"value": "None", "start": 0, "end": 0}},
    {"id": "UTCID07", "type": "A", "scenario": "Empty text", "input": {"text": ""}, "expected": {"value": "None", "start": 0, "end": 0}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_parse_amount_report_case(case):
    e = case["expected"]

    result = parse_amount(case["input"]["text"])

    if e["value"] == "None":
        assert result is None
        return
    assert (result.value, result.start, result.end) == (int(e["value"]), e["start"], e["end"])
