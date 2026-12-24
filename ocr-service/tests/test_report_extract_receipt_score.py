"""Unit report Function523: extract.receipt_score — how much the OCR text looks like a receipt."""
import pathlib
import sys

import pytest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))

from parsing.extract import receipt_score

TEXTS = {
    "receipt": ["HIGHLANDS COFFEE", "123 Le Loi Q1", "Ca phe sua 45.000", "Tra dao 55.000", "Banh mi 35.000", "TONG CONG 135.000", "Tien mat 200.000", "Tien thoi 65.000", "Cam on quy khach"],
    "menu": ["Thuc don", "Pho bo 45.000", "Bun cha 50.000"],
    "total_only": ["TONG CONG 135.000"],
    "id_card": ["CAN CUOC CONG DAN", "Ho va ten"],
    "empty": [],
}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Full receipt with total label and receipt words", "input": {"text": "receipt"}, "expected": {"score": 8}},
    {"id": "UTCID02", "type": "N", "scenario": "Menu has prices but no total label", "input": {"text": "menu"}, "expected": {"score": 2}},
    {"id": "UTCID03", "type": "B", "scenario": "Only a total line", "input": {"text": "total_only"}, "expected": {"score": 3}},
    {"id": "UTCID04", "type": "A", "scenario": "ID card text", "input": {"text": "id_card"}, "expected": {"score": 0}},
    {"id": "UTCID05", "type": "A", "scenario": "No lines", "input": {"text": "empty"}, "expected": {"score": 0}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_receipt_score_report_case(case):
    assert receipt_score(TEXTS[case["input"]["text"]]) == case["expected"]["score"]
