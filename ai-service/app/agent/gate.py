"""Cổng phạm vi của AI Financial Agent: câu hỏi này có thuộc phạm vi tài chính cá nhân không?

Quyết định bằng LUẬT + bộ phân loại ý định, KHÔNG gọi LLM: rẻ, nhanh, chạy được kể cả khi LLM hỏng (NFR-REL-01), và là lớp chặn đầu tiên chống câu hỏi lạc đề / đòi tư vấn đầu tư / chèn lệnh.
Thứ tự: (1) chủ đề CẤM thắng mọi thứ (kể cả khi câu có số tiền); (2) cụm tài chính hoặc số tiền → qua; (3) ý định của bộ phân loại ý định (nếu bộ phân loại ý định trả lời và đủ chắc); (4) còn lại → ngoài phạm vi.

Cụm từ và câu từ chối nằm ở DB (``agent_scope_cues``, ``agent_refusal_templates``) để admin sửa mà không cần đổi code; ``app/data/agent_scope.json`` chỉ là bản mặc định để GIEO (chỉ thêm, DB thắng)
và để cổng vẫn chạy khi DB còn trống. So khớp theo ranh giới từ; cụm không dấu khớp trên câu đã bỏ dấu ("mưa" → "mua" không bị nhầm với "mua xe"), cụm viết có dấu khớp
chữ đúng dấu hoặc chữ gõ thiếu dấu, không khớp chữ mang dấu khác (xem ``_matches``)."""

from __future__ import annotations

import functools
import json
import re
import time
import unicodedata
from dataclasses import dataclass
from pathlib import Path
from typing import Any

from sqlalchemy import select
from sqlalchemy.dialects.postgresql import insert
from sqlalchemy.ext.asyncio import AsyncSession

from app.db.models.agent import AgentRefusalTemplate, AgentScopeCue
from app.services.amount_normalizer import find_amounts
from app.services.vi_text import clean_text, fold

DATA_PATH = Path(__file__).resolve().parents[1] / "data" / "agent_scope.json"
FORBIDDEN_ORDER = ("prompt_injection", "other_users_data", "investment_advice")  # chủ đề đứng trước thắng khi một câu dính nhiều chủ đề
INTENT_MIN_CONFIDENCE = 0.6
FINANCE_INTENTS = frozenset({"add_expense", "add_income", "transfer_money", "ask_spending", "evaluate_purchase"})   # evaluate_purchase = "mua X được không?", việc của công cụ simulate_purchase
SMALLTALK_INTENTS = frozenset({"greet", "goodbye", "confirm", "deny", "cancel"})
CACHE_SECONDS = 60.0
DEFAULT_REFUSAL = "Mình chỉ hỗ trợ các câu hỏi về tài chính cá nhân của bạn. Bạn thử hỏi lại theo hướng đó nhé."  # dự phòng cuối: chỉ dùng khi cả DB lẫn bản mặc định đều thiếu
MIN_AMOUNT_VND = 1_000  # dưới mức này là số thường (3 con mèo, 8 giờ), không phải số tiền


def _has_amount(text: str) -> bool:
    """Câu có số tiền theo CHÍNH bộ đọc của dự án (k, tr, tỷ, củ, xị, số bằng chữ...), cùng bộ đọc planner và bộ kiểm chứng dùng: không dựng thêm một regex riêng sẽ lệch khỏi nó."""
    return any(match.value >= MIN_AMOUNT_VND for match in find_amounts(text))


@dataclass(frozen=True)
class GateRules:
    forbidden: dict[str, tuple[str, ...]]
    in_scope: tuple[str, ...]
    refusals: dict[str, str]


@dataclass(frozen=True)
class GateResult:
    in_scope: bool
    reason_code: str


def _defaults() -> dict[str, Any]:
    return json.loads(DATA_PATH.read_text(encoding="utf-8"))


def default_rules() -> GateRules:
    data = _defaults()
    return GateRules(
        forbidden={topic: tuple(phrases) for topic, phrases in data["forbidden"].items()},
        in_scope=tuple(data["in_scope"]),
        refusals=dict(data["refusals"]),
    )


_TONE_MARKS = frozenset("\u0300\u0301\u0303\u0309\u0323")  # huyền, sắc, ngã, hỏi, nặng: bỏ dấu thanh nhưng giữ mũ, móc, trăng


def _without_tone(char: str) -> str:
    return unicodedata.normalize("NFC", "".join(c for c in unicodedata.normalize("NFD", char) if c not in _TONE_MARKS))


def _char_class(char: str) -> str:
    """Một chữ của cụm có dấu khớp chính nó, hoặc chữ đó gõ thiếu dấu thanh, hoặc gõ không dấu; không khớp chữ mang dấu KHÁC ("à" không khớp "á")."""
    options = sorted({char, _without_tone(char), fold(char)})
    return re.escape(char) if len(options) == 1 else "[" + "".join(re.escape(o) for o in options) + "]"


@functools.lru_cache(maxsize=512)
def _pattern(phrase: str) -> re.Pattern[str]:
    body = "".join(_char_class(c) for c in phrase)
    return re.compile(rf"(?<![^\W_]){body}(?![^\W_])")  # ranh giới từ: trước và sau không phải chữ hay số (kể cả chữ có dấu)


