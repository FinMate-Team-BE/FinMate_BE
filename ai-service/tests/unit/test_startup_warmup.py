"""Test trên máy 01/12: bộ phân loại ý định chỉ huấn luyện ở câu chat ĐẦU TIÊN (16,8 giây), lâu hơn hạn chờ 15 giây của backend và app,
nên câu đầu sau khi khởi động luôn lỗi và app báo "không có mạng". Phải sẵn sàng trước khi nhận request."""

import pytest

from app import main
from app.services import intent_classifier


@pytest.mark.asyncio
async def test_intent_classifier_is_ready_before_the_first_request(monkeypatch):
    def no_database(*args, **kwargs):
        raise RuntimeError("unit test không có Postgres")

    monkeypatch.setattr(main, "AsyncSessionLocal", no_database)
    monkeypatch.setattr(intent_classifier, "_shared", None)
    monkeypatch.setattr(intent_classifier, "_shared_ready", False)

    async with main.lifespan(main.app):
        assert intent_classifier._shared_ready
        assert intent_classifier._shared is not None
