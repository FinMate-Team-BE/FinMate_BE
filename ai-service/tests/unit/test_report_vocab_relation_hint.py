"""Unit report Function512: notification_vocab.relation_hint — refund or reversal hint for money in; cashback and debt give none."""

import pytest

from app.services.notification_vocab import relation_hint

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Order refund", "input": {"text": "hoan tien don hang shopee"}, "expected": {"hint": "refund"}},
    {"id": "UTCID02", "type": "N", "scenario": "Reversed transaction", "input": {"text": "dao giao dich"}, "expected": {"hint": "reversal"}},
    {"id": "UTCID03", "type": "B", "scenario": "Accented refund phrase", "input": {"text": "hoàn tiền đơn hàng"}, "expected": {"hint": "refund"}},
    {"id": "UTCID04", "type": "B", "scenario": "Promotion refund is cashback, not a refund", "input": {"text": "hoan tien khuyen mai"}, "expected": {"hint": "None"}},
    {"id": "UTCID05", "type": "B", "scenario": "Longer debt phrase beats 'hoan tien'", "input": {"text": "hoan tien muon"}, "expected": {"hint": "None"}},
    {"id": "UTCID06", "type": "A", "scenario": "Cashback", "input": {"text": "cashback 5%"}, "expected": {"hint": "None"}},
    {"id": "UTCID07", "type": "A", "scenario": "Salary", "input": {"text": "luong thang 9"}, "expected": {"hint": "None"}},
    {"id": "UTCID08", "type": "A", "scenario": "Empty text", "input": {"text": ""}, "expected": {"hint": "None"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_relation_hint_report_case(case):
    e = case["expected"]["hint"]
    assert relation_hint(case["input"]["text"]) == (None if e == "None" else e)
