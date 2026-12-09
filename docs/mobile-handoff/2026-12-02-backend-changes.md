# Thay đổi backend cho app mobile (Flutter), 2026-12-02

Đối tượng: dev Flutter của `FinMate_FE_Mobile`. Tài liệu chỉ nói về thay đổi phía server có ảnh hưởng tới app.

## 0. Phạm vi và cách lập

**Mốc so sánh.**
- `main` hiện tại: `ac3099c4` (merge PR #55, 2026-12-02).
- Mốc cũ: `8a85d26e` (2026-11-30). Đây là trạng thái nhánh `dev/tuan` của backend ngay trước khi Phase 98 (DSAR) được kéo vào.
- App (`MinhTuan1804/FinMate_FE_Mobile`, nhánh `dev/tuan`, commit cuối `bc2bc34`, 2026-11-30 19:18:37) được viết theo backend `dev/tuan` tại `815a5802` (2026-11-30 19:18:36, cách nhau một giây). Commit đó đã chứa DSAR, nhưng **app chưa áp dụng thay đổi nào của DSAR, Auth (#50, #51) hay #55**: vẫn ghi cứng "30 ngày", không gọi `deletion-otp`, không xử lý mã lỗi mới. Vì vậy mốc thực tế của báo cáo là `8a85d26e`, không phải `815a5802`.
- Các tính năng của PR #49 (chi an toàn BR-SAFE, tài sản ròng, kế hoạch tài chính, trợ lý) app đã có màn hình, nên không liệt kê lại ở đây. Chỉ ghi phần đổi sau `815a5802`.

**Thêm ở PR bàn giao này** (nhánh `docs/mobile-handoff`, chưa có trên `main` lúc viết): trường `hasPassword` trong `GET /users/me` (§4.2, §4.6) và body `RATE_LIMITED` + header `Retry-After` cho mọi 429 (§3). Hai thay đổi chỉ thêm, không đổi gì đang có.

**PR trong phạm vi:** #43 (DSAR, Phase 98), #47 (SePay + gói thuê bao), #50 (Auth review, Phase 101), #51 (thu hồi token, cờ tính năng, sửa chi an toàn), #55 (giao dịch + số dư). #45 và #52 không đổi gì phía app.

**Cách lấy dữ liệu.**
- Repo không có file OpenAPI/swagger dựng sẵn. Thay vào đó, tôi so mọi thuộc tính `[Route]`, `[Http*]`, `[EnableRateLimiting]`, `[RequireSubscriptionFeature]` trong `backend/FinMate.API/Controllers` và mọi `record` request/response giữa hai mốc (`git diff 8a85d26e ac3099c4`).
- Mã lỗi lấy từ diff các file `*ErrorCodes.cs` và mọi chuỗi mã mới trong code, kèm loại exception để suy ra HTTP status (401 `AuthenticationException`, 403 `ForbiddenException`, 409 `ConflictException`, 422 `BusinessRuleException`, 503 `ServiceUnavailableException`).
- Hành vi lấy từ code, mục "Báo nhóm Flutter" trong mô tả PR #43, #47, #50, #51, #55, các plan trong `docs/superpowers/plans/` (2026-11-28-dsar, 2026-11-30-auth-review, 2026-11-30-sepay-review, 2026-12-01-transactions-review) và `docs/data-requests-api.md`, `docs/financial-accounts-api.md`.

**Đối chiếu với app:** **đọc được** repo app ở local (`~/Projects/FinMate_FE_Mobile`, `origin/dev/tuan` sau `git fetch`). Tôi đã đọc lớp mạng (`api_client.dart`, `auth_interceptor.dart`), các repository trong `lib/features/**/data`, phần Kotlin gửi thông báo, và màn xoá tài khoản. Mục nào app **đang dùng** được đánh dấu **[app đang dùng]**.

Định dạng phản hồi của mọi endpoint không đổi:
- Thành công: `{ "success": true, "data": …, "meta": … }`.
- Lỗi: `{ "success": false, "error": { "code": "…", "message": "…" } }`.
- `message` của backend đã là tiếng Việt, đọc được cho người dùng.

## 1. Tóm tắt

**Bắt buộc (7)** — không làm thì app sai thông tin hoặc người dùng bị kẹt:
1. Màn xoá tài khoản: bỏ chữ "30 ngày" cứng; đọc `accountDeletion` từ `/app-config` trước khi xoá và `scheduledHardDeleteAt` từ phản hồi sau khi xoá. [app đang dùng] (§5.4)
2. Xoá tài khoản cho tài khoản chỉ đăng nhập Google (`hasPassword = false` trong `GET /users/me`): gửi OTP qua `POST /auth/account/deletion-otp`, rồi `DELETE /auth/account` với `{ otp }`. Hiện màn này bắt nhập mật khẩu, nên tài khoản Google không xoá được. [app đang dùng] (§5.5)
3. Chỉ gọi refresh khi 401 có `error.code == "UNAUTHORIZED"`; 401 nghiệp vụ (sai mật khẩu, sai mã) có mã `AUTH_*` riêng. Hiện mỗi lần nhập sai mã xoá tài khoản bị tính hai lượt sai; sai mật khẩu khi xoá tài khoản hay đổi mật khẩu cũng làm xoay refresh token vô ích. [app đang dùng] (§2.3)
4. Hiện đúng thông báo khi refresh bị từ chối vì tài khoản bị khoá (`AUTH_ACCOUNT_LOCKED`), thay vì chỉ đưa về màn đăng nhập không lời giải thích. [app đang dùng] (§5.2)
5. Không tự tính số dư ví sau khi sửa, xoá hay gộp giao dịch; luôn đọc lại từ API. Sửa hoặc xoá một giao dịch ngân hàng đã nằm trong số dư ngân hàng thì số dư **không đổi**. [app đang dùng] (§5.7, `[cần xác nhận]` app có đọc lại sau mỗi thao tác không)
6. Xử lý `AUTH_OTP_LOCKED` ở xác minh email, quên mật khẩu, xuất dữ liệu: báo khoá tạm và **không** gợi ý "gửi mã mới". [app đang dùng] (§3)
7. Xử lý `TRANSACTION_REQUEST_IN_PROGRESS` (409) ở chat và giọng nói: hiện "đang xử lý" và thử lại **cùng** `clientRequestId`. Hiện app hiện câu chung "Dữ liệu đã bị thay đổi hoặc xung đột". [app đang dùng] (§3)

**Nên làm (8):**
1. Màn điều chỉnh số dư ở chi tiết ví (`POST /financial-accounts/{id}/balance-adjustments`, không có ô ghi chú). Đây là cách người dùng tự sửa khi số dư ví lệch ngân hàng (§4.3, §8).
2. Màn "Yêu cầu dữ liệu của tôi" (`GET /users/me/data-requests`): trạng thái yêu cầu xoá và yêu cầu cung cấp dữ liệu (§4.4).
3. `422 TRANSACTION_AMOUNT_TOO_LARGE` khi xác nhận nháp cũ: hiện thông báo và gợi ý xoá nháp (§3).
4. `503 CACHE_UNAVAILABLE`: hiện "Hệ thống đang bận, thử lại sau" (§3).
5. `429` (`RATE_LIMITED`, có `Retry-After`) ở mọi endpoint, đặc biệt đổi mật khẩu (giới hạn như đăng nhập) và điều chỉnh số dư (5 lần/phút) (§3).
6. Câu chữ ở đăng nhập Google: tài khoản đăng ký bằng mật khẩu nhưng chưa xác minh email, khi đăng nhập Google, sẽ bị gỡ mật khẩu (§5.3).
7. Giữ đếm ngược 60 giây ở "gửi lại mã xác minh": server giờ luôn trả 204, không còn báo "đợi một phút" (§2.4).
8. Kiểm lại phần Kotlin (widget, bộ đọc thông báo): khi 401 chỉ refresh **một** lần và không bao giờ refresh song song với app (§5.1, §5.2).

**Không đổi (9)** — không cần sửa code:
1. Định dạng phong bì JSON, mọi endpoint và DTO app đang gọi giữ nguyên hình dạng; các trường thêm mới đều không bắt buộc đọc.
2. `GET /financial-accounts/{id}/balance`, `PATCH /financial-accounts/{id}`, tạo ví với `initialBalanceCents`: như cũ.
3. `POST /notifications/analyze` (phía Kotlin): vẫn 2xx như cũ. Thông báo vượt 100 tỷ vẫn 200 nhưng không tạo nháp (§5.9).
4. Hàng đợi offline gửi lại với `clientRequestId`: gửi trùng gần như cùng lúc giờ được 200 kèm giao dịch cũ (trước đây có lúc 500); app không phải làm gì.
5. Refresh nối tiếp nhau: app đã chỉ refresh từ một chỗ (Android native), giữ nguyên.
6. Push: tự ghi giao dịch tắt mặc định; nháp độ tin cậy cao vẫn gửi `confirm_one_tap` (app đã xử lý). `transaction_auto_committed` chỉ có khi admin bật (app đã xử lý).
7. `/app-config` thêm `features.notificationAutoCommit` và `forecast.method` (chỉ để biết). Nhóm `config.dataRequests` chỉ là giá trị mặc định: **không đọc**.
8. Chi an toàn (BR-SAFE): sửa cách tính (khoản trả nợ có trong cả sổ vay lẫn trả góp chỉ tính một lần), không đổi API.
9. Đăng nhập Google qua trình duyệt (`/auth/google/start|callback|exchange`) trả 404 trừ khi server bật; app chỉ dùng `POST /auth/google` nên không ảnh hưởng.

## 2. Thay đổi gây hỏng

Không có thay đổi nào làm hỏng việc đọc JSON của bản app hiện tại. Các mục dưới đổi **hành vi** hoặc **hợp đồng** theo cách bản app hiện tại xử lý sai.

### 2.1. `DELETE /auth/account`: 204 → 200 có body; mật khẩu thành không bắt buộc [app đang dùng]

| | Trước | Sau |
|---|---|---|
| Request | `{ "password": "…" }` (bắt buộc) | `{ "password": "…" }` **hoặc** `{ "otp": "123456" }` cho tài khoản chỉ có Google |
| Phản hồi | `204` không body | `200` `{ scheduledHardDeleteAt, completeDueAt }` |
| Thời hạn xoá cứng | Cố định 30 ngày | Theo cấu hình: mặc định khoảng 17 ngày (hạn 20 ngày trừ 3 ngày an toàn); giá trị này **đang chờ pháp lý xác nhận** nên có thể đổi |
| Tài khoản chỉ có Google | 401 "Tài khoản này chưa có mật khẩu" (không xoá được) | Xoá được bằng OTP |

**Cách sửa:** đọc body để hiện ngày cụ thể; bỏ "30 ngày" ở `delete_account_screen.dart` (snackbar dòng 66 và đoạn giải thích dòng 147) và comment ở `auth_repository.dart`; thêm nhánh OTP (§4.2). Repo app không so `statusCode == 204` ở đâu nên code không vỡ, nhưng màn hình đang nói sai thời hạn.

### 2.2. Access token bị thu hồi ngay [app đang dùng]

**Trước:** access token sống tới hết hạn (tối đa 15 phút), kể cả sau khi đổi mật khẩu hay bị khoá.

**Sau:** token bị từ chối ngay (401, `error.code = "UNAUTHORIZED"`) sau một trong các việc: đổi mật khẩu, đặt lại mật khẩu, đăng xuất mọi thiết bị, xoá tài khoản, bị khoá, bị hạ quyền, refresh token bị dùng lại, liên kết Google gỡ mật khẩu.

**Cách sửa:** app đã gọi refresh khi 401 và về màn đăng nhập khi refresh bị từ chối (400/401/403), nên luồng chính đã đúng. Cần làm thêm §2.3 và Bắt buộc 4.

### 2.3. 401 không chỉ có nghĩa "token hết hạn" [app đang dùng]

**Trước và sau:** `DELETE /auth/account` sai mật khẩu hoặc sai mã trả **401** `AUTH_INVALID_CREDENTIALS`. `POST /auth/change-password` sai mật khẩu hiện tại cũng là 401 `AUTH_INVALID_CREDENTIALS`.

**Đổi:** OTP xoá tài khoản là mới (giới hạn 5 lần sai mỗi mã, 10 lần một giờ, 20 lần một ngày). Đổi mật khẩu giờ có giới hạn tần suất như đăng nhập.

**Vấn đề ở app:** `AuthInterceptor.onError` gặp 401 ở mọi đường không công khai thì refresh token rồi **gửi lại đúng request đó**. Hệ quả:
- Mỗi lần nhập sai mã xoá tài khoản bị tính **hai** lượt sai (hai request), nên người dùng bị khoá sau 3 lần nhập thay vì 5.
- Mỗi lần sai mật khẩu xoay refresh token một lần vô ích và tốn hai lượt giới hạn tần suất.

Điều này suy ra từ đọc code hai bên, `[cần xác nhận]` trên máy thật.

**Cách app nhận biết** (đã kiểm mọi chỗ trả 401 trong backend; không cần đổi gì phía server):

| 401 với `error.code` | Nghĩa | Ở đâu | App làm gì |
|---|---|---|---|
| `UNAUTHORIZED` | Access token thiếu, sai, hết hạn hoặc **đã bị thu hồi** | Mọi endpoint cần đăng nhập (`Program.cs`, `JwtBearerEvents.OnChallenge`) | Refresh một lần rồi gửi lại |
| `AUTH_INVALID_CREDENTIALS` | Sai email/mật khẩu, sai mật khẩu hiện tại, sai mật khẩu hoặc mã khi xoá tài khoản, tài khoản không có mật khẩu đổi mật khẩu | `POST /auth/login`, `/auth/change-password`, `DELETE /auth/account` | Hiện lỗi, **không** refresh |
| `AUTH_EMAIL_NOT_VERIFIED` | Đăng nhập khi chưa xác minh email | `POST /auth/login` | Sang màn xác minh |
| `AUTH_ACCOUNT_LOCKED` | Tài khoản bị khoá | `POST /auth/login`, `/auth/google`, `/auth/refresh` | Về đăng nhập, báo bị khoá |
| `AUTH_TOKEN_INVALID`, `AUTH_TOKEN_EXPIRED`, `AUTH_TOKEN_REUSE_DETECTED` | Refresh token (hoặc Google ID token) không dùng được | `POST /auth/refresh`, `/auth/google` | Về đăng nhập |

Quy tắc cho `AuthInterceptor`:
- **Chỉ refresh khi 401 có `error.code == "UNAUTHORIZED"`**; mọi 401 khác trả thẳng lỗi cho màn hình.
- Chính lời gọi `POST /auth/refresh` mà nhận `AUTH_TOKEN_INVALID`, `AUTH_TOKEN_EXPIRED` hoặc `AUTH_TOKEN_REUSE_DETECTED` (hoặc `AUTH_ACCOUNT_LOCKED`) thì xoá token và **về màn đăng nhập ngay, không thử refresh lại**: refresh token đó đã chết, gọi lại chỉ nhận cùng lỗi (và với `AUTH_TOKEN_REUSE_DETECTED`, mọi phiên đã bị thu hồi). Phía Android native refresh cũng nên phân biệt `AUTH_ACCOUNT_LOCKED` với các mã còn lại để hiện đúng câu (§5.2).

### 2.4. `AUTH_OTP_REQUESTED_TOO_SOON` bị bỏ

**Trước:** `POST /auth/resend-verification` gọi lại trong 60 giây trả lỗi `AUTH_OTP_REQUESTED_TOO_SOON`.

**Sau:** luôn `204`, kể cả trong thời gian chờ (để không lộ email nào có tài khoản). Mã bị chặn được bỏ qua âm thầm.

**Cách sửa:** app không tham chiếu mã này (đã grep), nên code không vỡ. Giữ đếm ngược 60 giây phía app để người dùng không bấm gửi lại vô ích.

### 2.5. Hai lần refresh cùng lúc với cùng một refresh token

**Trước:** có thể cả hai cùng thành công.

**Sau:** chỉ một lượt thành công. Lượt kia nhận 401 `AUTH_TOKEN_REUSE_DETECTED`, và **mọi phiên** của người dùng bị thu hồi.

**Cách sửa:** app đã đúng (chỉ phía Android native gọi `/auth/refresh`). Giữ nguyên, kể cả trong code Kotlin của widget và bộ đọc thông báo.

### 2.6. Số dư ví không còn bằng tổng giao dịch [app đang dùng]

**Trước:** xoá, sửa hay gộp một giao dịch ngân hàng luôn cộng/trừ lại số dư ví.

**Sau:** nếu ví đã lấy số dư ngân hàng (từ một thông báo có số dư) mà số đó đã gồm giao dịch này, thì xoá, sửa số tiền/chiều/ngày, gộp hay chuyển đổi **không đổi** số dư ví. Ví chỉ đổi ở lần lấy số ngân hàng kế tiếp. Chuyển giao dịch sang ví khác thì ví mới bị trừ như thường.

**Cách sửa:** không tự tính số dư từ danh sách giao dịch. Sau mỗi thao tác sửa/xoá/gộp/xác nhận, đọc lại ví (`GET /financial-accounts` hoặc `…/{id}/balance`). Tôi không thấy chỗ nào trong app tự cộng/trừ số dư sau khi sửa hay xoá (chỉ có ước tính "số dư sau khi chuyển" ở `transfer_screen.dart:614`, không ảnh hưởng). `[cần xác nhận]`: app có làm mới provider ví sau các thao tác này không.

### 2.7. Chat và giọng nói: cùng `clientRequestId` gửi khi lượt đầu chưa xong [app đang dùng]

**Trước:** có thể chạy song song.

**Sau:**
- 409 `TRANSACTION_REQUEST_IN_PROGRESS` khi lượt đầu còn đang chạy.
- Gửi lại một id đã lưu thì nhận lại giao dịch đó với `action = "saved"`, `intent = "replay"`.

**Cách sửa:** app đã dùng lại đúng id khi gửi lại (`assistant_controller.dart:840`). Chỉ cần đổi câu hiển thị cho mã 409 này và thử lại sau vài giây với **cùng** id; không tạo id mới.

## 3. Mã lỗi mới hoặc có điều kiện mới

| Mã | HTTP | Khi nào | Gợi ý câu hiển thị |
|---|---|---|---|
| `UNAUTHORIZED` | 401 | (Mã cũ, **điều kiện mới**) Access token đã bị thu hồi: đổi/đặt lại mật khẩu, đăng xuất mọi thiết bị, xoá tài khoản, bị khoá, bị hạ quyền, token bị dùng lại | Không hiện; refresh một lần, thất bại thì về đăng nhập |
| `AUTH_ACCOUNT_LOCKED` | 401 | (Mã cũ ở đăng nhập, **mới ở `POST /auth/refresh`**) Tài khoản bị khoá giữa phiên | "Tài khoản của bạn đã bị khoá. Vui lòng liên hệ hỗ trợ." rồi về đăng nhập |
| `AUTH_TOKEN_REUSE_DETECTED` | 401 | (Mã cũ, **điều kiện mới**) Hai lần refresh cùng lúc với cùng refresh token; mọi phiên bị thu hồi | "Phiên đăng nhập đã hết. Vui lòng đăng nhập lại." |
| `AUTH_OTP_LOCKED` | 422 (xác minh email, đặt lại mật khẩu, xoá tài khoản); 403 (tải gói dữ liệu cá nhân) | Sai mã quá 10 lần một giờ hoặc 20 lần một ngày cho cùng email và cùng mục đích; áp cho **mọi** mã, kể cả mã đúng và mã mới xin | "Bạn đã nhập sai mã quá nhiều lần. Vui lòng thử lại sau." Không hiện nút "gửi mã mới" |
| `ACCOUNT_DELETION_OTP_NOT_NEEDED` | 422 | Gọi `POST /auth/account/deletion-otp` cho tài khoản có mật khẩu | Không nên xảy ra: tài khoản có mật khẩu thì hiện ô mật khẩu |
| `ACCOUNT_DELETION_OTP_EMAIL_FAILED` | 422 | Server không gửi được email chứa mã | "Không gửi được email chứa mã. Vui lòng thử lại sau ít phút." |
| `AUTH_INVALID_CREDENTIALS` | 401 | (Mã cũ, **điều kiện mới**) `DELETE /auth/account` với `otp` sai hoặc hết hạn | "Mã xác nhận không đúng hoặc đã hết hạn." (xem §2.3) |
| `TRANSACTION_AMOUNT_TOO_LARGE` | 422 | `POST /transactions/{id}/confirm` với nháp có số tiền ngoài (0, 100 tỷ]. Chỉ nháp cũ; nháp mới vượt trần không còn được tạo | "Số tiền tối đa là 100 tỷ đồng." Gợi ý xoá nháp |
| `TRANSACTION_REQUEST_IN_PROGRESS` | 409 | `POST /transactions/chat` hoặc `/transactions/voice` với `clientRequestId` đang được xử lý | "Yêu cầu này đang được xử lý. Thử lại sau giây lát." |
| `CACHE_UNAVAILABLE` | 503 | Redis không phản hồi ở các thao tác cần khoá nguyên tử (chat/voice có `clientRequestId`, OTP, một số thao tác thuê bao) | "Hệ thống đang bận. Vui lòng thử lại sau ít phút." |
| `VALIDATION_ERROR` | 400 | `POST /financial-accounts/{id}/balance-adjustments`: `targetBalanceCents` thiếu, `null`, sai tên trường, hoặc ngoài ±100 tỷ | "Số dư phải từ −100 tỷ đến 100 tỷ." |
| `RATE_LIMITED` | 429 (+ `Retry-After`) | Mọi lần vượt giới hạn tần suất (chung 120 lần/phút mỗi người, đăng nhập 10 lần/phút mỗi IP, trợ lý 20 lần/phút). **Mới:** trước đây 429 không có body. Mới có giới hạn riêng ở `POST /auth/change-password` (giới hạn như đăng nhập) và `POST /financial-accounts/{id}/balance-adjustments` (5 lần/phút) | "Bạn thao tác quá nhanh. Vui lòng thử lại sau." |

**Mã bị bỏ:** `AUTH_OTP_REQUESTED_TOO_SOON` (§2.4).

Mọi 429 giờ có phong bì chuẩn và header `Retry-After` (số giây thật tới khi thử lại được, làm tròn lên). App nên tắt nút gửi trong khoảng đó. Ngưỡng giới hạn không đổi. Có hai nhóm:
- **Bộ giới hạn chung** (mọi endpoint 120 lần/phút mỗi người; đăng nhập/OTP 10 lần/phút mỗi IP; trợ lý 20 lần/phút; điều chỉnh số dư 5 lần/phút): mã `RATE_LIMITED`, message "Bạn thao tác quá nhanh. Vui lòng thử lại sau.". Mọi cửa sổ là 1 phút nên `Retry-After` ≤ 60.
- **Giới hạn nghiệp vụ** (mã riêng, có từ trước; trước đây không có `Retry-After`): `EXPORT_RATE_LIMITED` (gói dữ liệu cá nhân một lần mỗi 24 giờ; CSV giao dịch theo cửa sổ 1 giờ), `USER_SEARCH_RATE_LIMITED` (tìm người để mời vào nhóm), `GROUP_REMINDER_COOLDOWN` (nhắc nợ). `Retry-After` có thể tới khoảng 86.400 giây: hiện "thử lại sau N giờ" thay vì đếm ngược.

## 4. Endpoint mới

Mọi endpoint dưới đều cần `Authorization: Bearer <accessToken>` (quyền người dùng thường). Dữ liệu trong ví dụ là giả.

### 4.1. `DELETE /api/v1/auth/account` (đổi, xem §2.1)

Giới hạn tần suất: nhóm xác thực (như đăng nhập).

```http
DELETE /api/v1/auth/account
Content-Type: application/json

{ "password": "MatKhauGia#2026" }
```

Tài khoản chỉ có Google:

```json
{ "otp": "482913" }
```

```json
{
  "success": true,
  "data": {
    "scheduledHardDeleteAt": "2026-12-19T17:00:00+00:00",
    "completeDueAt": "2026-12-22T17:00:00+00:00"
  }
}
```

Lỗi:
- 401 `AUTH_INVALID_CREDENTIALS` (sai mật khẩu hoặc mã);
- 422 `AUTH_OTP_LOCKED`;
- 409 `DATA_EXPORT_IN_PROGRESS` (gói dữ liệu đang được tạo; mã cũ);
- 429.

### 4.2. `POST /api/v1/auth/account/deletion-otp` (mới)

Gửi mã 6 số (hiệu lực 10 phút, dùng một lần) tới email của tài khoản không có mật khẩu. Giới hạn tần suất: nhóm xác thực.

Request: không có body. Phản hồi: `204`.

Lỗi:
- 422 `ACCOUNT_DELETION_OTP_NOT_NEEDED` (tài khoản có mật khẩu);
- 422 `ACCOUNT_DELETION_OTP_EMAIL_FAILED`;
- 429.

**App biết dùng mật khẩu hay OTP bằng `hasPassword`** (bool, mới) trong `GET /api/v1/users/me`:
- `true`: tài khoản có mật khẩu (đăng ký bằng mật khẩu, hoặc đã liên kết Google sau khi xác minh email, hoặc tài khoản Google đã đặt mật khẩu qua "Quên mật khẩu"): hiện ô mật khẩu.
- `false`: tài khoản chỉ có Google (kể cả tài khoản đăng ký bằng mật khẩu chưa xác minh rồi đăng nhập Google, vì mật khẩu đã bị gỡ): gọi endpoint này rồi hiện ô nhập mã.

Hồ sơ không trả thêm gì khác về cách đăng nhập.

```json
{ "success": true, "data": { "id": "6c0f…", "email": "nguoidung@example.com", "displayName": "Người dùng thử", "hasPassword": false } }
```

(Ví dụ đã rút gọn; mọi trường cũ của hồ sơ giữ nguyên.)

### 4.3. `POST /api/v1/financial-accounts/{id}/balance-adjustments` (mới)

Đặt số dư ví về đúng số thật. Không tạo giao dịch nào, nên không tính là chi hay thu. Giới hạn 5 lần/phút mỗi người dùng.

```http
POST /api/v1/financial-accounts/3f2a9c1e-0b7d-4e55-9a61-2c8f0d4b7a10/balance-adjustments
Content-Type: application/json

{ "targetBalanceCents": 1250000 }
```

```json
{
  "success": true,
  "data": {
    "id": "3f2a9c1e-0b7d-4e55-9a61-2c8f0d4b7a10",
    "accountType": "Bank",
    "accountName": "Ví ngân hàng A",
    "packageName": "com.example.bank",
    "isMonitored": true,
    "balanceCents": 1250000,
    "providerDisplayName": "Ngân hàng A",
    "createdAt": "2026-10-01T02:00:00+00:00"
  }
}
```

- `targetBalanceCents` tính bằng đồng (như mọi trường `*Cents`), cho phép âm (thẻ tín dụng), từ −100 tỷ đến 100 tỷ.
- **Không có trường ghi chú**: trường lạ bị bỏ qua.
- Gửi rõ `0` nếu muốn đặt 0; thiếu trường là 400, không bao giờ hiểu thành 0.

Lỗi:
- 400 `VALIDATION_ERROR`;
- 404 `NOT_FOUND` (ví không có, đã xoá, hoặc của người khác);
- 409 `CONCURRENT_UPDATE` (hiếm);
- 429.

`accountType` là `Bank`, `EWallet` hoặc `Cash` (như mọi phản hồi ví hiện có).

### 4.4. `GET /api/v1/users/me/data-requests` (mới)

Các yêu cầu dữ liệu cá nhân của chính người gọi, mới nhất trước. Không phụ thuộc cờ hỗ trợ khách hàng.

```json
{
  "success": true,
  "data": [
    {
      "id": "9b1e4c2a-77d0-4a3f-8e21-5d6c0f9a1b22",
      "type": "access",
      "status": "completed",
      "outcome": "fulfilled",
      "receivedAt": "2026-11-20T03:15:00+00:00",
      "completeDueAt": "2026-11-30T16:59:59+00:00",
      "completedAt": "2026-11-20T03:20:00+00:00"
    }
  ]
}
```

| Trường | Giá trị |
|---|---|
| `type` | `access` (cung cấp dữ liệu), `erasure` (xoá), `other` |
| `status` | `open`, `completed`, `rejected`, `withdrawn` |
| `outcome` | `null` khi còn mở; khi đóng: `fulfilled`, `unverifiable`, `not_a_request`, `duplicate`, `customer_withdrew`, `deletion_cancelled` |

Yêu cầu tự vào sổ khi người dùng xin xoá tài khoản hoặc xin gói dữ liệu đầy đủ (`POST /exports/personal-data`). Tải CSV giao dịch không vào sổ.

### 4.5. `GET /api/v1/app-config` (thêm trường)

```json
{
  "success": true,
  "data": {
    "version": 12,
    "serverTime": "2026-12-02T08:00:00+00:00",
    "config": { "features": { "notificationAutoCommit": false }, "forecast": { "method": "mean_dow_income_sumband_v3" } },
    "dataExportPackageAvailable": true,
    "accountDeletion": { "days": 20, "unit": "calendarDays" }
  }
}
```

- `accountDeletion`: hạn hoàn tất yêu cầu xoá. `unit` là `calendarDays` hoặc `workingDays`. Dùng để nói "chậm nhất N ngày" **trước khi** người dùng bấm xoá. Ngày cụ thể sau khi xoá lấy từ `scheduledHardDeleteAt` (§4.1).
- Đoạn `config` trong ví dụ đã rút gọn.

### 4.6. `GET /api/v1/users/me` (thêm trường)

Thêm `hasPassword` (bool): tài khoản có mật khẩu hay không. Dùng cho màn xoá tài khoản (§4.2). Mọi trường cũ giữ nguyên.

## 5. Hành vi đổi app cần biết

### 5.1. Thu hồi token tức thì
401 giữa phiên dù token chưa hết hạn là bình thường sau các sự kiện ở §2.2. Luồng đúng:
1. Refresh **một** lần.
2. Refresh thành công thì gửi lại request.
3. Refresh bị từ chối (`AUTH_TOKEN_INVALID`, `AUTH_TOKEN_EXPIRED`, `AUTH_TOKEN_REUSE_DETECTED`, `AUTH_ACCOUNT_LOCKED`) thì xoá token và về màn đăng nhập; không refresh lặp.

Phiên vừa nhận ngay sau các thao tác trên dùng được ngay (đăng nhập lại sau khi đổi mật khẩu, phiên trả về khi liên kết Google). App hiện đã làm đúng các bước này ở `AuthInterceptor`. Phần Kotlin của widget và bộ đọc thông báo cũng gặp 401 này: giữ nguyên quy tắc "chỉ một nơi refresh".

### 5.2. `AUTH_ACCOUNT_LOCKED`
Trước đây chỉ có ở đăng nhập. Giờ có cả ở `POST /auth/refresh`: tài khoản bị khoá giữa phiên thì lần refresh sau trả 401 mã này. Trước đây tài khoản bị khoá vẫn refresh được mãi. App hiện xử lý như refresh thất bại chung (về đăng nhập), nhưng không nói lý do. Nên hiện "Tài khoản đã bị khoá" (đọc `error.code` từ phản hồi refresh; với Android cần chuyển mã này qua kênh native).

### 5.3. Xoay refresh token và liên kết Google
- Mỗi lần refresh trả refresh token mới; token cũ chết ngay. Dùng lại token cũ, hoặc hai lần refresh song song, thì mọi phiên bị thu hồi (§2.5).
- Đăng nhập Google vào một email đã đăng ký bằng mật khẩu nhưng **chưa xác minh**: mật khẩu cũ bị gỡ, mọi phiên cũ bị thu hồi, chủ email nhận email báo. Muốn đăng nhập bằng mật khẩu lại thì dùng "Quên mật khẩu". Tài khoản đã xác minh giữ mật khẩu như cũ.

### 5.4. Xoá tài khoản: 200 kèm `scheduledHardDeleteAt`
Bỏ mọi chỗ ghi "30 ngày":
- Trước khi xoá, đọc `accountDeletion { days, unit }` từ `/app-config` để nói "chậm nhất N ngày" (đơn vị theo `unit`).
- Sau khi xoá, hiện ngày từ `scheduledHardDeleteAt`.
- Người dùng cũng nhận email "Đã nhận yêu cầu xoá tài khoản" kèm hai ngày đó.
- Sau khi xoá, tài khoản bị khoá và mọi token bị thu hồi ngay.

### 5.5. OTP xoá tài khoản cho tài khoản chỉ có Google
1. Gọi `POST /auth/account/deletion-otp`; mã gửi tới email.
2. Người dùng nhập mã.
3. Gọi `DELETE /auth/account` với `{ "otp": "…" }`.

Mã hiệu lực 10 phút, dùng một lần, tối đa 5 lần sai mỗi mã; quá giới hạn theo giờ/ngày thì `AUTH_OTP_LOCKED`. Lưu ý §2.3: hiện mỗi lần sai bị tính hai lượt.

### 5.6. Điều chỉnh số dư (không có ghi chú)
Xem §4.3. Gợi ý đặt nút "Số dư không khớp ngân hàng?" ở chi tiết ví. Sau khi điều chỉnh:
- Xác nhận một nháp ngân hàng có thời điểm **trước** lúc điều chỉnh không đổi số dư nữa (số vừa đặt đã gồm nó).
- Nháp sau lúc điều chỉnh vẫn lấy số ngân hàng như thường.
- Thông báo ngân hàng chỉ ghi ngày (hoặc chỉ tới phút) mà **nhận sau** lúc điều chỉnh vẫn được tính là mới.

### 5.7. Sửa hoặc xoá giao dịch đã nằm trong số dư ngân hàng
Xem §2.6. Với ví theo dõi thông báo ngân hàng, số dư ví là số ngân hàng báo gần nhất, không phải tổng giao dịch. Người dùng xoá một giao dịch ngân hàng mà số dư không nhảy là **đúng**. Màn chi tiết ví nên có một dòng giải thích ngắn. Câu đề xuất (**chờ chốt câu chữ** với nhóm sản phẩm):

> "Số dư này theo thông báo gần nhất của ngân hàng, nên có thể khác tổng các giao dịch bạn thấy. Nếu chưa khớp, bấm **Điều chỉnh số dư**."

### 5.8. Trần 100 tỷ
- Thông báo ngân hàng đọc ra số tiền ngoài (0, 100 tỷ] không còn tạo nháp.
- Nháp cũ như vậy, khi xác nhận, trả 422 `TRANSACTION_AMOUNT_TOO_LARGE`.
- Nhập tay đã có trần này từ trước.
- Điều chỉnh số dư nhận từ −100 tỷ đến 100 tỷ.

### 5.9. Cửa sổ thử lại thông báo 48 giờ
- Nếu server dừng giữa lúc phân tích một thông báo (deploy, sập), server tự phân tích lại sau khoảng 10 phút, nhưng chỉ với thông báo nhận trong **48 giờ** gần nhất (cấu hình `notifications.retryMaxAgeHours`).
- Thông báo cũ hơn được đóng lại, không tạo nháp: người dùng nhập tay khoản đó nếu cần.
- Phía app không phải làm gì: `POST /notifications/analyze` vẫn trả 2xx; gửi lại cùng thông báo nhận lại kết quả cũ (trạng thái có thể là `Failed`, không có `draftTransactionId`).

### 5.10. Tự ghi giao dịch tắt mặc định
Trước PR #51, nháp từ thông báo có độ tin cậy cao có thể được tự ghi. Giờ mặc định **không tự ghi**: vẫn là nháp và gửi push `confirm_one_tap`. Chỉ khi admin bật `features.notificationAutoCommit` mới có push `transaction_auto_committed`. App đã xử lý cả hai loại push.

## 6. Đã bỏ: Cộng đồng

Tính năng Cộng đồng (bài viết, bình luận, địa điểm, đang tắt sau cờ `features.community`) đã gỡ khỏi backend ngày 2026-12-09 (quyết định của chủ sản phẩm ngày 2026-12-02, `.context/TASKS.md` Phase 112).
- App không gọi endpoint nào của Cộng đồng và không đọc `communityConsentGranted` (đã grep `lib/` trên `dev/tuan`), nên **không phải làm gì**. Fixture test `app_config*.json` và `community_error_consent_required.json` còn khoá `community`: xoá được, không bắt buộc.
- Đã biến mất: `/api/v1/community/*`, `communityConsentGranted` trong `GET /users/me`, `features.community` và nhóm `community` trong `GET /app-config`, loại đồng ý `community` ở `POST/DELETE /users/me/consents` (gửi lên giờ trả 400 `VALIDATION_ERROR`); `/community/*` trả 404.
- Web vận hành (repo dashboard) **có** dùng: trang `CommunityPage`, route `/ops/community` theo quyền `ModerateCommunity`, chuông `community_report`/`community_image_pending`, công tắc `features.community`, nhóm `community` trong `systemConfigSchema.json`. Web không vỡ (server bỏ qua khoá thừa khi lưu cấu hình, quyền lấy từ server), nhưng cần dọn.

## 7. Checklist theo màn hình

| ☐ | Màn hình | Việc cần làm | Mức | Mục |
|---|---|---|---|---|
| ☐ | Xoá tài khoản (`delete_account_screen.dart`) | Bỏ "30 ngày"; đọc `accountDeletion` trước khi xoá, hiện `scheduledHardDeleteAt` sau khi xoá | Bắt buộc | §2.1, §5.4 |
| ☐ | Xoá tài khoản | Đọc `hasPassword`; `false` thì nút gửi mã, ô nhập OTP, gửi `{ otp }` | Bắt buộc | §4.2, §5.5 |
| ☐ | Xoá tài khoản | Hiện đúng lỗi `AUTH_INVALID_CREDENTIALS`, `AUTH_OTP_LOCKED`, `ACCOUNT_DELETION_OTP_EMAIL_FAILED`, `DATA_EXPORT_IN_PROGRESS` | Bắt buộc | §3 |
| ☐ | Lớp mạng (`auth_interceptor.dart`) | Chỉ refresh khi 401 có `code = UNAUTHORIZED`; không refresh với lỗi sai mật khẩu/mã | Bắt buộc | §2.3 |
| ☐ | Lớp mạng + Android native refresh | Khi refresh trả `AUTH_ACCOUNT_LOCKED`: về đăng nhập kèm câu "Tài khoản đã bị khoá" | Bắt buộc | §5.2 |
| ☐ | Xác minh email, Quên mật khẩu (OTP) | `AUTH_OTP_LOCKED`: báo khoá tạm, ẩn "gửi mã mới" | Bắt buộc | §3 |
| ☐ | Xuất dữ liệu (`data_export_repository.dart`) | `AUTH_OTP_LOCKED` (403) khi tải gói | Bắt buộc | §3 |
| ☐ | Trợ lý: chat và giọng nói | 409 `TRANSACTION_REQUEST_IN_PROGRESS`: câu "đang xử lý", thử lại cùng id; 503 `CACHE_UNAVAILABLE` | Bắt buộc | §2.7, §3 |
| ☐ | Danh sách / chi tiết giao dịch, Gộp trùng | Sau sửa/xoá/gộp/xác nhận: đọc lại số dư ví từ API, không tự tính | Bắt buộc | §2.6, §5.7 |
| ☐ | Chi tiết ví | Màn điều chỉnh số dư (ô số, cho âm, không ghi chú), nút "Số dư không khớp ngân hàng?" | Nên | §4.3, §5.6 |
| ☐ | Chi tiết ví | Một dòng giải thích: số dư = số ngân hàng báo gần nhất | Nên | §5.7 |
| ☐ | Xác nhận nháp (Chờ duyệt) | 422 `TRANSACTION_AMOUNT_TOO_LARGE`: thông báo + gợi ý xoá nháp | Nên | §3, §5.8 |
| ☐ | Hồ sơ → Quyền riêng tư | Màn "Yêu cầu dữ liệu của tôi" (`GET /users/me/data-requests`) | Nên | §4.4 |
| ☐ | Lớp mạng (`api_client.dart`) | Đọc `RATE_LIMITED` và `Retry-After` cho mọi 429; tắt nút gửi tới khi hết thời gian chờ | Nên | §3 |
| ☐ | Đăng nhập Google | Câu chữ: tài khoản chưa xác minh bị gỡ mật khẩu khi liên kết Google | Nên | §5.3 |
| ☐ | Xác minh email | Giữ đếm ngược 60 giây cho "gửi lại mã" (server luôn 204) | Nên | §2.4 |
| ☐ | Widget, bộ đọc thông báo (Kotlin) | 401 thì refresh một lần qua native, không song song | Nên | §2.5, §5.1 |

## 8. Giới hạn đã biết (PR #55), theo góc nhìn người dùng

1. **Số dư lệch sau khi gộp một khoản nhập tay với thông báo ngân hàng của nó.**
   - Tình huống: người dùng ghi tay một khoản chi trên ví theo dõi thông báo ngân hàng, **trước khi** một thông báo ngân hàng khác (có số dư) được xác nhận. Sau đó họ gộp khoản ghi tay với nháp thông báo của chính khoản đó.
   - Kết quả: số dư ví cao hơn số ngân hàng đúng bằng số tiền khoản ghi tay.
   - Gộp một chuyển ví ghi tay với thông báo ngân hàng bị lệch theo chiều ngược lại (thấp hơn) khi chuyển ví được ghi **sau** thông báo.
   - Số dư tự đúng lại khi người dùng xác nhận thông báo ngân hàng kế tiếp có số dư, hoặc dùng điều chỉnh số dư (§4.3).
   - Sẽ sửa ở bản backend sau.
2. **Chuyển tiền giữa hai ví theo dõi thông báo ngân hàng, cả hai bên đều có thông báo.** Nếu ví nhận đã lấy số dư từ thông báo tiền vào, thì sửa số tiền hay xoá chuyển ví đó vẫn làm đổi số dư ví nhận, nên ví nhận lệch so với ngân hàng. Cách khắc phục như trên: chờ thông báo kế tiếp có số dư hoặc điều chỉnh số dư. Sẽ sửa cùng bản sau.
3. **Xác nhận một thông báo cũ có thể chậm hơn một chút với ví có nhiều lịch sử.** Khi xác nhận một nháp ngân hàng cũ, server đọc nhiều giao dịch hơn cần thiết để quyết định có lấy số dư ngân hàng hay không. Kết quả vẫn đúng; người dùng chỉ có thể thấy phản hồi chậm hơn ở ví rất nhiều giao dịch. Sẽ sửa cùng bản sau.
