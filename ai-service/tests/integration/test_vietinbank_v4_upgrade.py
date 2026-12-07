"""Phase 108: mẫu VietinBank v4 phải CÓ HIỆU LỰC trên DB đang chạy (production đọc pattern từ ``kb_provider_formats``), không chỉ trên DB mới.

DB đang chạy đã có v3 (seed từ file cũ). Seeder chỉ THÊM theo (package, pattern_name): trước Phase 108 nó nhét v4 thẳng vào định dạng đang ``active``, bỏ qua cổng
kích hoạt, nên mẫu kiểm tra cũ (cùng câu mẫu, kết quả của v3) trượt ``check_format`` và mọi bản clone sau này không kích hoạt được. Giờ một pattern có ``supersedes``
đi đúng vòng đời: clone bản active -> thêm pattern -> cập nhật kỳ vọng của mẫu mà nó giờ khớp -> qua cổng -> kích hoạt bản mới, lưu trữ bản cũ (còn để quay lại)."""

import json

from sqlalchemy import select
from structlog.testing import capture_logs

from app.db import seed_patterns
from app.db.models.bill import BillRuleAudit
from app.db.models.provider_format import ProviderFormat, ProviderFormatSample
from app.db.models.provider_pattern import ProviderPattern
from app.services import provider_formats
from app.services.provider_formats import SYSTEM_ACTOR
from app.utils.provider_patterns import PatternMatcher
from tests.conftest import pattern_rows

VIETINBANK = "com.vietinbank.ipay"
SAMPLE = "VietinBank:08/10/2026 11:08 TK:107876452515 GD:-5,000 VND SDC:2,860,075 VND ND:CT DI:628111031960 LE XUAN THO Chuyen tien; tai iPay"

# Bản v3 nguyên văn của file seed trước Phase 108 (main @ 37831583), để dựng lại một DB "đang chạy".
V3 = {
    "provider_key": "vietinbank",
    "package_name": VIETINBANK,
    "pattern_name": "vietinbank_v3",
    "transaction_type": None,
    "priority": 5,
    "regex": (
        r"VietinBank:\s*(?P<occurred_at>\d{1,2}/\d{1,2}/\d{2,4}\s+\d{1,2}:\d{2})\s*TK:\s*(?P<account>[\dx*]+)\s*GD:\s*(?P<sign>[-+])(?P<amount>[\d.,]+)\s*VND\s*"
        r"SDC:\s*(?P<balance>[\d.,]+)\s*VND\s*ND:\s*(?:CT\s+(?:DI|DEN):\s*(?P<provider_reference>[0-9A-Za-z]+)\s+)?(?:QR\s*-\s*)?(?P<merchant>.+?)\s*$"
    ),
    "sample_text": SAMPLE,
    "notes": "v3",
}


def _old_rows() -> list[dict]:
    return [V3 if row["package_name"] == VIETINBANK else row for row in pattern_rows()]


async def _formats(session) -> list[ProviderFormat]:
    return (await session.execute(select(ProviderFormat).where(ProviderFormat.package_name == VIETINBANK).order_by(ProviderFormat.version))).scalars().all()


async def _seed_running_database(session, tmp_path, monkeypatch) -> None:
    old = tmp_path / "provider_patterns_old.json"
    old.write_text(json.dumps(_old_rows(), ensure_ascii=False), encoding="utf-8")
    monkeypatch.setattr(seed_patterns, "SEED_PATH", old)
    await seed_patterns.seed(session)
    monkeypatch.undo()


async def test_v4_takes_effect_on_a_running_database_through_the_activation_gate(session, tmp_path, monkeypatch):
    await _seed_running_database(session, tmp_path, monkeypatch)
    (before,) = await _formats(session)
    assert PatternMatcher(await provider_formats.load_specs(session)).match(VIETINBANK, SAMPLE).pattern_name == "vietinbank_v3"

    await seed_patterns.seed(session)

    old, new = await _formats(session)
    assert (old.id, old.status, new.status, new.version) == (before.id, "archived", "active", before.version + 1)
    matched = PatternMatcher(await provider_formats.load_specs(session)).match(VIETINBANK, SAMPLE)
    assert matched.pattern_name == "vietinbank_v4"
    assert matched.merchant_name is None and matched.description == "LE XUAN THO Chuyen tien; tai iPay"  # ND là ghi chú, không còn là tên đối tác
    assert await provider_formats.check_format(session, new.id) == []  # bản đang chạy qua cổng, nên clone sau này kích hoạt được
    names = set((await session.execute(select(ProviderPattern.pattern_name).where(ProviderPattern.format_id == new.id))).scalars())
    assert names == {"vietinbank_v3", "vietinbank_v4"}  # v3 vẫn ở đó làm dự phòng, priority thấp hơn
    samples = (await session.execute(select(ProviderFormatSample).where(ProviderFormatSample.format_id == new.id))).scalars().all()
    assert [s.expected_fields.get("description") for s in samples if s.sample_text == SAMPLE] == ["LE XUAN THO Chuyen tien; tai iPay"]
    actions = (await session.execute(select(BillRuleAudit.action, BillRuleAudit.actor_hash).where(BillRuleAudit.resource == "provider_format"))).all()
    assert {"create", "activate", "deactivate"} <= {a for a, _ in actions} and {h for _, h in actions} == {SYSTEM_ACTOR}


async def test_the_upgrade_runs_once(session, tmp_path, monkeypatch):
    await _seed_running_database(session, tmp_path, monkeypatch)
    await seed_patterns.seed(session)

    assert await seed_patterns.seed(session) == 0
    assert [f.status for f in await _formats(session)] == ["archived", "active"]


