"""Unit report Function519: amount_slang.is_money — a slang unit means money unless the next word or context says otherwise."""

import pytest

from app.utils.amount_slang import is_money

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "'củ' means a million", "input": {"word": "củ", "text": "hai củ tiền nhà", "occurrence": "first"}, "expected": {"money": True}},
    {"id": "UTCID02", "type": "N", "scenario": "'tỏi' means a billion", "input": {"word": "tỏi", "text": "1 tỏi", "occurrence": "first"}, "expected": {"money": True}},
    {"id": "UTCID03", "type": "N", "scenario": "'lít' alone is money", "input": {"word": "lít", "text": "một lít", "occurrence": "first"}, "expected": {"money": True}},
    {"id": "UTCID04", "type": "B", "scenario": "Upper-case word is still matched", "input": {"word": "LÍT", "text": "một LÍT", "occurrence": "first"}, "expected": {"money": True}},
    {"id": "UTCID05", "type": "B", "scenario": "'củ từ ví' is money taken from a wallet", "input": {"word": "củ", "text": "1 củ từ ví", "occurrence": "first"}, "expected": {"money": True}},
    {"id": "UTCID06", "type": "B", "scenario": "Repeated word: last 'lít' without its own context is money", "input": {"word": "lít", "text": "đi chợ mua ba lít rượu hết một lít", "occurrence": "last"}, "expected": {"money": True}},
    {"id": "UTCID07", "type": "B", "scenario": "Repeated word: first 'lít' followed by 'rượu' is not money", "input": {"word": "lít", "text": "đi chợ mua ba lít rượu hết một lít", "occurrence": "first"}, "expected": {"money": False}},
    {"id": "UTCID08", "type": "A", "scenario": "Fuel context", "input": {"word": "lít", "text": "đổ xăng 2 lít", "occurrence": "first"}, "expected": {"money": False}},
    {"id": "UTCID09", "type": "A", "scenario": "'củ cải' is a radish", "input": {"word": "củ", "text": "mua 2 củ cải", "occurrence": "first"}, "expected": {"money": False}},
    {"id": "UTCID10", "type": "A", "scenario": "'củ từ' at the end is a yam", "input": {"word": "củ", "text": "mua củ từ", "occurrence": "first"}, "expected": {"money": False}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_is_money_report_case(case):
    i = case["input"]
    text, word = i["text"], i["word"]
    start = text.rindex(word) if i["occurrence"] == "last" else text.index(word)
    number_start = text.rindex(" ", 0, start - 1) + 1 if " " in text[:start - 1] else 0

    assert is_money(word, text, start + len(word), number_start) is case["expected"]["money"]
