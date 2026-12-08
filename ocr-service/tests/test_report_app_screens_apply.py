"""Unit report Function521: app_screens.apply — write screen fields over the receipt result; a remembered shop wins the category."""
import pathlib
import sys

import pytest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))

from parsing.app_screens import apply

SCREENS = {
    "ride": {"screen_type": "ride", "merchant": "Grab", "total_amount": 32000, "category": "transport"},
    "ride_forced": {"screen_type": "ride", "merchant": "Grab", "total_amount": 32000, "category": "transport", "force_review": True},
    "no_total": {"screen_type": "bus_ticket", "merchant": "Phuong Trang", "total_amount": None, "category": "transport"},
    "no_merchant": {"screen_type": "cinema_ticket", "merchant": None, "total_amount": 90000, "category": "entertainment"},
    "orders": {"screen_type": "order_list", "category": "shopping", "incomplete_orders": 1,
               "orders": [{"merchant": "SHOP A", "total_amount": 120000}, {"merchant": "SHOP B", "total_amount": 50000}]},
    "orders_empty": {"screen_type": "order_list", "category": "shopping", "incomplete_orders": 2, "orders": []},
}

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Single screen with category from the screen", "input": {"screen": "ride", "remembered": "none"}, "expected": {"merchant": "Grab", "total": "32000", "category": "transport/screen/0.8", "review": False, "orders": ""}},
    {"id": "UTCID02", "type": "N", "scenario": "Remembered shop wins the category", "input": {"screen": "ride", "remembered": "Grab=shopping"}, "expected": {"merchant": "Grab", "total": "32000", "category": "shopping/memory/1.0", "review": False, "orders": ""}},
    {"id": "UTCID03", "type": "N", "scenario": "Order list gives one entry per order and the first as summary", "input": {"screen": "orders", "remembered": "SHOP B=gifts"}, "expected": {"merchant": "SHOP A", "total": "120000", "category": "shopping/screen/0.8", "review": True, "orders": "SHOP A shopping from screen, SHOP B gifts from memory"}},
    {"id": "UTCID04", "type": "B", "scenario": "Screen asks for review on its own", "input": {"screen": "ride_forced", "remembered": "none"}, "expected": {"merchant": "Grab", "total": "32000", "category": "transport/screen/0.8", "review": True, "orders": ""}},
    {"id": "UTCID05", "type": "B", "scenario": "Order list with no readable order", "input": {"screen": "orders_empty", "remembered": "none"}, "expected": {"merchant": "None", "total": "None", "category": "shopping/screen/0.8", "review": True, "orders": "(none)"}},
    {"id": "UTCID06", "type": "A", "scenario": "Missing total needs review", "input": {"screen": "no_total", "remembered": "none"}, "expected": {"merchant": "Phuong Trang", "total": "None", "category": "transport/screen/0.8", "review": True, "orders": ""}},
    {"id": "UTCID07", "type": "A", "scenario": "Missing merchant needs review and is not looked up", "input": {"screen": "no_merchant", "remembered": "None=food"}, "expected": {"merchant": "None", "total": "90000", "category": "entertainment/screen/0.8", "review": True, "orders": ""}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_apply_report_case(case):
    i, e = case["input"], case["expected"]
    memory = {} if i["remembered"] == "none" else dict([i["remembered"].split("=")])
    looked_up = []

    def lookup(name):
        looked_up.append(name)
        return memory.get(name)

    result = {"merchant": "OLD", "total_amount": 1, "category": "other", "raw_lines": ["kept"]}

    apply(result, SCREENS[i["screen"]], lookup, lambda name: f"<{name}>")

    assert result["raw_lines"] == ["kept"] and result["screen_type"] == SCREENS[i["screen"]]["screen_type"]
    assert (str(result["merchant"]), str(result["total_amount"])) == (e["merchant"], e["total"])
    assert f"{result['category']}/{result['category_source']}/{result['category_confidence']}" == e["category"]
    assert result["needs_review"] is e["review"]
    assert None not in looked_up
    if e["orders"]:
        orders = result["orders"]
        if e["orders"] == "(none)":
            assert orders == [] and result["incomplete_orders"] == 2
        else:
            assert [(o["merchant"], o["merchant_display"], o["category"], o["category_source"]) for o in orders] == [
                ("SHOP A", "<SHOP A>", "shopping", "screen"), ("SHOP B", "<SHOP B>", "gifts", "memory")]
