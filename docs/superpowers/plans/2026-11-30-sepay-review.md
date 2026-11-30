# Review module SePay + thuê bao (Greptile, PR #46) — đối chiếu và phân loại

Ngày 2026-11-30. Chỉ review, **chưa sửa code**. PR chỉ-để-review: #46 (`review/sepay-base` ← `review/sepay-head`; diff = 25 file của module, đúng như trên `main`). Greptile chạy hai lượt: review bảo mật (3 nhận xét) và review code (3 nhận xét), điểm tin cậy 1/5. Mỗi nhận xét được đối chiếu với code trên `main` (`0ed0db76`). Cờ `features.subscriptions` đang **tắt**, nên mọi lỗi dưới đây chỉ có hiệu lực khi cờ bật.

Phạm vi PR: danh sách giao kèm 2 file danh sách gốc thiếu, `BillingSessionAuthenticationHandler.cs` và `BillingWebController.cs`. Phần nối module trong file dùng chung (Program.cs, `MaintenanceMiddleware.cs`, `BackendSecrets.cs`) không nằm trong diff; số dòng liên quan ghi trong mô tả PR. Head là `review/sepay-head` chứ không phải `main`: GitHub không mở được PR khi base chứa sẵn mọi commit của head.

## Nhận xét của Greptile

