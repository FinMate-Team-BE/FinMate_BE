"""Unit report Function501: gold_quantity.mentions_gold — a gold quantity or 'mua' right before the gold word."""

import pytest

from app.services.gold_quantity import mentions_gold

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Quantity with unit and gold word", "input": {"text": "mua 2 chỉ vàng"}, "expected": {"mentions": True}},
    {"id": "UTCID02", "type": "N", "scenario": "'mua' before the gold word without a quantity", "input": {"text": "mua vàng"}, "expected": {"mentions": True}},
    {"id": "UTCID03", "type": "N", "scenario": "Typed without accents", "input": {"text": "mua 2 chi vang"}, "expected": {"mentions": True}},
    {"id": "UTCID04", "type": "B", "scenario": "Quantity after the gold word", "input": {"text": "mua vàng 2 chỉ"}, "expected": {"mentions": True}},
    {"id": "UTCID05", "type": "B", "scenario": "Two different quantities without 'mua' are not counted", "input": {"text": "1 chỉ vàng và 2 chỉ vàng"}, "expected": {"mentions": False}},
    {"id": "UTCID06", "type": "A", "scenario": "Red wine 'vang đỏ' is not gold", "input": {"text": "vang đỏ"}, "expected": {"mentions": False}},
    {"id": "UTCID07", "type": "A", "scenario": "Milk skin 'váng sữa' is not gold", "input": {"text": "váng sữa"}, "expected": {"mentions": False}},
    {"id": "UTCID08", "type": "A", "scenario": "'2 chị em' is not a unit", "input": {"text": "2 chị em"}, "expected": {"mentions": False}},
    {"id": "UTCID09", "type": "A", "scenario": "Empty text", "input": {"text": ""}, "expected": {"mentions": False}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_mentions_gold_report_case(case):
    assert mentions_gold(case["input"]["text"]) is case["expected"]["mentions"]
