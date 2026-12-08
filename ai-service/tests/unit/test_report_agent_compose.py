"""Unit report Function465: composer.compose — retries once, falls back to the template, never invents numbers."""

import json
from datetime import datetime, timezone

import pytest

from app.agent.composer import NO_DATA_TEXT, compose
from app.agent.llm.provider import LlmFailed, LlmResult
from app.agent.schemas import Evidence

AS_OF = datetime(2026, 11, 7, 3, 0, tzinfo=timezone.utc)
EVIDENCE = [
    Evidence(id="price", key="price", value_vnd=600_000_000, text="Giá mục tiêu", unit="VND", source="user_entered", as_of=AS_OF, confidence=0.9),
    Evidence(id="balance", key="balance", value_vnd=100_000_000, text="Tổng số dư", unit="VND", source="confirmed", as_of=AS_OF, confidence=0.9),
]
REPLIES = {
    "good": {"claims": [{"text": "Bạn đang có 100 triệu, món đồ giá 600 triệu.", "evidence_ids": ["balance", "price"]}]},
    "invented": {"claims": [{"text": "Bạn đang có 150 triệu.", "evidence_ids": ["balance"]}]},
    "malformed": {"claims": "không phải danh sách"},
    "blank": {"claims": [{"text": "   ", "evidence_ids": []}]},
}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "A grounded answer is returned on the first try",
     "input": {"replies": "good", "verifier": True, "evidence": "two"}, "expected": {"mode": "llm", "calls": 1, "inputTokens": 400, "retryHint": "none"}},
    {"id": "UTCID02", "type": "N", "scenario": "An invented number is rejected and the second answer is used",
     "input": {"replies": "invented,good", "verifier": True, "evidence": "two"}, "expected": {"mode": "llm", "calls": 2, "inputTokens": 800, "retryHint": "number_unsupported"}},
    {"id": "UTCID03", "type": "N", "scenario": "With the verifier off the first answer is returned unchecked",
     "input": {"replies": "invented", "verifier": False, "evidence": "two"}, "expected": {"mode": "llm", "calls": 1, "inputTokens": 400, "retryHint": "none"}},
    {"id": "UTCID04", "type": "B", "scenario": "Two rejected answers fall back to the template",
     "input": {"replies": "invented,invented", "verifier": True, "evidence": "two"}, "expected": {"mode": "template", "calls": 2, "inputTokens": 800, "retryHint": "number_unsupported"}},
    {"id": "UTCID05", "type": "B", "scenario": "A malformed answer is retried as malformed_output",
     "input": {"replies": "malformed,good", "verifier": True, "evidence": "two"}, "expected": {"mode": "llm", "calls": 2, "inputTokens": 800, "retryHint": "malformed_output"}},
    {"id": "UTCID06", "type": "B", "scenario": "Only blank claims count as malformed twice and fall back",
     "input": {"replies": "blank,blank", "verifier": True, "evidence": "two"}, "expected": {"mode": "template", "calls": 2, "inputTokens": 800, "retryHint": "malformed_output"}},
    {"id": "UTCID07", "type": "A", "scenario": "No evidence answers no-data without calling the model",
     "input": {"replies": "", "verifier": True, "evidence": "none"}, "expected": {"mode": "no_data", "calls": 0, "inputTokens": 0, "retryHint": "none"}},
    {"id": "UTCID08", "type": "A", "scenario": "A model failure falls back to the template at once",
     "input": {"replies": "fail", "verifier": True, "evidence": "two"}, "expected": {"mode": "template", "calls": 1, "inputTokens": 0, "retryHint": "none"}},
]


class Scripted:
    def __init__(self, replies):
        self.replies = list(replies)
        self.users: list[dict] = []

    async def generate_json(self, system, user, schema, max_output_tokens):
        self.users.append(json.loads(user))
        reply = self.replies.pop(0)
        if reply == "fail":
            raise LlmFailed("timeout")
        return LlmResult(data=REPLIES[reply], input_tokens=400, output_tokens=80, provider="fake", model="fake-1")


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_compose_report_case(case):
    i, e = case["input"], case["expected"]
    replies = [r for r in i["replies"].split(",") if r]
    provider = Scripted(replies)
    evidence = EVIDENCE if i["evidence"] == "two" else []

    result = await compose(provider, "Mua xe 600 triệu được không?", evidence, max_output_tokens=512, verifier_enabled=i["verifier"])

    assert len(provider.users) == e["calls"]
    assert (result.usage.input_tokens if result.usage else 0) == e["inputTokens"]
    if e["mode"] == "no_data":
        assert result.no_data and [c.text for c in result.claims] == [NO_DATA_TEXT]
    elif e["mode"] == "template":
        assert result.used_template and not result.no_data
    else:
        assert not result.used_template and result.claims[0].text == REPLIES[replies[-1]]["claims"][0]["text"]
    hints = provider.users[1].get("previous_problems", []) if len(provider.users) > 1 else []
    assert (hints[0]["kind"] if hints else "none") == e["retryHint"]
    for user in provider.users:
        assert "150" not in json.dumps(user["evidence"], ensure_ascii=False)
