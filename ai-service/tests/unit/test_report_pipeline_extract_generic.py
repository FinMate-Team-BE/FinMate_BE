"""Unit report Function489: extract_generic — reads amount, direction, merchant and time from free text."""

from datetime import datetime, timedelta, timezone

import pytest

from app.pipeline.stages.extractor import extract_generic

NOW = datetime(2026, 9, 9, 12, 0, tzinfo=timezone.utc)

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Payment with a time in the text", "input": {"body": "Thanh toan 99,000 VND luc 10:15 09/09/2026", "title": "null"}, "expected": {"amount": 99000, "type": "debit", "merchant": "null", "time": "2026-09-09T10:15:00+07:00", "confidence": 0.6}},
    {"id": "UTCID02", "type": "N", "scenario": "Transfer names the receiver", "input": {"body": "Chuyen 1.000 VND cho Nguyen Van A", "title": "null"}, "expected": {"amount": 1000, "type": "debit", "merchant": "Nguyen Van A", "time": "received", "confidence": 0.7}},
    {"id": "UTCID03", "type": "N", "scenario": "Plus sign means money in", "input": {"body": "GD: +50,000VND ND: abc", "title": "null"}, "expected": {"amount": 50000, "type": "credit", "merchant": "null", "time": "received", "confidence": 0.6}},
    {"id": "UTCID04", "type": "B", "scenario": "Only an amount, direction comes from the title", "input": {"body": "50,000 VND", "title": "Nhan tien"}, "expected": {"amount": 50000, "type": "credit", "merchant": "null", "time": "received", "confidence": 0.6}},
    {"id": "UTCID05", "type": "B", "scenario": "Spoken short form 45k", "input": {"body": "trưa nay ăn phở 45k ở Phở Thìn", "title": "null"}, "expected": {"amount": 45000, "type": "debit", "merchant": "Phở Thìn", "time": "received", "confidence": 0.7}},
    {"id": "UTCID06", "type": "A", "scenario": "Text without money", "input": {"body": "hôm nay trời đẹp", "title": "null"}, "expected": {"result": "None"}},
    {"id": "UTCID07", "type": "A", "scenario": "Empty text", "input": {"body": "", "title": "null"}, "expected": {"result": "None"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_extract_generic_report_case(case):
    i, e = case["input"], case["expected"]
    title = None if i["title"] == "null" else i["title"]

    result = extract_generic(i["body"], NOW, title)

    if e.get("result") == "None":
        assert result is None
        return
    merchant = None if e["merchant"] == "null" else e["merchant"]
    assert (result.amount_cents, result.transaction_type.value, result.merchant_name) == (e["amount"], e["type"], merchant)
    when = NOW if e["time"] == "received" else datetime.fromisoformat(e["time"])
    assert result.transacted_at == when
    assert result.confidence == pytest.approx(e["confidence"])
