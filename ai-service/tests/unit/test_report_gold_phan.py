"""Unit report Function502: gold_quantity.find_gold_phan — gold quantity in phân (1 chỉ = 10 phân), None when unsure."""

import pytest

from app.services.gold_quantity import find_gold_phan

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Two chỉ", "input": {"text": "mua 2 chỉ vàng"}, "expected": {"phan": "20"}},
    {"id": "UTCID02", "type": "N", "scenario": "One cây is 100 phân", "input": {"text": "1 cây vàng"}, "expected": {"phan": "100"}},
    {"id": "UTCID03", "type": "N", "scenario": "Number written in words", "input": {"text": "hai chỉ vàng"}, "expected": {"phan": "20"}},
    {"id": "UTCID04", "type": "B", "scenario": "Half a chỉ", "input": {"text": "nửa chỉ vàng"}, "expected": {"phan": "5"}},
    {"id": "UTCID05", "type": "B", "scenario": "Two and a half chỉ", "input": {"text": "2 chỉ rưỡi vàng"}, "expected": {"phan": "25"}},
    {"id": "UTCID06", "type": "B", "scenario": "Decimal comma 0,5 chỉ", "input": {"text": "0,5 chỉ vàng"}, "expected": {"phan": "5"}},
    {"id": "UTCID07", "type": "B", "scenario": "Smallest unit one phân", "input": {"text": "1 phân vàng"}, "expected": {"phan": "1"}},
    {"id": "UTCID08", "type": "A", "scenario": "0,25 chỉ is not a whole phân", "input": {"text": "0,25 chỉ vàng"}, "expected": {"phan": "None"}},
    {"id": "UTCID09", "type": "A", "scenario": "Two different quantities", "input": {"text": "1 chỉ vàng và 2 chỉ vàng"}, "expected": {"phan": "None"}},
    {"id": "UTCID10", "type": "A", "scenario": "Gold without a quantity", "input": {"text": "mua vàng"}, "expected": {"phan": "None"}},
    {"id": "UTCID11", "type": "A", "scenario": "Wrong accents are not gold", "input": {"text": "2 chị em"}, "expected": {"phan": "None"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_find_gold_phan_report_case(case):
    e = case["expected"]["phan"]
    assert find_gold_phan(case["input"]["text"]) == (None if e == "None" else int(e))
