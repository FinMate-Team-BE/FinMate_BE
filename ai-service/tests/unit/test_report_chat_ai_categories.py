"""Unit report Function493: chat_ai.apply_ai_categories — AI decides product categories first; any difference from the rule needs confirmation."""

import asyncio
from datetime import UTC, datetime

import pytest

from app.services.chat_ai import apply_ai_categories
from app.services.transaction_parser import parse_chat
from tests.unit.test_item_classifier import FakeGemini, FakeKnowledge

NOW = datetime(2026, 10, 15, 10, 0, tzinfo=UTC)

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "AI disagrees with the rule", "input": {"text": "ăn phở 45k", "ai": "entertainment", "allowAi": True, "cache": "none"}, "expected": {"category": "entertainment", "source": "ai", "autoSave": False, "aiCalls": 1}},
    {"id": "UTCID02", "type": "N", "scenario": "AI agrees with the rule", "input": {"text": "ăn phở 45k", "ai": "food", "allowAi": True, "cache": "none"}, "expected": {"category": "food", "source": "rule", "autoSave": True, "aiCalls": 1}},
    {"id": "UTCID03", "type": "N", "scenario": "AI fills a product the rule does not know", "input": {"text": "mua ổ cắm điện 60k", "ai": "shopping", "allowAi": True, "cache": "none"}, "expected": {"category": "shopping", "source": "ai", "autoSave": False, "aiCalls": 1}},
    {"id": "UTCID04", "type": "B", "scenario": "A remembered answer is used without calling AI", "input": {"text": "mua ổ cắm điện 60k", "ai": "food", "allowAi": True, "cache": "mua o cam dien=shopping"}, "expected": {"category": "shopping", "source": "cache", "autoSave": False, "aiCalls": 0}},
    {"id": "UTCID05", "type": "B", "scenario": "Medicine is never sent to AI", "input": {"text": "mua vỉ thuốc hạ sốt 20k", "ai": "shopping", "allowAi": True, "cache": "none"}, "expected": {"category": "health", "source": "rule", "autoSave": "any", "aiCalls": 0}},
    {"id": "UTCID06", "type": "B", "scenario": "Income is not a product", "input": {"text": "nhận lương 15 triệu", "ai": "shopping", "allowAi": True, "cache": "none"}, "expected": {"category": "null", "source": "any", "autoSave": "any", "aiCalls": 0}},
    {"id": "UTCID07", "type": "A", "scenario": "No AI consent keeps the rule", "input": {"text": "ăn phở 45k", "ai": "entertainment", "allowAi": False, "cache": "none"}, "expected": {"category": "food", "source": "rule", "autoSave": True, "aiCalls": 0}},
    {"id": "UTCID08", "type": "A", "scenario": "AI error keeps the rule", "input": {"text": "ăn phở 45k", "ai": "fail", "allowAi": True, "cache": "none"}, "expected": {"category": "food", "source": "rule", "autoSave": True, "aiCalls": 1}},
    {"id": "UTCID09", "type": "A", "scenario": "AI slower than the time limit keeps the rule", "input": {"text": "ăn phở 45k", "ai": "slow", "allowAi": True, "cache": "none"}, "expected": {"category": "food", "source": "rule", "autoSave": True, "aiCalls": 0}},
]


class Slow(FakeGemini):
    async def classify(self, names, instruction):
        await asyncio.sleep(1)
        return ["shopping"] * len(names)


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_apply_ai_categories_report_case(case):
    i, e = case["input"], case["expected"]
    if i["ai"] == "slow":
        gemini = Slow()
    else:
        gemini = FakeGemini(lambda n: i["ai"], fail=i["ai"] == "fail")
    cache = {} if i["cache"] == "none" else dict([i["cache"].split("=")])
    parsed = parse_chat(i["text"], None, now=NOW)

    out = await apply_ai_categories(parsed, FakeKnowledge(cache=cache), gemini, "LUAT", i["allowAi"], timeout=0.05 if i["ai"] == "slow" else 6.0)

    entry = out.entries[0]
    assert entry.category == (None if e["category"] == "null" else e["category"])
    if e["source"] != "any":
        assert entry.category_source == e["source"]
    if e["autoSave"] != "any":
        assert entry.auto_save_ok is e["autoSave"]
    assert len(gemini.calls) == e["aiCalls"]
    assert entry.amount == parsed.entries[0].amount
