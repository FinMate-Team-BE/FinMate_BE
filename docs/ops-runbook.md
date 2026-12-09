# Quy trình vận hành: Staff, Manager, Admin

Tài liệu cho đội vận hành. API và ma trận quyền ở `docs/ops-api.md`. Các mức SLA là mức khởi điểm, chỉnh trong nhóm cấu hình `support`.

## Bốn quy tắc

1. **Không ai sửa tiền thay khách.** Staff chỉ tạo giao dịch nháp, khách phải xác nhận.
2. **Chỉ xem dữ liệu khi có ca và được khách đồng ý.** Áp dụng cho cả Manager và Admin.
3. **Việc nhạy cảm cần hai người.** Không ai duyệt đề xuất của mình.
4. **Mỗi ca có đúng một người phụ trách.** Chuyển cấp phải ghi rõ đã thử gì.

## Phân vai

| | Staff | Manager | Admin |
|---|---|---|---|
| Phụ trách | Xử lý ticket, nói chuyện với khách | Hàng đợi, phân công, duyệt, điều phối khi có lỗi diện rộng | Key, cấu hình, log, sửa lỗi kỹ thuật, cấp vai trò |
| Chỉ số chính | Thời gian phản hồi, tỉ lệ xử lý xong ngay lần đầu | Tỉ lệ đúng SLA, ca tồn, điểm hài lòng | Uptime, thời gian khôi phục |

## Xử lý ca hằng ngày

1. Mở hàng đợi, nhận ca có hạn gần nhất.
2. Trả lời khách, dùng câu trả lời mẫu nếu có. Ghi lại nhận định bằng ghi chú nội bộ.
3. Cần xem dữ liệu thì xin quyền, chỉ đúng phần cần và ghi lý do dễ hiểu: khách sẽ đọc lý do đó.
4. Giải quyết xong thì chuyển sang `Resolved`. Ca tự đóng sau 7 ngày nếu khách không phản hồi.
5. Vượt khả năng thì chuyển cấp, ghi rõ đã thử gì.

## AI không đọc được hóa đơn

1. Nhờ khách gửi ảnh vào ticket, vì ảnh quét không được lưu ở đâu.
2. Xin quyền phạm vi `Draft`; khách chọn ví khi đồng ý.
3. Đọc ảnh và tạo giao dịch nháp. Khách xác nhận trong app.
4. Nếu lỗi lặp lại ở nhiều khách, báo Manager.

## Giám sát hệ thống: việc phải làm một lần

Hệ thống **không tự báo được** trong hai trường hợp, nên cần chuẩn bị trước:

| Trường hợp | Vì sao | Cần làm |
|---|---|---|
| Giá xăng không xác nhận được (`market_data`) | Các nguồn lỗi hoặc lệch nhau nhiều lượt liền, cảnh báo giá xăng tạm ngừng | Xem `lastErrorCode` ở `GET /admin/market-sources`. Thêm nguồn khác, hạ `minAgreeingSources`, hoặc sửa giá bằng `POST /admin/fuel-prices` |
| Backend hoặc Postgres sập | Job giám sát chạy trong backend và lịch Hangfire nằm trong Postgres | Đăng ký dịch vụ theo dõi bên ngoài (ví dụ UptimeRobot), gọi `https://<domain>/health/ready` mỗi phút, báo về email khác hoặc điện thoại |
| Brevo hỏng | Email là kênh cảnh báo duy nhất | Mở trang trạng thái khi nghi ngờ; log có dòng mức Error. Đặt thêm cảnh báo của chính Brevo nếu có |

Admin và OpsManager phải dùng email thật, vì cảnh báo gửi về địa chỉ tài khoản.

## Gỡ Cộng đồng

Chủ sản phẩm quyết bỏ Cộng đồng (2026-12-02). Migration `20261212000000_RemoveCommunity` drop sáu bảng `community_*` (bài, bình luận, ảnh lưu `bytea`, lượt thích, báo cáo, địa điểm) và bốn cột hồ sơ trên `users`. **Không đảo ngược được:** Down chỉ tạo lại bảng rỗng. Ảnh nằm trong DB, không có file nào ngoài DB phải dọn.

Migration cố ý giữ: `users.community_consent_version`, `community_consent_at` (bằng chứng đồng ý, chỉ đọc, vẫn có trong `consents.json` của gói dữ liệu cá nhân); bit 14–15 trong `role_permissions` (còn tới lần lưu quyền có thay đổi đầu tiên của vai trò đó, sau đó tự mất, vô hại); dòng `ops_notifications` loại `community_report`, `community_image_pending`; audit `Ops.Community.*` và `User.ConsentChanged`.

**Trước khi deploy, chạy câu dưới trên đúng môi trường đó** (chỉ đọc, trong transaction `READ ONLY`). Lưu kết quả vào ghi chú deploy.

