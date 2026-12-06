# Kế hoạch tài chính ban đầu từ khảo sát — thiết kế

Ngày: 2026-11-23 · Nhánh nền: `dev/tuan`

## 1. Mục đích

Hiện tại khảo sát đầu vào chỉ cho ra **tên một phương pháp** (AI chọn 1 chính + ≤1 hỗ trợ từ signals). Người dùng muốn làm xong khảo sát là có **một kế hoạch tháng đầy đủ**:

> Thu nhập ~10tr · cố định (nhà, hóa đơn, nợ) X · từng danh mục được tiêu bao nhiêu · cuối tháng dư Y.

Kế hoạch đi theo phương pháp đã chọn, và khi người dùng bấm "Áp dụng" thì **hạn mức từng danh mục được tạo sẵn** (bảng `budgets`), nối luôn với cảnh báo T1/T2 đang có.

## 2. Mục tiêu / không làm / tuyệt đối tránh

**Mục tiêu**
- Khảo sát thu đủ số liệu để tính kế hoạch, không phải đoán.
- Mỗi phương pháp thực sự làm kế hoạch khác nhau (50/30/20 khác 6 hũ khác Trả cho mình trước).
- Người dùng xem bản nháp, sửa từng hạn mức, rồi mới áp dụng.

**Không làm ở bản này**
- Tự chỉnh lại kế hoạch sau 1 tháng theo chi tiêu thật (để bản sau).
- Hỏi số tiền và hạn chót của mục tiêu trong khảo sát; mục tiêu vẫn đi qua gợi ý mục tiêu hiện có (`goal_templates`).
- Màn báo cáo cuối kỳ.

**Tuyệt đối tránh**
- LLM sinh ra số tiền. Mọi con số do code tính; AI chỉ chọn phương pháp (như hiện tại).
- Tự tạo hạn mức khi người dùng chưa bấm áp dụng.
- Viết cứng danh mục, khoảng %, tỉ lệ nhóm trong code: tất cả nằm trong DB, admin sửa được.

## 3. Các hướng đã cân nhắc

| Hướng | Mô tả | Đánh đổi |
|---|---|---|
| **1. Code tính theo luật phương pháp (CHỌN)** | Mỗi phương pháp có bảng "nhóm % → danh mục"; code so chi khai báo với trần của nhóm, co lại nếu vượt, phần dư vào tiết kiệm | Số đúng, kiểm thử được, phương pháp quyết định kế hoạch. Phải cấu hình nhóm cho 13 phương pháp |
| 2. AI đề xuất số từng danh mục | Backend chỉ kiểm tổng | Linh hoạt nhưng số khó kiểm, ngược nguyên tắc "code tính tiền", va bộ kiểm chứng của agent |
| 3. Dùng lại `plan_budget` của agent | Lấy tỉ lệ khảo sát làm nguồn chia | Nhanh nhưng không biết phương pháp và khoản cố định → mọi phương pháp ra kế hoạch như nhau |

Người dùng chọn hướng 1.

## 4. Khảo sát: phần số liệu mới

Cách trả lời (đã chốt với người dùng): **thu nhập và khoản cố định nhập số**; **chi linh hoạt theo danh mục chọn khoảng theo % thu nhập**, app hiện khoảng ra số tiền.

### 4.1 Thay đổi dữ liệu
- `survey_questions.answer_type`: `choice` (mặc định, như cũ) | `amount`.
- `survey_questions.category_slug` (nullable): câu hỏi này nói về danh mục hệ thống nào. Plan dùng cột này để biết câu nào là chi của danh mục nào — không dò theo mã câu hỏi.
- `survey_questions.plan_role` (nullable): vai trò trong kế hoạch: `income` | `fixed` | `flexible` | `savings_balance`. Câu không có vai trò (10 câu cũ) chỉ phục vụ chọn phương pháp.
- `survey_options.share_min_pct`, `share_max_pct` (nullable, số nguyên): khoảng % thu nhập của đáp án, dùng cho câu `flexible`. Plan dùng **điểm giữa**; đáp án cuối có thể chỉ có `share_min_pct` → dùng `share_min_pct` (cách của builder, ghi lại trong code).
- `user_survey_answers.amount_vnd` (bigint, nullable): đáp án của câu `amount`; khi đó `option_code` rỗng. Kiểm 0 ≤ x ≤ 100 tỷ ở server.
- Validator admin: `amount` không có đáp án; `flexible` phải có `category_slug` trỏ tới danh mục hệ thống đang bật và mọi đáp án có khoảng %; `fixed` có thể không có `category_slug` (trả nợ không có danh mục chi).

