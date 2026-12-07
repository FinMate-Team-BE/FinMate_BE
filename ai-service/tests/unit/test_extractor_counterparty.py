"""Ghi chú chuyển khoản không còn thành tên đối tác (plan 2026-12-05-bank-notification-counterparty, Task 2).

Thông báo ngân hàng chỉ có NỘI DUNG do người chuyển gõ; tên đối tác chỉ có khi mẫu có trường tên riêng hoặc ghi chú có bằng chứng.
Mẫu đúng định dạng thật của từng ngân hàng, ghi chú thay bằng "tra no"."""

import pytest

from app.pipeline.stages.extractor import Extractor

VIETIN = "VietinBank:04/12/2026 22:51 TK:107876452515 GD:{sign}2,000 VND SDC:1,247,116 VND ND:{nd}"


def vietin(nd, sign="+"):
    return VIETIN.format(sign=sign, nd=nd)


def run(matcher, now, package, body):
    return Extractor(matcher).extract(package, body, now)


def test_vietinbank_free_note_is_a_note_not_a_counterparty(matcher, now):
    outcome = run(matcher, now, "com.vietinbank.ipay", vietin("CT DEN:504T26C060RWGXW5 tra no"))

    assert outcome.matched_pattern_name == "vietinbank_v4"
    assert outcome.merchant_name is None
    assert outcome.description == "tra no"
    assert "counterparty_source" not in (outcome.extra_fields or {})
    assert outcome.confidence >= 0.85  # thiếu đối tác vẫn một chạm được (mọi mức của mẫu ≥ ngưỡng)


@pytest.mark.parametrize(
    ("nd", "sign", "merchant", "description", "reference"),
    [
        ("CT DEN:504T26C060RWGXW5 LE MINH TUAN chuyen tien", "+", "LE MINH TUAN", "LE MINH TUAN chuyen tien", "504T26C060RWGXW5"),
        ("504D610198WKW4EV LE XUAN THO chuyen tien (0889341474)", "+", "LE XUAN THO", "LE XUAN THO chuyen tien (0889341474)", "504D610198WKW4EV"),
        ("CT DI:504K26B0LGD04NYZ QR - LE XUAN THO Chuyen tien; tai iPay", "-", "LE XUAN THO", "QR - LE XUAN THO Chuyen tien; tai iPay", "504K26B0LGD04NYZ"),
        ("CT DEN:504T26C06141GKL0 Le Minh Tuan chuyen khoan nhanh qua Zalo", "+", "Le Minh Tuan", "Le Minh Tuan chuyen khoan nhanh qua Zalo", "504T26C06141GKL0"),
        ("CT DI:628111031960 tra no", "-", None, "tra no", "628111031960"),
        ("CT DEN:504T26C06206E5KR tien com", "+", None, "tien com", "504T26C06206E5KR"),
    ],
)
def test_vietinbank_name_only_with_evidence(matcher, now, nd, sign, merchant, description, reference):
    outcome = run(matcher, now, "com.vietinbank.ipay", vietin(nd, sign))

    assert (outcome.merchant_name, outcome.description) == (merchant, description)
    assert (outcome.extra_fields or {}).get("counterparty_source") == ("rule" if merchant else None)


def test_vietinbank_note_with_more_than_a_generic_phrase_is_named_like_main(matcher, now):
    """Review lượt 2 PR #62 P1-1: ND chỉ thành ghi chú khi TOÀN BỘ ND là cụm trong ``GENERIC_NOTES``. "0982815244_Mua com" có thêm chữ nên ra tên
    như ``main`` (giới hạn đã biết, TASKS Phase 108), không còn luật "có chữ số" đoán thay."""
    outcome = run(matcher, now, "com.vietinbank.ipay", vietin("CT DEN:504T26C06206E5KQ 0982815244_Mua com"))

    assert (outcome.merchant_name, outcome.description) == ("0982815244_Mua com", "0982815244_Mua com")
    assert outcome.extra_fields["counterparty_source"] == "description"


@pytest.mark.parametrize(
    ("package", "body"),
    [
        ("com.mbmobile", "TK 0123456789|GD: +2,000VND 05/12/2026 08:00|SD: 17,500,000VND|ND: tra no"),
        (
            "com.vnpay.bidv",
            "Thời gian giao dịch: 01:30 04/12/2026. Tài khoản thanh toán: 1234567890 Số tiền GD: +2,000 VND Số dư cuối: 1,000,000 VND Nội dung giao dịch: tra no Mã giao dịch: 0001AbCdEf",
        ),
        ("com.tpb.mb.gprsandroid", "(TPBank): 04/12/25;22:07 TK: xxxx1234567 PS:+2,000VND SD: 980VND SD KHA DUNG: 980VND ND: tra no SO GD: 667DDBBVND000002"),
        ("com.vnpay.Agribank3g", "Agribank: 16:17 04/12/2026 Tài khoản 1234xxxx5678 +2,000VND. Nội dung giao dịch: tra no. Số dư cuối: 80,136,010VND"),
        ("com.VCB", "So du TK VCB 0011001234567 +2,000 VND luc 04-12-2026 09:30:00. So du 2,000,000 VND. Ref 55512345-tra no-MA GD 0042"),
        ("vn.vnpay.vnpayewallet", "Giao dich thanh cong. So tien: 2,000 VND. Noi dung: tra no. So du: 680,000 VND"),
    ],
)
def test_other_banks_with_only_a_note_have_no_counterparty(matcher, now, package, body):
    outcome = run(matcher, now, package, body)

    assert outcome.merchant_name is None
    assert outcome.description is not None and "tra no" in outcome.description


@pytest.mark.parametrize(
    ("package", "body", "merchant"),
    [
        ("com.mbmobile", "TK 0123456789|GD: -75,000VND 09/09/2026 10:28|SD: 2,500,000VND|ND: TT QR HIGHLANDS COFFEE", "HIGHLANDS COFFEE"),
        (
            "com.VCB",
            "So du TK VCB 9982815244 +2,000 VND luc 04-12-2026 16:16:02. So du 140,000 VND. Ref MBVCB.17184288636.673829.tra no.CT tu 6353866323 NGUYEN VAN A toi 9982815244 LE MINH TUAN tai BIDV",
            "NGUYEN VAN A",
        ),
        ("com.mservice.momotransfer", "Bạn đã nhận 500.000đ từ NGUYEN VAN A. Số dư: 3.000.000đ", "NGUYEN VAN A"),
        ("com.mbmobile", "TK 0123456789|GD: +2,000VND 05/12/2026 08:00|SD: 17,500,000VND|ND: NGUYEN VAN A chuyen tien", "NGUYEN VAN A"),
    ],
)
def test_structured_or_proven_names_are_kept(matcher, now, package, body, merchant):
    assert run(matcher, now, package, body).merchant_name == merchant
