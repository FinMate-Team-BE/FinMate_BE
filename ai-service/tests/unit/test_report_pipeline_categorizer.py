"""Unit report Function486: Categorizer.categorize — credit is income; dictionary before model; model slug outside the taxonomy falls back to the rule."""

import pytest

from app.core import confidence
from app.core.enums import ExtractionMethod, TransactionType
from app.pipeline.stages.categorizer import Categorizer

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Money in is always income", "input": {"merchant": "Highlands Coffee", "description": "null", "tx": "credit", "model": "none"}, "expected": {"category": "income", "method": "rule", "confidence": "categorizer.credit_income"}},
    {"id": "UTCID02", "type": "N", "scenario": "A known store matches the dictionary", "input": {"merchant": "Bamboo Airways", "description": "null", "tx": "debit", "model": "shopping"}, "expected": {"category": "transport", "method": "rule", "confidence": "categorizer.lexicon_hit"}},
    {"id": "UTCID03", "type": "N", "scenario": "An unknown store is predicted by the model", "input": {"merchant": "Cua Hang Zzz", "description": "null", "tx": "debit", "model": "shopping"}, "expected": {"category": "shopping", "method": "model", "confidence": "0.77"}},
    {"id": "UTCID04", "type": "B", "scenario": "A dictionary phrase in the description with accents", "input": {"merchant": "null", "description": "nạp điện thoại tháng 12", "tx": "debit", "model": "none"}, "expected": {"category": "bills", "method": "rule", "confidence": "categorizer.lexicon_hit"}},
    {"id": "UTCID05", "type": "B", "scenario": "A model slug outside the taxonomy falls back to the rule", "input": {"merchant": "Cua Hang Zzz", "description": "null", "tx": "debit", "model": "groceries"}, "expected": {"category": "other", "method": "rule", "confidence": "categorizer.fallback"}},
    {"id": "UTCID06", "type": "B", "scenario": "No model and no dictionary match", "input": {"merchant": "Cua Hang Zzz", "description": "null", "tx": "debit", "model": "none"}, "expected": {"category": "other", "method": "rule", "confidence": "categorizer.fallback"}},
    {"id": "UTCID07", "type": "A", "scenario": "No merchant and no description", "input": {"merchant": "null", "description": "null", "tx": "debit", "model": "shopping"}, "expected": {"category": "other", "method": "rule", "confidence": "categorizer.empty_text"}},
    {"id": "UTCID08", "type": "A", "scenario": "Only spaces", "input": {"merchant": "  ", "description": " ", "tx": "debit", "model": "shopping"}, "expected": {"category": "other", "method": "rule", "confidence": "categorizer.empty_text"}},
]


class FakeModel:
    version = "cat-1.2.0"

    def __init__(self, slug):
        self.slug = slug
        self.seen: list[str] = []

    def predict(self, text):
        self.seen.append(text)
        return self.slug, 0.77


class FakeRegistry:
    def __init__(self, model):
        self.model = model

    def get(self, stage):
        return self.model


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_categorize_report_case(case):
    i, e = case["input"], case["expected"]
    model = None if i["model"] == "none" else FakeModel(i["model"])
    text = lambda k: None if i[k] == "null" else i[k]

    result = Categorizer(FakeRegistry(model)).categorize(text("merchant"), text("description"), TransactionType(i["tx"]))

    assert (result.category_slug, result.method) == (e["category"], ExtractionMethod(e["method"]))
    expected = float(e["confidence"]) if e["confidence"][0].isdigit() else confidence.get(e["confidence"])
    assert result.confidence == expected
    assert (result.model_version == FakeModel.version) == (e["method"] == "model")
