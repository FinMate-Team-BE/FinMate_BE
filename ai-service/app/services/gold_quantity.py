"""Đọc SỐ LƯỢNG vàng trong câu hỏi ("2 chỉ vàng", "nửa chỉ vàng", "1 cây vàng") và quy ra phân, tất định, để planner kiểm ``gold_phan`` do LLM điền.

Từ vựng (đơn vị và hệ số, chữ vàng, "nửa", số bằng chữ) và mẫu nằm ở ``app/data/intent_cues.json`` (``gold_quantity``, ``gold_quantity_tail``); code chỉ giữ phép tính.
Mẫu khớp trên câu đã bỏ dấu để câu gõ không dấu vẫn đọc được; câu CÓ dấu thì đơn vị và chữ vàng phải đúng dạng có dấu trong danh sách, để "2 chị em", "váng sữa" không thành vàng.
Không chắc (không có, hai số lượng khác nhau, số lẻ không ra phân nguyên) thì trả None: planner hỏi lại, không đoán."""

from __future__ import annotations

import unicodedata
from fractions import Fraction

from app.services import intent_cues
from app.services.vi_text import clean_text, fold

_PATTERNS = ("gold_quantity", "gold_quantity_tail")
_HALF = Fraction(1, 2)


def _folded_same_length(text: str) -> str:
    """Bỏ dấu TỪNG ký tự để vị trí trong câu bỏ dấu trùng vị trí trong câu gốc (so dạng có dấu của đơn vị và chữ vàng)."""
    return "".join((fold(ch) or " ")[0] for ch in text)


def _value(match, cues: intent_cues.Cues) -> Fraction | None:
    units = {fold(word): value for word, value in intent_cues.valued(cues, "gold_units").items()}
    unit = units.get(match.group("unit"))
    if unit is None:
        return None
    if match.group("half_n"):
        return unit * _HALF
    raw = match.group("n")
    numbers = intent_cues.valued(cues, "goal_number_words")
    amount = Fraction(numbers[raw]) if raw in numbers else Fraction(raw.replace(",", "."))
    return (amount + (_HALF if match.group("half") else 0)) * unit


def _spelled_right(accented: str, match, cues: intent_cues.Cues) -> bool:
    units = set(intent_cues.valued(cues, "gold_units"))
    return accented[match.start("unit"):match.end("unit")] in units and accented[match.start("gold"):match.end("gold")] in cues.lists["gold_words"]


def _search(text: str, accented_pattern: str, plain_pattern: str) -> bool:
    """Câu có dấu khớp mẫu có dấu; cả câu không dấu thì không phân biệt được nên khớp mẫu bỏ dấu."""
    lowered = unicodedata.normalize("NFC", clean_text(text)).lower()
    folded = fold(lowered)
    patterns = intent_cues.current().patterns
    return bool(patterns[plain_pattern].search(folded) if folded == lowered else patterns[accented_pattern].search(lowered))


def names_unlisted_gold_kind(text: str) -> bool:
    """Câu nói tới một loại hay thương hiệu vàng khác loại mặc định (vàng ta, nhẫn, PNJ, 18K...; danh sách ``gold_other_kinds``)."""
    return _search(text, "gold_other_kind", "gold_other_kind_plain")


def mentions_gold(text: str) -> bool:
    """Câu nói tới mua vàng: có số lượng vàng ("2 chỉ vàng") hoặc "mua" ngay trước chữ vàng (mẫu agent_gold). Câu có dấu so đúng dấu (vang đỏ, váng sữa không tính);
    cả câu không dấu thì không phân biệt được nên so dạng không dấu. Chat và planner dùng chung để không lệch nhau."""
    return find_gold_phan(text) is not None or _search(text, "agent_gold", "agent_gold_plain")


def find_gold_phan(text: str) -> int | None:
    """Số phân vàng (1 chỉ = 10 phân) câu nói tới, hoặc None nếu không có hay không chắc."""
    cues = intent_cues.current()
    accented = unicodedata.normalize("NFC", clean_text(text)).lower()
    folded = _folded_same_length(accented)
    has_accents = accented != folded
    found: set[Fraction] = set()
    for name in _PATTERNS:
        for match in cues.patterns[name].finditer(folded):
            if has_accents and not _spelled_right(accented, match, cues):
                continue
            value = _value(match, cues)
            found.add(value if value is not None else Fraction(-1))
    if len(found) != 1:
        return None
    value = found.pop()
    return int(value) if value > 0 and value.denominator == 1 else None
