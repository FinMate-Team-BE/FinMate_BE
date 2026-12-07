# Lọc thông báo trên máy — `GET /api/v1/notifications/filter-vocabulary` (dev/tuan 2026-12)

Dấu hiệu để app loại thông báo **chắc chắn không phải giao dịch** ngay trên máy, trước khi gửi `POST /notifications/analyze`. Cùng nguồn với bộ phân loại luật của ai-service (tài liệu `notification_vocab`, admin sửa một chỗ), nên app và server lọc giống nhau.

Cần JWT người dùng. Không chứa dữ liệu người dùng: chỉ là các chuỗi.

```json
{
  "success": true,
  "data": {
    "nonFinancialMarkers": ["ma otp", "khuyen mai", "…"],
    "financialMarkers": ["gd:", "vnd", "so du", "…"]
  }
}
```

## Cách dùng (cùng luật với `classify_by_rules` ở ai-service)

1. Viết thường văn bản thông báo (tiêu đề + nội dung), khớp **chuỗi con** (không khớp nguyên từ, vì có đơn vị dính số như `75,000vnd` và ký hiệu như `gd:`).
2. Có bất kỳ `nonFinancialMarkers` → không gửi.
3. Còn lại → gửi như trước. `financialMarkers` chỉ để app ưu tiên hay hiển thị; **không** dùng để bỏ thông báo thiếu dấu hiệu: server vẫn cần thấy thông báo có số tiền mà không có bối cảnh để hỏi người dùng.

## Bộ nhớ đệm và lỗi

- Backend giữ kết quả 5 phút. App nên lưu bản cuối và tải lại khi mở app hoặc mỗi vài giờ.
- AI Service lỗi → **503**. App giữ danh sách cũ; chưa có danh sách nào thì gửi hết như trước. Không bao giờ chặn mọi thông báo vì không tải được danh sách.
