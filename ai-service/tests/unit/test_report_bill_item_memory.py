"""Unit report Function474-475: item_memory.lookup and record — per-user item categories, filtered names, rowcount totals, one trim and commit."""

import uuid

import pytest

from app.bill import item_memory
from app.bill.item_memory import MAX_ROWS_PER_USER, lookup, record

USER = "a" * 64
CAT = {"food": uuid.UUID(int=1), "drink": uuid.UUID(int=2)}

LOOKUP_CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Known keys return their category and source", "input": {"keys": "tra sua|ca phe", "stored": "tra sua=drink:corrected|ca phe=drink:accepted"}, "expected": {"hits": "ca phe=drink:accepted|tra sua=drink:corrected", "queries": 1}},
    {"id": "UTCID02", "type": "N", "scenario": "Keys the user has not saved are absent", "input": {"keys": "tra sua|banh mi", "stored": "tra sua=drink:corrected"}, "expected": {"hits": "tra sua=drink:corrected", "queries": 1}},
    {"id": "UTCID03", "type": "B", "scenario": "No saved key gives an empty result", "input": {"keys": "banh mi", "stored": ""}, "expected": {"hits": "", "queries": 1}},
    {"id": "UTCID04", "type": "A", "scenario": "An empty key list returns at once without a query", "input": {"keys": "", "stored": "tra sua=drink:corrected"}, "expected": {"hits": "", "queries": 0}},
]

RECORD_CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Two usable items are written", "input": {"entries": "Trà sữa trân châu=drink:corrected|Cà phê sữa=drink:accepted", "rowcounts": "1,1"}, "expected": {"written": 2, "upserts": "tra sua tran chau|ca phe sua"}},
    {"id": "UTCID02", "type": "N", "scenario": "An accepted item that does not override a correction is not counted", "input": {"entries": "Cà phê sữa=food:accepted", "rowcounts": "0"}, "expected": {"written": 0, "upserts": "ca phe sua"}},
    {"id": "UTCID03", "type": "B", "scenario": "A one-letter name is skipped", "input": {"entries": "A=food:corrected|Cà phê sữa=drink:corrected", "rowcounts": "1"}, "expected": {"written": 1, "upserts": "ca phe sua"}},
    {"id": "UTCID04", "type": "B", "scenario": "A name with a long digit run is skipped", "input": {"entries": "Bánh mì 0912345678=food:corrected", "rowcounts": ""}, "expected": {"written": 0, "upserts": ""}},
    {"id": "UTCID05", "type": "B", "scenario": "A product code is skipped", "input": {"entries": "SKU 8934567890123=food:accepted", "rowcounts": ""}, "expected": {"written": 0, "upserts": ""}},
    {"id": "UTCID06", "type": "A", "scenario": "No entries still trims and commits", "input": {"entries": "", "rowcounts": ""}, "expected": {"written": 0, "upserts": ""}},
]


def parse(text):
    out = {}
    for part in (p for p in text.split("|") if p):
        key, value = part.split("=")
        category, source = value.split(":")
        out[key] = (category, source)
    return out


class Rows:
    def __init__(self, rows=None, rowcount=0):
        self._rows, self.rowcount = rows or [], rowcount

    def all(self):
        return self._rows


class FakeSession:
    def __init__(self, stored=None, rowcounts=()):
        self.stored, self.rowcounts = stored or {}, list(rowcounts)
        self.calls: list[tuple[str, dict]] = []
        self.commits = 0

    async def execute(self, statement, params):
        sql = str(statement)
        self.calls.append((sql, params))
        if sql.startswith("SELECT"):
            return Rows([(k, CAT[c], s) for k, (c, s) in self.stored.items() if k in params["keys"]])
        if sql.startswith("INSERT"):
            return Rows(rowcount=self.rowcounts.pop(0))
        return Rows()

    async def commit(self):
        self.commits += 1


@pytest.mark.parametrize("case", LOOKUP_CASES, ids=[c["id"] for c in LOOKUP_CASES])
async def test_lookup_report_case(case):
    session = FakeSession(parse(case["input"]["stored"]))
    keys = [k for k in case["input"]["keys"].split("|") if k]

    hits = await lookup(session, USER, keys)

    names = {v: k for k, v in CAT.items()}
    assert "|".join(f"{k}={names[h.category_id]}:{h.source}" for k, h in sorted(hits.items())) == case["expected"]["hits"]
    assert len(session.calls) == case["expected"]["queries"]
    assert all(p["user"] == USER for _, p in session.calls)


@pytest.mark.parametrize("case", RECORD_CASES, ids=[c["id"] for c in RECORD_CASES])
async def test_record_report_case(case):
    i, e = case["input"], case["expected"]
    session = FakeSession(rowcounts=[int(x) for x in i["rowcounts"].split(",") if x])
    entries = [(name, CAT[c], s) for name, (c, s) in parse(i["entries"]).items()]

    written = await record(session, USER, entries)

    assert written == e["written"]
    upserts = [p for sql, p in session.calls if sql.startswith("INSERT")]
    assert "|".join(p["key"] for p in upserts) == e["upserts"]
    trims = [p for sql, p in session.calls if sql.startswith("DELETE")]
    assert trims == [{"user": USER, "cap": MAX_ROWS_PER_USER}]
    assert session.commits == 1