### 4.2 Câu hỏi seed (admin sửa/tắt được, seeder không ghi đè)
Nhóm mới `money` đứng **sau** các câu hiện có.

| Mã | Loại | Vai trò | Danh mục | Nội dung |
|---|---|---|---|---|
| `income_amount` | amount | income | — | Mỗi tháng bạn thực nhận khoảng bao nhiêu? |
| `fixed_housing` | amount | fixed | housing | Tiền nhà / thuê trọ mỗi tháng |
| `fixed_bills` | amount | fixed | bills | Điện, nước, internet, điện thoại |
| `fixed_debt` | amount | fixed | — | Trả góp / trả nợ mỗi tháng |
| `flex_food` … | choice | flexible | food, transport, shopping, entertainment, health, education, family | Bạn thường chi cho *X* khoảng bao nhiêu? |
| `savings_balance` | amount | savings_balance | — | Hiện bạn đã có bao nhiêu tiền tiết kiệm? |

Đáp án mặc định cho câu flexible: `0%` / `<5%` / `5–10%` / `10–20%` / `20–30%` / `≥30%` (`share_*` theo đó) + "bỏ qua". Các câu nhập số đều bỏ qua được; bỏ qua `income_amount` thì **không tạo được kế hoạch** (app báo và mời nhập thu nhập).

Khi gửi khảo sát, `income_amount` ghi đè `users.monthly_income_cents`.

**Lưu trữ (người dùng chốt 2026-11-23):** các câu trả lời số tiền lưu trên server như mọi câu khảo sát khác — mở rộng ngoại lệ "khảo sát lưu server" của kiến trúc local-first. Vẫn áp quy tắc chung: không log số tiền, không gửi số tiền sang ai-service (AI chỉ nhận signals như hiện tại), `DELETE /survey` xóa cả `amount_vnd`.

Câu cũ `avg_monthly_spend` giữ nguyên (`PreliminaryCapacityService` đang dùng); plan không đọc nó.

### 4.3 Mobile (`FinMate_FE`, feature `survey`)
- Ô nhập số tiền (định dạng nghìn, bàn phím số).
- Câu flexible: chip hiện **số tiền** = thu nhập × khoảng % (ví dụ thu 10tr → "1–2tr"). Nếu thu nhập bị bỏ qua thì hiện %.
- Các câu nhóm `money` vẽ trên **một màn**, không mỗi câu một màn, để khảo sát không dài thêm nhiều bước.

## 5. Phương pháp: bảng phân bổ

Cột mới `finance_methods.allocation` (jsonb), admin sửa được:

```json
[
  {"key":"needs_pct","label":"Nhu cầu","kind":"spend","categories":["housing","bills","food","transport","health","family"]},
  {"key":"wants_pct","label":"Mong muốn","kind":"spend","categories":["shopping","entertainment","education"]},
  {"key":"goals_pct","label":"Mục tiêu","kind":"save","categories":[]}
]
```

- `key` là một tham số `percent` có trong `param_defs` của chính phương pháp → % lấy từ **giá trị hiệu lực** (mặc định của phương pháp hoặc người dùng đã sửa), không lặp số trong `allocation`.
- `key` = `null` với `kind: "spend"` nghĩa là "phần còn lại": nhóm không có trần, giữ nguyên chi khai báo.
- Danh mục không thuộc nhóm nào → coi như thuộc nhóm "phần còn lại".
- Validator: mỗi danh mục thuộc tối đa một nhóm; `key` khác null phải là tham số percent của phương pháp; nhóm `save` bắt buộc có `key` và không có danh mục; nhiều nhất một nhóm `spend` có `key = null`. Hũ "Cho đi" của 6 hũ là nhóm `save` (tiền để riêng, không chi theo danh mục).

Phương pháp không có tham số chia % (Ghi chép tối thiểu, Tiền khả dụng, Dòng tiền, Phong bì, Zero-based, Quỹ khẩn cấp, Trả nợ, Tự động hóa) dùng một nhóm spend `key:null` chứa mọi danh mục + (nếu có) một nhóm save trỏ tới tham số để dành của nó (`saving_pct`, `contribution_pct`). Seeder điền `allocation` cho cả 13 phương pháp; với DB đã có (seeder không ghi đè) thì điền qua admin API như cách đổi tên phương pháp trước đây.

