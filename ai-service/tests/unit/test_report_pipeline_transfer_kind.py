"""Unit report Function490: transfer_kind_for — names the own-wallet move kind from text and direction."""

import pytest

from app.core.enums import TransactionType
from app.pipeline.stages.extractor import transfer_kind_for

CASES = [
    {"id": "UTCID01", "type": "N", "scenario": "ATM cash withdrawal", "input": {"text": "RUT TIEN ATM 500,000", "tx": "debit"}, "expected": {"kind": "atm_withdrawal"}},
    {"id": "UTCID02", "type": "N", "scenario": "Wallet top-up from a bank", "input": {"text": "Nap tien tu Vietcombank", "tx": "credit"}, "expected": {"kind": "wallet_topup"}},
    {"id": "UTCID03", "type": "N", "scenario": "Move to own account", "input": {"text": "Chuyen tien den TK chinh chu", "tx": "debit"}, "expected": {"kind": "own_account"}},
    {"id": "UTCID04", "type": "N", "scenario": "Withdraw from wallet to bank", "input": {"text": "Rut tien ve tai khoan ngan hang", "tx": "credit"}, "expected": {"kind": "wallet_withdrawal"}},
    {"id": "UTCID05", "type": "B", "scenario": "Top-up seen from the paying side", "input": {"text": "Nap tien vao vi MoMo", "tx": "debit"}, "expected": {"kind": "wallet_topup"}},
    {"id": "UTCID06", "type": "B", "scenario": "Cashback mentioning top-up is not a transfer", "input": {"text": "CASHBACK nap tien", "tx": "credit"}, "expected": {"kind": "None"}},
    {"id": "UTCID07", "type": "A", "scenario": "Refund text", "input": {"text": "Hoan tien don hang Shopee", "tx": "credit"}, "expected": {"kind": "None"}},
    {"id": "UTCID08", "type": "A", "scenario": "Ordinary purchase", "input": {"text": "Mua ca phe", "tx": "debit"}, "expected": {"kind": "None"}},
    {"id": "UTCID09", "type": "A", "scenario": "Empty text", "input": {"text": "", "tx": "debit"}, "expected": {"kind": "None"}},
]


@pytest.mark.parametrize("case", CASES, ids=[c["id"] for c in CASES])
def test_transfer_kind_report_case(case):
    i, e = case["input"], case["expected"]

    result = transfer_kind_for(i["text"], TransactionType(i["tx"]))

    assert result == (None if e["kind"] == "None" else e["kind"])
