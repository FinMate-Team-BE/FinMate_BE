"""Unit report Function481-482: mask_digits and anonymize_body — mask account, card, phone and email data; keep amounts."""

import pytest

from app.core.anonymizer import anonymize_body, mask_digits

MASK_CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "A 10-digit account keeps its last 4 digits", "input": {"value": "0123456789"}, "expected": {"masked": "xxxxxx6789"}},
    {"id": "UTCID02", "type": "N", "scenario": "A 16-digit card keeps its last 4 digits", "input": {"value": "9704123456789012"}, "expected": {"masked": "xxxxxxxxxxxx9012"}},
    {"id": "UTCID03", "type": "B", "scenario": "5 characters keep the last 4", "input": {"value": "12345"}, "expected": {"masked": "x2345"}},
    {"id": "UTCID04", "type": "B", "scenario": "4 characters are fully masked", "input": {"value": "1234"}, "expected": {"masked": "xxxx"}},
    {"id": "UTCID05", "type": "B", "scenario": "1 character is fully masked", "input": {"value": "7"}, "expected": {"masked": "x"}},
    {"id": "UTCID06", "type": "A", "scenario": "An empty value stays empty", "input": {"value": ""}, "expected": {"masked": ""}},
]

BODY_CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "An account number is masked and the amount kept", "input": {"body": "TK 0123456789 nhan +500,000 VND"}, "expected": {"masked": "TK xxxxxx6789 nhan +500,000 VND"}},
    {"id": "UTCID02", "type": "N", "scenario": "A card in groups of 4 keeps its last group", "input": {"body": "The 9704 1234 5678 9012 chi 120.000d"}, "expected": {"masked": "The xxxx xxxx xxxx 9012 chi 120.000d"}},
    {"id": "UTCID03", "type": "N", "scenario": "A card with dashes is masked too", "input": {"body": "The 9704-1234-5678-9012"}, "expected": {"masked": "The xxxx xxxx xxxx 9012"}},
    {"id": "UTCID04", "type": "N", "scenario": "An email address is replaced", "input": {"body": "Gui toi an.nguyen+bank@example.com.vn"}, "expected": {"masked": "Gui toi <email>"}},
    {"id": "UTCID05", "type": "B", "scenario": "A long amount followed by VND is kept", "input": {"body": "So tien 25000000VND"}, "expected": {"masked": "So tien 25000000VND"}},
    {"id": "UTCID06", "type": "B", "scenario": "7 digits are not masked", "input": {"body": "Ma GD 1234567"}, "expected": {"masked": "Ma GD 1234567"}},
    {"id": "UTCID07", "type": "B", "scenario": "8 digits are masked", "input": {"body": "SDT 09123456"}, "expected": {"masked": "SDT xxxx3456"}},
    {"id": "UTCID08", "type": "B", "scenario": "19 digits are masked", "input": {"body": "Ref 1234567890123456789"}, "expected": {"masked": "Ref xxxxxxxxxxxxxxx6789"}},
    {"id": "UTCID09", "type": "B", "scenario": "20 digits are not treated as an account", "input": {"body": "Ref 12345678901234567890"}, "expected": {"masked": "Ref 12345678901234567890"}},
    {"id": "UTCID10", "type": "A", "scenario": "Amounts with thousand separators are kept", "input": {"body": "SD 1.500.000.000 dong"}, "expected": {"masked": "SD 1.500.000.000 dong"}},
    {"id": "UTCID11", "type": "A", "scenario": "An empty body stays empty", "input": {"body": ""}, "expected": {"masked": ""}},
]


@pytest.mark.parametrize("case", MASK_CASES, ids=[c["id"] for c in MASK_CASES])
def test_mask_digits_report_case(case):
    assert mask_digits(case["input"]["value"]) == case["expected"]["masked"]


@pytest.mark.parametrize("case", BODY_CASES, ids=[c["id"] for c in BODY_CASES])
def test_anonymize_body_report_case(case):
    assert anonymize_body(case["input"]["body"]) == case["expected"]["masked"]
