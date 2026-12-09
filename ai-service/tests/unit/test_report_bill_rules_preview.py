"""Unit report Function480: rules_preview.preview — classify with proposed rules applied in memory, then restore the tables."""

import pytest

from app.bill import brands, classifier
from app.bill.rules_admin import RuleError
from app.bill.rules_preview import preview

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Without proposals only the current result is returned", "input": {"merchant": "Highlands Coffee", "item": "null", "brand": "none", "keyword": "none"}, "expected": {"outcome": "Success", "current": "food/brand", "proposed": "none", "changed": False}},
    {"id": "UTCID02", "type": "N", "scenario": "A proposed brand classifies an unknown store", "input": {"merchant": "Quán Zzz Mới", "item": "null", "brand": "Quan Zzz Moi=dining", "keyword": "none"}, "expected": {"outcome": "Success", "current": "none/none", "proposed": "food/brand", "changed": True}},
    {"id": "UTCID03", "type": "N", "scenario": "A proposed store keyword classifies an unknown store", "input": {"merchant": "Tiệm Qwerty", "item": "null", "brand": "none", "keyword": "merchant:entertainment=qwerty"}, "expected": {"outcome": "Success", "current": "none/none", "proposed": "entertainment/keyword", "changed": True}},
    {"id": "UTCID04", "type": "B", "scenario": "Switching a brand off falls back to the keyword", "input": {"merchant": "Highlands Coffee", "item": "null", "brand": "highlands coffee=dining:off", "keyword": "none"}, "expected": {"outcome": "Success", "current": "food/brand", "proposed": "food/keyword", "changed": True}},
    {"id": "UTCID05", "type": "B", "scenario": "A proposal equal to the current rule changes nothing", "input": {"merchant": "Highlands Coffee", "item": "null", "brand": "highlands coffee=dining", "keyword": "none"}, "expected": {"outcome": "Success", "current": "food/brand", "proposed": "food/brand", "changed": False}},
    {"id": "UTCID06", "type": "B", "scenario": "An item name alone is checked by the item rules", "input": {"merchant": "null", "item": "Trà sữa trân châu", "brand": "none", "keyword": "none"}, "expected": {"outcome": "Success", "current": "item food", "proposed": "none", "changed": False}},
    {"id": "UTCID07", "type": "A", "scenario": "A proposal with an unknown category is refused before any change", "input": {"merchant": "Highlands Coffee", "item": "null", "brand": "abc=food", "keyword": "none"}, "expected": {"outcome": "RuleError", "errorCode": "invalid_category", "status": 422}},
    {"id": "UTCID08", "type": "A", "scenario": "A proposal with no bill or item has nothing to compare", "input": {"merchant": "null", "item": "null", "brand": "abc=dining", "keyword": "none"}, "expected": {"outcome": "Success", "current": "empty", "proposed": "empty", "changed": False}},
]


def proposals(i):
    found_brands, found_keywords = [], []
    if i["brand"] != "none":
        key, rest = i["brand"].split("=")
        category, _, state = rest.partition(":")
        found_brands.append({"brand_key": key, "category_slug": category, "active": state != "off"})
    if i["keyword"] != "none":
        head, word = i["keyword"].split("=")
        kind, category = head.split(":")
        found_keywords.append({"kind": kind, "category_slug": category, "keyword": word})
    return found_brands, found_keywords


def show(side):
    if side is None:
        return "none"
    if side["bill"] is None:
        return f"item {side['item']['rule_slug']}" if side["item"] else "empty"
    return f"{side['bill']['category_slug'] or 'none'}/{side['bill']['source']}"


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_preview_report_case(case):
    i, e = case["input"], case["expected"]
    tables = (dict(brands.BRAND_CATEGORIES), set(brands.WHOLE_WORD_BRANDS), dict(classifier._CATEGORY_KEYWORDS), dict(classifier._PRODUCT_KEYWORDS))
    found_brands, found_keywords = proposals(i)

    def act():
        return preview(merchant_name=None if i["merchant"] == "null" else i["merchant"], item_name=None if i["item"] == "null" else i["item"],
                       proposed_brands=found_brands, proposed_keywords=found_keywords)

    if e["outcome"] != "Success":
        with pytest.raises(RuleError) as error:
            act()
        assert (error.value.status, error.value.code) == (e["status"], e["errorCode"])
    else:
        result = act()
        assert (show(result["current"]), show(result["proposed"]), result["changed"]) == (e["current"], e["proposed"], e["changed"])
    assert (dict(brands.BRAND_CATEGORIES), set(brands.WHOLE_WORD_BRANDS), dict(classifier._CATEGORY_KEYWORDS), dict(classifier._PRODUCT_KEYWORDS)) == tables
