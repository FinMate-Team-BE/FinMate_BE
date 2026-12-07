"""Đường cho app lọc thông báo trên máy: cần khóa nội bộ, trả đúng hai nhóm marker của từ vựng ĐANG CHẠY (admin sửa là app thấy)."""
import copy

import pytest
from fastapi import FastAPI
from fastapi.testclient import TestClient

from app.api.deps import verify_internal_api_key
from app.api.v1 import notification_filter
from app.services import notification_vocab


def _client(*, with_key: bool) -> TestClient:
    app = FastAPI()
    app.include_router(notification_filter.router, prefix="/api/v1")
    if with_key:
        app.dependency_overrides[verify_internal_api_key] = lambda: None
    return TestClient(app, raise_server_exceptions=False)


@pytest.fixture(autouse=True)
def restore_vocab():
    saved = copy.deepcopy(notification_vocab.current_data())
    yield
    notification_vocab.apply(saved)


def test_requires_the_internal_key():
    assert _client(with_key=False).get("/api/v1/internal/notification-filter").status_code in (401, 403)


def test_returns_the_two_marker_groups_of_the_running_vocab():
    body = _client(with_key=True).get("/api/v1/internal/notification-filter").json()

    assert set(body) == {"non_financial_markers", "financial_markers"}
    assert "otp" in body["non_financial_markers"]
    assert "gd:" in body["financial_markers"]


def test_follows_an_admin_edit():
    edited = copy.deepcopy(notification_vocab.current_data())
    edited["non_financial_markers"] = [*edited["non_financial_markers"], "dau hieu moi"]
    notification_vocab.apply(edited)

    body = _client(with_key=True).get("/api/v1/internal/notification-filter").json()

    assert "dau hieu moi" in body["non_financial_markers"]
