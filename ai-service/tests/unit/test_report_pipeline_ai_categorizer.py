"""Unit report Function485: categorize_with_ai — only an unmatched rule result of a debit narrative goes to the AI, scrubbed; failures keep the rule result."""

import pytest

from app.core import confidence
from app.core.enums import ExtractionMethod, TransactionType
from app.pipeline.stages.ai_categorizer import AiDeps, categorize_with_ai
from app.pipeline.stages.categorizer import CategorizationOutcome
from app.pipeline.stages.extractor import ExtractionOutcome
from tests.unit.test_item_classifier import FakeGemini, FakeKnowledge

OUTCOMES = {
    "rule-other": CategorizationOutcome("other", 0.3, ExtractionMethod.RULE),
    "rule-food": CategorizationOutcome("food", 0.9, ExtractionMethod.RULE),
    "model-other": CategorizationOutcome("other", 0.6, ExtractionMethod.MODEL, "m-1"),
}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "An unmatched debit narrative is categorized by the AI", "input": {"description": "mua quan ao", "allowAi": True, "deps": True, "outcome": "rule-other", "tx": "debit", "narrative": True, "ai": "shopping"}, "expected": {"category": "shopping", "confidence": "ai", "sent": "mua quan ao"}},
    {"id": "UTCID02", "type": "N", "scenario": "Account numbers and amounts are removed before sending", "input": {"description": "ck 0123456789 mua quan ao 150.000d", "allowAi": True, "deps": True, "outcome": "rule-other", "tx": "debit", "narrative": True, "ai": "shopping"}, "expected": {"category": "shopping", "confidence": "ai", "sent": "ck mua quan ao"}},
    {"id": "UTCID03", "type": "B", "scenario": "Without AI consent nothing is sent", "input": {"description": "mua quan ao", "allowAi": False, "deps": True, "outcome": "rule-other", "tx": "debit", "narrative": True, "ai": "shopping"}, "expected": {"category": "other", "confidence": "kept", "sent": ""}},
    {"id": "UTCID04", "type": "B", "scenario": "Without AI dependencies nothing is sent", "input": {"description": "mua quan ao", "allowAi": True, "deps": False, "outcome": "rule-other", "tx": "debit", "narrative": True, "ai": "shopping"}, "expected": {"category": "other", "confidence": "kept", "sent": ""}},
    {"id": "UTCID05", "type": "B", "scenario": "A rule that matched is kept", "input": {"description": "mua quan ao", "allowAi": True, "deps": True, "outcome": "rule-food", "tx": "debit", "narrative": True, "ai": "shopping"}, "expected": {"category": "food", "confidence": "kept", "sent": ""}},
    {"id": "UTCID06", "type": "B", "scenario": "A model decision of other is kept", "input": {"description": "mua quan ao", "allowAi": True, "deps": True, "outcome": "model-other", "tx": "debit", "narrative": True, "ai": "shopping"}, "expected": {"category": "other", "confidence": "kept", "sent": ""}},
    {"id": "UTCID07", "type": "B", "scenario": "A credit is never sent", "input": {"description": "mua quan ao", "allowAi": True, "deps": True, "outcome": "rule-other", "tx": "credit", "narrative": True, "ai": "shopping"}, "expected": {"category": "other", "confidence": "kept", "sent": ""}},
    {"id": "UTCID08", "type": "B", "scenario": "A description that is not a narrative is not sent", "input": {"description": "mua quan ao", "allowAi": True, "deps": True, "outcome": "rule-other", "tx": "debit", "narrative": False, "ai": "shopping"}, "expected": {"category": "other", "confidence": "kept", "sent": ""}},
    {"id": "UTCID09", "type": "B", "scenario": "A health purchase is never sent", "input": {"description": "mua vi thuoc ha sot", "allowAi": True, "deps": True, "outcome": "rule-other", "tx": "debit", "narrative": True, "ai": "shopping"}, "expected": {"category": "other", "confidence": "kept", "sent": ""}},
    {"id": "UTCID10", "type": "B", "scenario": "A description that is only an amount is not sent", "input": {"description": "50,000", "allowAi": True, "deps": True, "outcome": "rule-other", "tx": "debit", "narrative": True, "ai": "shopping"}, "expected": {"category": "other", "confidence": "kept", "sent": ""}},
    {"id": "UTCID11", "type": "A", "scenario": "An AI failure keeps the rule result", "input": {"description": "mua quan ao", "allowAi": True, "deps": True, "outcome": "rule-other", "tx": "debit", "narrative": True, "ai": "fail"}, "expected": {"category": "other", "confidence": "kept", "sent": "mua quan ao"}},
    {"id": "UTCID12", "type": "A", "scenario": "An AI answer of income is ignored", "input": {"description": "nhan tien thuong", "allowAi": True, "deps": True, "outcome": "rule-other", "tx": "debit", "narrative": True, "ai": "income"}, "expected": {"category": "other", "confidence": "kept", "sent": "nhan tien thuong"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_categorize_with_ai_report_case(case):
    i, e = case["input"], case["expected"]
    gemini = FakeGemini(lambda name: i["ai"], fail=i["ai"] == "fail")
    deps = AiDeps(gemini, FakeKnowledge(), "LUAT") if i["deps"] else None
    tx = TransactionType.DEBIT if i["tx"] == "debit" else TransactionType.CREDIT
    extraction = ExtractionOutcome(amount_cents=150_000, transaction_type=tx, merchant_name=None, description=i["description"], transacted_at=None,
                                   balance_after_cents=None, confidence=0.9, method=ExtractionMethod.RULE, matched_pattern_name=None,
                                   description_is_narrative=i["narrative"])
    outcome = OUTCOMES[i["outcome"]]

    result = await categorize_with_ai(outcome, extraction, i["allowAi"], deps, timeout=1.0)

    assert result.category_slug == e["category"]
    if e["confidence"] == "kept":
        assert result == outcome
    else:
        assert (result.confidence, result.method) == (confidence.get("categorizer.ai"), ExtractionMethod.RULE)
    assert gemini.calls == ([[e["sent"]]] if e["sent"] else [])
