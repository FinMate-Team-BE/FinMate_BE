"""Unit report Function510: notification_vocab.has_non_financial_marker — OTP, promotion and greeting texts are not transactions."""

import pytest

from app.services.notification_vocab import has_non_financial_marker

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "OTP message", "input": {"text": "ma otp cua ban la 123456"}, "expected": {"marker": True}},
    {"id": "UTCID02", "type": "N", "scenario": "Promotion", "input": {"text": "khuyen mai giam 50%"}, "expected": {"marker": True}},
    {"id": "UTCID03", "type": "N", "scenario": "Balance change", "input": {"text": "gd: -50,000vnd so du 1,000,000"}, "expected": {"marker": False}},
    {"id": "UTCID04", "type": "B", "scenario": "Marker is the whole text", "input": {"text": "otp"}, "expected": {"marker": True}},
    {"id": "UTCID05", "type": "B", "scenario": "Accented marker", "input": {"text": "chúc mừng năm mới quý khách"}, "expected": {"marker": True}},
    {"id": "UTCID06", "type": "A", "scenario": "Plain greeting without a marker", "input": {"text": "xin chao"}, "expected": {"marker": False}},
    {"id": "UTCID07", "type": "A", "scenario": "Empty text", "input": {"text": ""}, "expected": {"marker": False}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_has_non_financial_marker_report_case(case):
    assert has_non_financial_marker(case["input"]["text"]) is case["expected"]["marker"]
