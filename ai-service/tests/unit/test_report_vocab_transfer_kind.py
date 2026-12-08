"""Unit report Function513: notification_vocab.transfer_kind — longest phrase wins, exclusions first, kind must fit the direction."""

import pytest

from app.services.notification_vocab import transfer_kind

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "ATM withdrawal is money out", "input": {"text": "rut tien atm", "direction": "debit"}, "expected": {"kind": "atm_withdrawal"}},
    {"id": "UTCID02", "type": "N", "scenario": "ATM deposit is money in", "input": {"text": "nop tien atm", "direction": "credit"}, "expected": {"kind": "atm_deposit"}},
    {"id": "UTCID03", "type": "N", "scenario": "Wallet top-up", "input": {"text": "nap tien vi momo", "direction": "debit"}, "expected": {"kind": "wallet_topup"}},
    {"id": "UTCID04", "type": "N", "scenario": "Wallet withdrawal to a bank", "input": {"text": "rut tien ve ngan hang", "direction": "credit"}, "expected": {"kind": "wallet_withdrawal"}},
    {"id": "UTCID05", "type": "N", "scenario": "Own-account move", "input": {"text": "chuyen tien tk chinh chu", "direction": "debit"}, "expected": {"kind": "own_account"}},
    {"id": "UTCID06", "type": "B", "scenario": "Shorter 'rut tien' alone", "input": {"text": "rut tien", "direction": "debit"}, "expected": {"kind": "wallet_withdrawal"}},
    {"id": "UTCID07", "type": "B", "scenario": "ATM withdrawal in the wrong direction gives no hint", "input": {"text": "rut tien atm", "direction": "credit"}, "expected": {"kind": "None"}},
    {"id": "UTCID08", "type": "A", "scenario": "Phone top-up is excluded as a payment", "input": {"text": "nap tien dien thoai", "direction": "debit"}, "expected": {"kind": "None"}},
    {"id": "UTCID09", "type": "A", "scenario": "Ordinary purchase", "input": {"text": "mua hang", "direction": "debit"}, "expected": {"kind": "None"}},
    {"id": "UTCID10", "type": "A", "scenario": "Empty text", "input": {"text": "", "direction": "debit"}, "expected": {"kind": "None"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_transfer_kind_report_case(case):
    i, e = case["input"], case["expected"]["kind"]
    assert transfer_kind(i["text"], i["direction"]) == (None if e == "None" else e)