Khối `jars` trên trang chủ đang tự giữ danh sách danh mục riêng. Bản này **không** đụng tới nó; gộp về `allocation` là việc sau (ghi `ponytail:` ở chỗ đọc).

## 6. Thuật toán (code, tất định)

Đầu vào: thu nhập `I`; cố định `F_c` (theo danh mục) và `F_debt`; chi khai báo `D_c = I × điểm giữa %` (làm tròn xuống nghìn); phương pháp + tham số hiệu lực.

1. Với mỗi nhóm `spend` có trần: `cap = I × pct`. Tổng nhóm = cố định của danh mục trong nhóm + chi khai báo.
   - Tổng ≤ cap: giữ nguyên chi khai báo (**không** đẩy người dùng tiêu nhiều lên cho đủ trần).
   - Tổng > cap: co **chỉ phần chi linh hoạt** theo tỉ lệ để vừa trần. Nếu riêng cố định đã vượt trần: linh hoạt về 0 và gắn cảnh báo `fixed_exceeds_group`.
2. Nhóm `spend` không trần: giữ nguyên.
3. `planned_spend` = tổng các danh mục sau bước 1–2 + `F_debt`.
4. `surplus = I − planned_spend`. Nhóm `save`: `save_target = I × pct`. Nếu `surplus < save_target` → cảnh báo `below_save_target` (kèm còn thiếu bao nhiêu).
5. `surplus < 0` (chi cố định đã vượt thu) → vẫn trả kế hoạch, cờ `deficit`; app hiện thông điệp ổn định dòng tiền thay vì mục tiêu tiết kiệm.
6. Làm tròn xuống nghìn ở từng danh mục; phần lẻ dồn vào `surplus` (tổng luôn khớp `I`).
7. **Khoản cố định lấy thêm từ "Các khoản phải trừ"** (cập nhật 04/12/2026): ngoài câu trả lời khảo sát, kế hoạch dùng các khoản phải trả hằng tháng người dùng đã khai ở màn "Các khoản phải trừ" (khoản định kỳ, trả góp, khoản vay), tính bằng đúng `SafeSpendComponents.MonthlyCosts` của chi an toàn nên hai màn khớp nhau (`SafeSpendComponents.PlanCosts`). Khoản định kỳ không phải trả góp, có danh mục hệ thống thì vào danh mục đó (khoản năm chia 12); trả góp, khoản vay, khoản không có danh mục (hoặc danh mục riêng của người dùng) vào "khác" (như trả nợ). Cùng một danh mục có cả số trong khảo sát lẫn khoản định kỳ thì lấy số **lớn hơn**, không cộng hai lần; "khác" cũng vậy.
9. **Một con số thu nhập cho cả kế hoạch và chi an toàn** (04/12/2026): kế hoạch tháng không đọc riêng `users.monthly_income_cents` nữa mà gọi cùng hàm thu nhập của chi an toàn, để hai màn không lệch (người thu nhập thất thường: kế hoạch dựa trên số thận trọng).
10. **Nhóm chi không có trần** (Dòng tiền, Phong bì, Zero-based, Tối giản...; 04/12/2026): người dùng chưa khai chi linh hoạt thì phần còn lại = thu nhập − khoản cố định − phần để dành của phương pháp − trần các nhóm có trần khác, chia cho các danh mục chưa có khoản cố định theo trọng số: chi tiêu thật của chính người dùng 3 tháng trọn gần nhất → mẫu admin `agent.budgetTemplate` (cùng `plan_budget`) → không có cơ sở thì **không gợi ý**, không bịa. Co giãn theo thu nhập; khai bất kỳ khoản linh hoạt nào thì không gợi ý.
11. **Danh mục riêng cho từng cách và dòng tiền thống nhất** (04/12/2026): cột `allocation` của 9 cách không có tỉ lệ trần được chia nhóm chỉ để gom danh mục (Bắt buộc/Linh hoạt, Thiết yếu/Mong muốn, 3 phong bì...); nhiều nhóm chi không gắn % là hợp lệ và CHUNG một phần còn lại (chuẩn hóa trọng số trên mọi danh mục của chúng). Seeder chỉ nâng bảng cũ khi còn đúng bản mặc định cũ. "Tiền khả dụng" và số tiền từng hũ ở màn quản lý cách dùng thu nhập và khoản phải trừ của chi an toàn. Áp dụng kế hoạch từ cách quản lý đổi hạn mức NGAY trong tháng (`applyNow`), và app hỏi giữ hay bỏ hạn mức cũ của danh mục không còn trong kế hoạch.
8. **Người dùng chưa khai chi linh hoạt nào** (xảy ra từ khi khảo sát rút gọn 04/12/2026 tắt các câu chi theo nhóm): kế hoạch không được trống. Với mỗi nhóm `spend` có trần: lấy phần trần còn lại sau khi trừ khoản cố định của nhóm (cố định không bao giờ bị co), chia **đều** cho các danh mục của nhóm chưa có khoản cố định, làm tròn xuống nghìn đồng, đánh dấu `is_suggested = true`. Cố định đã chiếm hết trần thì không gợi ý gì cho nhóm đó (vẫn cảnh báo `fixed_exceeds_group`). Chỉ cần khai **một** khoản chi linh hoạt thì không gợi ý gì (giữ đúng số họ khai, không thêm số họ không nói). Danh mục của nhóm chỉ gồm danh mục hệ thống đang bật. Chia đều là mặc định đơn giản, chưa có trọng số riêng từng danh mục; người dùng sửa từng khoản được.

