"""Unit report Function507: market_extractor.parse_signals — keep valid items, drop bad ones, fail only on a non-array reply."""

import json

import pytest

from app.services.market_extractor import MarketExtractionFailed, parse_signals

TOPICS = ["fuel", "electricity", "other"]
GOOD = {"topic": "fuel", "direction": "up", "fact_status": "actual", "change_percent": 3.5, "effective_date": "2026-12-01", "evidence": " Giá xăng tăng 3,5% từ 1/12. "}


def item(**change):
    return {**GOOD, **change}


RAWS = {
    "one_good": json.dumps([GOOD]),
    "good_and_bad_topic": json.dumps([GOOD, item(topic="gold")]),
    "bad_direction": json.dumps([item(direction="sideways")]),
    "bad_status": json.dumps([item(fact_status="rumour")]),
    "blank_evidence": json.dumps([item(evidence="   ")]),
    "evidence_300": json.dumps([item(evidence="x" * 300)]),
    "evidence_301": json.dumps([item(evidence="x" * 301)]),
    "bool_percent": json.dumps([item(change_percent=True, effective_date=20261201)]),
    "seven_items": json.dumps([GOOD] * 7),
    "not_dict_items": json.dumps(["text", 1, GOOD]),
    "empty_list": "[]",
    "object": json.dumps({"topic": "fuel"}),
    "not_json": "Giá xăng tăng",
}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "One valid item is kept and its evidence trimmed", "input": {"raw": "one_good"}, "expected": {"count": 1, "first": "fuel/up/actual/3.5/2026-12-01", "evidence": "Giá xăng tăng 3,5% từ 1/12."}},
    {"id": "UTCID02", "type": "N", "scenario": "A topic outside the list drops only that item", "input": {"raw": "good_and_bad_topic"}, "expected": {"count": 1, "first": "fuel/up/actual/3.5/2026-12-01", "evidence": "Giá xăng tăng 3,5% từ 1/12."}},
    {"id": "UTCID03", "type": "N", "scenario": "Article without price changes", "input": {"raw": "empty_list"}, "expected": {"count": 0, "first": "", "evidence": ""}},
    {"id": "UTCID04", "type": "B", "scenario": "Evidence of exactly 300 characters is kept", "input": {"raw": "evidence_300"}, "expected": {"count": 1, "first": "fuel/up/actual/3.5/2026-12-01", "evidence": "300 chars"}},
    {"id": "UTCID05", "type": "B", "scenario": "Evidence of 301 characters is dropped", "input": {"raw": "evidence_301"}, "expected": {"count": 0, "first": "", "evidence": ""}},
    {"id": "UTCID06", "type": "B", "scenario": "Boolean percent and numeric date become empty", "input": {"raw": "bool_percent"}, "expected": {"count": 1, "first": "fuel/up/actual/None/None", "evidence": "Giá xăng tăng 3,5% từ 1/12."}},
    {"id": "UTCID07", "type": "B", "scenario": "Only the first 5 items are read", "input": {"raw": "seven_items"}, "expected": {"count": 5, "first": "fuel/up/actual/3.5/2026-12-01", "evidence": "Giá xăng tăng 3,5% từ 1/12."}},
    {"id": "UTCID08", "type": "B", "scenario": "Items that are not objects are skipped", "input": {"raw": "not_dict_items"}, "expected": {"count": 1, "first": "fuel/up/actual/3.5/2026-12-01", "evidence": "Giá xăng tăng 3,5% từ 1/12."}},
    {"id": "UTCID09", "type": "A", "scenario": "Unknown direction", "input": {"raw": "bad_direction"}, "expected": {"count": 0, "first": "", "evidence": ""}},
    {"id": "UTCID10", "type": "A", "scenario": "Unknown fact status", "input": {"raw": "bad_status"}, "expected": {"count": 0, "first": "", "evidence": ""}},
    {"id": "UTCID11", "type": "A", "scenario": "Blank evidence", "input": {"raw": "blank_evidence"}, "expected": {"count": 0, "first": "", "evidence": ""}},
    {"id": "UTCID12", "type": "A", "scenario": "Reply is an object, not an array", "input": {"raw": "object"}, "expected": {"outcome": "Error", "errorCode": "not_list"}},
    {"id": "UTCID13", "type": "A", "scenario": "Reply is not JSON", "input": {"raw": "not_json"}, "expected": {"outcome": "Error", "errorCode": "not_json"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_parse_signals_report_case(case):
    e = case["expected"]
    raw = RAWS[case["input"]["raw"]]

    if e.get("outcome") == "Error":
        with pytest.raises(MarketExtractionFailed) as error:
            parse_signals(raw, TOPICS)
        assert error.value.args[0] == e["errorCode"]
        return

    signals = parse_signals(raw, TOPICS)

    assert len(signals) == e["count"]
    if signals:
        s = signals[0]
        assert f"{s.topic}/{s.direction}/{s.fact_status}/{s.change_percent}/{s.effective_date}" == e["first"]
        assert s.evidence == ("x" * 300 if e["evidence"] == "300 chars" else e["evidence"])