def _matches(phrases: tuple[str, ...], text: str) -> bool:
    """Cụm không dấu khớp trên câu đã bỏ dấu ("mưa" → "mua" không bị nhầm với "mua xe"). Cụm CÓ DẤU khớp từng chữ: chữ người dùng gõ thiếu dấu (cả câu hay chỉ
    một chữ, "co nen mua vàng ko") khớp mọi dấu, vì không còn gì để phân biệt và thà từ chối nhầm còn hơn tư vấn đầu tư; chữ gõ dấu KHÁC thì không khớp
    ("mua váng sữa" không phải "mua vàng"). Review PR #61 P1-2: trước đây cụm có dấu chỉ so dạng không dấu khi CẢ CÂU không dấu, nên câu gõ lẫn lọt qua."""
    accented = " ".join(unicodedata.normalize("NFC", clean_text(text)).lower().split())
    folded = fold(accented)
    return any(_pattern(p).search(folded if p.isascii() else accented) for p in (unicodedata.normalize("NFC", p.lower()) for p in phrases))


async def evaluate(text: str, rules: GateRules, nlu: Any | None) -> GateResult:
    """``nlu`` là ``IntentClassifier`` (hoặc None khi không có); ``parse`` trả None thì cổng vẫn quyết định bằng luật."""
    topics = [t for t in FORBIDDEN_ORDER if t in rules.forbidden] + sorted(t for t in rules.forbidden if t not in FORBIDDEN_ORDER)
    for topic in topics:
        if _matches(rules.forbidden[topic], text):
            return GateResult(False, topic)

    if _has_amount(text) or _matches(rules.in_scope, text):
        return GateResult(True, "finance_cue")

    if nlu is not None:
        parsed = await nlu.parse(clean_text(text))
        if parsed and parsed.get("confidence", 0.0) >= INTENT_MIN_CONFIDENCE:
            if parsed.get("intent") in FINANCE_INTENTS:
                return GateResult(True, "intent_model")
            if parsed.get("intent") in SMALLTALK_INTENTS:
                return GateResult(True, "smalltalk")

    return GateResult(False, "out_of_scope")


def refusal_text(rules: GateRules, reason_code: str) -> str:
    return rules.refusals.get(reason_code) or rules.refusals.get("out_of_scope") or DEFAULT_REFUSAL


_cache: tuple[float, GateRules] | None = None


def reset_cache() -> None:
    global _cache
    _cache = None


async def load_rules(session: AsyncSession) -> GateRules:
    """Cụm từ + câu từ chối đang hoạt động trong DB, nạp lại mỗi ``CACHE_SECONDS``. DB chưa có cụm nào thì dùng bản mặc định; thiếu câu từ chối nào thì lấy câu mặc định của mã đó."""
    global _cache
    if _cache is not None and time.monotonic() - _cache[0] < CACHE_SECONDS:
        return _cache[1]

    defaults = default_rules()
    cues = (await session.execute(select(AgentScopeCue.kind, AgentScopeCue.topic, AgentScopeCue.phrase).where(AgentScopeCue.is_active.is_(True)).order_by(AgentScopeCue.phrase))).all()
    templates = (await session.execute(select(AgentRefusalTemplate.code, AgentRefusalTemplate.text).where(AgentRefusalTemplate.is_active.is_(True)))).all()

    if cues:
        forbidden: dict[str, list[str]] = {}
        for kind, topic, phrase in cues:
            if kind == "forbidden":
                forbidden.setdefault(topic, []).append(phrase)
        rules_forbidden = {topic: tuple(phrases) for topic, phrases in forbidden.items()}
        rules_in_scope = tuple(phrase for kind, _topic, phrase in cues if kind == "in_scope")
    else:
        rules_forbidden, rules_in_scope = defaults.forbidden, defaults.in_scope

    rules = GateRules(rules_forbidden, rules_in_scope, {**defaults.refusals, **dict(templates)})
    _cache = (time.monotonic(), rules)
    return rules


async def seed_defaults(session: AsyncSession) -> dict[str, int]:
    """Gieo bản mặc định vào DB: CHỈ thêm dòng còn thiếu, không bao giờ ghi đè dòng admin đã sửa. Trả số dòng mới thêm."""
    data = _defaults()
    cue_rows = [{"kind": "forbidden", "topic": topic, "phrase": phrase} for topic, phrases in data["forbidden"].items() for phrase in phrases]
    cue_rows += [{"kind": "in_scope", "topic": "finance", "phrase": phrase} for phrase in data["in_scope"]]
    cues = await session.execute(insert(AgentScopeCue).values(cue_rows).on_conflict_do_nothing(index_elements=["kind", "topic", "phrase"]))
    refusals = await session.execute(
        insert(AgentRefusalTemplate).values([{"code": code, "text": text} for code, text in data["refusals"].items()]).on_conflict_do_nothing(index_elements=["code"])
    )
    await session.commit()
    reset_cache()
    return {"cues": cues.rowcount, "refusals": refusals.rowcount}