| # | Mức (Greptile) | Mức (sau đối chiếu) | File:dòng | Kịch bản | Kết luận | Cách sửa nhỏ nhất | Ước lượng |
|---|---|---|---|---|---|---|---|
| G1 (bảo mật, 4732486800) + G4 (review code, 4732494542) — cùng một lỗi | P1 (bảo mật) / P1 (review code); bảng tổng của Greptile ghi G1 là P2 | **P1** | `SubscriptionEntitlementService.cs:60-64`, `:86-101`; `ChatCommandHandler.cs:91`; `RequireSubscriptionFeatureAttribute.cs:193-199` | Người dùng gói miễn phí tạo một giao dịch tay với `clientRequestId` bất kỳ (POST /transactions nhận id do client đặt). Sau đó gọi `POST /transactions/chat` hoặc `/voice` với **nội dung mới** và id đó. `IsFirstReplayAsync` chỉ hỏi "giao dịch có tồn tại không" (L88), nên `ReserveAsync` trả `null` **trước** khi kiểm gói (L61 nằm trước L69-73). Filter coi `null` là "không đếm" và cho action chạy; `HandleCoreAsync` gọi AI với nội dung mới (L91) trước mọi bước chống trùng. Dấu Redis là get rồi set (L94-99, không nguyên tử), sống 24 giờ. Vì vậy: (a) gửi song song cùng một id thì mọi request đều lọt; (b) mỗi id mới (tạo giao dịch tay, miễn phí) cho thêm một lượt; (c) mỗi ngày mỗi id dùng lại được. Kết quả: chức năng `ai_chat` / `voice_input` không giới hạn, không cần gói | **Đúng.** Code cũng làm khác `docs/subscription-api.md` L99, nơi gửi lại chỉ được "miễn lượt một lần", không miễn cổng gói | (1) Ở `ReserveAsync` kiểm gói trước nhánh gửi lại; gửi lại chỉ bỏ qua bước trừ lượt. (2) Ở chat / voice / parse: nếu `clientRequestId` đã có giao dịch thì trả giao dịch đó, **không gọi AI**. Khi đó miễn lượt mới an toàn. Dấu Redis đổi sang `SET NX` | 0,5–1 ngày (kèm test cho chat, voice, parse) |
| G2 (bảo mật, 4732486987) | P2 | **P2** | `BillingWebSessionStore.cs:270-286` | Mã handoff nằm trên URL `{web}/subscribe?code=…`, có thể lọt vào lịch sử trình duyệt hoặc log web. Người có mã gửi `POST /billing/web/session` cùng lúc với nạn nhân: cả hai `GetAsync` thấy giá trị trước khi một bên `RemoveAsync`, nên cả hai được phiên 30 phút. Phiên đó xem được gói, đơn và tạo được đơn nhân danh nạn nhân, nhưng không đọc được dữ liệu tài chính | **Đúng.** Đọc và xoá là hai lệnh riêng; kết quả xoá không quyết định gì. Cần lộ mã và thắng đua trong 5 phút | Đổi thành `GETDEL` nguyên tử (thêm hàm vào `ICacheService`, hoặc xoá có điều kiện: chỉ thành công khi xoá được đúng 1 key) | 1–2 giờ |
| G3 (bảo mật, 4732487134) | P2 | **P2** | `SubscriptionSettlementService.cs:145-151` | `VoidOrderAsync` tin `transaction.id` trong body IPN và chỉ từ chối khi **cả hai** id đều có mà khác nhau. Body không có `transaction.id`, hoặc đơn đã trả không ghi được `SepayTransactionId` (SePay không trả mảng `transactions`), thì kỳ đã trả bị huỷ mà không hỏi lại SePay. Muốn giả mạo phải có IPN secret | **Đúng một phần.** Lỗ mở khi thiếu id là có thật. Phần "không hỏi lại SePay" là thiếu một lớp phòng thủ, không phải lỗ cho người ngoài: header vẫn được so thời gian hằng (L85-95) | Đơn có `SepayTransactionId` thì bắt buộc id trong IPN bằng đúng id đó (thiếu là bỏ qua). Đơn không có id thì `NeedsReview` thay vì huỷ. Tốt hơn: hỏi lại SePay trước khi huỷ, giống đường cấp | 2–3 giờ |
| G5 (review code, 4732494547) | P1 | **P2** | `SubscriptionSettlementService.cs:131-143`; `SubscriptionRepository.cs:101-104` | ORDER_PAID và TRANSACTION_VOID về gần nhau: void đọc đơn đang `Pending` (không khoá) → settle commit `Paid` + thêm kỳ → void gọi `MarkNeedsReviewAsync`, câu này loại `Paid` nên không đổi gì → webhook vẫn trả 200. Khoản đã bị huỷ vẫn giữ quyền lợi, và đối soát không xét lại đơn `Paid` | **Đúng.** Hạ xuống P2: cần void về trong vài giây settle đang chạy (settle còn chờ SePay tới 10 s); người dùng không tự gây ra được | Đưa quyết định void vào chung khoá dòng `FOR UPDATE` với settle (gom `VoidOrderAsync` thành một hàm repository khoá đơn rồi rẽ nhánh `Paid` / chưa `Paid`). Nếu đọc lại thấy `Paid` thì huỷ kỳ như đường `Paid` | 2–3 giờ |
| G6 (review code, 4732494553) | P1 | **P2, nên sửa luôn vì chỉ vài dòng** | `SubscriptionPeriods.cs:6-7`; `SubscriptionRepository.cs:135,149` | `start` là `DateTimeOffset.UtcNow` (offset 0), `AddMonths` tính theo lịch UTC. Mua gói tháng lúc 00:30 ngày 1/3 giờ VN = 17:30 ngày 28/2 UTC; hết hạn 17:30 ngày 28/3 UTC = 00:30 ngày 29/3 giờ VN, tức 28 ngày thay vì 31. Xảy ra với mọi đơn trả trong 7 giờ đầu của ngày 1 (giờ VN), khi tháng trước ngắn hơn | **Đúng.** Không ai khai thác được; khách bị thiếu ngày đã trả tiền | `EndOf`: đổi `start` sang `VietnamTime.Offset`, `AddMonths` / `AddYears`, rồi đổi lại UTC | 1 giờ |

## 9 mục kiểm

