"""Unit report Function515: provider_format_admin.update_format — change priority and notes of a draft; audit only real changes."""

import uuid
from types import SimpleNamespace

import pytest

from app.bill.rules_admin import RuleError
from app.schemas.provider_formats import FormatUpdate
from app.services import provider_format_admin as admin

FORMAT_ID = uuid.UUID(int=7 << 120)

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Change priority and notes", "input": {"body": "priority=10;notes=new", "status": "draft"}, "expected": {"priority": 10, "notes": "new", "audit": "priority,notes"}},
    {"id": "UTCID02", "type": "N", "scenario": "Change notes only", "input": {"body": "notes=new", "status": "draft"}, "expected": {"priority": 100, "notes": "new", "audit": "notes"}},
    {"id": "UTCID03", "type": "B", "scenario": "Clear notes with an explicit null", "input": {"body": "notes=null", "status": "draft"}, "expected": {"priority": 100, "notes": "null", "audit": "notes"}},
    {"id": "UTCID04", "type": "B", "scenario": "Priority null is ignored", "input": {"body": "priority=null", "status": "draft"}, "expected": {"priority": 100, "notes": "old", "audit": ""}},
    {"id": "UTCID05", "type": "B", "scenario": "Empty body changes nothing", "input": {"body": "", "status": "draft"}, "expected": {"priority": 100, "notes": "old", "audit": ""}},
    {"id": "UTCID06", "type": "A", "scenario": "Format is not a draft", "input": {"body": "priority=10", "status": "active"}, "expected": {"outcome": "Error", "errorCode": "format_not_draft"}},
]


class FakeSession:
    def __init__(self):
        self.added, self.flushes = [], 0

    def add(self, item):
        self.added.append(item)

    async def flush(self):
        self.flushes += 1


def body(text):
    data = {}
    for part in filter(None, text.split(";")):
        key, value = part.split("=")
        data[key] = None if value == "null" else (int(value) if key == "priority" else value)
    return FormatUpdate(**data)


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_update_format_report_case(case, monkeypatch):
    i, e = case["input"], case["expected"]
    fmt = SimpleNamespace(id=FORMAT_ID, status=i["status"], priority=100, notes="old", updated_at=None)

    async def fake_draft(_session, format_id):
        if fmt.status != "draft":
            raise RuleError(409, "format_not_draft", "not draft")
        return fmt

    async def fake_detail(_session, format_id):
        return {"id": format_id}

    monkeypatch.setattr(admin, "_draft", fake_draft)
    monkeypatch.setattr(admin, "detail", fake_detail)
    session = FakeSession()

    if e.get("outcome") == "Error":
        with pytest.raises(RuleError) as error:
            await admin.update_format(session, FORMAT_ID, body(i["body"]), "actor")
        assert error.value.code == e["errorCode"] and session.added == []
        return

    result = await admin.update_format(session, FORMAT_ID, body(i["body"]), "actor")

    assert result == {"id": FORMAT_ID}
    assert (fmt.priority, fmt.notes) == (e["priority"], None if e["notes"] == "null" else e["notes"])
    if e["audit"]:
        assert session.added[0].after == {"change": "format", "fields": e["audit"].split(",")} and session.flushes == 1
    else:
        assert session.added == [] and session.flushes == 0 and fmt.updated_at is None
