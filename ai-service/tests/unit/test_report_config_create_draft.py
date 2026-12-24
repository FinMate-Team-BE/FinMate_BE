"""Unit report Function498: config_documents.create_draft — validate, number the next version and show the diff."""

import pytest

from app.bill.rules_admin import RuleError
from app.services import config_documents as docs
from tests.unit._report_config_fakes import FakeSession, fake_spec, row

CONTENTS = {"changed": {"a": 1, "b": 5}, "added": {"a": 1, "b": 2, "c": 3}, "bad": {"a": 1, "bad": True}, "empty": {}}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "First draft over the shipped default", "input": {"content": "changed", "note": "raise b", "active": "none", "maxVersion": "null", "commitError": False}, "expected": {"version": 1, "changed": "b", "added": ""}},
    {"id": "UTCID02", "type": "N", "scenario": "Next draft after version 3 compared with the active row", "input": {"content": "added", "note": "add c", "active": "v3", "maxVersion": "3", "commitError": False}, "expected": {"version": 4, "changed": "a,b", "added": "c"}},
    {"id": "UTCID03", "type": "B", "scenario": "Note of exactly 3 characters is accepted", "input": {"content": "changed", "note": "fix", "active": "none", "maxVersion": "null", "commitError": False}, "expected": {"version": 1, "changed": "b", "added": ""}},
    {"id": "UTCID04", "type": "A", "scenario": "Note shorter than 3 characters", "input": {"content": "changed", "note": "ok", "active": "none", "maxVersion": "null", "commitError": False}, "expected": {"outcome": "Error", "errorCode": "note_required"}},
    {"id": "UTCID05", "type": "A", "scenario": "Empty document", "input": {"content": "empty", "note": "empty", "active": "none", "maxVersion": "null", "commitError": False}, "expected": {"outcome": "Error", "errorCode": "invalid_document"}},
    {"id": "UTCID06", "type": "A", "scenario": "Document fails the spec validation", "input": {"content": "bad", "note": "broken", "active": "none", "maxVersion": "null", "commitError": False}, "expected": {"outcome": "Error", "errorCode": "invalid_document"}},
    {"id": "UTCID07", "type": "A", "scenario": "Someone saved the same version at the same time", "input": {"content": "changed", "note": "race", "active": "none", "maxVersion": "null", "commitError": True}, "expected": {"outcome": "Error", "errorCode": "version_conflict"}},
    {"id": "UTCID08", "type": "A", "scenario": "Unknown document name", "input": {"content": "changed", "note": "nope", "active": "none", "maxVersion": "null", "commitError": False, "name": "missing"}, "expected": {"outcome": "Error", "errorCode": "not_found"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_create_draft_report_case(case, monkeypatch):
    i, e = case["input"], case["expected"]
    monkeypatch.setattr(docs, "SPECS", {"demo": fake_spec()})
    active = None if i["active"] == "none" else row(3, "active", {"a": 0, "b": 0})
    max_version = None if i["maxVersion"] == "null" else int(i["maxVersion"])
    session = FakeSession(scalars=[active, max_version], commit_error=i["commitError"])

    if e.get("outcome") == "Error":
        with pytest.raises(RuleError) as error:
            await docs.create_draft(session, i.get("name", "demo"), CONTENTS[i["content"]], note=i["note"], actor="actor")
        assert error.value.code == e["errorCode"]
        assert session.commits == 0
        return

    result = await docs.create_draft(session, "demo", CONTENTS[i["content"]], note=i["note"], actor="actor")

    assert (result["version"], result["status"], result["validation"]) == (e["version"], "draft", "ok")
    assert ",".join(result["diff_vs_active"]["changed"]) == e["changed"]
    assert ",".join(result["diff_vs_active"]["added"]) == e["added"]
    assert session.commits == 1 and session.added[0].note == i["note"].strip()