```sql
BEGIN TRANSACTION READ ONLY;

-- ĐIỀU KIỆN DỪNG 1: báo cáo self_harm còn mở. Phải > 0 thì DỪNG: Manager xem từng báo cáo và xử lý như ca khẩn
-- (chưa có cách liên hệ tác giả ẩn danh) trước khi drop.
SELECT count(*) AS open_self_harm_reports FROM community_reports WHERE reason = 'self_harm' AND status = 'open';

-- ĐIỀU KIỆN DỪNG 2: BẤT KỲ yêu cầu xuất dữ liệu nào đang pending hoặc running (không lọc theo nội dung Cộng đồng).
-- > 0 thì DỪNG: chờ các yêu cầu đó xong (gói dựng bằng bản cũ có thể còn community.json, còn job đang chạy có thể
-- đọc bảng Cộng đồng đúng lúc bị drop), chạy lại câu này cho tới khi bằng 0 rồi mới deploy.
SELECT count(*) AS pending_exports FROM personal_data_exports WHERE status IN ('pending', 'running');

-- Kiểm kê (không phải điều kiện dừng)
SELECT 'community_places' AS tbl, count(*) AS rows, pg_size_pretty(pg_total_relation_size('community_places')) AS size FROM community_places
UNION ALL SELECT 'community_posts',       count(*), pg_size_pretty(pg_total_relation_size('community_posts'))       FROM community_posts
UNION ALL SELECT 'community_comments',    count(*), pg_size_pretty(pg_total_relation_size('community_comments'))    FROM community_comments
UNION ALL SELECT 'community_post_images', count(*), pg_size_pretty(pg_total_relation_size('community_post_images')) FROM community_post_images
UNION ALL SELECT 'community_post_votes',  count(*), pg_size_pretty(pg_total_relation_size('community_post_votes'))  FROM community_post_votes
UNION ALL SELECT 'community_reports',     count(*), pg_size_pretty(pg_total_relation_size('community_reports'))     FROM community_reports;

SELECT status, count(*) AS images, coalesce(sum(octet_length(data)), 0) AS stored_bytes
FROM community_post_images GROUP BY status ORDER BY status;

SELECT reason, status, count(*) FROM community_reports GROUP BY reason, status ORDER BY reason, status;

-- Cột trên users: bốn cột sẽ bị drop; hai cột đồng ý được giữ.
SELECT count(*) FILTER (WHERE community_consent_version IS NOT NULL) AS consent_any_version,
       count(*) FILTER (WHERE community_consent_version = 1)          AS consent_granted_v1,
       min(community_consent_at) AS first_consent_at, max(community_consent_at) AS last_consent_at,
       count(*) FILTER (WHERE community_province_code IS NOT NULL OR community_area_code IS NOT NULL) AS has_region,
       count(*) FILTER (WHERE community_prompts_enabled = false)      AS prompts_disabled,
       count(*) FILTER (WHERE community_muted_until IS NOT NULL)      AS ever_muted
FROM users;

-- Đồng ý chỉ còn bằng chứng ở cột users (cho trước 2026-11-25, chưa có lịch sử trong audit)
SELECT count(*) AS consent_without_audit_history FROM users u
WHERE u.community_consent_version IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM audit_logs a
                  WHERE a.user_id = u.id AND a.event_type = 'User.ConsentChanged' AND a.metadata->>'type' = 'Community');

SELECT metadata->>'accepted' AS accepted, count(*), min(created_at), max(created_at)
FROM audit_logs WHERE event_type = 'User.ConsentChanged' AND metadata->>'type' = 'Community' GROUP BY 1;

SELECT event_type, count(*), min(created_at), max(created_at)
FROM audit_logs WHERE event_type LIKE 'Ops.Community.%' GROUP BY event_type ORDER BY event_type;

SELECT type, related_entity_type, count(*), count(*) FILTER (WHERE read_at IS NULL) AS unread
FROM ops_notifications
WHERE type IN ('community_report', 'community_image_pending') OR related_entity_type LIKE 'Community%'
GROUP BY 1, 2;

-- Bit 14 (ModerateCommunity = 16384), 15 (MuteCommunityAuthors = 32768): server lọc bỏ khi đọc; tự mất ở lần lưu quyền có thay đổi kế tiếp
SELECT role_id, capabilities, (capabilities & 16384) <> 0 AS moderate, (capabilities & 32768) <> 0 AS mute
FROM role_permissions ORDER BY role_id;

-- Cờ đã từng bật chưa; disabledTypes nhắc loại Cộng đồng (vẫn hợp lệ vì hai loại enum được giữ)
SELECT version, status, created_at, content->'features'->>'community' AS features_community,
       content->'opsNotifications'->'disabledTypes' AS disabled_types
FROM system_config_versions
WHERE name = 'app' AND version IS NOT NULL
  AND (content->'features'->>'community' = 'true'
       OR content->'opsNotifications'->'disabledTypes' ?| array['community_report', 'community_image_pending'])
ORDER BY version;

-- Văn bản pháp lý đã lưu có nhắc Cộng đồng không (nếu có: báo người phụ trách pháp lý trước bản xuất bản tới)
SELECT version, status, terms_sections::text ILIKE '%cộng đồng%' AS terms_mentions,
       privacy_sections::text ILIKE '%cộng đồng%' AS privacy_mentions
FROM legal_versions ORDER BY version NULLS LAST;

ROLLBACK;
```

**Sau khi deploy:** sáu bảng không còn (`SELECT to_regclass('community_posts')` trả NULL); `consent_granted_v1` bằng đúng số đã ghi trước deploy. Web dashboard còn trang `/ops/community` và công tắc `features.community`: trang báo 404 hoặc ẩn vì không ai còn quyền `ModerateCommunity`; dọn ở repo dashboard.

## Lỗi diện rộng

1. **Phát hiện:** hệ thống tự mở sự cố và email cho Admin, OpsManager. Với OCR, sự cố `Google Vision đang lỗi` thường là key hết hạn mức hoặc không còn hiệu lực. Manager cũng có thể tự thấy qua nhiều ca cùng loại trên bảng điều hành.
2. **Nhận xử lý:** Manager bấm nhận để hệ thống ngừng nhắc, và báo Admin nếu Admin chưa nhận.
3. **Khách hàng:** nếu có khách bị ảnh hưởng, Manager chọn một ca làm ca cha, gom các ca còn lại, trả lời hàng loạt. Staff ngừng xử lý từng ca riêng lẻ.
4. **Khắc phục:** Admin xem `technicalDetail` của sự cố và danh sách lỗi. Với lỗi key, đổi ở `/admin/secrets` và kiểm tra bằng `/test`. Cần chi tiết hơn thì dùng `traceId` tra `docker logs`.
5. **Kết thúc:** sự cố tự đóng khi dịch vụ tốt lại, hoặc đóng tay kèm ghi chú. Manager trả lời hàng loạt với `resolve = true`. Trong 2 ngày, Manager và Admin viết báo cáo nguyên nhân và cách phòng lặp lại.

Trong suốt sự cố, Manager là người duy nhất điều phối và phát ngôn, còn Admin tập trung sửa lỗi.

## Tài khoản khách

| Tình huống | Staff | Manager | Admin |
|---|---|---|---|
| Nghi tài khoản bị chiếm | Khóa khẩn cấp theo ca | Rà soát ca đã chuyển cấp | |
| Mở khóa | Đề xuất sau khi xác minh | Duyệt | |
| Khách đổi ý về yêu cầu xóa tài khoản | Đề xuất trong 30 ngày | Duyệt | |
| Cấp hoặc thu hồi vai trò nội bộ | | Đề nghị | Thực hiện |

