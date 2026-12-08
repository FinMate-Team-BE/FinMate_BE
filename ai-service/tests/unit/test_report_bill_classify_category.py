"""Unit report Function473: classify_category_detailed — brand > merchant keyword > body brand > products > body keyword > model > other."""

import pytest

from app.bill.classifier import classify_category_detailed
from app.core import confidence

MIN_PROB = confidence.get("bill.min_model_prob")
MAX_MODEL = confidence.get("bill.max_model")

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "A brand in the store name wins", "input": {"merchant": "Highlands Coffee", "lines": "", "model": "none", "prob": "0.0"}, "expected": {"category": "dining", "source": "brand", "confidence": "bill.brand_in_merchant"}},
    {"id": "UTCID02", "type": "N", "scenario": "A keyword in the store name", "input": {"merchant": "BENHVIEN QUANY103", "lines": "Tong chi phi", "model": "none", "prob": "0.0"}, "expected": {"category": "healthcare", "source": "keyword", "confidence": "bill.keyword_in_merchant"}},
    {"id": "UTCID03", "type": "N", "scenario": "Most item lines are medicine", "input": {"merchant": "null", "lines": "Paracetamol 500mg|Vitamin C|Khau trang y te", "model": "none", "prob": "0.0"}, "expected": {"category": "healthcare", "source": "product", "confidence": "bill.product_majority"}},
    {"id": "UTCID04", "type": "N", "scenario": "The model suggests a category under the cap", "input": {"merchant": "Qwerty Zzz", "lines": "Abc 12", "model": "shopping", "prob": "0.95"}, "expected": {"category": "shopping", "source": "model", "confidence": "model"}},
    {"id": "UTCID05", "type": "B", "scenario": "A grocery store name beats a same-named pharmacy chain", "input": {"merchant": "BÁCH HÓA MINI AN KHANG", "lines": "Sua tuoi Vinamilk 1L", "model": "none", "prob": "0.0"}, "expected": {"category": "groceries", "source": "keyword", "confidence": "bill.keyword_in_merchant"}},
    {"id": "UTCID06", "type": "B", "scenario": "A single item line is a plurality, not a majority", "input": {"merchant": "null", "lines": "Paracetamol 500mg", "model": "none", "prob": "0.0"}, "expected": {"category": "healthcare", "source": "product", "confidence": "bill.product_plurality"}},
    {"id": "UTCID07", "type": "B", "scenario": "Model probability exactly at the minimum is accepted", "input": {"merchant": "Qwerty Zzz", "lines": "Abc 13", "model": "shopping", "prob": "minimum"}, "expected": {"category": "shopping", "source": "model", "confidence": "model"}},
    {"id": "UTCID08", "type": "B", "scenario": "Model probability below the minimum is ignored", "input": {"merchant": "Qwerty Zzz", "lines": "Abc 14", "model": "shopping", "prob": "minimum - 0.01"}, "expected": {"category": "other", "source": "none", "confidence": "zero"}},
    {"id": "UTCID09", "type": "B", "scenario": "A model answer of other is ignored", "input": {"merchant": "Qwerty Zzz", "lines": "Abc 15", "model": "other", "prob": "0.99"}, "expected": {"category": "other", "source": "none", "confidence": "zero"}},
    {"id": "UTCID10", "type": "A", "scenario": "Nothing recognisable and no model is other", "input": {"merchant": "Qwerty Zzz", "lines": "Abc 12|Tong 50.000", "model": "none", "prob": "0.0"}, "expected": {"category": "other", "source": "none", "confidence": "zero"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_classify_category_report_case(case):
    i, e = case["input"], case["expected"]
    prob = {"minimum": MIN_PROB, "minimum - 0.01": round(MIN_PROB - 0.01, 4)}.get(i["prob"]) or float(i["prob"])
    calls: list[tuple] = []

    def predict(merchant, lines):
        calls.append((merchant, lines))
        return i["model"], prob

    merchant = None if i["merchant"] == "null" else i["merchant"]
    lines = [line for line in i["lines"].split("|") if line]

    category, source, score = classify_category_detailed(merchant, lines, None if i["model"] == "none" else predict)

    assert (category, source) == (e["category"], e["source"])
    expected_score = {"zero": 0.0, "model": round(min(prob, MAX_MODEL), 2)}.get(e["confidence"]) if e["confidence"] in ("zero", "model") else confidence.get(e["confidence"])
    assert score == expected_score
    assert len(calls) == (1 if i["model"] != "none" else 0)
