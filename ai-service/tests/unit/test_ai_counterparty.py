"""Lớp phụ AI tìm tên đối tác trong nội dung chuyển khoản (plan 2026-12-05-bank-notification-counterparty, Task 3).

Chỉ chạy khi người dùng đã đồng ý AI và luật chưa ra tên; chỉ gửi MỘT cụm đã che số; tên AI trả phải có nguyên văn trong cụm; lỗi thì giữ kết quả luật."""

import asyncio
import json

import pytest
from structlog.testing import capture_logs

from app.core.config import Settings, settings
from app.core.enums import ExtractionMethod, TransactionType
from app.pipeline.stages.ai_categorizer import AiDeps
from app.pipeline.stages.ai_counterparty import counterparty_with_ai
from app.pipeline.stages.extractor import ExtractionOutcome


@pytest.fixture(autouse=True)
def _counterparty_on(monkeypatch):
    """Các test dưới kiểm lớp phụ khi ĐÃ bật; mặc định tắt (Phase 108) được kiểm riêng."""
    monkeypatch.setattr(settings, "notification_ai_counterparty_enabled", True)


def test_it_is_off_by_default():
    """Phase 108: gửi tên người cho Gemini chỉ được bật sau khi Điều khoản và màn đồng ý AI nói tới nó."""
    assert Settings.model_fields["notification_ai_counterparty_enabled"].default is False


class FakeLlm:
    def __init__(self, raw=None, error=None, delay=0.0):
        self.raw, self.error, self.delay, self.prompts = raw, error, delay, []

    async def generate_text(self, prompt, schema):
        self.prompts.append(prompt)
        if self.delay:
            await asyncio.sleep(self.delay)
        if self.error:
            raise self.error
        return self.raw


def answering(name):
    return FakeLlm(raw=json.dumps({"name": name}))


def extraction(description, merchant=None, narrative=True):
    return ExtractionOutcome(
        amount_cents=2_000_000, transaction_type=TransactionType.CREDIT, merchant_name=merchant, description=description, transacted_at=None,
        balance_after_cents=1_247_116_00, confidence=0.96, method=ExtractionMethod.RULE, matched_pattern_name="p", description_is_narrative=narrative,
    )


async def run(description, llm, *, allow_ai=True, deps=True, timeout=1.0, **kw):
    return await counterparty_with_ai(extraction(description, **kw), allow_ai, AiDeps(llm, None, "") if deps else None, timeout=timeout)


async def test_ai_names_the_counterparty_found_verbatim_in_the_note():
    llm = answering("NGUYEN VAN A")

    got = await run("CK 0123456789012 NGUYEN VAN A tra no", llm)

    assert got.merchant_name == "NGUYEN VAN A"
    assert got.extra_fields["counterparty_source"] == "ai"
    assert len(llm.prompts) == 1
    sent = llm.prompts[0]
    assert "NGUYEN VAN A" in sent
    assert "0123456789012" not in sent  # số dài đã che
    assert "2000000" not in sent and "1247116" not in sent  # không bao giờ gửi số tiền hay số dư


@pytest.mark.parametrize(
    "kwargs",
    [
        {"allow_ai": False},
        {"deps": False},
        {"merchant": "LE MINH TUAN"},  # luật đã ra tên
        {"narrative": False},
    ],
)
async def test_ai_is_not_called_when_a_condition_fails(kwargs):
    llm = answering("NGUYEN VAN A")

    got = await run("NGUYEN VAN A tra no", llm, **kwargs)

    assert got.merchant_name == kwargs.get("merchant")
    assert llm.prompts == []


@pytest.mark.parametrize("note", ["tra no", "tien com", "Mua nuoc", "0982815244_Mua com", ""])
async def test_a_note_without_a_name_shaped_phrase_is_not_worth_a_call(note):
    llm = answering("tra no")

    got = await run(note, llm)

    assert got.merchant_name is None and llm.prompts == []


async def test_the_switch_in_settings_turns_it_off(monkeypatch):
    monkeypatch.setattr(settings, "notification_ai_counterparty_enabled", False)
    llm = answering("NGUYEN VAN A")

    got = await run("NGUYEN VAN A tra no", llm)

    assert got.merchant_name is None and llm.prompts == []


@pytest.mark.parametrize(
    "answer",
    [
        "TRAN VAN B",  # không có trong cụm: AI bịa
        "NGUYEN VAN A 2",  # có số
        "NGUYEN VAN A tra no",  # chứa cụm trả nợ
        "N",  # quá ngắn
        "",
        None,
        "A B C D E F G",  # quá dài để là tên (và không có trong cụm)
    ],
)
async def test_a_name_that_is_not_verbatim_and_plausible_is_dropped(answer):
    llm = answering(answer)

    got = await run("NGUYEN VAN A tra no", llm)

    assert got.merchant_name is None
    assert len(llm.prompts) == 1


@pytest.mark.parametrize("raw", ["khong phai json", json.dumps(["NGUYEN VAN A"]), json.dumps({"other": 1})])
async def test_a_malformed_answer_is_dropped(raw):
    got = await run("NGUYEN VAN A tra no", FakeLlm(raw=raw))

    assert got.merchant_name is None


async def test_ai_failure_keeps_the_rule_result():
    got = await run("NGUYEN VAN A tra no", FakeLlm(error=RuntimeError("http_503")))

    assert got.merchant_name is None


async def test_the_log_never_carries_the_name_or_the_note():
    """Phase 108: lỗi chỉ ghi loại lỗi; tên người, ghi chú chuyển khoản và cả thông điệp lỗi (có thể chứa nội dung) không vào log."""
    with capture_logs() as logs:
        await run("NGUYEN VAN A tra no", FakeLlm(error=RuntimeError("NGUYEN VAN A tra no")))
        await run("NGUYEN VAN A tra no", FakeLlm(raw="khong phai json NGUYEN VAN A"))

    assert logs, "lỗi vẫn phải được ghi (chỉ loại lỗi)"
    dumped = repr(logs)
    assert "NGUYEN" not in dumped and "tra no" not in dumped


async def test_ai_timeout_keeps_the_rule_result():
    got = await run("NGUYEN VAN A tra no", FakeLlm(raw=json.dumps({"name": "NGUYEN VAN A"}), delay=0.5), timeout=0.05)

    assert got.merchant_name is None


async def test_a_health_phrase_is_never_sent():
    """Review PR #62 P2-3: cùng bộ lọc với bộ phân loại AI (``ai_categorizer.shareable_phrase``): đồ sức khỏe không bao giờ ra ngoài."""
    llm = answering("NGUYEN VAN A")

    got = await run("Mua thuoc dieu tri HIV cho NGUYEN VAN A", llm)

    assert got.merchant_name is None and llm.prompts == []


async def test_money_in_the_note_is_not_sent():
    llm = answering("NGUYEN VAN A")

    got = await run("NGUYEN VAN A gui 500k tien an", llm)

    assert got.merchant_name == "NGUYEN VAN A"
    assert len(llm.prompts) == 1 and "500" not in llm.prompts[0].split("CỤM:")[-1]
