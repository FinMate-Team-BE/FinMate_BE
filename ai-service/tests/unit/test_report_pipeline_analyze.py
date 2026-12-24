"""Unit report Function484: Pipeline.analyze — classify, extract, categorize, check duplicates, persist; a retried request returns the stored row."""

import uuid
from datetime import UTC, datetime

import pytest

from app.core.config import settings
from app.db.models.pipeline_request import PipelineRequest
from app.pipeline import orchestrator
from app.pipeline.models.model_registry import ModelRegistry
from app.pipeline.stages import duplicate_detector
from app.schemas.request import AnalyzeRequest

BODIES = {
    "debit": "TK 1234 GD: -1,000,000VND luc 29-10-2026 09:15. SD: 4,915,000VND. ND: mua quan ao",
    "credit": "TK 1234 GD: +2,500,000VND luc 29-10-2026 09:15. SD: 7,415,000VND. ND: nhan luong",
    "promo": "Chao ban! Uu dai cuoi tuan tai cua hang, tai app ngay hom nay",
}
PREVIOUS_ID = uuid.UUID(int=99)

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "A bank debit is extracted, categorized and saved", "input": {"body": "debit", "stored": "none", "duplicate": False}, "expected": {"result": "financial", "amount": "1000000", "category": "shopping", "duplicate": False, "detects": 1, "saves": 1}},
    {"id": "UTCID02", "type": "N", "scenario": "A bank credit is income", "input": {"body": "credit", "stored": "none", "duplicate": False}, "expected": {"result": "financial", "amount": "2500000", "category": "income", "duplicate": False, "detects": 1, "saves": 1}},
    {"id": "UTCID03", "type": "N", "scenario": "A promotion is not financial and skips extraction", "input": {"body": "promo", "stored": "none", "duplicate": False}, "expected": {"result": "non_financial", "amount": "none", "category": "none", "duplicate": False, "detects": 0, "saves": 1}},
    {"id": "UTCID04", "type": "B", "scenario": "A suspected duplicate is flagged with the earlier request id", "input": {"body": "debit", "stored": "none", "duplicate": True}, "expected": {"result": "financial", "amount": "1000000", "category": "shopping", "duplicate": True, "detects": 1, "saves": 1}},
    {"id": "UTCID05", "type": "B", "scenario": "A retried request returns the stored result without running again", "input": {"body": "debit", "stored": "plain", "duplicate": False}, "expected": {"result": "financial", "amount": "1000000", "category": "shopping", "duplicate": False, "detects": 0, "saves": 0}},
    {"id": "UTCID06", "type": "B", "scenario": "A retried duplicate maps back to the earlier backend id", "input": {"body": "debit", "stored": "duplicate", "duplicate": False}, "expected": {"result": "financial", "amount": "1000000", "category": "shopping", "duplicate": True, "detects": 0, "saves": 0}},
]


def make_request(body):
    return AnalyzeRequest.model_validate({
        "backend_request_id": str(uuid.uuid4()), "user_id_hash": "a" * 64, "package_name": "com.unknown.bank",
        "notification_title": "Bank", "notification_body": BODIES[body], "received_at": datetime(2026, 10, 29, 9, 15, tzinfo=UTC).isoformat(),
    })


def stored_row(kind):
    return PipelineRequest(
        backend_request_id=uuid.uuid4(), user_id_hash="a" * 64, package_name="com.unknown.bank", received_at=datetime(2026, 10, 29, tzinfo=UTC),
        pipeline_result="financial", classifier_label="financial", classifier_confidence=0.95, amount_cents=1_000_000, transaction_type="debit",
        transacted_at=datetime(2026, 10, 29, 2, 15, tzinfo=UTC), extraction_confidence=0.9, category_slug="shopping", categorization_confidence=0.8,
        is_potential_duplicate=kind == "duplicate", duplicate_of_request_id=uuid.UUID(int=5) if kind == "duplicate" else None,
        classifier_version="c-1", categorizer_version="k-1", extractor_version="rule-1.0.0", processing_ms=3,
    )


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_analyze_report_case(case, monkeypatch):
    i, e = case["input"], case["expected"]
    detects, saves = [], []

    async def none(*a, **k):
        return None

    async def existing(session, backend_request_id):
        return None if i["stored"] == "none" else stored_row(i["stored"])

    async def backend_id(session, row_id):
        return PREVIOUS_ID

    async def add(session, row):
        saves.append(row)
        return row

    async def detect(*a, **k):
        detects.append(k)
        return duplicate_detector.DuplicateOutcome(True, PREVIOUS_ID, uuid.UUID(int=5)) if i["duplicate"] else duplicate_detector.DuplicateOutcome(False)

    pipeline = orchestrator.Pipeline(ModelRegistry())
    monkeypatch.setattr(pipeline, "refresh", none)
    monkeypatch.setattr(orchestrator.pipeline_repo, "get_by_backend_request_id", existing)
    monkeypatch.setattr(orchestrator.pipeline_repo, "get_backend_request_id", backend_id)
    monkeypatch.setattr(orchestrator.pipeline_repo, "add", add)
    monkeypatch.setattr(duplicate_detector, "detect", detect)
    monkeypatch.setattr(settings, "collect_raw_samples", False)

    result = await pipeline.analyze(None, make_request(i["body"]))

    assert result.pipeline_result == e["result"]
    assert (str(result.extraction.amount_cents) if result.extraction else "none") == e["amount"]
    assert (result.categorization.category_slug if result.categorization else "none") == e["category"]
    assert result.duplicate.is_potential_duplicate is e["duplicate"]
    assert result.duplicate.duplicate_request_id == (PREVIOUS_ID if e["duplicate"] else None)
    assert (len(detects), len(saves)) == (e["detects"], e["saves"])
