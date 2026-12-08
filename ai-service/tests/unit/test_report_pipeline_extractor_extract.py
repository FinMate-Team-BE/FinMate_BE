"""Unit report Function488: Extractor.extract — a provider pattern wins; otherwise the generic reader; non-money text gives None."""

import pytest

from app.pipeline.stages.extractor import Extractor

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "MB Bank QR payment matches its pattern", "input": {"package": "com.mbmobile", "body": "TK 0123456789|GD: -75,000VND 09/09/2026 10:28|SD: 2,500,000VND|ND: TT QR HIGHLANDS COFFEE", "title": "null"}, "expected": {"amount": 75000, "type": "debit", "merchant": "HIGHLANDS COFFEE", "confidence": 0.98}},
    {"id": "UTCID02", "type": "N", "scenario": "MB Bank incoming transfer matches its pattern", "input": {"package": "com.mbmobile", "body": "TK 0123456789|GD: +1,200,000VND 09/09/2026 08:00|SD: 3,700,000VND|ND: NGUYEN VAN A chuyen tien", "title": "null"}, "expected": {"amount": 1200000, "type": "credit", "merchant": "NGUYEN VAN A", "confidence": 0.98}},
    {"id": "UTCID03", "type": "N", "scenario": "Unknown app falls back to the generic reader", "input": {"package": "com.unknown.app", "body": "trưa nay ăn phở 45k ở Phở Thìn", "title": "null"}, "expected": {"amount": 45000, "type": "debit", "merchant": "Phở Thìn", "confidence": 0.7}},
    {"id": "UTCID04", "type": "B", "scenario": "Generic reader treats salary words as money in", "input": {"package": "com.unknown.app", "body": "nhận lương tháng 9 15tr từ công ty ABC", "title": "null"}, "expected": {"amount": 15000000, "type": "credit", "merchant": "công ty ABC", "confidence": 0.7}},
    {"id": "UTCID05", "type": "B", "scenario": "Body with only an amount uses the title for direction", "input": {"package": "com.unknown.app", "body": "50,000 VND", "title": "Nhan tien"}, "expected": {"amount": 50000, "type": "credit", "merchant": "null", "confidence": 0.6}},
    {"id": "UTCID06", "type": "A", "scenario": "Known bank app with text that has no money", "input": {"package": "com.mbmobile", "body": "hôm nay trời đẹp", "title": "null"}, "expected": {"result": "None"}},
    {"id": "UTCID07", "type": "A", "scenario": "Unknown app with text that has no money", "input": {"package": "com.unknown.app", "body": "hôm nay trời đẹp", "title": "null"}, "expected": {"result": "None"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_extract_report_case(case, matcher, now):
    i, e = case["input"], case["expected"]
    title = None if i["title"] == "null" else i["title"]

    result = Extractor(matcher).extract(i["package"], i["body"], now, title)

    if e.get("result") == "None":
        assert result is None
        return
    merchant = None if e["merchant"] == "null" else e["merchant"]
    assert (result.amount_cents, result.transaction_type.value, result.merchant_name) == (e["amount"], e["type"], merchant)
    assert result.confidence == pytest.approx(e["confidence"])
