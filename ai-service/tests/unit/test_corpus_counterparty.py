"""Review PR #62, P1-1: tên đối tác theo từng ngân hàng trên corpus không được ít hơn ``main``.

Ngân hàng chỉ có ND (VCB, VNPay, MB không QR) lấy tên từ ND như ``main`` (``_merchant_from_description``), TRỪ khi TOÀN BỘ ND nằm trong danh sách
ghi chú chung (``notification_vocab.GENERIC_NOTES``). Mất tên thì ``CounterpartyKey`` null, khoản định kỳ cũ hết khớp và chi an toàn trừ hai lần.

Mức sàn đo trên ``main`` @ 37831583 bằng cùng Extractor và cùng file seed (bảng trước/sau trong ``.context/TASKS.md`` Phase 108):
(số thông báo tài chính có tên, số tên trùng nhãn ``label.merchant_name``)."""

import json
import pathlib

import pytest

from app.pipeline.stages.extractor import Extractor

CORPUS = pathlib.Path(__file__).resolve().parents[2] / "data" / "corpus"

MAIN_FLOOR = {
    "manual_entry": (8, 8),
    "mb_bank": (32, 31),
    "momo": (33, 33),
    "vietcombank": (34, 32),
    "vnpay": (26, 22),
    "zalopay": (34, 33),
}


def _counts(matcher, now, bank: str) -> tuple[int, int]:
    extractor = Extractor(matcher)
    named = correct = 0
    for line in (CORPUS / f"{bank}.jsonl").read_text(encoding="utf-8").splitlines():
        if not line.strip():
            continue
        row = json.loads(line)
        label = row.get("label") or {}
        if not label.get("is_financial"):
            continue
        outcome = extractor.extract(row["package_name"], row["body"], now)
        name = outcome.merchant_name if outcome else None
        named += bool(name)
        correct += bool(name and label.get("merchant_name") and name.strip().lower() == label["merchant_name"].strip().lower())
    return named, correct


@pytest.mark.parametrize("bank", sorted(MAIN_FLOOR))
def test_each_bank_names_at_least_as_many_counterparties_as_main(matcher, now, bank):
    named, correct = _counts(matcher, now, bank)
    floor_named, floor_correct = MAIN_FLOOR[bank]

    assert named >= floor_named, f"{bank}: {named} thông báo có tên, main có {floor_named}"
    assert correct >= floor_correct, f"{bank}: {correct} tên đúng nhãn, main có {floor_correct}"


VCB = "So du TK VCB 0011001234567 {sign}2,000,000 VND luc 04-12-2026 09:30:00. So du 9,000,000 VND. Ref MBVCB.1234567. ND {nd}"
VNPAY = "Giao dich thanh cong. So tien: 2,000 VND. Noi dung: {nd}. So du: 680,000 VND"
MB = "TK 0123456789|GD: {sign}2,000VND 05/12/2026 08:00|SD: 17,500,000VND|ND: {nd}"
PACKAGES = {"vcb": ("com.VCB", VCB), "vnpay": ("vn.vnpay.vnpayewallet", VNPAY), "mb": ("com.mbmobile", MB)}


def _extract(matcher, now, bank, nd, sign="+"):
    package, template = PACKAGES[bank]
    return Extractor(matcher).extract(package, template.format(nd=nd, sign=sign), now)


# Review lượt 2 PR #62: bảng của reviewer. Mọi ND mà ``main`` ra tên thì PR ra ĐÚNG chuỗi đó (đo trên ``main`` @ 37831583, cả ba ngân hàng ra ND nguyên văn).
# Những ca này từng bị các luật đoán (động từ chi ở đầu, có số, quá 6 từ, chứa cụm trả nợ) xoá mất tên.
MAIN_NAMES = [
    "CONG TY ABC TRA LUONG THANG 11",
    "TRA LUONG T12 CONG TY ABC",
    "TRA LUONG CONG TY ABC",
    "EVN HCMC THANH TOAN TIEN DIEN KY 12",
    "DAT XANH GROUP",
    "DI DONG VIET",
    "AN KHANG",
    "DONG A BANK",
    "AN BINH BANK",
    "NAP TIEN VIETTEL",
    "DONG HOC PHI",
    "MUA HANG SHOPEE",
    "TRA TIEN NHA CO LAN",
    "CONG TY TNHH THUONG MAI DICH VU ABC",
    "TRUONG DAI HOC BACH KHOA HA NOI",
    "CONG TY ABC TRA LUONG THANG",
    "PHARMACITY",
    "TIEN NHA THANG",
    "TRA NO THANG 11",  # ghi chú chung có thêm chữ: vẫn ra tên như main (giới hạn đã biết)
    "Mua com",
]


@pytest.mark.parametrize("bank", sorted(PACKAGES))
@pytest.mark.parametrize("nd", MAIN_NAMES)
def test_a_note_main_names_gives_the_same_name(matcher, now, bank, nd):
    outcome = _extract(matcher, now, bank, nd)

    assert outcome.merchant_name == nd
    assert (outcome.extra_fields or {}).get("counterparty_source") in ("description", "rule")


@pytest.mark.parametrize("bank", sorted(PACKAGES))
def test_a_qr_payment_note_still_names_the_shop(matcher, now, bank):
    assert _extract(matcher, now, bank, "TT QR HIGHLANDS COFFEE").merchant_name == "HIGHLANDS COFFEE"


@pytest.mark.parametrize("bank", sorted(PACKAGES))
@pytest.mark.parametrize("nd", ["tra no", "Trả nợ", "TRA NO", "tien com", "TIEN COM", "chuyen tien", "chuyen khoan", "ck", "an trua", "nhan tien", "  tra   no  "])
def test_a_note_that_is_entirely_a_generic_note_has_no_counterparty(matcher, now, bank, nd):
    assert _extract(matcher, now, bank, nd).merchant_name is None