Khách bị khóa hoặc đã yêu cầu xóa thì không đăng nhập được, nên không gửi ticket trong app được. Đội cần thống nhất kênh liên hệ và cách xác minh chính chủ cho trường hợp này.

**Khách báo "không nhập được mã" (`AUTH_OTP_LOCKED`).** Mỗi email có hạn mức lượt nhập sai mã cho từng việc (đặt lại mật khẩu, xác minh email, xoá tài khoản, tải dữ liệu, 2FA nội bộ): mặc định 10 lượt/giờ, 20 lượt/ngày, cộng dồn qua mọi lần xin mã mới (`OTP_FAILED_ATTEMPTS_PER_HOUR`, `OTP_FAILED_ATTEMPTS_PER_DAY`). Vượt hạn mức thì không mã nào được kiểm, kể cả mã đúng, tới hết cửa sổ (tối đa một ngày); chủ tài khoản nhận một email báo mỗi ngày. Không có thao tác nào để mở sớm. **Đánh đổi đã chấp nhận:** kẻ xấu biết email của khách có thể cố tình nhập sai để khoá chức năng quên mật khẩu của khách trong một ngày. Đăng nhập bằng mật khẩu hiện tại hoặc bằng Google không bị ảnh hưởng. Nếu khách vừa mất mật khẩu vừa bị khoá mã, hướng dẫn đăng nhập bằng Google (nếu email là Gmail) hoặc chờ hết ngày.

**Tài khoản vừa liên kết Google bị mất mật khẩu.** Khi ai đó đăng nhập Google vào một tài khoản có email **chưa từng xác minh**, mật khẩu cũ bị xoá, mọi phiên cũ bị đăng xuất, và chủ email nhận email "Tài khoản của bạn vừa được liên kết với Google" (audit `Auth.Google.Linked.PasswordRemoved`). Lý do: mật khẩu đó có thể do người khác đặt khi đăng ký trước bằng email của khách. Khách muốn dùng lại mật khẩu thì chọn "Quên mật khẩu".

**Khách báo "số dư ví không khớp ngân hàng".** Số dư ví theo số ngân hàng báo trên thông báo mới nhất đã xác nhận, không phải theo tổng các giao dịch (`docs/financial-accounts-api.md`). Sau khi khách xoá hay sửa một giao dịch ngân hàng đã báo, số dư cố ý **không** đổi; nếu số ngân hàng sai, hoặc một khoản khách nhập tay trước đó đã bị số ngân hàng "nuốt", khách tự sửa bằng **"Điều chỉnh số dư"** ở chi tiết ví (audit `FinancialAccount.BalanceAdjusted` ghi số dư cũ và mới). Staff không có thao tác chỉnh số dư thay khách và không hướng dẫn khách xoá rồi tạo lại giao dịch để "chữa" số dư.

## Yêu cầu dữ liệu cá nhân

Mọi yêu cầu dữ liệu cá nhân nằm trong hàng chờ `/ops/data-requests` (Phase 98, `docs/ops-api.md`). Hạn tiếp nhận và hoàn thành do hệ thống tính từ cấu hình `dataRequests`. **Các mốc hiện là giá trị giữ chỗ** (tiếp nhận 2 ngày làm việc, cung cấp 10 ngày, xoá 20 ngày, khác 10 ngày lịch) theo cách nhóm hiểu Luật BVDLCN 91/2025/QH15 và Nghị định 356/2025/NĐ-CP, **chưa được người phụ trách pháp lý xác nhận**; đừng hứa với khách con số khác con số hệ thống hiện.