Kết quả cho mỗi danh mục: `declared_vnd`, `limit_vnd`, `reduced_by_vnd` (không âm), `group_key`, `is_suggested`. Tổng: `income`, `fixed`, `planned_spend`, `surplus`, `save_target`, `warnings[]`.

Code nằm ở `FinMate.Application/FinanceMethods/` (cạnh `GoalPlanningService`), là hàm thuần nhận dữ liệu và trả kết quả, để test bằng số.

## 7. API

- `GET /api/v1/me/financial-plan/draft` — tính từ câu trả lời khảo sát + phương pháp chính **đang dùng** của người dùng. Không lưu. Chưa chọn phương pháp → lỗi nghiệp vụ `FINANCE_PLAN_NO_ACTIVE_METHOD`; chưa có thu nhập → `FINANCE_PLAN_NO_INCOME` (cùng kiểu `BusinessRuleException` và mã HTTP như các lỗi nghiệp vụ khác). Thu nhập lấy từ `ISafeSpendService.GetIncomeAsync` — đúng số thu nhập của chi an toàn (BR-SAFE-03): người thu nhập thất thường lấy số thấp hơn giữa số đã khai và ước tính thận trọng từ lịch sử; chưa khai số thì dùng khoản thu định kỳ (cập nhật 04/12/2026).
- Áp dụng: **dùng lại** `POST /api/v1/forecast/categories/apply` (Phase 56, `items: [{categoryId, limitCents}]`): danh mục chưa có ngân sách → tạo và áp ngay; đã có → áp từ tháng sau. Người mới chưa có ngân sách nên áp ngay. Draft trả kèm `categoryId` để app gửi thẳng. Không viết API áp dụng thứ hai. Dòng `limit = 0` app không gửi.

Mobile: màn "Kế hoạch tháng của bạn" trong feature `finance_methods`, mở ngay sau khi chọn phương pháp gợi ý: dòng tổng (thu → cố định → chi → **dư**), danh sách danh mục (khai báo → hạn mức, ghi chú nếu bị co), sửa từng dòng thì số dư tính lại ngay trên máy, nút "Áp dụng" và "Để sau". Mở lại được từ trang chủ phương pháp.

## 8. Admin web (`FinMate_Admin`)
- Câu hỏi khảo sát: chọn loại (`choice`/`amount`), vai trò, danh mục; đáp án có khoảng %.
- Phương pháp: trình sửa `allocation` (nhóm, tham số %, danh mục).

## 9. Kiểm thử
- Hàm tính kế hoạch: nhóm dưới trần / vượt trần / cố định vượt trần / thâm hụt / làm tròn tổng khớp thu nhập; một ca cho mỗi kiểu phương pháp (50/30/20, 6 hũ, có tham số để dành, không có).
- Validator `allocation` và câu hỏi mới.
- Draft: `409 no_active_method` / `no_income`; trả `categoryId` đúng danh mục hệ thống.

## 10. Để builder quyết
- Tên migration/cột cụ thể, cách đặt DTO.
- Thứ tự hiển thị danh mục trên màn kế hoạch.
- Nội dung chữ của cảnh báo (đặt trong DB/config như các văn bản khác, không viết cứng ở app).
