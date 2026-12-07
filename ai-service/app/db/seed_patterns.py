"""Nạp ``app/data/provider_patterns.json`` vào bảng ``kb_provider_patterns``.

Mỗi pattern mới được gắn vào một định dạng (``kb_provider_formats``; tạo v1 ``active`` nếu package chưa có), kèm khai báo trường và mẫu kiểm tra dựng từ ``sample_text``.

Idempotent theo ``(package_name, pattern_name)`` và chỉ THÊM, không bao giờ ghi đè: pattern
đã nằm trong DB có thể đã được người vận hành sửa để khớp template thật của ngân hàng, và
một lần restart container không được phép cuốn trôi bản sửa đó.

Ngoại lệ có kiểm soát: một dòng mang ``supersedes`` (tên pattern cũ) mà bản active của package còn pattern cũ thì được nâng cấp qua
``provider_formats.upgrade_for_seed``: bản mới (clone + pattern mới) phải qua cổng kích hoạt, bản cũ được lưu trữ chứ không bị sửa. Đây là cách
một pattern sửa trong file seed tới được DB production (đọc từ ``kb_provider_formats``), không cần migration dữ liệu.

Cùng vai trò với ``ProviderConfigSeeder`` bên backend, chạy sau khi migration xong.
"""

from __future__ import annotations

import json
import pathlib

import structlog
from sqlalchemy.ext.asyncio import AsyncSession

from app.db.models.provider_pattern import ProviderPattern
from app.db.repositories import pattern_repo
from app.services import provider_formats

logger = structlog.get_logger(__name__)

SEED_PATH = (
    pathlib.Path(__file__).resolve().parents[1] / "data" / "provider_patterns.json"
)


async def seed(session: AsyncSession) -> int:
    if not SEED_PATH.exists():
        logger.warning("provider_pattern_seed_missing", path=str(SEED_PATH))
        return 0

    rows = json.loads(SEED_PATH.read_text(encoding="utf-8"))
    existing = await pattern_repo.existing_names(session)

    added = 0
    for row in rows:
        key = (row["package_name"], row["pattern_name"])
        if key in existing:
            continue
        if await provider_formats.upgrade_for_seed(session, row) is not None:
            added += 1
            continue
        fmt = await provider_formats.format_for_seed(session, row)
        pattern = await pattern_repo.add(
            session,
            ProviderPattern(
                format_id=fmt.id,
                pattern_name=row["pattern_name"],
                regex=row["regex"],
                transaction_type=row.get("transaction_type"),
                priority=row.get("priority", 100),
                sample_text=row.get("sample_text"),
                notes=row.get("notes"),
            ),
        )
        await provider_formats.sync_fields_and_sample(session, fmt, pattern)
        added += 1

    if added:
        await session.commit()
    logger.info("provider_patterns_seeded", added=added, total=len(rows))
    return added
