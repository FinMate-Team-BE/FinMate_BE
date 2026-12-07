"""GET /api/v1/internal/notification-filter: dấu hiệu để app Android loại thông báo CHẮC CHẮN không phải giao dịch ngay trên máy. Cần khóa nội bộ (chỉ backend gọi).

Trả đúng hai nhóm của tài liệu ``notification_vocab`` đang chạy (admin sửa ở một chỗ), nguyên văn, không dựng thêm luật: app khớp chuỗi con trên văn bản viết thường,
cùng luật với ``classify_by_rules``."""
from fastapi import APIRouter, Depends

from app.api.deps import verify_internal_api_key
from app.services import notification_vocab

router = APIRouter(dependencies=[Depends(verify_internal_api_key)])


@router.get("/internal/notification-filter")
async def notification_filter() -> dict[str, list[str]]:
    data = notification_vocab.current_data()
    return {
        "non_financial_markers": list(data["non_financial_markers"]),
        "financial_markers": list(data["financial_markers"]),
    }
