"""Unit report Function499: config_documents.activate — switch the running version with optimistic checks and a preview gate."""

import pytest

from app.bill.rules_admin import RuleError
from app.services import config_documents as docs
from tests.unit._report_config_fakes import FakeSession, fake_spec, row

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Activate a draft over the active version", "input": {"target": 3, "expected": 2, "rows": "v2 active,v3 draft", "preview": False, "force": False, "delta": 0}, "expected": {"active": 3, "previous": 2, "archived": "2", "applied": True}},
    {"id": "UTCID02", "type": "N", "scenario": "Roll back to an archived version", "input": {"target": 1, "expected": 2, "rows": "v1 archived,v2 active", "preview": False, "force": False, "delta": 0}, "expected": {"active": 1, "previous": 2, "archived": "2", "applied": True}},
    {"id": "UTCID03", "type": "B", "scenario": "First activation when nothing is active", "input": {"target": 1, "expected": 0, "rows": "v1 draft", "preview": False, "force": False, "delta": 0}, "expected": {"active": 1, "previous": 0, "archived": "", "applied": True}},
    {"id": "UTCID04", "type": "B", "scenario": "Preview with no change passes", "input": {"target": 3, "expected": 2, "rows": "v2 active,v3 draft", "preview": True, "force": False, "delta": 0}, "expected": {"active": 3, "previous": 2, "archived": "2", "applied": True}},
    {"id": "UTCID05", "type": "B", "scenario": "Force skips a worse preview", "input": {"target": 3, "expected": 2, "rows": "v2 active,v3 draft", "preview": True, "force": True, "delta": -2}, "expected": {"active": 3, "previous": 2, "archived": "2", "applied": True}},
    {"id": "UTCID06", "type": "A", "scenario": "Preview shows lower accuracy", "input": {"target": 3, "expected": 2, "rows": "v2 active,v3 draft", "preview": True, "force": False, "delta": -2}, "expected": {"outcome": "Error", "errorCode": "preview_regression"}},
    {"id": "UTCID07", "type": "A", "scenario": "Active version changed since the page was opened", "input": {"target": 3, "expected": 1, "rows": "v2 active,v3 draft", "preview": False, "force": False, "delta": 0}, "expected": {"outcome": "Error", "errorCode": "stale_active"}},
    {"id": "UTCID08", "type": "A", "scenario": "Target is already active", "input": {"target": 2, "expected": 2, "rows": "v2 active,v3 draft", "preview": False, "force": False, "delta": 0}, "expected": {"outcome": "Error", "errorCode": "already_active"}},
    {"id": "UTCID09", "type": "A", "scenario": "Version does not exist", "input": {"target": 9, "expected": 2, "rows": "v2 active,v3 draft", "preview": False, "force": False, "delta": 0}, "expected": {"outcome": "Error", "errorCode": "not_found"}},
]


def build_rows(text, delta):
    out = []
    for part in text.split(","):
        version, status = part.split()
        out.append(row(int(version[1:]), status, {"a": 1, "delta": delta}))
    return out


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_activate_report_case(case, monkeypatch):
    i, e = case["input"], case["expected"]
    applied = []
    monkeypatch.setattr(docs, "SPECS", {"demo": fake_spec(preview=i["preview"], applied=applied)})
    rows = build_rows(i["rows"], i["delta"])
    session = FakeSession(rows=rows)

    if e.get("outcome") == "Error":
        with pytest.raises(RuleError) as error:
            await docs.activate(session, "demo", i["target"], actor="actor", expected_active=i["expected"], force=i["force"])
        assert error.value.code == e["errorCode"]
        assert (session.commits, session.rollbacks, applied) == (0, 1, [])
        return

    result = await docs.activate(session, "demo", i["target"], actor="actor", expected_active=i["expected"], force=i["force"])

    assert (result["version"], result["status"], result["previous_active"], result["applied_here"]) == (e["active"], "active", e["previous"], e["applied"])
    assert ",".join(str(r.version) for r in rows if r.status == "archived") == e["archived"]
    assert session.commits == 1 and len(applied) == 1
    assert docs.APPLIED.pop("demo") == e["active"]
