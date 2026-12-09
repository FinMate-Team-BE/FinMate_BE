"""Unit report Function491: amount_normalizer.find_amounts — every money amount in a sentence, in order."""

import pytest

from app.services.amount_normalizer import find_amounts

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "One amount with the k short form", "input": {"text": "ăn phở 45k"}, "expected": {"values": "45000", "assumed": "False"}},
    {"id": "UTCID02", "type": "N", "scenario": "Two amounts in one sentence keep their order", "input": {"text": "ăn cơm 20k, uống nước 10k"}, "expected": {"values": "20000,10000", "assumed": "False,False"}},
    {"id": "UTCID03", "type": "N", "scenario": "Amount written in words with a unit", "input": {"text": "hai trăm nghìn"}, "expected": {"values": "200000", "assumed": "False"}},
    {"id": "UTCID04", "type": "B", "scenario": "Decimal comma with million short form", "input": {"text": "1,5tr tiền nhà"}, "expected": {"values": "1500000", "assumed": "False"}},
    {"id": "UTCID05", "type": "B", "scenario": "Quantity before the item is not money", "input": {"text": "mua 2 lít sữa 50k"}, "expected": {"values": "50000", "assumed": "False"}},
    {"id": "UTCID06", "type": "B", "scenario": "Spoken number without a unit is marked as assumed", "input": {"text": "năm mươi"}, "expected": {"values": "50", "assumed": "True"}},
    {"id": "UTCID07", "type": "B", "scenario": "Slang word for billion", "input": {"text": "1 tỏi"}, "expected": {"values": "1000000000", "assumed": "False"}},
    {"id": "UTCID08", "type": "A", "scenario": "A percentage is not money", "input": {"text": "giảm năm mươi phần trăm"}, "expected": {"values": "", "assumed": ""}},
    {"id": "UTCID09", "type": "A", "scenario": "Text without numbers", "input": {"text": "hôm nay trời đẹp"}, "expected": {"values": "", "assumed": ""}},
    {"id": "UTCID10", "type": "A", "scenario": "Empty text", "input": {"text": ""}, "expected": {"values": "", "assumed": ""}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_find_amounts_report_case(case):
    e = case["expected"]

    result = find_amounts(case["input"]["text"])

    assert ",".join(str(m.value) for m in result) == e["values"]
    assert ",".join(str(m.assumed) for m in result) == e["assumed"]