async def test_a_new_database_gets_v4_in_a_single_first_version(session):
    await seed_patterns.seed(session)

    (fmt,) = await _formats(session)
    assert (fmt.version, fmt.status) == (1, "active")
    assert PatternMatcher(await provider_formats.load_specs(session)).match(VIETINBANK, SAMPLE).pattern_name == "vietinbank_v4"
    assert await provider_formats.check_format(session, fmt.id) == []


async def test_two_instances_starting_together_make_exactly_one_new_version(engine, session, tmp_path, monkeypatch):
    """Hai instance khởi động cùng lúc: seeder giữ advisory lock theo transaction nên chạy nối tiếp; cả hai xong không lỗi, đúng một phiên bản mới."""
    import asyncio

    from sqlalchemy.ext.asyncio import async_sessionmaker

    await _seed_running_database(session, tmp_path, monkeypatch)
    factory = async_sessionmaker(engine, expire_on_commit=False)

    async def boot():
        async with factory() as own:
            return await seed_patterns.seed(own)

    results = await asyncio.gather(boot(), boot(), return_exceptions=True)

    assert not [r for r in results if isinstance(r, BaseException)], results
    assert sorted(results) == [0, 1]  # một instance nâng cấp, instance kia thấy đã có v4
    session.expire_all()
    formats = await _formats(session)
    assert [(f.version, f.status) for f in formats] == [(1, "archived"), (2, "active")]


async def test_rolling_back_to_the_archived_version_survives_the_next_boot(session, tmp_path, monkeypatch):
    """Runbook: v4 đọc sai -> clone bản đã lưu trữ (``--from``) -> kích hoạt -> lưu trữ v4. Lần khởi động sau seeder không tự nâng cấp lại."""
    await _seed_running_database(session, tmp_path, monkeypatch)
    await seed_patterns.seed(session)
    old, broken = await _formats(session)

    restored = await provider_formats.clone(session, VIETINBANK, actor_hash=SYSTEM_ACTOR, reason="v4 đọc sai", source=old)
    await provider_formats.activate(session, restored.id, actor_hash=SYSTEM_ACTOR)
    await provider_formats.archive(session, broken.id, actor_hash=SYSTEM_ACTOR)
    await session.commit()

    assert await seed_patterns.seed(session) == 0
    assert [(f.version, f.status) for f in await _formats(session)] == [(1, "archived"), (2, "archived"), (3, "active")]
    assert PatternMatcher(await provider_formats.load_specs(session)).match(VIETINBANK, SAMPLE).pattern_name == "vietinbank_v3"


OPERATOR_SAMPLE = "VietinBank:09/10/2026 08:15 TK:107876452515 GD:+250,000 VND SDC:3,110,075 VND ND:CT DEN:504T26C06141GKL9 TRAN THI B"


async def test_an_operator_sample_v4_reads_differently_blocks_the_upgrade(session, tmp_path, monkeypatch):
    """Review PR #62 P2-6: chỉ mẫu đi kèm dòng seed (cùng câu) lấy kỳ vọng của dòng seed; mẫu người vận hành đã khẳng định thì giữ nguyên, nên v4 đọc
    sai nó thì cổng chặn: không kích hoạt, bản draft ở lại, bản đang chạy không đổi, lần khởi động sau không tự thử lại."""
    await _seed_running_database(session, tmp_path, monkeypatch)
    (active,) = await _formats(session)
    session.add(ProviderFormatSample(format_id=active.id, sample_text=OPERATOR_SAMPLE, expected_fields={"merchant_name": "TRAN THI B"}))
    await session.commit()

    with capture_logs() as logs:
        await seed_patterns.seed(session)

    old, draft = await _formats(session)
    assert (old.id, old.status, draft.status) == (active.id, "active", "draft")
    kept = (await session.execute(select(ProviderFormatSample).where(ProviderFormatSample.format_id == draft.id, ProviderFormatSample.sample_text == OPERATOR_SAMPLE))).scalar_one()
    assert kept.expected_fields == {"merchant_name": "TRAN THI B"}
    assert PatternMatcher(await provider_formats.load_specs(session)).match(VIETINBANK, SAMPLE).pattern_name == "vietinbank_v3"
    blocked = [entry for entry in logs if entry["event"] == "provider_pattern_upgrade_blocked"]
    assert blocked == [{"event": "provider_pattern_upgrade_blocked", "pattern": "vietinbank_v4", "problems": 1, "log_level": "warning"}]

    assert await seed_patterns.seed(session) == 0  # không tự thử lại: tên vietinbank_v4 đã có trong bản draft
    assert [f.status for f in await _formats(session)] == ["active", "draft"]


async def test_a_sample_with_no_expectation_is_filled_from_v4(session, tmp_path, monkeypatch):
    await _seed_running_database(session, tmp_path, monkeypatch)
    (active,) = await _formats(session)
    session.add(ProviderFormatSample(format_id=active.id, sample_text=OPERATOR_SAMPLE, expected_fields={}))
    await session.commit()

    await seed_patterns.seed(session)

    _, new = await _formats(session)
    assert new.status == "active"
    filled = (await session.execute(select(ProviderFormatSample).where(ProviderFormatSample.format_id == new.id, ProviderFormatSample.sample_text == OPERATOR_SAMPLE))).scalar_one()
    assert filled.expected_fields["description"] == "TRAN THI B" and "merchant_name" not in filled.expected_fields
