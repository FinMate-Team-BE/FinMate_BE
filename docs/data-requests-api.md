# Yêu cầu dữ liệu cá nhân (DSAR) — Phase 98

Kế hoạch, quyết định D1–D20 và S1–S10: `docs/superpowers/plans/2026-11-28-dsar.md`. Mục này mô tả **tầng 1** (đã làm). Tầng 2 (ticket tự vào sổ, email nhắc hạn, sự cố thiếu ngày nghỉ, OTP xoá cho tài khoản Google, `/users/me/data-requests`, `accountDeletion` trong `/app-config`) ghi ở cuối.

> **Mốc hạn là giá trị giữ chỗ.** Các số mặc định dưới đây là cách nhóm hiểu Luật Bảo vệ dữ liệu cá nhân 91/2025/QH15 và Nghị định 356/2025/NĐ-CP, **chưa đối chiếu điều khoản cụ thể và cần người phụ trách pháp lý xác nhận** (REQUIREMENTS §13.4). Mọi mốc nằm trong cấu hình, không có trong code.

## 1. Sổ yêu cầu

Bảng `data_subject_requests`: một dòng mỗi yêu cầu, **không có khoá ngoại tới `users`** nên còn lại sau khi khách bị xoá cứng (chỉ id, loại, các mốc, trạng thái; không chụp email). Lịch sử bước ở `data_subject_request_events` (chỉ mã và id, không chữ tự do).

| Trường | Ý nghĩa |
|---|---|
| `type` | `access` (cung cấp bản sao), `erasure` (xoá), `other` (chỉnh sửa, phản đối, hạn chế… — tầng 1 xử lý tay) |
| `source` | `app_export`, `app_deletion`, `ticket`, `staff`, `backfill` |
| `status` | `open`, `completed`, `rejected`, `withdrawn` |
| `outcome` | Khi đóng: `fulfilled`, `unverifiable`, `not_a_request`, `duplicate`, `customer_withdrew`, `deletion_cancelled` |
| `receivedAt` | Lúc khách gửi yêu cầu |
| `ackDueAt` / `acknowledgedAt` | Mốc tiếp nhận. **Chỉ theo dõi với yêu cầu nhân viên tạo** (và ticket, tầng 2). Yêu cầu do hệ thống tạo có `acknowledgedAt = receivedAt`, `ackDueAt = null` |
| `completeDueAt` / `completedAt` | Hạn hoàn thành và lúc đóng (theo hướng nào thì xem `status`) |
| `ruleSnapshot` | Quy tắc đã dùng lúc nhận (`type`, `days`, `unit`, `ackDays`, `ackUnit`, `configVersion`). Đổi cấu hình sau đó **không** đổi hạn đã chụp |

Một khách có tối đa một dòng `open` cho mỗi loại `access` và `erasure` (chỉ mục duy nhất một phần).

### Vào sổ tự động

| Sự kiện | Dòng sổ |
|---|---|
| `DELETE /auth/account` | Dòng `erasure`, `app_deletion`, cùng lần lưu với `data_deletion_requests` và `users.deleted_at`. Đã có dòng `erasure` mở do nhân viên tạo thì gắn vào đó |
| Huỷ yêu cầu xoá (`POST /admin/data-deletion-requests/{id}/cancel` **hoặc** duyệt đề xuất `CancelDeletion`) | `withdrawn`, `deletion_cancelled`, cùng lần lưu với việc huỷ |
| Xoá cứng (`DataDeletionJob`) | `completed`, `fulfilled`, trong cùng DB transaction với việc xoá và `status = processed`. Yêu cầu vừa bị huỷ sau khi job đọc danh sách thì không xoá ai |
| `POST /exports/personal-data` (gói đầy đủ) | Dòng `access`, `app_export`. Đã có dòng `access` mở thì gắn gói mới vào (hạn vẫn tính từ lần đầu) |
| Gói `Ready` | Dòng gắn với gói đóng `completed`, `completedAt = readyAt`, cùng transaction |
| Gói `Failed` / `Expired` | Dòng vẫn mở, vẫn theo hạn |
| CSV giao dịch | Không vào sổ |

## 2. Hạn

Cấu hình `dataRequests` trong `/admin/system-config` (Admin). Không có trong `GET /app-config`.

