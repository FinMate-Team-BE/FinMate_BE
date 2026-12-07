# Tên đối tác trong thông báo ngân hàng — thiết kế

Ngày 05/12/2026. User duyệt: làm cả hai lớp (luật có bằng chứng, rồi AI làm lớp phụ).

## Vấn đề

Thông báo biến động số dư chỉ có phần **nội dung (ND)** do người chuyển tự gõ. Bộ đọc ai-service coi cả ND là "tên cửa hàng / đối tác" (`merchant_name`), nên giao dịch ghi chú "tra no" ra đối tác "tra no".

- VietinBank (`com.vietinbank.ipay`): thông báo gốc `ND:CT DEN:504T26C060RWGXW5 tra no` không có tên người chuyển (tên chỉ nằm trong màn chi tiết của app ngân hàng). Mẫu `vietinbank_v3` bắt cả ND vào group `merchant`.
- Ngân hàng chỉ có ND (MB, BIDV, TPBank, Agribank, VNPay, VCB mẫu ghi chú tự do): `Extractor._merchant_from_description` lấy ND làm đối tác.
- Đo 05/12 trên 9 mẫu đúng định dạng thật với ghi chú "tra no": 7/9 sai. Dữ liệu thật có đối tác "tra no", "Mua nuoc", "0982815244_Mua com", "Le Minh Tuan chuyen khoan nhanh qua Zalo".
- Hậu quả: bản nháp và thông báo ghi "từ tra no"; `merchant_category_overrides` học danh mục theo ghi chú; `RecurringDetector` dùng tên làm khóa khoản định kỳ.

## Mục tiêu / không làm

- Tên đối tác chỉ được đặt khi có **bằng chứng**; không có thì `merchant_name = null`, ghi chú nằm ở `description`.
- **Không** lưu chữ "Chưa phân loại" vào cột đối tác (hệ thống sẽ học và gom nhầm); app chỉ **hiển thị** "Chưa rõ" khi trống.
- Không đoán tên theo hình dạng (CHỮ HOA) vì ghi chú cũng có dạng đó ("CONG TY ABC TRA LUONG THANG 8").
- Không đụng dữ liệu cũ trong DB (dọn riêng, hỏi user).

## Lớp 1 — luật (ai-service, không gọi mạng)

Bằng chứng của một tên đối tác, theo thứ tự tin cậy:
1. **Trường có cấu trúc** của mẫu ngân hàng: group `merchant` của MB QR, VCB (`CT tu … TÊN`), MoMo, ZaloPay. Tin nguyên văn.
2. **Tiền tố thanh toán / QR** trong ND (`TT QR`, `THANH TOAN`, `QR -`): phần sau là tên đơn vị.
3. **Ghi chú mặc định "TÊN chuyen tien / chuyen khoan"**: phần trước cụm là tên người chuyển.

Còn lại: không có tên. Từ chối cả ứng viên có số, quá 6 chữ, hoặc chứa cụm trả nợ / hoàn tiền (`debt_repayment_markers`, `refund_markers`), vì đó là ghi chú.

- `notification_vocab.counterparty_from_note(note)` mới, đọc hai nhóm từ vựng **mới** `counterparty_prefixes` (thanh toán / QR; không có `chuyen tien`/`chuyen khoan` vì đứng đầu ghi chú không chứng minh gì) và `counterparty_suffixes` (`chuyen tien`, `chuyen khoan`). Dùng nhóm mới vì DB đang có bản `notification_vocab` do admin kích hoạt, chỉ tự bổ sung nhóm còn thiếu chứ không đổi nội dung nhóm cũ. Mọi cụm nằm ở `notification_vocab.json` (admin sửa được). `is_plausible_name` dùng chung cho luật và kiểm đầu ra AI.
- Lưu ý khi deploy: mẫu `vietinbank_v3` đã seed trong DB vẫn còn; `vietinbank_v4` mang priority 4 (< 5) nên được thử trước. File seed không còn v3.
- `Extractor._from_pattern`: `merchant = group merchant (cấu trúc)` hoặc `counterparty_from_note(description)`; hết fallback "lấy cả ND".
- Mẫu mới `vietinbank_v4` (priority 4, trước v3): group `description` thay cho `merchant`, tách mã tham chiếu (`CT DI/DEN:<mã>` hoặc mã dài chữ+số đứng đầu) vào `provider_reference`. `description` = ghi chú sạch ("tra no").
- Độ tin cậy mẫu giữ nguyên (mọi mức ≥ 0,9 ≥ ngưỡng một chạm), nên giao dịch thiếu đối tác vẫn một chạm được.

## Lớp 2 — AI làm lớp phụ (ai-service)

Chỉ chạy khi: người dùng đã đồng ý AI (`allow_ai`), có `AiDeps`, luật chưa ra tên, ghi chú có cụm **≥ 2 chữ viết hoa đầu** liên tiếp (ghi chú toàn chữ thường như "tra no" không đáng gọi). Gửi **một cụm duy nhất** là ghi chú đã qua `anonymize_body` và bỏ chuỗi số ≥ 4 chữ số; không bao giờ gửi cả thông báo, số tiền, số dư, số tài khoản. Hỏi: có tên người hoặc đơn vị trong cụm này không, chép NGUYÊN VĂN hoặc trả null.

Kiểm đầu ra: tên phải **có nguyên văn trong cụm đã gửi** (so không dấu, không phân biệt hoa thường), 2–60 ký tự, ≤ 6 chữ, không có số, không chứa cụm trả nợ / hoàn tiền; sai thì bỏ (null). Lỗi / quá hạn: giữ kết quả luật. Chạy TRƯỚC bước phân loại để từ điển cửa hàng thấy tên. `extra_fields.counterparty_source` = `pattern` | `rule` | `ai` để theo dõi. Bật/tắt và số chữ hoa tối thiểu ở cấu hình (`settings`), không viết cứng.

Giới hạn đã biết: AI không thể bịa tên người chuyển khi thông báo không có (ca VietinBank "tra no" vẫn ra trống). Tên trong ghi chú không che được; nên chỉ chạy khi người dùng đã đồng ý AI.

## App (FinMate_FE)

Ô "Cửa hàng / đối tác" ở màn sửa giao dịch chờ duyệt có `hintText: 'Chưa rõ'` khi trống. Backend không đổi (đã xử lý đối tác null: `TransactionReviewPush`, `LoanSuggestionRanker` đọc cả `description`).

## Cách đã cân nhắc

- Chỉ sửa mẫu VietinBank: 6 ngân hàng còn lại vẫn lỗi.
- Đoán theo hình dạng: sai với ghi chú viết hoa.
- Chỉ AI: tốn phí, gửi dữ liệu ra ngoài cho mọi thông báo, không ổn định. AI chỉ làm lớp phụ sau luật.

## Quyết định tôi tự đặt (user kiểm)

- Bỏ `chuyen tien` / `chuyen khoan` khỏi tiền tố: câu "chuyen khoan tra no" không còn cho đối tác "tra no".
- Ngưỡng ≥ 2 chữ viết hoa đầu để gọi AI (tiết kiệm gọi vô ích).
- Dọn các giao dịch cũ có đối tác là ghi chú: chưa làm, chờ user.
