# Trợ lý làm thêm việc trên app — thiết kế

Ngày 03/12/2026. User duyệt làm cả 3 hướng (thêm lệnh chat, thêm nút đề xuất, kế hoạch nhiều việc bấm một lần); hướng "mở màn hình" bỏ.

## Vì sao

Trợ lý hiện ghi được giao dịch, ngân sách, khoản định kỳ, vay nợ và tạo mục tiêu, nhưng còn hở những việc người dùng hay gặp (góp tiền vào mục tiêu, sửa giao dịch cũ, chuyển tiền giữa ví), và câu trả lời phân tích chỉ gợi ý được 5 loại nút. Mục tiêu: nói một câu là app làm được việc, và sau khi phân tích thì làm theo lời khuyên chỉ bằng một lần bấm.

## Mục tiêu / không làm / không được xảy ra

- **Mục tiêu:** 4 nhóm lệnh chat mới (A), 3 nút đề xuất mới (B), nút "Áp dụng cả kế hoạch" (C).
- **Không làm:** trợ lý tự thay đổi dữ liệu không qua lệnh hay nút bấm của người dùng; tạo/xoá ví; đổi cài đặt; tư vấn đầu tư; mở màn hình (hướng 4).
- **Không được xảy ra:** sửa/xoá NHẦM mục khi tên trùng hay mơ hồ (phải hỏi lại); con số do LLM bịa (số tiền luôn từ luật đọc câu hoặc từ bằng chứng của công cụ); một gói kế hoạch làm dở dang (lỗi giữa chừng thì hoàn tác phần đã làm).

## Ràng buộc (giữ như cũ)

- Từ vựng, mẫu câu, câu hỏi lại nằm ở `ai-service/app/data/intent_cues.json` (hoặc bản DB do admin bật); con số cấu hình (vd số tháng quỹ khẩn cấp) ở system config; chữ trên nút ở `agent.texts`. Không hard-code.
- Số tiền và ngày chỉ do luật đọc câu hoặc code công cụ sinh ra, không do LLM.
- App chỉ gọi API sẵn có của chính người dùng (backend lọc theo `userId` từ JWT). Không thêm API backend nào cho phần A.
- Quy tắc bấm: lệnh đủ thông tin và **hoàn tác được** → làm ngay, hiện "Đã lưu" + "Hoàn tác" (giống ngân sách/định kỳ hiện nay). Lệnh **không hoàn tác được** (xoá, góp tiền) → hiện thẻ xác nhận trước.
- Test: chỉ phần đã sửa; chạy rộng thì hỏi. Rebuild 8080 thì hỏi. Commit khi user bảo.

## Cách làm đã chọn (và các cách đã cân nhắc)

1. **Lệnh chat mới (A): mở rộng bộ đọc câu sẵn có (`item_parser.py`) thay vì cho agent/LLM làm.** Lý do: khuôn "đọc câu → bản nháp → app gọi API → Hoàn tác" đã chạy cho ngân sách/định kỳ/vay nợ; số tiền ra từ luật nên không bịa được. Cách bỏ: thêm công cụ ghi dữ liệu cho agent — LLM chọn đối tượng sửa, rủi ro sửa nhầm và trái nguyên tắc "agent không tự đổi dữ liệu".
2. **Nút đề xuất mới (B): công cụ phân tích sinh thẻ từ bằng chứng của chính nó**, như `goal_plan` đang làm. Không cách nào khác hợp lý.
3. **Kế hoạch bấm một lần (C): backend gửi thêm "gói" = danh sách chỉ số các nút đi cùng nhau; app chạy lần lượt, lỗi thì hoàn tác phần đã chạy.** Cách bỏ: một API backend "áp dụng kế hoạch" trong một transaction DB — sạch hơn nhưng phải viết lại mọi lệnh tạo mục tiêu/hạn mức ở backend, nhân đôi logic app đang có. Gói chỉ gồm việc hoàn tác được (tạo mục tiêu, đặt hạn mức, đổi hạn), nên hoàn tác phía app là đủ.

## A. Lệnh chat mới

Thêm loại `goal` vào `item_parser` (cạnh `budget`/`recurring`/`loan`), và mở rộng tìm theo tên (`_findNamedItems` ở app) sang mục tiêu, giao dịch, ví.

| Lệnh | Ví dụ | API app gọi | Hoàn tác |
|---|---|---|---|
| A1 Góp vào mục tiêu | "góp 500k vào mục tiêu mua xe" | `POST /saving-goals/{id}/contribute` | Không có API gỡ → **thẻ xác nhận trước** |
| A2 Sửa mục tiêu theo tên | "đổi mục tiêu mua xe thành 60 triệu", "dời mục tiêu mua xe tới tháng 12/2027" | `PATCH /saving-goals/{id}` | Có (PATCH lại giá trị cũ) |
| A3 Huỷ mục tiêu theo tên | "huỷ mục tiêu mua xe" | `POST /saving-goals/{id}/cancel` | **Thẻ xác nhận trước** |
| A4 Tạm dừng / bật lại khoản định kỳ | "tạm dừng khoản Netflix" | `POST /recurring-items/{id}/pause` / `resume` | Có (gọi ngược lại) |
| A5 Chuyển tiền giữa ví của mình | "chuyển 2 triệu từ tiền mặt sang Vietcombank" | `POST /transactions/transfer` | Có (xoá giao dịch chuyển) |
| A6 Sửa giao dịch cũ | "sửa khoản phở hôm qua thành 60k", "đổi khoản grab sáng nay sang nhóm đi lại" | `PATCH /transactions/{id}` | Có (PATCH lại) |
| A7 Xoá giao dịch cũ | "xoá khoản phở hôm qua" | `DELETE /transactions/{id}` | **Thẻ xác nhận trước** |

