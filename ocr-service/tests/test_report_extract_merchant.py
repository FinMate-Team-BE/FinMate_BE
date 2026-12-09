"""Unit report Function524: extract.extract_merchant — the shop name, or None when only a venue word or a greeting is left."""
import pathlib
import sys

import pytest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))

from parsing.extract import extract_merchant

TEXTS = {
    "highlands": ["HIGHLANDS COFFEE", "123 Le Loi Q1", "Ca phe sua 45.000", "TONG CONG 45.000"],
    "venue_only": ["COFFEE", "Ca phe 45.000"],
    "greeting_first": ["Xin chao quy khach", "PHO THIN", "Pho 60.000"],
    "address_only": ["123 Le Loi Q1"],
    "empty": [],
}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Shop name on the first line", "input": {"text": "highlands"}, "expected": {"merchant": "HIGHLANDS COFFEE"}},
    {"id": "UTCID02", "type": "B", "scenario": "Only an address line is returned as is", "input": {"text": "address_only"}, "expected": {"merchant": "123 Le Loi Q1"}},
    {"id": "UTCID03", "type": "A", "scenario": "Only a venue word left after the logo was lost", "input": {"text": "venue_only"}, "expected": {"merchant": "None"}},
    {"id": "UTCID04", "type": "A", "scenario": "Greeting first line gives no name", "input": {"text": "greeting_first"}, "expected": {"merchant": "None"}},
    {"id": "UTCID05", "type": "A", "scenario": "No lines", "input": {"text": "empty"}, "expected": {"merchant": "None"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_extract_merchant_report_case(case):
    e = case["expected"]["merchant"]
    assert extract_merchant(TEXTS[case["input"]["text"]]) == (None if e == "None" else e)
