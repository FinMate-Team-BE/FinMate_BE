"""Unit report Function514: provider_format_admin.create_blank — next empty draft version of a package, provider key must match."""

from types import SimpleNamespace

import pytest
from sqlalchemy.exc import IntegrityError

from app.bill.rules_admin import RuleError
from app.db.models.bill import BillRuleAudit
from app.schemas.provider_formats import FormatCreate
from app.services import provider_format_admin as admin

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "First format of a new package", "input": {"existing": "", "providerKey": "mbbank", "flushError": False}, "expected": {"version": 1, "audit": "create"}},
    {"id": "UTCID02", "type": "N", "scenario": "Next version after v1 and v2", "input": {"existing": "mbbank:1,mbbank:2", "providerKey": "mbbank", "flushError": False}, "expected": {"version": 3, "audit": "create"}},
    {"id": "UTCID03", "type": "B", "scenario": "Versions with a gap take max plus one", "input": {"existing": "mbbank:1,mbbank:5", "providerKey": "mbbank", "flushError": False}, "expected": {"version": 6, "audit": "create"}},
    {"id": "UTCID04", "type": "A", "scenario": "Package already belongs to another provider key", "input": {"existing": "vcb:1", "providerKey": "mbbank", "flushError": False}, "expected": {"outcome": "Error", "errorCode": "provider_key_mismatch"}},
    {"id": "UTCID05", "type": "A", "scenario": "Another admin saved the same version", "input": {"existing": "mbbank:1", "providerKey": "mbbank", "flushError": True}, "expected": {"outcome": "Error", "errorCode": "conflict"}},
]


class FakeSession:
    def __init__(self, existing, flush_error):
        self.existing, self.flush_error = existing, flush_error
        self.added, self.rollbacks = [], 0

    async def execute(self, stmt):
        return SimpleNamespace(all=lambda: self.existing)

    def add(self, item):
        self.added.append(item)

    async def flush(self):
        if self.flush_error:
            raise IntegrityError("insert", {}, Exception("duplicate"))

    async def rollback(self):
        self.rollbacks += 1


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_create_blank_report_case(case, monkeypatch):
    i, e = case["input"], case["expected"]
    existing = [tuple([k, int(v)]) for k, v in (p.split(":") for p in i["existing"].split(",") if p)]
    session = FakeSession(existing, i["flushError"])

    async def fake_detail(_session, format_id):
        return {"detail_of": session.added[0]}

    monkeypatch.setattr(admin, "detail", fake_detail)
    body = FormatCreate(provider_key=i["providerKey"], package_name="com.mbmobile", priority=50, notes="n", reason="new bank")

    if e.get("outcome") == "Error":
        with pytest.raises(RuleError) as error:
            await admin.create_blank(session, body, "actor")
        assert error.value.code == e["errorCode"]
        assert not any(isinstance(a, BillRuleAudit) for a in session.added)
        return

    result = await admin.create_blank(session, body, "actor")

    fmt, audit = session.added
    assert result["detail_of"] is fmt
    assert (fmt.version, fmt.status, fmt.provider_key, fmt.priority, fmt.created_by) == (e["version"], "draft", "mbbank", 50, "actor")
    assert (audit.action, audit.reason, audit.actor_hash) == (e["audit"], "new bank", "actor")
