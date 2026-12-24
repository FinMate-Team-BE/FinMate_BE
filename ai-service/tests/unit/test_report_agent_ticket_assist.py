"""Unit report Function470: ticket_assist.assist — summary and reply may only use amounts from the ticket; one retry, then no reply."""

import json

import pytest

from app.agent.llm.provider import LlmResult
from app.agent.ticket_assist import REPLY_MAX, SUMMARY_MAX, TicketAssistRequest, TicketMessage, assist

OUTPUTS = {
    "ok": {"summary": "Khách bị trừ 200.000 đồng hai lần.", "suggested_reply": "Chúng tôi đang kiểm tra khoản 200.000 đồng."},
    "history": {"summary": "Khách nhắc lại khoản 50.000 đồng.", "suggested_reply": "Chúng tôi sẽ hoàn 50.000 đồng."},
    "invented": {"summary": "Khách bị trừ 300.000 đồng.", "suggested_reply": "Sẽ hoàn 300.000 đồng."},
    "noamount": {"summary": "Khách cần hỗ trợ đổi mật khẩu.", "suggested_reply": "Bạn vào Cài đặt để đổi mật khẩu."},
    "blank": {"summary": "  ", "suggested_reply": "Xin chào"},
    "missing": {"summary": "Thiếu câu trả lời"},
    "long": {"summary": "a" * 900, "suggested_reply": "b" * 3000},
}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "An answer using the ticket amount is accepted", "input": {"outputs": "ok", "history": False}, "expected": {"verified": True, "reply": "ok", "calls": 1, "inputTokens": 100}},
    {"id": "UTCID02", "type": "N", "scenario": "An amount from the ticket history is allowed", "input": {"outputs": "history", "history": True}, "expected": {"verified": True, "reply": "history", "calls": 1, "inputTokens": 100}},
    {"id": "UTCID03", "type": "N", "scenario": "An answer with no amount is accepted", "input": {"outputs": "noamount", "history": False}, "expected": {"verified": True, "reply": "noamount", "calls": 1, "inputTokens": 100}},
    {"id": "UTCID04", "type": "N", "scenario": "An invented amount is retried once and the second answer used", "input": {"outputs": "invented,ok", "history": False}, "expected": {"verified": True, "reply": "ok", "calls": 2, "inputTokens": 200}},
    {"id": "UTCID05", "type": "B", "scenario": "Long text is cut to the size limits", "input": {"outputs": "long", "history": False}, "expected": {"verified": True, "reply": "long", "calls": 1, "inputTokens": 100}},
    {"id": "UTCID06", "type": "B", "scenario": "A blank summary is retried", "input": {"outputs": "blank,ok", "history": False}, "expected": {"verified": True, "reply": "ok", "calls": 2, "inputTokens": 200}},
    {"id": "UTCID07", "type": "A", "scenario": "Two invented answers give no reply and the subject as summary", "input": {"outputs": "invented,invented", "history": False}, "expected": {"verified": False, "reply": "none", "calls": 2, "inputTokens": 200}},
    {"id": "UTCID08", "type": "A", "scenario": "Two answers without a reply give no reply", "input": {"outputs": "missing,missing", "history": False}, "expected": {"verified": False, "reply": "none", "calls": 2, "inputTokens": 200}},
]

SUBJECT = "Bị trừ tiền hai lần"


class Scripted:
    def __init__(self, names):
        self.names = list(names)
        self.users: list[dict] = []

    async def generate_json(self, system, user, schema, max_output_tokens):
        self.users.append(json.loads(user))
        return LlmResult(data=OUTPUTS[self.names.pop(0)], input_tokens=100, output_tokens=20, provider="fake", model="fake-1")


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_assist_report_case(case):
    i, e = case["input"], case["expected"]
    provider = Scripted(i["outputs"].split(","))
    history = [TicketMessage(role="user", text="Tôi nạp thêm 50.000 đồng")] if i["history"] else []
    request = TicketAssistRequest(subject=SUBJECT, body="Hôm qua tôi bị trừ 200.000 đồng hai lần.", history=history)

    result = await assist(provider, request, max_output_tokens=400)

    assert result.verified is e["verified"]
    assert len(provider.users) == e["calls"]
    assert result.usage.input_tokens == e["inputTokens"]
    if e["reply"] == "none":
        assert result.suggested_reply is None and result.summary == SUBJECT
    else:
        out = OUTPUTS[e["reply"]]
        assert result.summary == out["summary"].strip()[:SUMMARY_MAX]
        assert result.suggested_reply == out["suggested_reply"].strip()[:REPLY_MAX]
    if e["calls"] == 2:
        assert provider.users[1]["previous_errors"] == ["amounts_not_in_ticket"]
    assert "previous_errors" not in provider.users[0]
