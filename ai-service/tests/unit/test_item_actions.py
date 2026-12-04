"""Lệnh chat mới trên mục ĐÃ CÓ (plan 2026-12-03-assistant-app-actions, Task 5–8): mục tiêu, tạm dừng khoản định kỳ, chuyển giữa ví của mình, giao dịch cũ."""

from datetime import date, datetime
from zoneinfo import ZoneInfo

import pytest

from app.services import transaction_parser as tp
from app.services.item_parser import GOAL, RECURRING, TRANSACTION, TRANSFER, parse_item

NOW = datetime(2026, 12, 3, 10, 0, tzinfo=ZoneInfo("Asia/Ho_Chi_Minh"))


def parse(text):
    return parse_item(text, NOW, tp.category_from_text)


def draft(text):
    result = parse(text)
    assert result is not None and result.draft is not None, (text, result)
    return result.draft


# ---- Task 5: mục tiêu ----


def test_contribute_to_a_goal_by_name():
    d = draft("góp 500k vào mục tiêu mua xe")

    assert (d.kind, d.amount, d.name, d.operation) == (GOAL, 500_000, "Mua xe", "contribute_named")


def test_change_a_goal_amount_by_name():
    d = draft("đổi mục tiêu mua xe thành 60 triệu")

    assert (d.kind, d.amount, d.name, d.operation) == (GOAL, 60_000_000, "Mua xe", "update_named")


def test_move_a_goal_deadline_by_name():
    d = draft("dời mục tiêu mua xe đến tháng 12 năm 2027")

    assert (d.kind, d.name, d.operation, d.deadline) == (GOAL, "Mua xe", "reschedule_named", date(2027, 12, 31))


def test_cancel_a_goal_by_name():
    d = draft("huỷ mục tiêu mua xe")

    assert (d.kind, d.name, d.operation) == (GOAL, "Mua xe", "delete_named")


def test_a_goal_command_without_a_name_asks_which_goal():
    result = parse("góp 500k vào mục tiêu")

    assert result.draft is None
    assert "mục tiêu nào" in result.reply


@pytest.mark.parametrize("text", ["mục tiêu mua xe của tôi đến đâu rồi", "tạo mục tiêu mua xe 50 triệu trong 1 năm"])
def test_goal_questions_and_new_goals_are_not_commands(text):
    assert parse(text) is None


def test_contributing_through_chat_is_an_item_not_a_new_goal():
    parsed = tp.parse_chat("góp 500k vào mục tiêu mua xe", now=NOW)

    assert parsed.intent == "create_item"
    assert parsed.item.operation == "contribute_named"


def test_creating_a_goal_through_chat_still_creates_a_goal():
    assert tp.parse_chat("tạo mục tiêu mua xe 50 triệu trong 1 năm", now=NOW).intent == "create_goal"


# ---- Task 6: tạm dừng / bật lại khoản định kỳ ----


@pytest.mark.parametrize(
    ("text", "name", "operation"),
    [("tạm dừng khoản Netflix", "Netflix", "pause_named"), ("bật lại gói Spotify", "Spotify", "resume_named")],
)
def test_pause_and_resume_a_recurring_item_by_name(text, name, operation):
    d = draft(text)

    assert (d.kind, d.name, d.operation) == (RECURRING, name, operation)


@pytest.mark.parametrize("text", ["thôi", "dừng ăn vặt 200k"])
def test_not_a_pause(text):
    result = parse(text)

    assert result is None or result.draft is None or result.draft.operation != "pause_named"


# ---- Task 7: chuyển giữa ví của mình ----


def test_move_money_between_own_wallets():
    d = draft("chuyển 2 triệu từ tiền mặt sang Vietcombank")

    assert (d.kind, d.amount, d.name, d.target_name, d.operation) == (TRANSFER, 2_000_000, "Tiền mặt", "Vietcombank", "transfer")


def test_an_unlisted_direction_word_is_not_a_transfer():
    assert parse("rút 500k từ MoMo về tiền mặt") is None


def test_paying_someone_is_still_an_expense():
    assert parse("chuyển khoản cho An 500k") is None
    assert tp.parse_chat("chuyển khoản cho An 500k", now=NOW).intent != "create_item"


def test_a_transfer_without_the_source_wallet_stays_a_recorded_transfer():
    assert parse("chuyển 2 triệu sang Vietcombank") is None  # câu cũ "chuyển ... sang tiết kiệm" vẫn ghi giao dịch chuyển


# ---- Task 8: giao dịch cũ ----


def test_change_the_amount_of_yesterdays_transaction():
    d = draft("sửa khoản phở hôm qua thành 60k")

    assert (d.kind, d.name, d.amount, d.operation, d.date_from, d.date_to) == (TRANSACTION, "Phở", 60_000, "update_named", date(2026, 12, 2), date(2026, 12, 2))


def test_editing_an_old_transaction_records_nothing_new():
    parsed = tp.parse_chat("sửa khoản phở hôm qua thành 60k", now=NOW)

    assert parsed.intent == "create_item"
    assert parsed.item.kind == TRANSACTION
    assert parsed.entry is None and not parsed.entries


def test_move_a_transaction_to_another_category():
    d = draft("đổi khoản grab sáng nay sang nhóm đi lại")

    assert (d.kind, d.name, d.operation, d.date_from, d.date_to) == (TRANSACTION, "Grab", "recategorize_named", date(2026, 12, 3), date(2026, 12, 3))
    assert d.category == tp.category_from_text("di lai")


def test_delete_a_transaction_without_a_day_searches_the_last_days():
    d = draft("xoá giao dịch cà phê")

    assert (d.kind, d.name, d.operation, d.date_from, d.date_to) == (TRANSACTION, "Cà phê", "delete_named", date(2026, 11, 26), date(2026, 12, 3))


def test_deleting_a_named_item_without_a_day_is_unchanged():
    d = draft("xoá khoản Netflix")

    assert (d.kind, d.operation) == ("any", "delete_named")


@pytest.mark.parametrize("text", ["hôm nay tăng lương lên 20 triệu", "hôm qua đổi tiền còn 500k", "sáng nay xoá app ngân hàng"])
def test_a_date_alone_does_not_make_a_transaction_edit(text):
    assert parse(text) is None


@pytest.mark.parametrize("text", ["chuyển 35k từ ví sang thẻ", "chuyển 1tr2 từ thẻ sang ví"])
def test_generic_wallet_words_keep_the_old_transfer_draft(text):
    assert parse(text) is None
    assert tp.parse_chat(text, now=NOW).intent == "transfer_money"


def test_a_transaction_command_without_a_name_is_not_a_command():
    assert parse("bỏ giao dịch này") is None
