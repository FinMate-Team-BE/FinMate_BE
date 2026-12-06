"""Tên đối tác chỉ được lấy từ ghi chú chuyển khoản khi có bằng chứng (plan 2026-12-05-bank-notification-counterparty, Task 1)."""

import pytest

from app.services import notification_vocab


@pytest.mark.parametrize(
    ("note", "name"),
    [
        ("LE MINH TUAN chuyen tien", "LE MINH TUAN"),  # ghi chú mặc định "TÊN chuyen tien"
        ("QR - LE XUAN THO Chuyen tien; tai iPay", "LE XUAN THO"),  # tiền tố QR, rồi cắt hậu tố
        ("TT QR HIGHLANDS COFFEE", "HIGHLANDS COFFEE"),  # tiền tố thanh toán QR
        ("THANH TOAN hoa don EVN", "hoa don EVN"),
        ("Le Minh Tuan chuyen khoan nhanh qua Zalo", "Le Minh Tuan"),
    ],
)
def test_a_name_is_taken_only_when_the_note_proves_it(note, name):
    assert notification_vocab.counterparty_from_note(note) == name


@pytest.mark.parametrize(
    "note",
    [
        "tra no",
        "tien com",
        "Mua nuoc",
        "0982815244_Mua com",
        "chuyen khoan tra no",  # đứng đầu ghi chú không chứng minh gì
        "tra no chuyen tien",  # ứng viên "tra no" là ghi chú trả nợ
        "CONG TY ABC TRA LUONG THANG 8",  # chữ HOA cũng là ghi chú
        "NGUYEN VAN A 2 chuyen tien",  # có số: không phải tên
        "a b c d e f g chuyen tien",  # quá dài để là tên
        "",
        None,
    ],
)
def test_a_free_note_is_not_a_counterparty(note):
    assert notification_vocab.counterparty_from_note(note) is None