| Mục | Greptile | Đối chiếu của mình |
|---|---|---|
| 1. IPN giả / gửi lại, so secret, secret rỗng, tin body | Báo **an toàn** cho phần cấp quyền: hỏi lại SePay, so thời gian hằng, secret rỗng thì từ chối tất cả. Phần **tin body** thì báo lỗi G3 | Đồng ý. `.env.example` để trống `SEPAY_IPN_SECRET_KEY`, nên chưa cấu hình thì mọi IPN đều bị từ chối (L88) |
| 2. Trả ít hơn | Báo **an toàn**: giá, chu kỳ, bản chụp lấy từ server; so số tiền + VND | Đồng ý. **Greptile không nhắc** mã đơn có đoán được không: 6 byte ngẫu nhiên (48 bit) + chỉ mục duy nhất `uq_subscription_orders_invoice`, an toàn. DB còn chặn giá ≤ 0 (CHECK) |
| 3. Cộng hai lần | Báo **an toàn**: khoá dòng + chỉ mục duy nhất `uq_user_subscription_periods_order` | Đồng ý: IPN trùng, đối soát và hai instance đều đi qua `RecordPaymentAsync` (`FOR UPDATE` + kiểm trạng thái + advisory lock theo user). Lượt hỏi trạng thái từ app chỉ đọc, không cấp gì |
| 4. TRANSACTION_VOID | Báo lỗi G3 và G5 | **Greptile không nhắc** kỳ xếp chồng, đơn lạ, đơn đã huỷ. Mình kiểm: đơn lạ → false; đã `Voided` → false; kỳ xếp chồng thì các kỳ sau được dời lên đúng phần chưa dùng (`VoidPaymentAsync` L170-184), đúng ý |
| 5. Kiểm quyền lợi ở server | Báo lỗi G1/G4 | **Không nhắc** cache cũ hay hạ gói. Mình kiểm: không có cache, mỗi request đọc kỳ từ DB; không có thao tác hạ gói, các kỳ chỉ xếp chồng nối tiếp |
| 6. SubscriptionPeriods | Báo lỗi G6 (UTC thay vì UTC+7) | **Không nhắc** cuối tháng và năm nhuận khi xếp chồng: xem lỗi tự phát hiện TP1 |
| 7. Ops cấp / gia hạn / hoàn tiền | Báo **an toàn**: không có endpoint ops cấp, gia hạn hay hoàn tiền; sửa gói cần Manager+ và OTP, quyền đọc lại từ DB, có audit | Đồng ý. **Không nhắc** duyệt hai người khi đổi giá: xem TP2 |
| 8. BillingWebSessionStore | Báo **an toàn** độ ngẫu nhiên (256 bit, lưu SHA-256) và phạm vi phiên; báo lỗi dùng một lần (G2) | Hạn 5 phút / 30 phút, mình đã kiểm (`HandoffTtl`, `SessionTtl`) |
| 9. Log, lỗi SePay | **Không nhắc** (coi là chưa kiểm) | Mình kiểm: không log body IPN, phản hồi SePay, secret hay token (chỉ log id đơn và mã lý do). Lỗi SePay ném `SePayUnavailableException`, không bao giờ đi tới `RecordPaymentAsync` |

## Lỗi tự phát hiện (Greptile bỏ sót)

