"""Số lượng vàng trong câu hỏi ("2 chỉ vàng", "nửa chỉ vàng", "1 cây vàng") quy ra PHÂN (1 chỉ = 10 phân, 1 cây = 1 lượng = 100 phân), đọc tất định.

Planner dùng số này để kiểm ``gold_phan`` do LLM điền: AI không bao giờ tự chọn số lượng. Không chắc thì trả None để hỏi lại, không đoán."""

import pytest

from app.services.gold_quantity import find_gold_phan, mentions_gold, names_unlisted_gold_kind


@pytest.mark.parametrize(
    ("text", "phan"),
    [
        ("mua 2 chỉ vàng được không", 20),
        ("Mua 2 CHỈ VÀNG được không", 20),
        ("nửa chỉ vàng có đủ tiền không", 5),
        ("mua 2 chỉ rưỡi vàng", 25),
        ("mua 1,5 chỉ vàng", 15),
        ("mua một chỉ vàng được không", 10),
        ("1 cây vàng hết bao nhiêu", 100),
        ("tôi định mua 1 lượng vàng", 100),
        ("mua 5 phân vàng", 5),
        ("mua vàng miếng 2 chỉ được không", 20),
        ("mua 2 chi vang duoc khong", 20),
        ("mua 2 chỉ vàng, 2 chỉ vàng thôi", 20),
    ],
)
def test_a_gold_quantity_is_read_in_phan(text, phan):
    assert find_gold_phan(text) == phan


@pytest.mark.parametrize(
    "text",
    [
        "chỉ còn 2 triệu mua vàng được không",
        "2 chị em đi mua váng sữa",
        "mua 1 cây quất 300k",
        "mua vàng 20 triệu được không",
        "có nên mua vàng không",
        "mua 2 chỉ vàng và 1 cây vàng",
        "mua 1,25 phân vàng",
        "mua 2 chỉ váng sữa",
    ],
)
def test_no_clear_gold_quantity_gives_none(text):
    assert find_gold_phan(text) is None


@pytest.mark.parametrize(
    ("text", "gold"),
    [("mua vàng 20 triệu", True), ("mua 2 chỉ vàng", True), ("mua vang 20 trieu", True), ("mua vang đỏ 500k", False), ("mua váng sữa", False), ("mua áo màu vàng", False)],
)
def test_mentions_gold_follows_the_same_accent_rule(text, gold):
    assert mentions_gold(text) is gold


@pytest.mark.parametrize(("text", "phan"), [("mua vàng 18K 5 chỉ được không", 50), ("mua vàng PNJ 2 chỉ", 20), ("mua vàng ta 1 cây", 100)])
def test_a_kind_word_between_gold_and_the_quantity_is_allowed(text, phan):
    assert find_gold_phan(text) == phan


@pytest.mark.parametrize(
    ("text", "named"),
    [
        ("mua 2 chỉ vàng ta được không", True), ("mua 2 chi vang ta duoc khong", True), ("mua vàng tây 18K", True), ("mua 2 chỉ vàng PNJ", True),
        ("mua nhẫn vàng 3 chỉ", True), ("mua vàng 18k 5 chỉ", True),
        ("mua 2 chỉ vàng được không", False), ("mua 1 cây vàng miếng SJC", False), ("chúng ta mua 2 chỉ vàng nhé", False),
    ],
)
def test_naming_a_kind_that_is_not_the_default_is_detected(text, named):
    assert names_unlisted_gold_kind(text) is named
