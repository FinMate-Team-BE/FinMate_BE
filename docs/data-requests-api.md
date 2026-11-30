# Yêu cầu dữ liệu cá nhân (DSAR) — Phase 98

Kế hoạch, quyết định D1–D20 và S1–S10: `docs/superpowers/plans/2026-11-28-dsar.md`. Tầng 1 và tầng 2 đều đã làm.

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
| `ackDueAt` / `acknowledgedAt` | Mốc tiếp nhận. **Chỉ theo dõi với yêu cầu nhân viên tạo và ticket** (ticket: tin nhắn đầu tiên nhân viên gửi khách làm đạt, ghi chú nội bộ không tính). Yêu cầu do hệ thống tạo khác có `acknowledgedAt = receivedAt`, `ackDueAt = null` |
| `completeDueAt` / `completedAt` | Hạn hoàn thành và lúc đóng (theo hướng nào thì xem `status`) |
| `ruleSnapshot` | Quy tắc đã dùng lúc nhận (`type`, `days`, `unit`, `ackDays`, `ackUnit`, `configVersion`). Đổi cấu hình sau đó **không** đổi hạn đã chụp |

Một khách có tối đa một dòng `open` cho mỗi loại `access` và `erasure` (chỉ mục duy nhất một phần).

### Vào sổ tự động