| # | Mức | File:dòng | Kịch bản | Cách sửa nhỏ nhất | Ước lượng |
|---|---|---|---|---|---|
| TP1 (tự phát hiện) | P2 | `SubscriptionPeriods.cs:6-10`; `SubscriptionRepository.cs:135` | Kỳ gia hạn bắt đầu đúng lúc kỳ trước hết; `AddMonths` kẹp về ngày cuối tháng. Mua 31/1 → hết 28/2 → gia hạn → hết 28/3 (không phải 31/3). Chuỗi gia hạn mất 3 ngày vĩnh viễn, còn khách mua mới ngày 1/3 được đủ tháng 3 | Nếu chấp nhận "1 tháng = tháng lịch, kẹp cuối tháng" thì ghi giới hạn đã biết. Nếu không thì neo ngày theo đơn đầu (giống `anchor_day` của khoản định kỳ) | Ghi giới hạn: 0; sửa: 0,5 ngày |
| TP2 (tự phát hiện) | P2 (người nội bộ) | `OpsSubscriptionService.cs:141-250` | Một OpsManager đổi giá hoặc chức năng của gói đang bán mà không cần người thứ hai duyệt. Đơn đã tạo giữ bản chụp nên đơn cũ không bị ảnh hưởng, nhưng đơn mới mua theo giá mới (vd. hạ giá gói cao xuống tối thiểu 1 đ) | Đưa đổi giá / chức năng qua `IOpsApprovalService` (luồng hai người đã có), hoặc ghi rõ đây là chính sách chấp nhận | 0,5–1 ngày (hoặc 0 nếu chấp nhận) |

## Đề xuất

- **P0:** không có. Người ngoài không cấp được quyền lợi hay gây mất tiền: đường cấp luôn hỏi lại SePay; secret rỗng thì từ chối tất cả.
- **P1, gom một PR sửa, mỗi lỗi một test đỏ trước:** G1/G4 (lách cổng gói bằng `clientRequestId`). Nên sửa trước khi bật `features.subscriptions`.
- **P2 nên sửa luôn vì nhỏ** (cho vào cùng PR, mỗi lỗi một test): G6 (UTC+7 trong `EndOf`, vài dòng), G2 (`GETDEL`), G5 (void dưới cùng khoá với settle), G3 (bắt buộc id giao dịch khớp, đơn không có id thì `NeedsReview`).
- **P2 ghi "giới hạn đã biết"** nếu không chọn sửa: TP1 (kẹp cuối tháng khi gia hạn), TP2 (đổi giá chỉ cần một người).

PR #46 và hai nhánh `review/sepay-base`, `review/sepay-head` vẫn giữ nguyên, chưa merge, chưa đóng, chưa xoá.

## Quyết định (chủ sản phẩm, 2026-11-30)

Nhánh `fix/sepay-review` từ `origin/main`. Sửa theo TDD, mỗi lỗi một commit, test đỏ trước.

**Tầng 1 (bắt buộc):**
- **G1/G4.** `ReserveAsync` kiểm gói **trước** nhánh gửi lại; gửi lại chỉ được miễn trừ lượt. Ở chat / voice / parse: nếu `clientRequestId` đã có giao dịch thì trả giao dịch đó, **không gọi AI**. Dấu Redis đổi sang `SET NX`.
- **S1.** Tra giao dịch theo `clientRequestId` luôn lọc theo user đang gọi. Id của người khác coi như chưa có, không bao giờ trả giao dịch của người khác. Báo lại ràng buộc unique của `client_request_id` đang theo user hay toàn hệ thống.
- **G6.** `EndOf` tính theo `VietnamTime.Offset` rồi đổi lại UTC.

**Tầng 2:**
- **G2.** Đổi mã handoff bằng `GETDEL` nguyên tử (thêm vào `ICacheService`, cả bản Redis lẫn in-memory).
- **G5.** Một hàm repository khoá đơn `FOR UPDATE` rồi rẽ nhánh: đơn `Paid` thì huỷ kỳ như đường `Paid`; chưa `Paid` thì như hiện tại.
- **G3.** Đơn có `SepayTransactionId` thì IPN void phải mang đúng id đó; thiếu hoặc khác thì bỏ qua và log mã lý do. Đơn không có id → `NeedsReview`, không huỷ.

**Không sửa, ghi giới hạn đã biết:** TP1 (gia hạn nối tiếp kẹp về cuối tháng; quy ước theo tháng lịch), TP2 (đổi giá / chức năng gói chỉ cần một OpsManager có OTP; đơn cũ giữ bản chụp và có audit; duyệt hai người để phase sau). Phase sau: hỏi lại SePay trước khi huỷ (void).
