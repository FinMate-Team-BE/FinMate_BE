# Tài sản ròng — API

`GET /api/v1/me/net-worth` (cần đăng nhập). Chỉ đọc, tính lúc gọi: không bảng mới, không migration. `userId` chỉ lấy từ JWT.
Tiền là số nguyên đồng. Quy tắc: BR-19 (tổng tài sản), BR-20 (tổng nợ), BR-21 (ròng = tài sản − nợ). Mã: `Application/NetWorth/`.

## Cách tính

| Phần | Gồm |
|---|---|
| `walletsCents` | `balance_cents` của **mọi** ví chưa xoá, kể cả ví tắt "tính vào dự báo"; số âm cộng nguyên như vậy |
| `receivablesCents` | gốc còn lại (gốc − đã trả) của khoản **cho vay** đang `open`, chưa xoá |
| `loanDebtCents` | gốc còn lại của khoản **đi vay** đang `open`, chưa xoá, kể cả khoản không có hạn; trừ khoản bị coi là trùng |
| `installmentDebtCents` | khoản chi định kỳ có tổng số kỳ, trạng thái `active` hoặc `paused`: số kỳ còn lại × số tiền mỗi kỳ hiện tại (ước tính) |

Không tính: mục tiêu tiết kiệm (khoản góp chỉ là ghi sổ, tiền vẫn nằm trong ví nên cộng nữa là đếm hai lần), quỹ nhóm, lãi chưa trả,
tài sản khác như vàng hay bất động sản. Khoản định kỳ chỉ có ngày kết thúc (không có tổng số kỳ) không phải khoản nợ.

## Một khoản nợ ghi hai nơi

Khoản đi vay được coi là chính khoản trả góp (chỉ tính theo trả góp) khi có một trong hai dấu hiệu, không đoán thêm:

1. Gốc còn lại bằng đúng **một kỳ** trả góp và hạn nằm trong cửa sổ trả của kỳ đó (cùng hàm `SafeSpendComponents.IsSameRepayment` với chi an toàn).
2. Gốc còn lại bằng đúng **toàn bộ số còn lại** của khoản trả góp (không cần hạn).

Mỗi khoản trả góp loại tối đa một khoản vay. Dấu hiệu 1 xét trước dấu hiệu 2, nên khi có hai khoản vay cùng khớp một khoản trả góp thì khoản nhỏ hơn bị loại
(tổng nợ không bị báo thấp). Khi có khoản bị loại, `warnings` chứa `possible_duplicate_debt`, và khoản vay đó vẫn nằm trong `loanDebts` với
`counted = false`, `duplicateOfRecurringItemId` trỏ tới khoản trả góp.

## Trả về (`data`)

```json
{
  "walletsCents": 58000000,
  "receivablesCents": 4000000,
  "totalAssetsCents": 62000000,
  "loanDebtCents": 3000000,
  "installmentDebtCents": 8000000,
  "totalLiabilitiesCents": 11000000,
  "netWorthCents": 51000000,
  "wallets": [{ "id": "…", "name": "Ví chính", "accountType": "Cash", "balanceCents": 10000000 }],
  "receivables": [{ "loanId": "…", "title": "…", "counterparty": "…", "remainingCents": 4000000, "dueDate": null }],
  "loanDebts": [{ "loanId": "…", "title": "…", "counterparty": "…", "remainingCents": 8000000, "dueDate": null,
                  "counted": false, "duplicateOfRecurringItemId": "…" }],
  "installmentDebts": [{ "recurringItemId": "…", "name": "…", "amountCents": 2000000, "remainingPeriods": 4,
                         "remainingCents": 8000000, "status": "active" }],
  "warnings": ["possible_duplicate_debt"]
}
```

`netWorthCents` có thể âm. Người chưa có dữ liệu nhận toàn số 0 và danh sách rỗng. Không phân trang: đây là bảng tổng hợp, danh sách phải khớp với tổng.
Không có khoá đăng nhập thì 401.