| Sự kiện | Dòng sổ |
|---|---|
| `DELETE /auth/account` | Dòng `erasure`, `app_deletion`, cùng lần lưu với `data_deletion_requests` và `users.deleted_at`. Đã có dòng `erasure` mở do nhân viên tạo thì gắn vào đó |
| Huỷ yêu cầu xoá (`POST /admin/data-deletion-requests/{id}/cancel` **hoặc** duyệt đề xuất `CancelDeletion`) | `withdrawn`, `deletion_cancelled`, cùng lần lưu với việc huỷ |
| Xoá cứng (`DataDeletionJob`) | `completed`, `fulfilled`, trong cùng DB transaction với việc xoá và `status = processed`. Job đọc lại `pending` trước khi gọi AI Service và kiểm lại trong transaction: yêu cầu vừa bị huỷ thì không xoá ai. **Khe hở đã biết:** huỷ đúng lúc job đang gọi AI Service thì dữ liệu ở AI Service vẫn mất, tài khoản được giữ |
| `POST /exports/personal-data` (gói đầy đủ) | Dòng `access`, `app_export`. Đã có dòng `access` mở thì gắn gói mới vào (hạn vẫn tính từ lần đầu) |
| Gói `Ready` | Dòng gắn với gói đóng `completed`, `completedAt = readyAt`, cùng transaction |
| Gói `Failed` / `Expired` | Dòng vẫn mở, vẫn theo hạn |
| CSV giao dịch | Không vào sổ |
| Ticket `PersonalDataRequest` (khi `features.support` bật) | Dòng `other`, `ticket`, nhận lúc tạo ticket, mốc tiếp nhận được theo dõi. Đổi mức ưu tiên ticket không đổi hạn. **Tối đa một dòng mở từ ticket mỗi khách** (DB giữ bằng chỉ mục duy nhất một phần `ux_data_subject_requests_user_open_ticket`): ticket thêm khi đã có dòng mở chỉ được ghi `linked` vào lịch sử dòng đó; hai ticket tạo cùng lúc thì ticket thua được gom vào dòng của ticket kia; nếu dòng kia vừa đóng thì ticket thua được lưu lại với dòng mới của chính nó, nên ticket không bao giờ thiếu dòng theo dõi hạn |
| Ticket đóng (khách đóng, nhân viên đóng, hoặc hệ thống tự đóng ca `Resolved`) | **Không** đổi dòng: chỉ thêm event `ticket_closed` (detail chỉ có `ticketId`) lên các dòng đang mở gắn với ticket đó (dòng có `ticketId` này, và dòng mở từ ticket của khách nếu ticket này đã được ghi `linked` vào nó), cùng lần lưu đóng ticket. Ticket của một yêu cầu đã xong không ghi vào lịch sử yêu cầu khác. Trạng thái ticket không phải trạng thái pháp lý của yêu cầu; người phụ trách tự đóng hoặc từ chối dòng |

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
  "alertRetryHours": 24,
  "customerLookupsPerHour": 20,
  "staffCreatesPerHour": 30,
  "holidays": [ { "name": "Tết Nguyên đán 2027", "start": "2027-02-05", "end": "2027-02-11" } ],
  "extraWorkingDays": [ "2027-02-20" ]
}
```

(Ngày lễ trong ví dụ chỉ minh hoạ hình dạng; mặc định `holidays` rỗng, Admin nhập theo thông báo nghỉ chính thức hằng năm.)

- Giờ Việt Nam (UTC+7 cố định). Ngày nhận không tính; hạn là **23:59:59.999999 VN của ngày thứ N**.
- `calendarDays` không xét ngày nghỉ. `workingDays` đếm thứ Hai–Sáu không thuộc `holidays`, cộng `extraWorkingDays` (thứ Bảy / Chủ nhật làm bù).
- Thiếu ngày nghỉ thì hạn ra sớm hơn thực tế (sai về phía an toàn).
- **Xoá cứng:** `scheduled_hard_delete_at = completeDueAt − erasureSafetyDays` (S1). Mặc định: hạn 23:59 VN ngày 20, lịch 23:59 VN ngày 17, job 03:00 VN thử ở ngày 18, 19, 20.
- Validator: `days` 1–60; đơn vị `workingDays` | `calendarDays`; `erasureSafetyDays` 0–30 và nhỏ hơn `deadlines.erasure.days`; `dueSoonHours` 1–168; `alertRetryHours` 1–168; `customerLookupsPerHour` 1–200; `staffCreatesPerHour` 1–500; tối đa 40 khoảng nghỉ, mỗi khoảng ≤ 15 ngày, không chồng nhau; tối đa 20 ngày làm bù, phải là thứ Bảy / Chủ nhật ngoài khoảng nghỉ.

### Yêu cầu xoá có từ trước Phase 98

Lúc khởi động, `DataRequestBackfill` vào sổ mọi yêu cầu xoá `pending` chưa có dòng sổ (`source = backfill`) và đặt lại lịch xoá:
`max(min(lịch cũ, hạn mới − dự phòng), cuối ngày VN của (hôm nay + 7))`. Chỉ đụng yêu cầu chưa có dòng sổ nên khởi động lại không dời lịch lần nữa; hai máy khởi động cùng lúc xếp hàng sau `pg_advisory_xact_lock`. Log `DSAR backfill: {Created} rows created, {Rescheduled} hard-delete dates changed, {Unchanged} unchanged` và audit `DataRequest.Backfilled`. Lỗi không chặn khởi động: log Error và mở sự cố `data_requests:backfill` (High). Yêu cầu đã chờ hơn 20 ngày hiện **quá hạn** ngay sau deploy (chấp nhận, xem runbook).

## 3. API đội vận hành — `/api/v1/ops/data-requests`

Quyền đọc từ DB mỗi lần (`IOpsAccessService`), cần 2FA nội bộ như mọi `/ops/*`.

| Quyền | Mặc định | Cho phép |
|---|---|---|
| `HandleDataRequests` (`1 << 23`) | Staff, OpsManager, Admin | Xem hàng chờ, tạo tay, tra khách, nhận, tiếp nhận, đổi loại, đóng `other`, từ chối |
| `ViewDataRequestCompliance` (`1 << 24`) | OpsManager, Admin | Phân công lại; nhận email sắp hạn khi chưa ai nhận và email quá hạn |

| Endpoint | Quyền | Ghi chú |
|---|---|---|
| `GET /ops/data-requests?status=open\|closed\|all&type=&assignee=me\|none\|{id}&due=overdue\|dueSoon&cursor=&limit=` | Handle | Mặc định `status=open`, sắp theo hạn hoàn thành gần nhất, `limit` ≤ 200 (mặc định 50), `nextCursor`. Mỗi dòng: id, loại, nguồn, trạng thái, kết quả, các mốc, người phụ trách, khách (`userId`, email đã che, `deletionPending`, hoặc `deleted: true` sau xoá cứng), `ticketId`, `overdue`, `dueSoon` |
| `GET /ops/data-requests/{id}` | Handle | `{ request, ruleSnapshot, scheduledHardDeleteAt, events[] }` |
| `POST /ops/data-requests` | Handle | `{ type, channel: email\|ticket\|other, receivedAt, ticketId?, customerUserId? }` → 201. `receivedAt` trong 30 ngày qua, không ở tương lai; có `ticketId` thì lấy lúc tạo ticket và người tạo ticket. Mốc tiếp nhận được theo dõi; người tạo là người phụ trách. Khách đã có dòng cùng loại đang mở (`access`, `erasure` hay `other`) → 409 `DATA_REQUEST_ALREADY_OPEN` kèm id dòng đó. Mỗi nhân viên tạo tối đa `staffCreatesPerHour` (30) dòng / 60 phút, đếm nguyên tử trong DB → quá thì 429 `DATA_REQUEST_CREATE_RATE_LIMITED`. Có `ticketId` mà khách đã có dòng mở nguồn ticket (một dòng mỗi khách) → cùng 409, thông báo kèm id dòng đó để xử lý trên dòng có sẵn |
| `POST /ops/data-requests/lookup-customer` | Handle | `{ email }` khớp chính xác (không phân biệt hoa thường), gồm tài khoản đang chờ xoá, chỉ tài khoản khách → `{ userId, maskedEmail, deletionPending }` hoặc 404. Audit `Ops.DataRequest.CustomerLookup` có `targetUserId` khi thấy, không ghi gì khi không thấy. Quá `customerLookupsPerHour` lần / 60 phút mỗi nhân viên → 429 `DATA_REQUEST_LOOKUP_RATE_LIMITED`. Đếm nguyên tử trong DB: advisory lock theo nhân viên, đếm audit `Ops.DataRequest.CustomerLookup` 60 phút qua rồi ghi audit của lượt này trong cùng transaction, nên gửi song song cũng không vượt; bị chặn thì không trả kết quả đã tra |
| `POST /ops/data-requests/{id}/claim` | Handle | Đã có người → 409 `DATA_REQUEST_ALREADY_ASSIGNED`; hai người cùng lúc → người sau 409 |
| `POST /ops/data-requests/{id}/assign` `{ assigneeUserId }` | Compliance | Chỉ nhân viên có `HandleDataRequests`, không phải chính khách → nếu không 422 `DATA_REQUEST_INVALID_ASSIGNEE` |
| `POST /ops/data-requests/{id}/acknowledge` | người phụ trách | Chỉ khi mốc tiếp nhận được theo dõi và chưa đạt (422 `DATA_REQUEST_ACK_NOT_TRACKED`) |
| `POST /ops/data-requests/{id}/type` `{ type }` | người phụ trách | Chỉ nguồn `ticket`/`staff`, chưa tiếp nhận (422 `DATA_REQUEST_TYPE_LOCKED`); tính lại hạn từ `receivedAt` theo cấu hình hiện tại, ghi hạn cũ/mới vào lịch sử |
| `POST /ops/data-requests/{id}/complete` | người phụ trách | Chỉ loại `other` → `completed`/`fulfilled`. `access`/`erasure` đóng tự động (422 `DATA_REQUEST_CLOSED_AUTOMATICALLY`) |
| `POST /ops/data-requests/{id}/reject` `{ outcome }` | người phụ trách | `unverifiable`, `not_a_request`, `duplicate` → `rejected`; `customer_withdrew` → `withdrawn`. Yêu cầu xoá đang chờ chỉ dừng qua đề xuất `CancelDeletion` (hai người duyệt) → 422 |

Không người phụ trách → 422 `DATA_REQUEST_NOT_ASSIGNEE` cho các thao tác của người phụ trách; dòng đã đóng → 422 `DATA_REQUEST_NOT_OPEN`. Dòng đã gắn với yêu cầu xoá hoặc gói xuất (**409 `DATA_REQUEST_LINKED`**):
- `type`: luôn chặn;
- `complete`: luôn chặn (dòng gắn kèm chỉ đóng tự động);
- `reject`: chặn khi yêu cầu xoá còn `pending` (chỉ dừng qua đề xuất `CancelDeletion`) hoặc gói đang `Pending`/`Running`. Gói đã kết thúc mà không thành (`Failed`, hoặc `Expired` chưa từng `Ready`) thì cho từ chối với `customer_withdrew` (→ `withdrawn`) hoặc `duplicate` (→ `rejected`), các kết quả khác vẫn 409; nhờ vậy dòng không mở mãi và nhắc quá hạn mãi khi khách không xuất lại.

Không có endpoint xoá dòng, sửa hạn, xoá sớm, hay tạo/tải gói thay khách (test kiến trúc Phase 91 giữ nguyên). Hàng chờ xoá chỉ-Admin `/admin/data-deletion-requests` giữ nguyên.

## 4. Giám sát

- `data_deletion:stuck` (High): còn yêu cầu `pending` có lịch xoá trước mốc lần chạy `data-deletion` gần nhất (03:30 VN hôm nay nếu đã qua 03:30, ngược lại hôm qua) — mở ngay sau lần chạy thất bại đầu tiên, tự đóng khi hết. Tiêu đề không có id; chi tiết kỹ thuật (Admin) chỉ có số yêu cầu và lịch sớm nhất.
- `data_requests:backfill` (High): bước vào sổ lúc khởi động lỗi.

## 5. Audit

Metadata chỉ có id, loại, mã: `DataDeletion.Processed`, `DataRequest.Backfilled`, `Ops.DataRequest.Created`, `.Claimed`, `.Assigned`, `.Acknowledged`, `.TypeChanged`, `.Completed`, `.Rejected`, `.CustomerLookup`.

## 6. Phía khách

| Endpoint | Ghi chú |
|---|---|
| `DELETE /auth/account` | `{ password }`, hoặc `{ otp }` khi tài khoản chỉ có Google. **200** `{ scheduledHardDeleteAt, completeDueAt }` (trước Phase 98 là 204); gửi email "Đã nhận yêu cầu xoá tài khoản" kèm hai ngày, không link. Sai mật khẩu / mã → 401 `INVALID_CREDENTIALS`. Gắn giới hạn tần suất của nhóm xác thực (`AuthPolicy`, như đăng nhập) để giới hạn 5 lần sai của OTP không bị vượt bằng đoán song song |
| `POST /auth/account/deletion-otp` | Gửi mã mục đích `AccountDeletion` (10 phút, một lần, 5 lần sai) cho tài khoản không có mật khẩu; tài khoản có mật khẩu → 422 `ACCOUNT_DELETION_OTP_NOT_NEEDED`; gửi email lỗi → 422 `ACCOUNT_DELETION_OTP_EMAIL_FAILED` |
| `GET /users/me/data-requests` | Yêu cầu của chính mình, mới nhất trước: `id`, `type`, `status`, `outcome`, `receivedAt`, `completeDueAt`, `completedAt`. Không người phụ trách, không lịch sử nội bộ. Không phụ thuộc `features.support` |
| `GET /app-config` | `accountDeletion: { days, unit }` = `dataRequests.deadlines.erasure`. Nhóm `config.dataRequests` **vẫn xuất hiện trong JSON nhưng chỉ là giá trị mặc định** (cùng cách với `monitoring`, `kpi`), không phản ánh cấu hình thật: **app không được đọc nhóm này, chỉ đọc `accountDeletion`** |

## 7. Cảnh báo hạn

Job `data-request-deadlines` (phút 10 mỗi giờ). Sắp hạn (còn ≤ `dueSoonHours`) → người phụ trách; chưa ai nhận → mọi người có `ViewDataRequestCompliance`. Quá hạn → người phụ trách và mọi người có `ViewDataRequestCompliance`. Mỗi mốc (tiếp nhận nếu được theo dõi, hoàn thành) mỗi loại chỉ báo một lần. Mỗi lượt giữ dòng bằng khoá có hạn 15 phút (`alert_lease_until`), đọc lại dòng, gửi, rồi **mới** ghi `*_notified_at` cho mốc mà mọi email chứa nó đều đi được; cuối lượt bỏ khoá. Lượt bị ngắt giữa chừng không ghi "đã báo" cho mốc chưa gửi; khoá tự hết hạn và lượt sau gửi lại (có thể trùng, không sót). Mốc còn người nhận lỗi chỉ được thử lại trong `alertRetryHours` (mặc định 24) kể từ lúc cần báo (sắp hạn: hạn − `dueSoonHours`; quá hạn: hạn); hết thời gian thì log Error (id rút gọn, loại mốc, số người nhận lỗi; không địa chỉ), lưu sự cố Normal `data_requests:alert_delivery`, và **chỉ sau khi sự cố đã lưu** mới ghi "đã báo" cho mốc đó (dừng giữa chừng thì lượt sau báo lại; sự cố gom theo fingerprint). Sự cố tự đóng ở lượt sau gửi đủ. Job có `[DisableConcurrentExecution]`. Một email gộp mỗi người nhận mỗi lần chạy; chỉ 8 ký tự đầu của id, loại, mốc, hạn giờ VN. Dòng đã đóng không bao giờ được báo.

Sự cố thêm: `data_requests:holidays:{năm}` (Normal) — chỉ kiểm năm của (hôm nay VN + 90 ngày); năm đó chưa có khoảng nghỉ nào thì mở, có rồi thì tự đóng; chỉ kiểm khi có mốc tính theo ngày làm việc.
