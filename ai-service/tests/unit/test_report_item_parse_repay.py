"""Unit report Function505: item_parser.parse_repay — a repayment sentence becomes a loan 'repay' suggestion."""

import pytest

from app.services.item_parser import parse_repay

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Someone repaid me", "input": {"text": "bạn An đã trả cho tôi 500k"}, "expected": {"amount": "500000", "direction": "lend", "who": "Bạn An"}},
    {"id": "UTCID02", "type": "N", "scenario": "I repaid someone", "input": {"text": "tôi trả An 300k"}, "expected": {"amount": "300000", "direction": "borrow", "who": "An"}},
    {"id": "UTCID03", "type": "N", "scenario": "Short form 'An trả tôi'", "input": {"text": "An trả tôi 200k"}, "expected": {"amount": "200000", "direction": "lend", "who": "An"}},
    {"id": "UTCID04", "type": "B", "scenario": "Typed without accents", "input": {"text": "ban An da tra cho toi 500k"}, "expected": {"amount": "500000", "direction": "lend", "who": "Ban An"}},
    {"id": "UTCID05", "type": "B", "scenario": "Name with a kinship word is not read as a repayment", "input": {"text": "tôi trả chị Lan 1 triệu"}, "expected": {"amount": "None", "direction": "", "who": ""}},
    {"id": "UTCID06", "type": "A", "scenario": "No person named", "input": {"text": "trả tôi 500k"}, "expected": {"amount": "None", "direction": "", "who": ""}},
    {"id": "UTCID07", "type": "A", "scenario": "No amount", "input": {"text": "tôi trả An"}, "expected": {"amount": "None", "direction": "", "who": ""}},
    {"id": "UTCID08", "type": "A", "scenario": "Amount without a unit is not trusted", "input": {"text": "tôi trả An năm mươi"}, "expected": {"amount": "None", "direction": "", "who": ""}},
    {"id": "UTCID09", "type": "A", "scenario": "Ordinary spending sentence", "input": {"text": "ăn phở 45k"}, "expected": {"amount": "None", "direction": "", "who": ""}},
    {"id": "UTCID10", "type": "A", "scenario": "Empty text", "input": {"text": ""}, "expected": {"amount": "None", "direction": "", "who": ""}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_parse_repay_report_case(case):
    e = case["expected"]

    draft = parse_repay(case["input"]["text"])

    if e["amount"] == "None":
        assert draft is None
        return
    assert (draft.kind, draft.operation, draft.amount, draft.direction, draft.counterparty) == ("loan", "repay", int(e["amount"]), e["direction"], e["who"])
