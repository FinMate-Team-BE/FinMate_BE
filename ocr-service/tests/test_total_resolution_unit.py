from parsing.totals import resolve_total
from parsing.extract import items_cross_check
from reading.ocr import OcrBox


def test_resolve_printed_subtotal_and_total():
    boxes = [OcrBox("Tam tinh", .99, 50, 100, 400, 130), OcrBox("120.000", .99, 800, 100, 950, 130),
             OcrBox("Tong thanh toan", .99, 50, 150, 400, 180), OcrBox("120.000", .99, 800, 150, 950, 180)]
    assert resolve_total(boxes, [b.text for b in boxes]) == (120_000, True, "read")


def test_resolve_empty_has_no_total():
    assert resolve_total([], []) == (None, False, "read")


def test_cross_check_empty_has_no_items():
    assert items_cross_check([]) == {"items_sum": None, "items_count": 0}


def test_cross_check_ignores_account_and_date_lines():
    assert items_cross_check(["STK 2 50000 100000", "Ngay 2/12/2026"]) == {"items_sum": None, "items_count": 0}