- **Kênh nhận:** trong app (xin xoá, tải gói, ticket `PersonalDataRequest` khi `features.support` bật) thì tự vào sổ. Yêu cầu qua **email hỗ trợ** (hoặc thư, điện thoại) — đặc biệt khi `features.support` đang tắt — Staff tạo tay: tra khách bằng email (`lookup-customer`, khớp chính xác, mỗi lần tra đều ghi audit), rồi `POST /ops/data-requests` với `receivedAt` là **lúc khách gửi**, không phải lúc nhập. Không xác định được tài khoản thì vẫn tạo (không có khách) và từ chối với `unverifiable` nếu cần.
- **Ticket `PersonalDataRequest`:** mỗi khách chỉ có một dòng mở từ ticket; các ticket sau của cùng khách được ghi `linked` vào lịch sử dòng đó (xem cả các ticket khi xử lý).
- **Ticket đóng không đóng dòng sổ** (khách đóng, nhân viên đóng hay hệ thống tự đóng ca đã giải quyết): dòng chỉ có thêm event `ticket_closed`, giữ nguyên trạng thái, hạn và nhắc hạn. Người phụ trách xem event đó rồi tự quyết: hoàn thành (`other`), hoặc từ chối với `customer_withdrew` nếu khách đã rút / `duplicate` nếu trùng. Dòng `access`/`erasure` vẫn chỉ đóng tự động.
- **Tiếp nhận:** yêu cầu tạo tay và ticket có hạn tiếp nhận. Trả lời khách (tin nhắn ticket gửi khách, không phải ghi chú nội bộ; hoặc email rồi bấm "tiếp nhận") trước hạn.
- **Khách còn đăng nhập được muốn bản sao:** gửi câu trả lời mẫu "Hướng dẫn tự tải dữ liệu cá nhân". Khi khách tự tải gói, dòng `access` tự đóng lúc gói sẵn sàng. Không tạo, không tải, không gửi file thay khách.
- **Khách đã xin xoá tài khoản** (không đăng nhập được) **muốn lấy dữ liệu:** Staff đề xuất `CancelDeletion`, người khác duyệt → khách đăng nhập tự tải → khách xin xoá lại (tính hạn xoá mới). Ghi cả chuỗi vào dòng `access` của khách.
- **Chỉnh sửa, phản đối, hạn chế xử lý:** tầng 1 ghi nhận dưới loại `other`. Phần khách tự làm được trong app thì hướng dẫn; giao dịch sửa thay khách chỉ qua nháp `source = Support` khách xác nhận; việc khác chuyển Manager. Đóng bằng `complete` khi xong.
- **Xoá:** lịch xoá cứng là hạn hoàn thành trừ `erasureSafetyDays` (3 ngày) để job 03:00 còn vài đêm thử lại. Staff không xoá sớm, không huỷ; khách đổi ý thì đi đề xuất `CancelDeletion` (hai người).
- **Huỷ đúng lúc job đang chạy:** job đọc lại trạng thái trước khi gọi AI Service và kiểm lại trong transaction xoá, nên tài khoản được giữ. **Khe hở đã biết:** nếu lệnh huỷ tới đúng lúc job đang gọi AI Service cho người đó, mẫu huấn luyện và bộ nhớ món ở AI Service đã bị xoá (không lấy lại được); dữ liệu tài chính còn nguyên. Báo khách phần cá nhân hoá AI sẽ học lại từ đầu.
- **Sự cố `data_deletion:stuck` (High):** mở sau lần chạy xoá thất bại đầu tiên. Kiểm AI Service (xoá mẫu huấn luyện / bộ nhớ món lỗi là nguyên nhân hay gặp) và job `data-deletion` trên Hangfire; với dự phòng 3 ngày còn khoảng 2 đêm trước hạn.
- **Sau khi triển khai Phase 98:** yêu cầu xoá đã chờ hơn 20 ngày hiện **quá hạn** ngay và OpsManager nhận email quá hạn; chúng được xoá ở mốc sàn (ngày deploy + 7). Đây là hệ quả đã chấp nhận của việc chuyển từ 30 sang 20 ngày.
- **Ngày nghỉ:** Admin nhập ngày nghỉ năm sau ở `/admin/system-config` (`dataRequests.holidays`, kèm `extraWorkingDays` cho ngày làm bù) ngay khi có thông báo chính thức; sự cố `data_requests:holidays:{năm}` nhắc khi năm của (hôm nay + 90 ngày) chưa có khoảng nghỉ nào, tức từ khoảng đầu tháng 10 cho năm sau. Thiếu ngày nghỉ thì hạn ra sớm hơn thực tế (an toàn).
- **Email sắp hạn / quá hạn:** chỉ có mã rút gọn của yêu cầu; mở hàng chờ để xem. Quá hạn thì Manager phân công lại hoặc xử lý ngay và ghi lý do vào ghi chú nội bộ của ticket. **Có thể nhận trùng, tối đa trong `dataRequests.alertRetryHours` (mặc định 24 giờ):** mốc chỉ được ghi "đã báo" khi mọi email chứa nó đều gửi được; nếu email tới một người lỗi, hoặc lượt gửi bị ngắt giữa chừng, lượt sau (mỗi giờ) gửi lại mốc đó cho mọi người nhận. Hết `alertRetryHours` kể từ lúc mốc cần báo mà vẫn còn người nhận lỗi thì hệ thống ghi "đã báo", dừng gửi lại và mở sự cố Normal `data_requests:alert_delivery`; kiểm hộp thư của người nhận lỗi (log Error ghi mã yêu cầu rút gọn và số người nhận lỗi, không ghi địa chỉ). Sự cố tự đóng ở lượt kế tiếp gửi đủ. Hai email giống nhau cho cùng mã là chuyện bình thường, không phải hai yêu cầu.
- **Sự cố `data_export:overdue`:** có yêu cầu chưa xong sau 5 ngày. Kiểm `features.dataExport` (tắt quá lâu là nguyên nhân hay gặp), `SECRETS_MASTER_KEY`, và job `data-export-sweep` trên Hangfire. Không để công tắc tắt quá 7 ngày khi còn yêu cầu chờ.
- **Sự cố `data_export:archive_too_large`:** nâng `dataExport.maxArchiveMb` (tối đa 200) ở `/admin/system-config` rồi nhắn khách gửi yêu cầu lại; yêu cầu thất bại không chiếm hạn mức 24 giờ của khách.
- **Sao lưu:** gói nằm trong Postgres (bảng `personal_data_export_archives`, đã mã hoá bằng `SECRETS_MASTER_KEY`) nên có thể còn trong bản sao lưu DB lâu hơn 72 giờ. Bản sao lưu phải được bảo vệ như DB chính; khoá chủ không được lưu cùng bản sao lưu.

## Tranh chấp trong nhóm

1. Staff nhận ca, xem thành viên và lịch sử nhóm. Không có quyền xem giao dịch của nhóm.
2. Nếu chủ nhóm lạm quyền hoặc mất liên lạc, Staff đề xuất chuyển chủ, Manager duyệt.
3. Mọi thành viên được thông báo khi nhóm đổi chủ.

## Thay đổi hệ thống

**Dashboard Hangfire và đăng nhập Google qua trình duyệt mặc định tắt ngoài Development.** `/hangfire` chỉ tồn tại khi `HANGFIRE_DASHBOARD_ENABLED=true` (vẫn có basic auth); bật để điều tra rồi tắt lại. `/auth/google/start|callback|exchange` chỉ chạy khi `GOOGLE_WEB_FLOW_ENABLED=true`; chưa bật khi chưa sửa xong các giới hạn ghi ở `.context/TASKS.md` Phase 101 (G4, TP9 và gắn `state` với trình duyệt).

- **Thường:** Admin ghi lý do và cách hoàn tác, Manager báo trước cho Staff.
- **Rủi ro cao** (bật cờ tính năng, đổi ngưỡng, Điều khoản mới): có người thứ hai xem qua.
- **Khẩn cấp:** Admin làm trước, bổ sung hồ sơ trong 24 giờ.

## Giới hạn đăng nhập sau proxy

Đăng nhập, đăng ký và OTP bị giới hạn 10 lần mỗi phút **theo địa chỉ IP** (`RATE_LIMIT_AUTH_PER_MINUTE`). Vì vậy:

- Khi `TRUSTED_PROXIES` để trống mà dịch vụ chạy sau proxy/CDN, mọi người dùng chung một IP (của proxy) và chung một hạn mức: một người nhập sai 10 lần là cả admin cũng bị 429 trong phút đó. Đặt `TRUSTED_PROXIES` đúng dải IP của proxy.
- Không đặt `0.0.0.0/0` nếu client có thể tự gửi `X-Forwarded-For`: kẻ tấn công sẽ giả IP để né giới hạn.
- Kiểm tra sau khi triển khai: gửi 11 lần `POST /api/v1/auth/login` sai từ một máy, rồi từ máy khác đăng nhập đúng; máy khác phải vào được. Nếu cũng bị 429 thì `TRUSTED_PROXIES` chưa đúng.
- Người dùng thật bị 429 thì chờ hết phút; không cần can thiệp DB hay Redis.

### Triển khai bản đổi khoá mốc thu hồi access token (PR #51, một lần)

PR #51 đổi mốc thu hồi access token sang mili giây và chuyển sang khoá Redis mới (`auth:revoked-before-ms:{userId}`). Mốc ghi theo khoá cũ (`auth:revoked-before:{userId}`) trong **16 phút trước lúc chuyển bản** (`JWT_ACCESS_TTL_MINUTES` + 1) không còn được đọc. Access token đã bị thu hồi trong khoảng đó dùng lại được tới hết hạn (tối đa 15 phút). Refresh token của họ vẫn bị thu hồi (DB), nên không gia hạn được. Chỉ xảy ra **một lần**, quanh lần triển khai này; không có code chuyển tiếp.

**Khoảng cần soát:** từ 16 phút trước lúc **bắt đầu** chuyển bản tới khi instance chạy bản cũ **tắt hẳn**, vì trong lúc hai bản cùng chạy, instance cũ vẫn ghi mốc theo khoá cũ. Production hiện chỉ một instance backend (`docker-compose.prod.yml`), nên khoảng chồng lấn bằng 0 và khoảng soát là đúng 16 phút trước lúc chuyển; triển khai lăn (nhiều instance) thì soát thêm tới lúc instance cũ cuối cùng tắt.

**Trước khi chuyển bản**, xem audit 16 phút gần nhất:

```sql
SELECT event_type,
       COALESCE((metadata->>'targetUserId')::uuid, user_id) AS affected_user,
       metadata->>'from' AS role_from, metadata->>'to' AS role_to,
       created_at
FROM audit_logs
WHERE created_at >= now() - interval '16 minutes'
  AND event_type IN ('Admin.User.Locked', 'Admin.User.RoleChanged', 'Auth.LogoutAllDevices',
                     'Auth.PasswordChanged', 'Auth.PasswordReset', 'Auth.Google.Linked.PasswordRemoved',
                     'Auth.TokenReuse.Detected', 'Auth.AccountDeletionRequested')
ORDER BY created_at;
```

(Với `Admin.User.RoleChanged`, chỉ các dòng hạ quyền mới cần xử lý: `role_to` thấp hơn `role_from`. Khoá khẩn cấp của Ops cũng ghi `Admin.User.Locked`.)

- **Không có dòng nào:** chuyển bản.
- **Có:** chọn một trong hai cách.
  - **Chờ.** Chuyển bản khi đã qua 16 phút kể từ dòng cuối cùng. Cách này đơn giản nhất và áp được cho mọi trường hợp.
  - **Làm lại thao tác thu hồi sau khi chuyển bản**, để mốc được ghi theo khoá mới (`PATCH /api/v1/admin/users/{id}/lock`):
    - Tài khoản **đang bị khoá**: mở khoá rồi khoá lại ngay. Khoá lại tài khoản đang khoá thì không ghi gì, nên phải mở trước.
    - Tài khoản **bị hạ quyền**, hoặc người dùng tự **đổi / đặt lại mật khẩu, đăng xuất mọi thiết bị**, **liên kết Google xoá mật khẩu**, hoặc bị phát hiện **dùng lại refresh token**: khoá rồi mở khoá ngay. Khoá thu hồi mọi phiên, kể cả phiên họ mở lại sau thao tác, nên họ phải đăng nhập lại một lần.
    - Tài khoản **đang chờ xoá** (`Auth.AccountDeletionRequested`): không làm lại được qua API (tài khoản bị ẩn khỏi trang quản trị). Muốn chặn ngay thì dùng cách "Chờ".
- Ghi lại trong nhật ký triển khai: đã kiểm gì và đã làm gì.

### Triển khai đợt dev/tuan 04/12 (Phase 107, một lần): thứ tự migration và rollback

Đợt này có 5 migration: `20261201163737_AddGoldPriceConfirmedAt`, ba migration `AddOpsNotificationWave{1,2,3}Types`, rồi `20261204100916_AddOpsNotificationMarks`.

- **Thứ tự.** `AddGoldPriceConfirmedAt` mang timestamp **sớm hơn** `20261203163516_GroupB2ReviewFixes` (Phase 105) đã chạy ở mọi môi trường. EF chạy mọi migration chưa có trong `__EFMigrationsHistory`, nên migration này vẫn được áp, chỉ là **sau** `GroupB2ReviewFixes` dù đứng trước trong danh sách. Hai migration không đụng cùng bảng (`gold_prices` và nhóm), nên thứ tự không đổi kết quả. Không cần làm gì thêm. Sau khi chuyển bản, kiểm `SELECT migration_id FROM "__EFMigrationsHistory" ORDER BY migration_id DESC LIMIT 6;` thấy đủ cả 5 migration.
- **Điền dữ liệu.** `AddGoldPriceConfirmedAt` gán `confirmed_at = first_seen_at` cho giá cũ, nên giá cũ hơn `marketData.gold.maxQuoteAgeHours` (36 giờ) không được trợ lý dùng cho tới lần đọc giá kế tiếp (3 giờ một lần). `AddOpsNotificationMarks` lấy dấu "đã báo" từ chuông `ticket_overdue` / `approval_problem` đã gửi, để môi trường đã chạy `dev/tuan` không báo lại.
- **Rollback.** `Down` của ba migration loại chuông **xoá** các dòng `ops_notifications` mang loại của đợt đó trước khi thu hẹp CHECK (chỉ là chuông nội bộ, không phải dữ liệu khách). `Down` của `AddOpsNotificationMarks` xoá bảng dấu: lên lại bản mới thì hai job sẽ báo lại một lần các ca/đề xuất đang quá hạn. Lùi về trước `GroupB2ReviewFixes` sẽ rollback cả `AddGoldPriceConfirmedAt` (đứng trước theo timestamp); muốn giữ Phase 105 thì lùi tới `20261203163516_GroupB2ReviewFixes`.

