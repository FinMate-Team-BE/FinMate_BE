"""Unit report Function526: items.payable_total — the amount on the same row as the payable label; 'Tổng cộng' only when it is the only one."""
import pathlib
import sys

import pytest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))

from parsing.items import payable_total
from reading.ocr import OcrBox

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Payable label with its amount", "input": {"rows": "Tong thanh toan=135.000"}, "expected": {"total": "135000"}},
    {"id": "UTCID02", "type": "N", "scenario": "Payable label wins over subtotal and tax", "input": {"rows": "Tong cong=120.000;Thue VAT=12.000;Phai tra=132.000"}, "expected": {"total": "132000"}},
    {"id": "UTCID03", "type": "N", "scenario": "Single 'Tổng cộng' row", "input": {"rows": "Tong cong=120.000"}, "expected": {"total": "120000"}},
    {"id": "UTCID04", "type": "B", "scenario": "Two 'Tổng cộng' rows are block subtotals", "input": {"rows": "Tong cong=120.000;Tong cong=80.000"}, "expected": {"total": "None"}},
    {"id": "UTCID05", "type": "B", "scenario": "Amount below the minimum is ignored", "input": {"rows": "Phai tra=500"}, "expected": {"total": "None"}},
    {"id": "UTCID06", "type": "A", "scenario": "Goods subtotal is not the total", "input": {"rows": "Tong cong tien hang=120.000"}, "expected": {"total": "None"}},
    {"id": "UTCID07", "type": "A", "scenario": "Cash given is not the total", "input": {"rows": "Tien khach dua=200.000"}, "expected": {"total": "None"}},
    {"id": "UTCID08", "type": "A", "scenario": "No boxes", "input": {"rows": ""}, "expected": {"total": "None"}},
]


def boxes(text):
    out = []
    for n, row in enumerate(filter(None, text.split(";"))):
        label, amount = row.split("=")
        y = 100 + 40 * n
        out += [OcrBox(label, 0.9, 0, y, 150, y + 10), OcrBox(amount, 0.9, 200, y, 260, y + 10)]
    return out


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_payable_total_report_case(case):
    e = case["expected"]["total"]
    assert payable_total(boxes(case["input"]["rows"])) == (None if e == "None" else int(e))
