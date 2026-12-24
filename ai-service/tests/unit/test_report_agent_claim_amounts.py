"""Unit report Function471: claim_amounts — every money amount in a sentence; years, dates, legal numbers and small numbers are not money."""

import pytest

from app.agent.verifier import claim_amounts

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Amount with the đồng unit", "input": {"text": "Bạn còn 1.500.000 đồng"}, "expected": {"amounts": "1500000"}},
    {"id": "UTCID02", "type": "N", "scenario": "Amounts written in words and short units", "input": {"text": "Giá 600 triệu, đã có 75k"}, "expected": {"amounts": "75000|600000000"}},
    {"id": "UTCID03", "type": "N", "scenario": "A plain number without unit still counts", "input": {"text": "Số dư là 1500000"}, "expected": {"amounts": "1500000"}},
    {"id": "UTCID04", "type": "N", "scenario": "Decimal million", "input": {"text": "Mỗi tháng cần góp 1,5 triệu"}, "expected": {"amounts": "1500000"}},
    {"id": "UTCID05", "type": "B", "scenario": "1,000 VND is the smallest amount", "input": {"text": "Phí 1.000 đồng"}, "expected": {"amounts": "1000"}},
    {"id": "UTCID06", "type": "B", "scenario": "999 VND is not an amount", "input": {"text": "Phí 999 đồng"}, "expected": {"amounts": ""}},
    {"id": "UTCID07", "type": "B", "scenario": "A year after năm is not money", "input": {"text": "Kế hoạch năm 2026"}, "expected": {"amounts": ""}},
    {"id": "UTCID08", "type": "B", "scenario": "Dates are not money", "input": {"text": "Từ 31/10/2026 đến 2026-12-31"}, "expected": {"amounts": ""}},
    {"id": "UTCID09", "type": "B", "scenario": "A legal document number is not money", "input": {"text": "Theo Nghị định 188/2025/NĐ-CP mức đóng là 1.500.000 đồng"}, "expected": {"amounts": "1500000"}},
    {"id": "UTCID10", "type": "A", "scenario": "Months and percentages are not money", "input": {"text": "Trong 24 tháng, tiết kiệm 20%"}, "expected": {"amounts": ""}},
    {"id": "UTCID11", "type": "A", "scenario": "Empty text has no amount", "input": {"text": ""}, "expected": {"amounts": ""}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_claim_amounts_report_case(case):
    amounts = claim_amounts(case["input"]["text"])

    assert "|".join(str(a) for a in sorted(amounts)) == case["expected"]["amounts"]
