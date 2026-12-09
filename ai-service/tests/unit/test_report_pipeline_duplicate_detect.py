"""Unit report Function487: duplicate_detector.detect — no amount or time means no check; a hit returns the earlier request's ids."""

import uuid
from datetime import datetime, timedelta, timezone
from types import SimpleNamespace

import pytest

from app.pipeline.stages import duplicate_detector

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "An earlier notification with the same amount is found", "input": {"amount": 75000, "time": "2026-09-09T10:28", "existing": "yes"}, "expected": {"isDuplicate": True, "ids": "earlier", "repoCalled": True}},
    {"id": "UTCID02", "type": "N", "scenario": "No earlier notification is found", "input": {"amount": 75000, "time": "2026-09-09T10:28", "existing": "no"}, "expected": {"isDuplicate": False, "ids": "none", "repoCalled": True}},
    {"id": "UTCID03", "type": "B", "scenario": "Smallest amount of 1 VND is still checked", "input": {"amount": 1, "time": "2026-09-09T10:28", "existing": "yes"}, "expected": {"isDuplicate": True, "ids": "earlier", "repoCalled": True}},
    {"id": "UTCID04", "type": "B", "scenario": "Amount 0 is checked because it is not missing", "input": {"amount": 0, "time": "2026-09-09T10:28", "existing": "no"}, "expected": {"isDuplicate": False, "ids": "none", "repoCalled": True}},
    {"id": "UTCID05", "type": "A", "scenario": "Missing amount skips the check", "input": {"amount": "null", "time": "2026-09-09T10:28", "existing": "yes"}, "expected": {"isDuplicate": False, "ids": "none", "repoCalled": False}},
    {"id": "UTCID06", "type": "A", "scenario": "Missing time skips the check", "input": {"amount": 75000, "time": "null", "existing": "yes"}, "expected": {"isDuplicate": False, "ids": "none", "repoCalled": False}},
]

EARLIER_REQUEST = uuid.UUID(int=1 << 120)
EARLIER_ROW = uuid.UUID(int=2 << 120)
CURRENT_REQUEST = uuid.UUID(int=3 << 120)


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_detect_report_case(case, monkeypatch):
    i, e = case["input"], case["expected"]
    calls = []

    async def fake_find(session, **kwargs):
        calls.append(kwargs)
        if i["existing"] == "yes":
            return SimpleNamespace(backend_request_id=EARLIER_REQUEST, id=EARLIER_ROW)
        return None

    monkeypatch.setattr(duplicate_detector.pipeline_repo, "find_duplicate", fake_find)
    amount = None if i["amount"] == "null" else i["amount"]
    when = None if i["time"] == "null" else datetime.fromisoformat(i["time"]).replace(tzinfo=timezone(timedelta(hours=7)))

    result = await duplicate_detector.detect(object(), "user-hash", amount, when, CURRENT_REQUEST)

    assert result.is_potential_duplicate is e["isDuplicate"]
    if e["ids"] == "earlier":
        assert (result.duplicate_request_id, result.duplicate_of_row_id) == (EARLIER_REQUEST, EARLIER_ROW)
    else:
        assert (result.duplicate_request_id, result.duplicate_of_row_id) == (None, None)
    assert bool(calls) is e["repoCalled"]
    if calls:
        assert calls[0] == {"user_id_hash": "user-hash", "amount_cents": amount, "transacted_at": when, "exclude_backend_request_id": CURRENT_REQUEST}