```json
"dataRequests": {
  "deadlines": {
    "acknowledge": { "days": 2,  "unit": "workingDays" },
    "access":      { "days": 10, "unit": "calendarDays" },
    "erasure":     { "days": 20, "unit": "calendarDays" },
    "other":       { "days": 10, "unit": "calendarDays" }
  },
  "erasureSafetyDays": 3,
  "dueSoonHours": 24,
  "customerLookupsPerHour": 20,
  "holidays": [ { "name": "Tết Nguyên đán 2027", "start": "2027-02-05", "end": "2027-02-11" } ],
  "extraWorkingDays": [ "2027-02-20" ]
}
```

(Ngày lễ trong ví dụ chỉ minh hoạ hình dạng; mặc định `holidays` rỗng, Admin nhập theo thông báo nghỉ chính thức hằng năm.)

- Giờ Việt Nam (UTC+7 cố định). Ngày nhận không tính; hạn là **23:59:59.999999 VN của ngày thứ N**.
- `calendarDays` không xét ngày nghỉ. `workingDays` đếm thứ Hai–Sáu không thuộc `holidays`, cộng `extraWorkingDays` (thứ Bảy / Chủ nhật làm bù).
- Thiếu ngày nghỉ thì hạn ra sớm hơn thực tế (sai về phía an toàn).
- **Xoá cứng:** `scheduled_hard_delete_at = completeDueAt − erasureSafetyDays` (S1). Mặc định: hạn 23:59 VN ngày 20, lịch 23:59 VN ngày 17, job 03:00 VN thử ở ngày 18, 19, 20.
- Validator: `days` 1–60; đơn vị `workingDays` | `calendarDays`; `erasureSafetyDays` 0–30 và nhỏ hơn `deadlines.erasure.days`; `dueSoonHours` 1–168; `customerLookupsPerHour` 1–200; tối đa 40 khoảng nghỉ, mỗi khoảng ≤ 15 ngày, không chồng nhau; tối đa 20 ngày làm bù, phải là thứ Bảy / Chủ nhật ngoài khoảng nghỉ.

### Yêu cầu xoá có từ trước Phase 98

Lúc khởi động, `DataRequestBackfill` vào sổ mọi yêu cầu xoá `pending` chưa có dòng sổ (`source = backfill`) và đặt lại lịch xoá:
`max(min(lịch cũ, hạn mới − dự phòng), cuối ngày VN của (hôm nay + 7))`. Chỉ đụng yêu cầu chưa có dòng sổ nên khởi động lại không dời lịch lần nữa; hai máy khởi động cùng lúc xếp hàng sau `pg_advisory_xact_lock`. Log `DSAR backfill: {Created} rows created, {Rescheduled} hard-delete dates changed, {Unchanged} unchanged` và audit `DataRequest.Backfilled`. Lỗi không chặn khởi động: log Error và mở sự cố `data_requests:backfill` (High). Yêu cầu đã chờ hơn 20 ngày hiện **quá hạn** ngay sau deploy (chấp nhận, xem runbook).

## 3. API đội vận hành — `/api/v1/ops/data-requests`

Quyền đọc từ DB mỗi lần (`IOpsAccessService`), cần 2FA nội bộ như mọi `/ops/*`.

| Quyền | Mặc định | Cho phép |
|---|---|---|
| `HandleDataRequests` (`1 << 23`) | Staff, OpsManager, Admin | Xem hàng chờ, tạo tay, tra khách, nhận, tiếp nhận, đổi loại, đóng `other`, từ chối |
| `ViewDataRequestCompliance` (`1 << 24`) | OpsManager, Admin | Phân công lại (tầng 2: nhận email quá hạn) |

