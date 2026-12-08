"""Unit report Function506: item_parser.parse_item — budget, recurring and loan drafts from chat, or a follow-up question."""

from datetime import date, datetime, timedelta, timezone

import pytest

from app.services import transaction_parser as tp
from app.services.item_parser import parse_item

NOW = datetime(2026, 11, 20, 10, 0, tzinfo=timezone(timedelta(hours=7)))

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Recurring subscription with a due day", "input": {"text": "gia hạn gói Claude Pro 600k hằng tháng ngày 5"}, "expected": {"kind": "recurring", "amount": "600000", "name": "Claude Pro", "detail": "2026-12-05", "reply": ""}},
    {"id": "UTCID02", "type": "N", "scenario": "Budget for a known category", "input": {"text": "đặt ngân sách ăn uống 2 triệu"}, "expected": {"kind": "budget", "amount": "2000000", "name": "Ăn uống", "detail": "dining", "reply": ""}},
    {"id": "UTCID03", "type": "N", "scenario": "I owe someone", "input": {"text": "tôi nợ An 700k"}, "expected": {"kind": "loan", "amount": "700000", "name": "Vay An", "detail": "borrow", "reply": ""}},
    {"id": "UTCID04", "type": "N", "scenario": "Someone owes me", "input": {"text": "An nợ tôi 300k"}, "expected": {"kind": "loan", "amount": "300000", "name": "Cho An vay", "detail": "lend", "reply": ""}},
    {"id": "UTCID05", "type": "B", "scenario": "Budget without a category asks which one", "input": {"text": "đặt ngân sách 2 triệu"}, "expected": {"kind": "", "amount": "", "name": "", "detail": "", "reply": "nhóm chi tiêu"}},
    {"id": "UTCID06", "type": "B", "scenario": "Budget without an amount asks how much", "input": {"text": "đặt ngân sách ăn uống"}, "expected": {"kind": "", "amount": "", "name": "", "detail": "", "reply": "bao nhiêu"}},
    {"id": "UTCID07", "type": "B", "scenario": "Recurring without a due day asks when", "input": {"text": "gia hạn gói Claude Pro hằng tháng 600k"}, "expected": {"kind": "", "amount": "", "name": "", "detail": "", "reply": "ngày nào"}},
    {"id": "UTCID08", "type": "B", "scenario": "Loan without an amount asks how much", "input": {"text": "tôi nợ An"}, "expected": {"kind": "", "amount": "", "name": "", "detail": "", "reply": "bao nhiêu tiền"}},
    {"id": "UTCID09", "type": "A", "scenario": "Budget word without a verb and unknown category", "input": {"text": "ngân sách thẻ tín dụng 5 triệu"}, "expected": {"kind": "None", "amount": "", "name": "", "detail": "", "reply": ""}},
    {"id": "UTCID10", "type": "A", "scenario": "Ordinary spending sentence", "input": {"text": "ăn trưa 50k"}, "expected": {"kind": "None", "amount": "", "name": "", "detail": "", "reply": ""}},
    {"id": "UTCID11", "type": "A", "scenario": "Empty text", "input": {"text": ""}, "expected": {"kind": "None", "amount": "", "name": "", "detail": "", "reply": ""}},
]


def detail(draft):
    if draft.kind == "recurring":
        return draft.next_due.isoformat()
    return draft.category if draft.kind == "budget" else draft.direction


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_parse_item_report_case(case):
    e = case["expected"]

    result = parse_item(case["input"]["text"], NOW, tp.category_from_text)

    if e["kind"] == "None":
        assert result is None
        return
    if e["reply"]:
        assert result.draft is None and e["reply"] in result.reply
        return
    d = result.draft
    assert (d.kind, d.amount, d.name, detail(d)) == (e["kind"], int(e["amount"]), e["name"], e["detail"])
    assert result.reply is None
