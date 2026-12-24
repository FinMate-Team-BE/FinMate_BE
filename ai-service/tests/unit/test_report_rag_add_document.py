"""Unit report Function469: add_document — one Draft document plus its embedded chunks in one commit, refused when chunks and vectors differ."""

import uuid
from datetime import datetime, timezone

import pytest

from app.agent.rag.store import KbError, add_document

DOC_ID = uuid.UUID(int=42)
AS_OF = datetime(2026, 11, 1, tzinfo=timezone.utc)

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Two chunks are stored in order with their vectors", "input": {"chunks": 2, "embeddings": 2, "effectiveTo": "null", "sourceUrl": "https://sbv.gov.vn/a"}, "expected": {"outcome": "Success", "chunkRows": 2, "commits": 1}},
    {"id": "UTCID02", "type": "N", "scenario": "A document with an end date and no URL", "input": {"chunks": 3, "embeddings": 3, "effectiveTo": "2027-01-01", "sourceUrl": "null"}, "expected": {"outcome": "Success", "chunkRows": 3, "commits": 1}},
    {"id": "UTCID03", "type": "B", "scenario": "A single chunk is enough", "input": {"chunks": 1, "embeddings": 1, "effectiveTo": "null", "sourceUrl": "null"}, "expected": {"outcome": "Success", "chunkRows": 1, "commits": 1}},
    {"id": "UTCID04", "type": "A", "scenario": "No chunks are refused", "input": {"chunks": 0, "embeddings": 0, "effectiveTo": "null", "sourceUrl": "null"}, "expected": {"outcome": "KbError", "errorCode": "kb_chunk_mismatch", "chunkRows": 0, "commits": 0}},
    {"id": "UTCID05", "type": "A", "scenario": "Fewer vectors than chunks are refused", "input": {"chunks": 2, "embeddings": 1, "effectiveTo": "null", "sourceUrl": "null"}, "expected": {"outcome": "KbError", "errorCode": "kb_chunk_mismatch", "chunkRows": 0, "commits": 0}},
    {"id": "UTCID06", "type": "A", "scenario": "More vectors than chunks are refused", "input": {"chunks": 1, "embeddings": 2, "effectiveTo": "null", "sourceUrl": "null"}, "expected": {"outcome": "KbError", "errorCode": "kb_chunk_mismatch", "chunkRows": 0, "commits": 0}},
]


class Scalar:
    def scalar_one(self):
        return DOC_ID


class FakeSession:
    def __init__(self):
        self.statements: list[tuple[str, dict]] = []
        self.commits = 0

    async def execute(self, statement, params):
        self.statements.append((str(statement), params))
        return Scalar()

    async def commit(self):
        self.commits += 1


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_add_document_report_case(case):
    i, e = case["input"], case["expected"]
    session = FakeSession()
    chunks = [f"đoạn {n}" for n in range(i["chunks"])]
    embeddings = [[0.5, float(n)] for n in range(i["embeddings"])]
    effective_to = None if i["effectiveTo"] == "null" else datetime.fromisoformat(i["effectiveTo"]).replace(tzinfo=timezone.utc)
    url = None if i["sourceUrl"] == "null" else i["sourceUrl"]

    async def act():
        return await add_document(session, title="Quy tắc 50/30/20", source_name="SBV", source_url=url, as_of=AS_OF,
                                  effective_from=AS_OF, effective_to=effective_to, chunks=chunks, embeddings=embeddings)

    if e["outcome"] != "Success":
        with pytest.raises(KbError) as error:
            await act()
        assert error.value.args[0] == e["errorCode"]
        assert session.statements == []
    else:
        assert await act() == DOC_ID
        document_sql, document_params = session.statements[0]
        assert "agent_kb_documents" in document_sql and document_params["source_url"] == url and document_params["effective_to"] == effective_to
        chunk_rows = session.statements[1:]
        assert [p["i"] for _, p in chunk_rows] == list(range(e["chunkRows"]))
        assert all(p["d"] == DOC_ID and p["t"] == chunks[p["i"]] for _, p in chunk_rows)
    assert len(session.statements) == (1 + e["chunkRows"] if e["outcome"] == "Success" else 0)
    assert session.commits == e["commits"]
