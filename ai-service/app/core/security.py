"""Internal API key authentication for requests coming from the Backend."""

import hmac

from fastapi import Header, HTTPException, Request, status

from app.core.config import settings


# Những đường ocr-service gọi (ocr-service/storage/ai_api.py). (method, tiền tố); "*" = mọi method.
_OCR_ROUTES = (
    ("*", "/api/v1/ocr-store/"),
    ("GET", "/api/v1/internal/secrets/"),
    ("GET", "/api/v1/admin/config/documents/"),
)


def _same(token: str, key: str | None) -> bool:
    return bool(key) and hmac.compare_digest(token.encode(), key.encode())


async def verify_internal_api_key(
    authorization: str | None = Header(default=None),
    request: Request = None,
) -> None:
    """Verify the ``Authorization: Bearer {key}`` header against INTERNAL_API_KEY."""
    if not authorization or not authorization.startswith("Bearer "):
        raise HTTPException(
            status_code=status.HTTP_401_UNAUTHORIZED,
            detail="Missing or malformed Authorization header",
        )

    token = authorization.removeprefix("Bearer ").strip()
    ocr_allowed = request is not None and any(
        method in ("*", request.method) and request.url.path.startswith(prefix)
        for method, prefix in _OCR_ROUTES
    )
    if not (
        _same(token, settings.internal_api_key)
        or (ocr_allowed and _same(token, settings.ocr_client_api_key))
    ):
        raise HTTPException(
            status_code=status.HTTP_401_UNAUTHORIZED,
            detail="Invalid internal API key",
        )
