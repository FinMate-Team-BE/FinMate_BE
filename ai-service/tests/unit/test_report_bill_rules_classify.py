"""Unit report Function479: classify_by_rules — backend brand > classifier result > item vote for family/education; capped at bill.max_result."""

import pytest

from app.bill.rules_classify import classify_by_rules

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "A brand outside the 9 bill groups returns its backend slug", "input": {"merchant": "Con Cưng Mẹ và Bé", "lines": ""}, "expected": {"slug": "family", "local": "none", "source": "brand", "confidence": "0.8"}},
    {"id": "UTCID02", "type": "N", "scenario": "A store brand maps its group to the backend slug", "input": {"merchant": "Highlands Coffee", "lines": ""}, "expected": {"slug": "food", "local": "dining", "source": "brand", "confidence": "0.8"}},
    {"id": "UTCID03", "type": "N", "scenario": "A store-name keyword maps healthcare to health", "input": {"merchant": "BENHVIEN QUANY103", "lines": "Tong chi phi"}, "expected": {"slug": "health", "local": "healthcare", "source": "keyword", "confidence": "0.75"}},
    {"id": "UTCID04", "type": "N", "scenario": "Baby items vote for family", "input": {"merchant": "null", "lines": "Sữa bột Similac|Tã Bobby|Bình sữa Pigeon"}, "expected": {"slug": "family", "local": "none", "source": "product", "confidence": "0.7"}},
    {"id": "UTCID05", "type": "N", "scenario": "School items vote for education", "input": {"merchant": "null", "lines": "Bút bi Thiên Long|Vở ô ly|Thước kẻ"}, "expected": {"slug": "education", "local": "none", "source": "product", "confidence": "0.7"}},
    {"id": "UTCID06", "type": "B", "scenario": "A backend brand seen only in the bill body", "input": {"merchant": "Qwerty", "lines": "www.conthuong.vn|kids plaza"}, "expected": {"slug": "family", "local": "none", "source": "brand", "confidence": "0.7"}},
    {"id": "UTCID07", "type": "B", "scenario": "Medicine items keep the 9-group result", "input": {"merchant": "null", "lines": "Paracetamol 500mg|Vitamin C"}, "expected": {"slug": "health", "local": "healthcare", "source": "product", "confidence": "0.7"}},
    {"id": "UTCID08", "type": "A", "scenario": "Nothing recognised returns no category", "input": {"merchant": "Qwerty Zzz", "lines": "Abc 12"}, "expected": {"slug": "none", "local": "none", "source": "none", "confidence": "0.0"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_classify_by_rules_report_case(case):
    i, e = case["input"], case["expected"]
    merchant = None if i["merchant"] == "null" else i["merchant"]

    result = classify_by_rules(merchant, [line for line in i["lines"].split("|") if line])

    assert (result.category_slug or "none", result.local_category or "none", result.source) == (e["slug"], e["local"], e["source"])
    assert result.confidence == float(e["confidence"])
