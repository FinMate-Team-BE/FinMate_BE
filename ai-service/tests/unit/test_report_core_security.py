"""Unit report Function483: verify_internal_api_key — only "Bearer <INTERNAL_API_KEY>" passes; anything else is 401."""

import pytest
from fastapi import HTTPException

from app.core import security

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "The right bearer key passes", "input": {"authorization": "Bearer secret-key"}, "expected": {"outcome": "Success", "detail": "none"}},
    {"id": "UTCID02", "type": "B", "scenario": "Spaces around the key are trimmed", "input": {"authorization": "Bearer   secret-key  "}, "expected": {"outcome": "Success", "detail": "none"}},
    {"id": "UTCID03", "type": "A", "scenario": "A missing header is refused", "input": {"authorization": "null"}, "expected": {"outcome": "HTTPException", "status": 401, "detail": "Missing or malformed Authorization header"}},
    {"id": "UTCID04", "type": "A", "scenario": "Another scheme is refused", "input": {"authorization": "Basic secret-key"}, "expected": {"outcome": "HTTPException", "status": 401, "detail": "Missing or malformed Authorization header"}},
    {"id": "UTCID05", "type": "A", "scenario": "The scheme is case sensitive", "input": {"authorization": "bearer secret-key"}, "expected": {"outcome": "HTTPException", "status": 401, "detail": "Missing or malformed Authorization header"}},
    {"id": "UTCID06", "type": "A", "scenario": "A wrong key is refused", "input": {"authorization": "Bearer other-key"}, "expected": {"outcome": "HTTPException", "status": 401, "detail": "Invalid internal API key"}},
    {"id": "UTCID07", "type": "A", "scenario": "An empty key is refused", "input": {"authorization": "Bearer "}, "expected": {"outcome": "HTTPException", "status": 401, "detail": "Invalid internal API key"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_verify_internal_api_key_report_case(case, monkeypatch):
    monkeypatch.setattr(security.settings, "internal_api_key", "secret-key")
    header = None if case["input"]["authorization"] == "null" else case["input"]["authorization"]
    e = case["expected"]

    if e["outcome"] == "Success":
        assert await security.verify_internal_api_key(header) is None
        return
    with pytest.raises(HTTPException) as error:
        await security.verify_internal_api_key(header)
    assert (error.value.status_code, error.value.detail) == (e["status"], e["detail"])
