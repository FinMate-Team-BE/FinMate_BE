"""Unit report Function511: notification_vocab.financial_signals — count of balance-change markers, each counted once."""

import pytest

from app.services.notification_vocab import financial_signals

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Bank template with several markers", "input": {"text": "gd: -50,000vnd so du 1,000,000"}, "expected": {"count": 3}},
    {"id": "UTCID02", "type": "N", "scenario": "Balance line with a transaction", "input": {"text": "tk 123 so du 2,000,000 gd +100,000vnd luc 10:00"}, "expected": {"count": 2}},
    {"id": "UTCID03", "type": "B", "scenario": "Overlapping phrases each count once", "input": {"text": "thanh toan thanh cong"}, "expected": {"count": 2}},
    {"id": "UTCID04", "type": "B", "scenario": "Same marker repeated counts once", "input": {"text": "so du so du so du"}, "expected": {"count": 1}},
    {"id": "UTCID05", "type": "A", "scenario": "OTP text has no marker", "input": {"text": "ma otp cua ban la 123456"}, "expected": {"count": 0}},
    {"id": "UTCID06", "type": "A", "scenario": "Empty text", "input": {"text": ""}, "expected": {"count": 0}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_financial_signals_report_case(case):
    assert financial_signals(case["input"]["text"]) == case["expected"]["count"]