| Endpoint | Quyền | Ghi chú |
|---|---|---|
| `GET /ops/data-requests?status=open\|closed\|all&type=&assignee=me\|none\|{id}&due=overdue\|dueSoon&cursor=&limit=` | Handle | Mặc định `status=open`, sắp theo hạn hoàn thành gần nhất, `limit` ≤ 200 (mặc định 50), `nextCursor`. Mỗi dòng: id, loại, nguồn, trạng thái, kết quả, các mốc, người phụ trách, khách (`userId`, email đã che, `deletionPending`, hoặc `deleted: true` sau xoá cứng), `ticketId`, `overdue`, `dueSoon` |
| `GET /ops/data-requests/{id}` | Handle | `{ request, ruleSnapshot, scheduledHardDeleteAt, events[] }` |
| `POST /ops/data-requests` | Handle | `{ type, channel: email\|ticket\|other, receivedAt, ticketId?, customerUserId? }` → 201. `receivedAt` trong 30 ngày qua, không ở tương lai; có `ticketId` thì lấy lúc tạo ticket và người tạo ticket. Mốc tiếp nhận được theo dõi; người tạo là người phụ trách. Khách đã có dòng cùng loại `access`/`erasure` đang mở → 409 `DATA_REQUEST_ALREADY_OPEN` |
| `POST /ops/data-requests/lookup-customer` | Handle | `{ email }` khớp chính xác (không phân biệt hoa thường), gồm tài khoản đang chờ xoá, chỉ tài khoản khách → `{ userId, maskedEmail, deletionPending }` hoặc 404. Audit `Ops.DataRequest.CustomerLookup` có `targetUserId` khi thấy, không ghi gì khi không thấy. Quá `customerLookupsPerHour` lần / 60 phút mỗi nhân viên → 429 `DATA_REQUEST_LOOKUP_RATE_LIMITED` |
| `POST /ops/data-requests/{id}/claim` | Handle | Đã có người → 409 `DATA_REQUEST_ALREADY_ASSIGNED`; hai người cùng lúc → người sau 409 |
| `POST /ops/data-requests/{id}/assign` `{ assigneeUserId }` | Compliance | Chỉ nhân viên có `HandleDataRequests`, không phải chính khách → nếu không 422 `DATA_REQUEST_INVALID_ASSIGNEE` |
| `POST /ops/data-requests/{id}/acknowledge` | người phụ trách | Chỉ khi mốc tiếp nhận được theo dõi và chưa đạt (422 `DATA_REQUEST_ACK_NOT_TRACKED`) |
| `POST /ops/data-requests/{id}/type` `{ type }` | người phụ trách | Chỉ nguồn `ticket`/`staff`, chưa tiếp nhận (422 `DATA_REQUEST_TYPE_LOCKED`); tính lại hạn từ `receivedAt` theo cấu hình hiện tại, ghi hạn cũ/mới vào lịch sử |
| `POST /ops/data-requests/{id}/complete` | người phụ trách | Chỉ loại `other` → `completed`/`fulfilled`. `access`/`erasure` đóng tự động (422 `DATA_REQUEST_CLOSED_AUTOMATICALLY`) |
| `POST /ops/data-requests/{id}/reject` `{ outcome }` | người phụ trách | `unverifiable`, `not_a_request`, `duplicate` → `rejected`; `customer_withdrew` → `withdrawn`. Yêu cầu xoá đang chờ chỉ dừng qua đề xuất `CancelDeletion` (hai người duyệt) → 422 |

Không người phụ trách → 422 `DATA_REQUEST_NOT_ASSIGNEE` cho các thao tác của người phụ trách; dòng đã đóng → 422 `DATA_REQUEST_NOT_OPEN`.

Không có endpoint xoá dòng, sửa hạn, xoá sớm, hay tạo/tải gói thay khách (test kiến trúc Phase 91 giữ nguyên). Hàng chờ xoá chỉ-Admin `/admin/data-deletion-requests` giữ nguyên.

## 4. Giám sát

- `data_deletion:stuck` (High): còn yêu cầu `pending` có lịch xoá trước mốc lần chạy `data-deletion` gần nhất (03:30 VN hôm nay nếu đã qua 03:30, ngược lại hôm qua) — mở ngay sau lần chạy thất bại đầu tiên, tự đóng khi hết. Tiêu đề không có id; chi tiết kỹ thuật (Admin) chỉ có số yêu cầu và lịch sớm nhất.
- `data_requests:backfill` (High): bước vào sổ lúc khởi động lỗi.

## 5. Audit

Metadata chỉ có id, loại, mã: `DataDeletion.Processed`, `DataRequest.Backfilled`, `Ops.DataRequest.Created`, `.Claimed`, `.Assigned`, `.Acknowledged`, `.TypeChanged`, `.Completed`, `.Rejected`, `.CustomerLookup`.

## 6. Tầng 2 (chưa làm)

Ticket `PersonalDataRequest` tự vào sổ (D10, S10), email sắp hạn / quá hạn (D14), sự cố thiếu ngày nghỉ (D16, S9), OTP xoá cho tài khoản chỉ có Google, `DELETE /auth/account` trả 200 `{ scheduledHardDeleteAt, completeDueAt }`, `accountDeletion` trong `/app-config`, `GET /users/me/data-requests`, email tiếp nhận xoá (D17).
