"""Stage 2b: nhờ AI tìm tên người/đơn vị trong NỘI DUNG chuyển khoản khi luật (notification_vocab.counterparty_from_note) không ra tên.

Lớp phụ, không thay luật. An toàn: chỉ chạy khi người dùng đã đồng ý AI; chỉ gửi MỘT cụm là phần nội dung đã qua ``anonymize_body`` và bỏ chuỗi số dài, không bao giờ cả thông báo,
số tiền, số dư, số tài khoản. Tên trong nội dung không che được nên bước này phụ thuộc vào sự đồng ý AI. Tên AI trả phải CÓ NGUYÊN VĂN trong cụm đã gửi (so không dấu, không phân biệt hoa thường)
và qua cùng phép kiểm hợp lý của luật (không số, không quá dài, không phải cụm trả nợ); sai thì bỏ. Lỗi / quá hạn: giữ kết quả luật. Không log nội dung, chỉ loại lỗi.
"""

from __future__ import annotations

import asyncio
import json
import pathlib
from dataclasses import replace

import structlog

from app.bill.item_classifier import _strip_money
from app.core.config import settings
from app.pipeline.stages.ai_categorizer import AiDeps, shareable_phrase
from app.pipeline.stages.extractor import ExtractionOutcome
from app.services import notification_vocab
from app.services.vi_text import fold

logger = structlog.get_logger(__name__)

_PROMPT = (pathlib.Path(__file__).resolve().parents[2] / "data" / "notification_counterparty_prompt.txt").read_text(encoding="utf-8").strip()
_SCHEMA = {"type": "OBJECT", "properties": {"name": {"type": "STRING", "nullable": True}}, "required": ["name"]}
_MIN_NAME_CHARS = 2
_MAX_NAME_CHARS = 60
_EDGE = ".,;:()[]-_"


def _name_shaped_run(phrase: str, minimum: int) -> bool:
    """Có ít nhất ``minimum`` chữ liền nhau bắt đầu bằng chữ viết hoa ("NGUYEN VAN A", "Le Minh Tuan"); ghi chú toàn chữ thường thì không."""
    run = 0
    for token in phrase.split():
        word = token.strip(_EDGE)
        if word[:1].isupper():
            run += 1
            if run >= minimum:
                return True
        else:
            run = 0
    return False


def _phrase(extraction: ExtractionOutcome) -> str | None:
    """Cùng bộ lọc với bộ phân loại AI (``shareable_phrase``: che, chặn đồ sức khỏe), rồi bỏ mọi từ có chữ số (số tiền "500k", "2tr", mã): tên người không có số."""
    if not extraction.description_is_narrative:
        return None
    phrase = shareable_phrase(extraction.description)
    if phrase is None:
        return None
    phrase = " ".join(token for token in _strip_money(phrase).split() if not any(char.isdigit() for char in token))
    return phrase if any(char.isalpha() for char in phrase) else None


def _verified(name: object, phrase: str) -> str | None:
    if not isinstance(name, str):
        return None
    name = " ".join(name.split()).strip(_EDGE)
    if not _MIN_NAME_CHARS <= len(name) <= _MAX_NAME_CHARS or not notification_vocab.is_plausible_name(name):
        return None
    return name if fold(name) in fold(phrase) else None


async def counterparty_with_ai(extraction: ExtractionOutcome, allow_ai: bool, deps: AiDeps | None, *, timeout: float) -> ExtractionOutcome:
    if not allow_ai or deps is None or not settings.notification_ai_counterparty_enabled or extraction.merchant_name:
        return extraction
    phrase = _phrase(extraction)
    if phrase is None or not _name_shaped_run(phrase, settings.notification_ai_counterparty_min_cap_words):
        return extraction
    try:
        raw = await asyncio.wait_for(deps.gemini.generate_text(f"{_PROMPT}\n\nCỤM: {json.dumps(phrase, ensure_ascii=False)}", _SCHEMA), timeout)
        data = json.loads(raw)
    except Exception as error:  # noqa: BLE001 - AI lỗi/chậm/trả sai dạng: giữ kết quả của luật
        logger.warning("notification_ai_counterparty_failed", error_type=type(error).__name__)
        return extraction
    name = _verified(data.get("name") if isinstance(data, dict) else None, phrase)
    if name is None:
        return extraction
    return replace(extraction, merchant_name=name, extra_fields={**(extraction.extra_fields or {}), "counterparty_source": "ai"})