- Tìm đối tượng: 0 kết quả → nói không thấy; đúng 1 → làm/hiện thẻ; nhiều hơn 1 → hiện danh sách để người dùng chọn. Không bao giờ đoán.
- A6/A7: API danh sách giao dịch không có tìm theo chữ, nên app lấy giao dịch trong ngày được nói tới (`fromDate`/`toDate`) rồi so mô tả/tên nơi bán. Câu không nói ngày → mặc định 7 ngày gần nhất (số ngày ở cấu hình chat).
- A5: tên ví so với tên ví của người dùng; không khớp đúng một ví ở mỗi đầu → hỏi lại.
- A1, A2, A3 tên mục tiêu so với mục tiêu đang hoạt động.

## B. Nút đề xuất mới

| Công cụ | Khi nào | Nút | Loại thẻ |
|---|---|---|---|
| `runway`, `stress_test` | Số dư đủ sống ít hơn N tháng (N = `agent.emergencyFundMonths`, mặc định 3) và chưa có mục tiêu quỹ khẩn cấp | "Tạo quỹ khẩn cấp X đồng" (X = N × chi tiêu tháng mà công cụ đã tính) | `create_goal` có thêm tên |
| `compare_spending` | Một nhóm chi tăng mạnh nhất kỳ này | "Đặt hạn mức nhóm Y = Z/tháng" (Z = mức kỳ trước) | `set_budget_limit` (đã có) |
| `get_loans` | Có khoản mình đang nợ còn dư | "Ghi trả nợ [khoản]" → mở thẻ trả nợ sẵn có để người dùng nhập số tiền và xác nhận | `repay_loan` (mới, `TargetId` = id khoản vay) |

- Thêm trường tuỳ chọn `Name` vào `SuggestedActionDto` để thẻ tạo mục tiêu có tên ("Quỹ khẩn cấp"); thiếu thì app dùng tên mặc định như hiện nay. Tên lấy từ `agent.texts`.
- Mọi số trên nút phải có bằng chứng trong lượt đó (`EvidenceIds`), như quy tắc hiện tại.
- Tên người trong khoản vay không đưa vào kết quả công cụ (quy tắc Phase 90): nút chỉ mang `TargetId`, app tự hiện tên từ dữ liệu của nó.

## C. Kế hoạch nhiều việc, bấm một lần

- Câu trả lời agent thêm `bundles: [{ title, actionIndexes }]`. App cũ không biết trường này thì bỏ qua (tương thích ngược).
- Nguồn gói:
  - `goal_plan` khi có phương án cắt giảm: một gói gồm "tạo mục tiêu theo hạn có cắt giảm" + "đặt hạn mức nhóm bị cắt". Cần thêm một nút `create_goal` đúng với hạn đó (hiện các nút tạo mục tiêu là các hạn thay thế, không khớp với phương án cắt giảm).
  - `plan_budget`: một gói "Đặt tất cả hạn mức".
- Các nút thay thế lẫn nhau (nhiều hạn khác nhau) không bao giờ nằm chung gói.
- App: nút "Áp dụng cả kế hoạch" chạy từng việc theo thứ tự; việc thứ k lỗi → hoàn tác việc 1..k-1 rồi báo lý do. Xong hết → một nút "Hoàn tác cả gói". Hoàn tác đặt hạn mức = trả về hạn mức cũ (app ghi lại trước khi đổi) hoặc xoá hạn mức nếu trước đó chưa có.
- Gói chỉ chứa việc hoàn tác được; công cụ không được cho `repay_loan` hay việc không hoàn tác được vào gói.

## Thứ tự làm

1. B (rẻ nhất, khuôn có sẵn).
2. A theo độ khó: A4 → A1–A3 → A5 → A6–A7.
3. C.

Mỗi phần chạy được và test được riêng.

## Để người làm tự quyết

Tên chính xác của loại trong `item_parser`, mẫu câu cụ thể trong `intent_cues.json`, cách hiện danh sách chọn khi trùng tên, chữ trên nút (đặt ở `agent.texts`), giao diện thẻ xác nhận (dùng lại thẻ sẵn có nếu được).

## Quyết định tôi tự đặt (user kiểm khi đọc)

- Góp tiền và xoá/huỷ luôn hỏi xác nhận trước; các lệnh khác làm ngay kèm Hoàn tác.
- Sửa/xoá giao dịch cũ không nói ngày → tìm trong 7 ngày gần nhất.
- Quỹ khẩn cấp mặc định 3 tháng chi tiêu, đổi được trong cấu hình.
- Nút trả nợ không điền sẵn số tiền.
