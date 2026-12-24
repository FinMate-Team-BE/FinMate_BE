"""Khóa riêng của ocr-service chỉ mở đúng các đường nó dùng; thân request quá lớn bị chặn trước khi nhận hết."""
from fastapi import Depends, FastAPI, Request
from fastapi.testclient import TestClient

from app.core import security
from app.core.body_limit import BodyLimit
from app.core.config import settings


def _client(monkeypatch, scoped="khoa-ocr"):
    monkeypatch.setattr(settings, "internal_api_key", "khoa-chinh")
    monkeypatch.setattr(settings, "ocr_client_api_key", scoped)
    app = FastAPI(dependencies=[Depends(security.verify_internal_api_key)])

    @app.api_route("/{path:path}", methods=["GET", "POST", "PUT"])
    async def any_route(path: str):
        return {}

    return TestClient(app)


def _status(client, method, path, key):
    return client.request(method, path, headers={"Authorization": f"Bearer {key}"}).status_code


def test_the_main_key_still_opens_everything(monkeypatch):
    client = _client(monkeypatch)
    assert _status(client, "PUT", "/api/v1/admin/secrets/gemini_api_key", "khoa-chinh") == 200


def test_the_ocr_key_only_opens_the_routes_ocr_service_calls(monkeypatch):
    client = _client(monkeypatch)
    for method, path in (("POST", "/api/v1/ocr-store/unknown-scans"), ("GET", "/api/v1/internal/secrets/google_vision"),
                         ("GET", "/api/v1/admin/config/documents/thresholds")):
        assert _status(client, method, path, "khoa-ocr") == 200, path
    for method, path in (("GET", "/api/v1/admin/secrets"), ("PUT", "/api/v1/admin/secrets/gemini_api_key"),
                         ("POST", "/api/v1/admin/config/documents/thresholds/drafts"), ("GET", "/api/v1/stats")):
        assert _status(client, method, path, "khoa-ocr") == 401, path


def test_an_unset_ocr_key_opens_nothing_and_a_non_ascii_token_is_rejected(monkeypatch):
    client = _client(monkeypatch, scoped=None)
    assert _status(client, "GET", "/api/v1/ocr-store/knowledge", "") == 401
    assert client.get("/x", headers={"Authorization": "Bearer khóa".encode("utf-8")}).status_code == 401


def test_an_oversized_body_is_refused_with_or_without_content_length():
    app = FastAPI()
    app.add_middleware(BodyLimit, max_bytes=100)

    @app.post("/x")
    async def x(request: Request):
        return {"n": len(await request.body())}

    client = TestClient(app)
    assert client.post("/x", content=b"a" * 100).json() == {"n": 100}
    assert client.post("/x", content=b"a" * 101).status_code == 413
    assert client.post("/x", content=iter([b"a" * 60, b"a" * 60])).status_code == 413  # chunked, không khai độ dài
