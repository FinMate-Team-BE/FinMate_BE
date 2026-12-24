"""Unit report Function516: provider_formats.derive_fields — contract fields the regexes really capture; amount is required."""

import pytest
import regex

from app.services.provider_formats import derive_fields

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "Full bank template", "input": {"regexes": r"GD: (?P<sign>[+-])(?P<amount>[\d,]+)VND (?P<occurred_at>\S+ \S+)\|SD: (?P<balance>[\d,]+)VND\|ND: (?P<description>.+)"}, "expected": {"fields": "amount,sign,description,occurred_at,balance", "required": "amount"}},
    {"id": "UTCID02", "type": "N", "scenario": "Two patterns are merged", "input": {"regexes": r"(?P<amount>\d+)||(?P<merchant>\w+) (?P<amount>\d+)"}, "expected": {"fields": "amount,merchant", "required": "amount"}},
    {"id": "UTCID03", "type": "B", "scenario": "Only the amount group", "input": {"regexes": r"(?P<amount>\d+)"}, "expected": {"fields": "amount", "required": "amount"}},
    {"id": "UTCID04", "type": "B", "scenario": "Extra non-contract group is ignored", "input": {"regexes": r"(?P<amount>\d+) (?P<ref>\w+)"}, "expected": {"fields": "amount", "required": "amount"}},
    {"id": "UTCID05", "type": "A", "scenario": "No named group", "input": {"regexes": r"\d+"}, "expected": {"fields": "", "required": ""}},
    {"id": "UTCID06", "type": "A", "scenario": "No regex at all", "input": {"regexes": ""}, "expected": {"fields": "", "required": ""}},
    {"id": "UTCID07", "type": "A", "scenario": "Regex that does not compile", "input": {"regexes": r"(?P<amount>\d+"}, "expected": {"outcome": "Error", "errorCode": "regex.error"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_derive_fields_report_case(case):
    e = case["expected"]
    regexes = [r for r in case["input"]["regexes"].split("||") if r]

    if e.get("outcome") == "Error":
        with pytest.raises(regex.error):
            derive_fields(regexes)
        return

    fields = derive_fields(regexes)

    assert ",".join(f["field_key"] for f in fields) == e["fields"]
    assert ",".join(f["field_key"] for f in fields if f["is_required"]) == e["required"]
    assert all(f["source_kind"] == "regex_group" and f["source_ref"] == f["field_key"] for f in fields)
