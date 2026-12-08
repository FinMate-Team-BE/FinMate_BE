"""Unit report Function522: app_screens.parse — recognised app screenshots give screen fields; anything else gives None."""
import pathlib
import sys

import pytest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from parsing.app_screens import parse
from test_app_screens import CINEMA, RIDE, SERVICE, SHOPEE

SCREENS = {
    "ride": RIDE, "service": SERVICE, "shopee": SHOPEE, "cinema": CINEMA,
    "cinema_priced": ["THE VAO PHONG CHIEU PHIM", "CGV Vincom Nguyen Chi Thanh", "Nha Ba Nu [C16]", "Gold Class", "TICKET", "TICKET", "TICKET", "VND 195.000", "VND 105.000", "VND 300.000"],
    "paper": ["HIGHLANDS COFFEE", "Cam on quy khach", "TONG CONG 125.000"],
    "no_total": ["Hoàn thành", "Mua lại"],
    "parking": ["PARKING TICKET", "TICKET", "TICKET", "Gio vao 08:00", "Phi 5.000"],
    "empty": [],
}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Ride-hailing screen", "input": {"screen": "ride"}, "expected": {"screenType": "ride", "merchant": "Chuyến xe công nghệ", "total": "32000", "category": "transport", "orders": "0"}},
    {"id": "UTCID02", "type": "N", "scenario": "Electricity bill payment screen", "input": {"screen": "service"}, "expected": {"screenType": "service_payment", "merchant": "ĐIỆN LỰC HỒ CHÍ MINH", "total": "802278", "category": "housing", "orders": "0"}},
    {"id": "UTCID03", "type": "N", "scenario": "Shopping order list", "input": {"screen": "shopee"}, "expected": {"screenType": "order_list", "merchant": "-", "total": "-", "category": "shopping", "orders": "3"}},
    {"id": "UTCID04", "type": "B", "scenario": "Cinema ticket from OCR scraps has no price", "input": {"screen": "cinema"}, "expected": {"screenType": "cinema_ticket", "merchant": "None", "total": "None", "category": "entertainment", "orders": "0"}},
    {"id": "UTCID05", "type": "B", "scenario": "Cinema ticket with prices", "input": {"screen": "cinema_priced"}, "expected": {"screenType": "cinema_ticket", "merchant": "CGV", "total": "300000", "category": "entertainment", "orders": "0"}},
    {"id": "UTCID06", "type": "A", "scenario": "Paper receipt is not an app screen", "input": {"screen": "paper"}, "expected": {"screenType": "None"}},
    {"id": "UTCID07", "type": "A", "scenario": "Order words without an order total", "input": {"screen": "no_total"}, "expected": {"screenType": "None"}},
    {"id": "UTCID08", "type": "A", "scenario": "Parking ticket is not a cinema ticket", "input": {"screen": "parking"}, "expected": {"screenType": "None"}},
    {"id": "UTCID09", "type": "A", "scenario": "No lines", "input": {"screen": "empty"}, "expected": {"screenType": "None"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_parse_report_case(case):
    e = case["expected"]

    result = parse(SCREENS[case["input"]["screen"]])

    if e["screenType"] == "None":
        assert result is None
        return
    assert (result["screen_type"], result["category"]) == (e["screenType"], e["category"])
    if e["merchant"] != "-":
        assert str(result["merchant"]) == e["merchant"] and str(result["total_amount"]) == e["total"]
    assert len(result.get("orders", [])) == int(e["orders"])
