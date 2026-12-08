"""Unit report Function468: retrieve — hybrid search merged by RRF, switched off by the flag, cached per (query, k, version)."""

import json
import uuid
from datetime import datetime, timezone

import pytest

from app.agent.rag.cache import KbCache, query_hash
from app.agent.rag.retriever import retrieve

NOW = datetime(2026, 12, 7, 3, 0, tzinfo=timezone.utc)
CHUNK = {name: uuid.UUID(int=(i + 1) << 120) for i, name in enumerate("abcd")}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Vector and text rankings are merged by RRF", "input": {"query": "quy tắc 50/30/20", "vector": "a,b", "text": "b,c", "k": 3, "enabled": True, "cache": "none", "missing": ""}, "expected": {"ids": "b|a|c", "embeds": 1}},
    {"id": "UTCID02", "type": "N", "scenario": "Only the top k are returned", "input": {"query": "quy tắc 50/30/20", "vector": "a,b", "text": "b,c", "k": 1, "enabled": True, "cache": "none", "missing": ""}, "expected": {"ids": "b", "embeds": 1}},
    {"id": "UTCID03", "type": "N", "scenario": "A cache miss searches and stores the result", "input": {"query": "tiết kiệm", "vector": "a", "text": "", "k": 3, "enabled": True, "cache": "miss", "missing": ""}, "expected": {"ids": "a", "embeds": 1}},
    {"id": "UTCID04", "type": "N", "scenario": "A cache hit returns stored rows without searching", "input": {"query": "tiết kiệm", "vector": "a", "text": "", "k": 3, "enabled": True, "cache": "hit", "missing": ""}, "expected": {"ids": "d", "embeds": 0}},
    {"id": "UTCID05", "type": "B", "scenario": "A text-only hit is still returned", "input": {"query": "50/30/20", "vector": "", "text": "c", "k": 3, "enabled": True, "cache": "none", "missing": ""}, "expected": {"ids": "c", "embeds": 1}},
    {"id": "UTCID06", "type": "B", "scenario": "No ranked chunk returns nothing", "input": {"query": "không liên quan", "vector": "", "text": "", "k": 3, "enabled": True, "cache": "none", "missing": ""}, "expected": {"ids": "", "embeds": 1}},
    {"id": "UTCID07", "type": "B", "scenario": "A chunk gone before fetch is skipped", "input": {"query": "quy tắc 50/30/20", "vector": "a,b", "text": "", "k": 3, "enabled": True, "cache": "none", "missing": "a"}, "expected": {"ids": "b", "embeds": 1}},
    {"id": "UTCID08", "type": "A", "scenario": "Switched off returns nothing", "input": {"query": "quy tắc 50/30/20", "vector": "a", "text": "", "k": 3, "enabled": False, "cache": "none", "missing": ""}, "expected": {"ids": "", "embeds": 0}},
    {"id": "UTCID09", "type": "A", "scenario": "A blank query returns nothing", "input": {"query": "   ", "vector": "a", "text": "", "k": 3, "enabled": True, "cache": "none", "missing": ""}, "expected": {"ids": "", "embeds": 0}},
]


def ids(value):
    return [CHUNK[x] for x in value.split(",") if x]


class Result:
    def __init__(self, scalars=None, mappings=None):
        self._scalars, self._mappings = scalars or [], mappings or []

    def scalars(self):
        return self

    def mappings(self):
        return Result(scalars=self._mappings)

    def all(self):
        return self._scalars


class FakeSession:
    def __init__(self, vector, text, missing):
        self.vector, self.text, self.missing = vector, text, missing

    async def execute(self, statement, params):
        sql = str(statement)
        if "<=>" in sql:
            return Result(scalars=self.vector)
        if "to_tsvector" in sql:
            return Result(scalars=self.text)
        rows = [{"id": uuid.UUID(i), "text": f"đoạn {i}", "source_name": "SBV", "source_url": None, "as_of": NOW}
                for i in params["ids"] if uuid.UUID(i) not in self.missing]
        return Result(mappings=rows)


class FakeRedis:
    def __init__(self):
        self.store: dict[str, str] = {}

    async def get(self, key):
        return self.store.get(key)

    async def set(self, key, value, ex=None):
        self.store[key] = value

    async def incr(self, key):
        return 1


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
async def test_retrieve_report_case(case):
    i = case["input"]
    embeds: list[list[str]] = []

    async def embedder(texts):
        embeds.append(texts)
        return [[0.1, 0.2]]

    redis = FakeRedis()
    cache = None if i["cache"] == "none" else KbCache(redis)
    if i["cache"] == "hit":
        stored = [{"id": f"kb:{CHUNK['d'].hex[:16]}", "key": "knowledge", "text": "đệm", "unit": "text", "source": "document",
                   "as_of": NOW.isoformat(), "confidence": 1.0, "source_name": "SBV", "source_url": None}]
        redis.store[f"agent:kb:{await cache.version()}:{query_hash(i['query'], i['k'])}"] = json.dumps(stored)
    session = FakeSession(ids(i["vector"]), ids(i["text"]), set(ids(i["missing"])))

    result = await retrieve(session, i["query"], i["k"], NOW, cache=cache, embedder=embedder, enabled=i["enabled"])

    names = {f"kb:{v.hex[:16]}": k for k, v in CHUNK.items()}
    assert "|".join(names[e.id] for e in result) == case["expected"]["ids"]
    assert len(embeds) == case["expected"]["embeds"]
    assert all(e.source == "document" and e.key == "knowledge" for e in result)
    if i["cache"] == "miss":
        assert len(redis.store) == 1
