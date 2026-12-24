"""Unit report Function525: extract.analyze — merchant, total, category and the review flag from OCR lines."""
import pathlib
import sys

import pytest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))

from parsing.extract import analyze

RECEIPT = ["HIGHLANDS COFFEE", "123 Le Loi Q1", "Ca phe sua 45.000", "Tra dao 55.000", "Banh mi 35.000", "TONG CONG 135.000", "Tien mat 200.000", "Tien thoi 65.000", "Cam on quy khach"]
TEXTS = {"receipt": RECEIPT, "no_total": ["PHO THIN", "Pho 60.000", "Tra da 5.000"], "empty": []}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Clear receipt from a known brand", "input": {"text": "receipt", "conf": 0.95, "lookup": "none", "known": "none", "forced": "null"}, "expected": {"merchant": "HIGHLANDS COFFEE", "total": "135000", "category": "dining/brand", "review": False}},
    {"id": "UTCID02", "type": "N", "scenario": "User's remembered category wins", "input": {"text": "receipt", "conf": 0.95, "lookup": "shopping", "known": "none", "forced": "null"}, "expected": {"merchant": "HIGHLANDS COFFEE", "total": "135000", "category": "shopping/memory", "review": False}},
    {"id": "UTCID03", "type": "N", "scenario": "A shop the user confirmed before is found anywhere", "input": {"text": "receipt", "conf": 0.95, "lookup": "none", "known": "Highlands Coffee", "forced": "null"}, "expected": {"merchant": "Highlands Coffee", "total": "135000", "category": "dining/brand", "review": False}},
    {"id": "UTCID04", "type": "B", "scenario": "Row-based total replaces the line rule", "input": {"text": "receipt", "conf": 0.95, "lookup": "none", "known": "none", "forced": "150000"}, "expected": {"merchant": "HIGHLANDS COFFEE", "total": "150000", "category": "dining/brand", "review": False}},
    {"id": "UTCID05", "type": "B", "scenario": "Low OCR confidence drops the shop name and needs review", "input": {"text": "receipt", "conf": 0.3, "lookup": "none", "known": "none", "forced": "null"}, "expected": {"merchant": "None", "total": "135000", "category": "dining/brand", "review": True}},
    {"id": "UTCID06", "type": "A", "scenario": "No total line needs review", "input": {"text": "no_total", "conf": 0.9, "lookup": "none", "known": "none", "forced": "null"}, "expected": {"merchant": "PHO THIN", "total": "None", "category": "-", "review": True}},
    {"id": "UTCID07", "type": "A", "scenario": "No lines at all", "input": {"text": "empty", "conf": 0.9, "lookup": "none", "known": "none", "forced": "null"}, "expected": {"merchant": "None", "total": "None", "category": "other/-", "review": True}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_analyze_report_case(case):
    i, e = case["input"], case["expected"]
    lines = [(t, i["conf"]) for t in TEXTS[i["text"]]]
    lookup = None if i["lookup"] == "none" else (lambda merchant: i["lookup"])
    find_known = None if i["known"] == "none" else (lambda texts: i["known"])
    forced = None if i["forced"] == "null" else int(i["forced"])

    result = analyze(lines, lookup=lookup, find_known=find_known, forced_total=forced)

    assert (str(result["merchant"]), str(result["total_amount"])) == (e["merchant"], e["total"])
    category, source = e["category"].split("/") if "/" in e["category"] else (e["category"], "-")
    if category != "-":
        assert result["category"] == category
    if source != "-":
        assert result["category_source"] == source
    assert result["needs_review"] is e["review"]
    assert result["raw_lines"] == TEXTS[i["text"]]