### Triển khai đợt dev/tuan 06–07/12 (Phase 108, một lần): VietinBank v4 tự kích hoạt

Không có migration backend hay alembic mới. Khi ai-service khởi động (`SEED_PROVIDER_PATTERNS` bật, mặc định), seeder **tự nâng cấp** định dạng VietinBank (`com.vietinbank.ipay`) trên DB đã có v3: tạo phiên bản mới (v3 + v4), cập nhật mẫu kiểm tra, kích hoạt qua cổng và **lưu trữ** bản cũ. Log: `provider_pattern_upgraded pattern=vietinbank_v4 version=<n>`. Nhiều instance khởi động cùng lúc thì seeder chạy nối tiếp (advisory lock), nên chỉ có một phiên bản mới.

- **Kiểm sau deploy.** `python scripts/provider_format.py list | grep vietinbank` (trong container ai-service): bản cũ `archived`, bản mới `active` với 2 pattern. Thông báo VietinBank mới: nội dung (ND) nằm ở ghi chú, không còn thành tên đối tác.
- **Log `provider_pattern_upgrade_blocked pattern=vietinbank_v4 problems=<n>`.** Bản mới không qua cổng: v4 đọc khác một mẫu kiểm tra mà người vận hành đã khẳng định trên bản đang chạy (chỉ mẫu đi kèm dòng seed và mẫu chưa có kỳ vọng được cập nhật theo v4; mẫu khác giữ nguyên kỳ vọng, review PR #62 P2-6). Bản đang chạy giữ nguyên (VietinBank vẫn đọc bằng v3), bản draft ở lại.
  - **Không tự thử lại.** Các lần khởi động sau bỏ qua vì tên `vietinbank_v4` đã có trong bản draft; restart không giải quyết được gì.
  - **Xử lý.** `python scripts/provider_format.py check <id draft>` liệt kê mẫu nào lệch và lệch trường nào. Nếu kỳ vọng cũ đúng (v4 đọc sai): `archive <id draft>`, báo dev sửa regex v4 (dòng seed mới phải đổi tên, ví dụ `vietinbank_v5` với `supersedes: vietinbank_v3`). Nếu v4 đúng và kỳ vọng cũ là theo v3 (ND là tên đối tác): sửa `expected_fields` của mẫu đó **trong bản draft** bằng SQL (`UPDATE kb_provider_format_samples SET expected_fields = … WHERE format_id = '<id draft>' AND id = …`), chạy `check` tới khi sạch, rồi `activate <id draft>` và `archive <id bản cũ>`.
- **Quay lại nếu v4 đọc sai.** Dùng id lấy từ `list`:
  1. `python scripts/provider_format.py clone com.vietinbank.ipay --from <id bản cũ archived> --reason "v4 đọc sai"`: tạo draft sao đúng bản v3 cũ.
  2. `check <id draft>`, rồi `activate <id draft>`.
  3. `archive <id bản v4>`.

  AI Service nạp lại trong vòng 60 giây, không cần restart. Các lần khởi động sau **không** tự nâng cấp lại, vì tên `vietinbank_v4` đã có trong bản lưu trữ. Muốn thử v4 lần nữa thì `clone --from <id bản v4>` rồi kích hoạt. Kích hoạt trước rồi mới lưu trữ, để package không lúc nào thiếu bản active (thiếu thì rơi về nhánh đọc chung).

### `TRUSTED_PROXIES: "*"` trong `docker-compose.prod.yml` (đánh giá 2026-12-01, review Greptile PR #49)

Greptile cảnh báo `"*"` cho phép client giả IP qua `X-Forwarded-For`. Với cách triển khai trong repo thì **không khai thác được**:

- **Caddy ghi đè, không nối thêm.** `deploy/Caddyfile` dùng `reverse_proxy backend:8080` trên image `caddy:2` (≥ 2.5). Từ 2.5, khi chưa khai `trusted_proxies`, Caddy không tin `X-Forwarded-For` client gửi lên mà thay nó bằng IP thật của kết nối. Header giả không tới được backend.
- **Backend chỉ đọc giá trị cuối.** `ForwardLimit` = 1, nên kể cả khi proxy nối thêm thì backend cũng chỉ lấy giá trị cuối cùng, tức giá trị do Caddy ghi.
- **Backend không nghe ra ngoài.** Compose chỉ mở `127.0.0.1:8080` (để `curl` kiểm tra và mở `/hangfire` qua SSH tunnel); từ Internet chỉ vào được qua Caddy. Ai gọi thẳng cổng 8080 thì đã có quyền trên VPS.

**Siết thêm (không bắt buộc):** đặt `TRUSTED_PROXIES` bằng dải mạng compose (xem bằng `docker network inspect <tên mạng>`, ví dụ `172.18.0.0/16`) thay cho `"*"`. Khi đó tiến trình khác trên VPS gọi thẳng `127.0.0.1:8080` không tự khai được IP. Phải đổi lại nếu dải mạng đổi khi dựng lại compose.

**Phải xem lại nếu:** thay Caddy bằng proxy khác, khai `trusted_proxies` trong Caddy, đặt CDN phía trước Caddy, hoặc mở cổng 8080 ra ngoài. Cách kiểm tra sau triển khai: gửi `POST /api/v1/auth/login` sai 11 lần, mỗi lần kèm một `X-Forwarded-For` khác; lần thứ 11 phải bị 429.

## Bật/tắt categoryHierarchy

Cờ `features.categoryHierarchy` (cấu hình hệ thống, mục Features) quyết định số theo danh mục cha có cộng các con hay không. Phase 109, review PR #64 (P2-4).

- **Cách đổi:** lưu cấu hình hệ thống với `features.categoryHierarchy` đổi giá trị. Phiên bản mới kích hoạt ngay; sau đó hệ thống **tự xếp hàng** `CategoryHierarchyRebuildJob`. Phần *tính toán* theo cây (cộng con vào cha, tính lại kỳ ngân sách) không cần khởi động lại.
- **25 danh mục con mặc định cần khởi động lại API:** chúng chỉ được gieo lúc API khởi động (`Program.cs` gọi `CategorySeeder.SeedAsync(..., includeChildren: <cờ lúc khởi động>)`). Bật cờ khi API đang chạy thì chưa có danh mục con mặc định nào; muốn có chúng thì **khởi động lại API sau khi bật cờ**. Lỗi gieo danh mục con chỉ ghi log, không làm hỏng khởi động (P2-2).
- **Việc job làm:** tính lại mọi kỳ ngân sách đang chạy của các danh mục cha có con, cho cả ngân sách cá nhân và ngân sách nhóm, theo đúng cờ mới. Bật thì con cộng vào cha; tắt thì số trở về như trước khi bật.
- **Kiểm tra sau khi đổi:** log có dòng `Category hierarchy rebuild finished for N parent categories`. Nếu không có cha nào có con, log ghi `no parent categories, nothing to recompute` và không có gì để tính lại.
- **Trong lúc job chạy** (thường vài giây đến vài phút tuỳ số ngân sách) số theo cha có thể chưa khớp với cờ mới. Không có downtime.
- **Chạy lại an toàn:** job tính lại từ giao dịch, không cộng dồn, nên xếp hàng lại nhiều lần cho cùng kết quả. Nếu job lỗi, xếp hàng lại từ Hangfire (hoặc đổi cờ một lần nữa rồi đổi lại).
- **Job kiểm cờ trước khi chạy:** job mang giá trị cờ vừa lưu. Nếu máy chạy job còn đọc giá trị cũ (bộ nhớ đệm cấu hình), job xoá bộ nhớ đệm rồi đọc lại; vẫn lệch thì job **bỏ qua**, không tính lại và không báo lỗi, chỉ ghi log mức information `Category hierarchy rebuild skipped: expected categoryHierarchy=…, current=…`. Trường hợp thường gặp là cờ bị đổi hai lần liền nhau: job của lần đổi trước bỏ qua, job của lần đổi sau mang đúng giá trị và làm việc này. Nếu thấy dòng `skipped` mà cờ KHÔNG bị đổi thêm, cấu hình giữa các máy chưa đồng bộ: kiểm tra cấu hình đang active rồi đổi cờ lại một lần để xếp hàng job mới.
- **Xung đột khi đang có giao dịch mới:** mỗi người được tính lại và lưu riêng. Nếu kỳ ngân sách của một người vừa bị một giao dịch khác sửa, job thử lại người đó tối đa 3 lần rồi làm tiếp những người khác. Còn người nào chưa xong thì job báo lỗi ở cuối để Hangfire thử lại cả lượt; những người đã xong không bị ảnh hưởng và không nhận cảnh báo lặp.
- **Bật cờ có thể đẩy cảnh báo hàng loạt:** khi con được cộng vào cha, ngân sách cha của nhiều người có thể vượt mốc T1/T2 cùng lúc, và job gửi cảnh báo ngân sách cho từng người đó ngay trong lượt chạy. **Nên bật cờ vào giờ ít người dùng** (ví dụ đêm muộn, ngoài giờ cao điểm) và báo trước cho bộ phận hỗ trợ. Tắt cờ không gửi cảnh báo mới (số chỉ giảm).
- **Lỗi xếp hàng** chỉ được ghi log (`Could not enqueue category hierarchy rebuild`); việc lưu cấu hình vẫn thành công. Khi thấy dòng này, xếp hàng job thủ công theo cách trên.

### Điều kiện bật cờ

Đây là danh sách việc phải xong trước khi bật cờ trên môi trường thật. Chủ dự án quyết định thời điểm bật; danh sách chỉ nêu điều kiện kỹ thuật.

1. App đã phát hành màn hình cây danh mục và **ẩn ô chọn cha khi cờ tắt** (bàn giao `docs/mobile-handoff/2026-12-08-category-hierarchy.md`, mục 1). Nếu không, người dùng gặp 422 `CATEGORY_HIERARCHY_DISABLED`.
2. Migration `20261209000000_CategoryTreeLock` và `20261210000000_CategoryTreeLockWhenChecking` đã chạy ở môi trường đó (khoá cây danh mục chỉ khi đổi cha hoặc loại; nếu thiếu, sửa cha song song có thể tạo cây ba cấp).
3. Trước khi bật, chạy kiểm tra số liệu trên bản sao DB: số theo cha có thể đổi (đúng theo quy tắc R3), nên báo cho người nhận báo cáo biết.
4. Các giới hạn đã biết trong `.context/TASKS.md` Phase 109 đã được chấp nhận (báo cáo nhóm và nhật ký theo danh mục chưa cộng con; danh mục nhóm vẫn phẳng).
5. Có người trực để xem log của job rebuild trong ngày đầu, và chọn giờ bật ít người dùng (xem mục cảnh báo hàng loạt ở trên).
6. Nếu môi trường từng bật cờ trước bản sửa P1-2: chạy câu SQL dọn danh mục đã xoá mềm còn giữ cha (`.context/TASKS.md` Phase 109, lượt soát thứ hai), nếu không admin có thể bị chặn đổi cha của danh mục hệ thống.

Tắt cờ là đường lùi: làm đúng các bước trên với giá trị `false`. Dữ liệu cây (cha của từng danh mục) không bị xoá khi tắt.

## Gợi ý cách quản lý: cách tỷ lệ cứng và `occasional_shortfall`

Phase 111 (2026-12-09): năm cách tỷ lệ cứng (`category_budget` 50/30/20, `rule_70_20_10`, `rule_80_20`, `six_jars`, `goal_fund` Trả cho mình trước) không được gợi ý cho người thỉnh thoảng thiếu tiền cuối tháng (`occasional_shortfall`), như với người thường xuyên thiếu (`cash_shortfall`).

- **Không cần thao tác:** migration `20261211000000_ExcludeFixedRatioMethodsOnOccasionalShortfall` chạy cùng các migration khác khi API khởi động. Nó thêm `occasional_shortfall` vào `eligibility.excludes` của năm cách đó, giữ nguyên trọng số cùng mọi phần admin đã sửa, và tăng `version` của dòng được thêm (gợi ý mới ghi version mới).
- **Admin đang mở form sửa một trong năm cách lúc triển khai:** PATCH không kiểm `version`, nên không có lỗi xung đột. Lưu form cũ có trường `eligibility` sẽ ghi đè `excludes` mới và làm mất `occasional_shortfall`. Tải lại trang trước khi sửa.
- **Kiểm tra sau khi triển khai** (kết quả phải rỗng):
  ```sql
  SELECT code FROM finance_methods
  WHERE code IN ('category_budget','rule_70_20_10','rule_80_20','six_jars','goal_fund')
    AND NOT (COALESCE(eligibility->'excludes','[]'::jsonb) ? 'occasional_shortfall');
  ```
  Có dòng nào thì một admin đã lưu form cũ và đè mất signal. Thêm lại `occasional_shortfall` vào `excludes` của cách đó qua `PATCH /api/v1/admin/finance-methods/{id}`.
- **Người dùng đang dùng 80/20 (hay cách tỷ lệ cứng khác) giữ nguyên cách đã chọn.** Chỉ các lần gợi ý mới (làm lại khảo sát) bị ảnh hưởng.

## Phương pháp dự báo v6 và bảng mức chi theo khảo sát

**KHÔNG bật v6 và KHÔNG nhập `agent.surveySpendEstimate`.** `forecast.method` giữ `mean_dow_income_sumband_v3` (mặc định).

Lý do: Phase 113 đã backtest `mean_dow_income_sumband_survey_v6` trên tập phát triển và tập kiểm tra. Kết quả là không đạt: nhánh khảo sát làm dự báo số dư của người dùng mới (thiếu lịch sử, chưa đặt ngân sách) **kém hơn v3**, ở mọi phương án nhạy. Chi tiết và nguyên nhân ở `docs/evaluation/phase113/notes.md`. Tóm tắt nguyên nhân: khoảng trả lời rất thô, và mức khai bị trừ chi cố định, nên chi sinh hoạt ước ra thấp hơn chi thật nhiều.

`agent.surveySpendEstimate` để rỗng còn vì nó **không chỉ** dùng cho v6. Khi có giá trị, nó còn làm lệch hai chỗ sau, kể cả khi dự báo vẫn chạy v3:

- **Mục tiêu tiết kiệm:** với người thiếu lịch sử, `expectedSavingCents` của chi an toàn được tính từ khảo sát. Số này bị **thổi phồng** (thu nhập − nợ − mức khai), và nó là khả năng góp mà `/saving-goals/feasibility` và `/saving-goals/{id}/progress` dùng, nên mục tiêu được báo khả thi hơn thật.
- **Trợ lý:** khả năng góp sơ khảo của `goal_plan` và `forecast_goal` (căn cứ `survey_spend`) bị **thổi phồng**, nên một mục tiêu không với tới có thể được nói là `tight` thay vì `infeasible`.

Bảng A–E trong `docs/evaluation/forecast-backtest-generator-spec.md` §10 chỉ là tham chiếu của backtest, **không** phải giá trị để nhập. Muốn đổi bất kỳ điều nào ở trên thì cần một backtest mới (dev rồi test) cho đúng phương pháp đó.

## Nhịp vận hành

- **Mỗi ca:** bàn giao ca đang mở, ca sắp trễ hạn, sự cố đang diễn ra.
- **Mỗi ngày:** Manager xem ca tồn, ca trễ và trạng thái hệ thống. Admin đọc email gom sự cố mức thường lúc 08:00.
- **Mỗi tuần:** chấm mẫu vài ca của mỗi Staff, xem lỗi lặp lại, họp ngắn với Admin.
- **Mỗi tháng:** Admin rà quyền truy cập, hạn key, hạn mức; Manager rà nhật ký xem dữ liệu khách.

## Đơn đăng ký cần kiểm tra (`NeedsReview`)

Có sự cố `subscription_payments` nghĩa là khách đã trả tiền nhưng hệ thống chưa cấp gói. Hệ thống không có nút cấp gói hay hoàn tiền tay trong đợt này. Mã đơn nằm ở `GET /ops/subscriptions/orders?status=NeedsReview`; Admin xem được mã đơn trong chi tiết kỹ thuật của sự cố.

1. Đối chiếu đơn với trang quản lý giao dịch của SePay theo `invoiceNumber`.
2. `amount_mismatch`: số tiền hoặc tiền tệ khác đơn. Danh sách đơn không có id người dùng, nên việc với khách làm khi họ mở ticket kèm mã đơn. Hoàn tiền trên SePay nếu cần.
3. `user_missing`: tài khoản đã bị xóa hẳn trước khi tiền về, không còn cách liên hệ qua hệ thống. Hoàn tiền trên SePay.
4. `void_before_payment`: SePay báo hủy giao dịch khi đơn chưa ghi nhận tiền. Kiểm tra trên SePay xem tiền còn hay không. Đơn này không tự cấp gói.
5. Ghi kết quả vào phần giải quyết sự cố rồi đóng. Sự cố không mở lại.

## Bật gói đăng ký

Trước khi bật cờ `features.subscriptions`:

1. Xác nhận với chính sách thanh toán của Google Play rằng được dẫn khách ra web để mua.
2. Điều khoản dịch vụ trả phí, chính sách hoàn tiền, nghĩa vụ xuất hóa đơn đã được duyệt.
3. Đã kích hoạt cổng SePay, cấu hình `SEPAY_*`, `SUBSCRIPTION_WEB_*` và khai báo URL IPN kiểu `SECRET_KEY`.
4. Đã chạy một lần mua thật trên Sandbox rồi trên Production.
5. Manager đã chốt hạn mức gói miễn phí và tạo gói trả phí. Bật cờ là hạn mức có hiệu lực ngay với mọi người dùng.
6. App và web đã có màn hình, app xử lý được `SUBSCRIPTION_FEATURE_LOCKED` và `SUBSCRIPTION_LIMIT_REACHED`.
