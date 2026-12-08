"""Unit report Function494: chat_ai.apply_ai_goal — AI only points at the time phrase; the deadline is computed by code."""

from datetime import datetime

import pytest

from app.services.chat_ai import apply_ai_goal
from app.services.transaction_parser import VN, parse_chat
from tests.unit.test_chat_goal_ai import FakeLlm

NOW = datetime(2026, 11, 19, 16, 42, tzinfo=VN)
YEAR = "đặt mục tiêu mua nhà 1 tỷ vào năm dự kiến là 2029"
SPAN = "đặt mục tiêu mua xe 500 triệu, dự kiến mua sau chừng 3 năm"
SENTENCES = {"year": YEAR, "span": SPAN}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "AI points at a specific year", "input": {"sentence": "year", "unit": "none", "durationSlot": 0, "yearSlot": 2, "allowAi": True, "ai": "ok"}, "expected": {"deadline": "2029-12-31T23:59:59", "target": 1000000000, "aiAssisted": True}},
    {"id": "UTCID02", "type": "N", "scenario": "AI points at a span of years", "input": {"sentence": "span", "unit": "year", "durationSlot": 2, "yearSlot": 0, "allowAi": True, "ai": "ok"}, "expected": {"deadline": "2029-11-19T23:59:59", "target": 500000000, "aiAssisted": True}},
    {"id": "UTCID03", "type": "B", "scenario": "Slot points at the amount instead of the time", "input": {"sentence": "span", "unit": "year", "durationSlot": 1, "yearSlot": 0, "allowAi": True, "ai": "ok"}, "expected": {"deadline": "None", "target": 500000000, "aiAssisted": False}},
    {"id": "UTCID04", "type": "B", "scenario": "Slot number outside the sentence", "input": {"sentence": "span", "unit": "year", "durationSlot": 9, "yearSlot": 0, "allowAi": True, "ai": "ok"}, "expected": {"deadline": "None", "target": 500000000, "aiAssisted": False}},
    {"id": "UTCID05", "type": "A", "scenario": "No AI consent", "input": {"sentence": "span", "unit": "year", "durationSlot": 2, "yearSlot": 0, "allowAi": False, "ai": "ok"}, "expected": {"deadline": "None", "target": 500000000, "aiAssisted": False}},
    {"id": "UTCID06", "type": "A", "scenario": "AI not available", "input": {"sentence": "span", "unit": "year", "durationSlot": 2, "yearSlot": 0, "allowAi": True, "ai": "unavailable"}, "expected": {"deadline": "None", "target": 500000000, "aiAssisted": False}},
    {"id": "UTCID07", "type": "A", "scenario": "AI error keeps the rule result", "input": {"sentence": "span", "unit": "year", "durationSlot": 2, "yearSlot": 0, "allowAi": True, "ai": "fail"}, "expected": {"deadline": "None", "target": 500000000, "aiAssisted": False}},
    {"id": "UTCID08", "type": "A", "scenario": "AI returns text that is not JSON", "input": {"sentence": "span", "unit": "year", "durationSlot": 2, "yearSlot": 0, "allowAi": True, "ai": "garbage"}, "expected": {"deadline": "None", "target": 500000000, "aiAssisted": False}},
]


async def reparse(text):
    return parse_chat(text, None, now=NOW)


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_apply_ai_goal_report_case(case):
    i, e = case["input"], case["expected"]
    text = SENTENCES[i["sentence"]]
    llm = FakeLlm(
        {"duration_unit": i["unit"], "duration_slot": i["durationSlot"], "year_slot": i["yearSlot"]},
        available=i["ai"] != "unavailable",
        fail=i["ai"] == "fail",
        raw="not json" if i["ai"] == "garbage" else None,
    )

    out = await apply_ai_goal(text, parse_chat(text, None, now=NOW), reparse, llm, i["allowAi"], NOW)

    goal = out.goal
    expected = None if e["deadline"] == "None" else datetime.fromisoformat(e["deadline"]).replace(tzinfo=VN)
    assert (goal.deadline, goal.target, goal.ai_assisted) == (expected, e["target"], e["aiAssisted"])
