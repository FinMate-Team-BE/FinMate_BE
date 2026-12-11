# Tổng hợp business rule về SỐ TIỀN đã áp dụng trong FinMate

Ngày 04/12/2026. Gom từ code backend (`dev/tuan`), `docs/business-rules/*`, các kế hoạch/báo cáo Phase 81–97 và `BR_vs_Code_Report.md`. Đọc code và tài liệu, **chưa chạy lại từng quy tắc**. Mục nào ghi *(config)* là giá trị mặc định, admin đổi được trong system config, không hard-code.

Quy ước: tiền là số nguyên đồng (cột `*_cents`, 1 cent = 1 đồng). "Tháng" là tháng dương lịch giờ Việt Nam.

---

## 1. Quy tắc chung cho mọi số tiền nhập vào

| Mã | Quy tắc | Nơi áp dụng |
|---|---|---|
| M1 | **Trần 100 tỷ đồng** (`MoneyLimits.MaxAmountCents = 100_000_000_000`). Lỗi: "Số tiền tối đa là 100 tỷ đồng." Lý do: cộng dồn vài khoản cực lớn làm tràn `bigint` (pentest 28/11, #18) | Giao dịch (tạo tay/sửa/chuyển ví), ngân sách, mục tiêu tiết kiệm và góp, ví/điều chỉnh số dư, QR, khoản định kỳ, vay, dự báo, khảo sát, chi an toàn, ngân sách và mục tiêu nhóm, hóa đơn và quỹ nhóm |
| M2 | Giao dịch, góp mục tiêu, khoản định kỳ, mua thử: số tiền **> 0**. Điều chỉnh số dư ví và dòng quỹ nhóm được âm nhưng trong ±100 tỷ | Validator từng lệnh |
| M3 | Trần còn có ở **ràng buộc cơ sở dữ liệu** của bảng `transactions` (migration thêm dạng NOT VALID: dòng cũ không bị kiểm) | `TransactionConfiguration` |
| M4 | Số tiền do **AI/OCR trích ra** cũng phải `> 0` và `≤ 100 tỷ` mới được tạo nháp; ngoài khoảng thì bỏ | `AnalyzeNotification`, `RetryFailedNotification`, `ConfirmTransaction` |
| M5 | **Ngày giao dịch** hợp lệ: từ 01/01/2000 đến hết **ngày mai** giờ VN (BR-37) | Tạo, sửa, chuyển khoản, hoàn tiền, sổ vay |
| M6 | Thông báo ngân hàng có **số dư sau giao dịch** hợp lệ (0 → 100 tỷ) thì số dư ví lấy theo số của ngân hàng, không cộng trừ tiếp | `ConfirmTransaction` |
| M7 | Làm tròn: chia nguyên thì **xuống** (chi an toàn); số lẻ dự báo làm tròn `AwayFromZero`; số cần góp mục tiêu làm tròn **lên** | `SafeSpend`, `Forecasting`, `GoalFeasibilityCalculator` |

## 2. Giao dịch, số dư, trạng thái

| Mã | Quy tắc |
|---|---|
| T1 | Chỉ giao dịch `Confirmed` mới đổi số dư, ngân sách, nhóm và báo cáo. `Draft` không tính (BR-19, 20, 60) |
| T2 | `Transfer` (chuyển ví, rút/nạp ATM) **không phải chi hay thu**, không cần danh mục, không ăn ngân sách |
| T3 | Khoản `loan` (cho vay/mượn) **không ăn hạn mức ngân sách**, không vào chi/thu, không là khoản gốc của hoàn tiền, không chia sẻ nhóm được |
| T4 | Tổng thu loại: vay mượn, chuyển ví, hoàn tiền, cặp đảo. Tổng chi loại: chuyển ví, cho vay, trả gốc; **lãi trả nợ vào chi** (BR-09, 10) |
| T5 | Thu nhập còn lại = thu − chi; tỷ lệ tiết kiệm `= (thu − chi) × 100 ÷ thu`, làm tròn 1 chữ số; không có thu thì `null` (hiện N/A) (BR-11, 12) |
| T6 | Tổng vào − tổng ra = dòng tiền thuần (`netCents`); xem mọi ví thì chuyển nội bộ bù về 0 (BR-05, 06, 07) |
| T7 | Idempotent: `client_request_id` trùng thì trả 200 với bản đã tạo, không ghi lần hai |

## 3. Ngân sách (BR-45 → 51)

| Mã | Quy tắc |
|---|---|
| B1 | Có ngân sách tổng (`CategoryId = null`) và ngân sách theo danh mục; hạn mức `0 < limit ≤ 100 tỷ` |
| B1a | Nếu có ngân sách tổng thì **tổng hạn mức các danh mục ≤ ngân sách tổng** (phần chưa phân bổ là hợp lệ). Tạo/sửa hạn mức danh mục vượt, hoặc đặt/hạ ngân sách tổng xuống dưới tổng các danh mục: 422 `BUDGET_CATEGORY_EXCEEDS_TOTAL` / `BUDGET_TOTAL_BELOW_CATEGORIES`. Giữ nguyên hoặc hạ một hạn mức luôn được phép, để dữ liệu cũ đã vượt vẫn sửa giảm được. Chỉ ngân sách cá nhân theo tháng; ngân sách nhóm không tính. Code: `Budgets/BudgetTotalRule.cs` |
| B2 | Ngưỡng cảnh báo **T1 = 70%**, **T2 = 90%** *(config)*; người dùng tự chỉnh với `1 ≤ T1 < T2 ≤ 99`. Trạng thái `ok / t1 / t2 / over` (vượt 100%) |
| B3 | Mỗi mốc **chỉ báo một lần** (`AlertT1SentAt`, `AlertT2SentAt`, `AlertOverSentAt`); cờ này **không bao giờ bị reset**; hoàn tiền chỉ được xét khi số mới lớn hơn số cũ |
| B4 | Tính lại ngay khi `Confirm` (`BudgetAlertEvaluator`); kỳ ngân sách tạo theo tháng từ `limit_cents` hiện tại |
| B5 | Hoàn tiền trừ vào chi của danh mục ở **kỳ của ngày hoàn** (BR-RF-04); đảo giao dịch hoàn tác ở **kỳ của khoản gốc**; bản thân lệnh đảo không có tác động ngân sách |
| B6 | Rủi ro vượt ngân sách: `dự kiến = đã chi + (tốc độ ngày × số ngày còn lại) + khoản định kỳ sắp tới`; chỉ xét khi còn ít nhất `budgetRiskMinDaysRemaining = 3` ngày *(config)* |
| B7 | Hạn mức đề xuất làm tròn lên bội của **10.000 đ** *(config)* |

## 4. Mục tiêu tiết kiệm (BR-52 → 59)

| Mã | Quy tắc |
|---|---|
| G1 | Mục tiêu: tên, số tiền đích (`0 < target ≤ 100 tỷ`), hạn. Góp: `0 < số tiền ≤ 100 tỷ` |
| G2 | Góp mục tiêu **không tạo giao dịch**, không tính chi/thu, không đổi số dư ví (BR-57) |
| G3 | **Chặn góp vượt phần còn lại** (`SAVING_GOAL_CONTRIBUTION_EXCEEDS_REMAINING`). Lệch so với BR-59 (cho over-saving) |
| G4 | Đạt 100% thì tự `Completed` và gửi push chúc mừng. Trạng thái có `Active/Completed/Cancelled` và `Draft`, **không có `Paused`** (BR-56) |
| G5 | Số cần góp: `còn thiếu ÷ số kỳ còn lại`, **làm tròn lên**; tháng = 30 ngày, tối thiểu 1 kỳ; tính lại mỗi lần đọc |
| G6 | Khả thi khi `cần góp mỗi tháng ≤ khả năng`; `khả năng = tiết kiệm dự kiến của chi an toàn − phần các mục tiêu khác đang cần góp`. Chưa ước được chi sống thì thay bằng tổng hạn mức ngân sách |
| G7 | Không có thu nhập thì chỉ trả "mỗi tháng cần bao nhiêu", **không kết luận** khả thi |
| G8 | Tốc độ góp tính từ tối đa **6 tháng** gần nhất *(config)*; gợi ý cắt chi tiêu tùy ý mặc định **10%** *(config)* |

## 5. Chi an toàn (BR-SAFE-01 → 27)

Một phép tính duy nhất (`SafeSpendService`, BR-SAFE-02); không nơi nào tự tính lại.

**Quỹ sinh hoạt tự do của tháng:** `F = A − B − C − D − E`

| Ký hiệu | Khoản | Quy tắc |
|---|---|---|
| A | Thu nhập thực nhận | Hồ sơ → thu định kỳ → mức thận trọng. Thu không ổn định thì lấy **số nhỏ hơn** giữa khai báo và mức thận trọng (SAFE-03) |
| B | Trả nợ trong tháng | Gốc còn lại của khoản **đi vay** đến hạn trong tháng (kể cả quá hạn); khoản cho vay không cộng; khoản không có hạn không tính. Trả góp trùng sổ vay chỉ trừ **một lần** (`RepaymentMatcher`, cùng số tiền, cửa sổ sớm 3/14/60 ngày theo tuần/tháng/năm, trễ tới `overdueGraceDays = 7`) (SAFE-04) |
| C | Chi cố định | Hằng tháng: đúng số tiền; hằng tuần: `số tiền × 52 ÷ 12` (SAFE-05) |
| D | Khoản không đều | Hằng năm: `số tiền ÷ 12`; quý/một lần chưa hỗ trợ (SAFE-06, 25) |
| E | Tiết kiệm | `max(tổng cần góp mỗi tháng của mục tiêu; A × tỷ lệ để dành của phương pháp; số đã góp trong tháng)`, không cộng hai nguồn đầu (SAFE-07) |

| Mã | Quy tắc |
|---|---|
| S-01 | Mức khảo sát (số người dùng thường chi) **không bao giờ** làm mức được chi (SAFE-01) |
| S-02 | `F < 0`: không hiện mức chi an toàn, báo thiếu `−F` và khoản lớn nhất (SAFE-08) |
| S-03 | Mỗi nhóm B, C, D, E có `unknown` / `none` / `declared`. `unknown` **không được coi là 0**; còn nhóm `unknown` hoặc không có A thì **không đưa số "an toàn"**, chỉ liệt kê nhóm còn thiếu (SAFE-09, 10, 24) |
| S-04 | Ngân sách tổng: `G = min(F; ngân sách tổng − B − C − D)`; G < 0 báo ngân sách không đủ cho khoản bắt buộc (SAFE-22) |
| S-05 | `S` = chi ròng trước hôm nay, **trừ** lần trả khoản định kỳ, trả/cho vay, chuyển nội bộ, góp mục tiêu; hoàn tiền trừ lại. Lần trả nhận ra theo 3 luật: đã liên kết, cùng người nhận, hoặc cùng chiều + danh mục + đúng số tiền + trong cửa sổ trả (SAFE-11, 26) |
| S-06 | **Mức của ngày = min(F ÷ N; (F − S) ÷ R)**, N = số ngày của tháng, R = số ngày còn lại kể cả hôm nay; âm thì hiện 0 kèm số vượt; tính từ đầu ngày (SAFE-12) |
| S-07 | `Còn lại của tháng = F − S` khi `F − S ≥ 0`; không gọi là "an toàn" (SAFE-27) |
| S-08 | **Trần theo tiền thật:** `(Số dư − Phải trả trước kỳ thu kế − Tiết kiệm chưa cất − Dự phòng) ÷ Số ngày tới kỳ thu kế`. Dự phòng = số người dùng đặt, không thì **5% thu nhập** *(config)* (SAFE-14) |
| S-09 | **Chi an toàn hôm nay = min(mức của ngày; max(0; Trần))**; kết quả bước 2 âm thì giữ âm (SAFE-15) |
| S-10 | Chi dự kiến `L`: đủ dữ liệu thì học từ lịch sử; chưa đủ thì `L = khảo sát − (C + D)` và ghi "tham khảo". Dự kiến để dành = `E + (F − L)` (SAFE-16, 17, 18) |
| S-11 | "Đủ chi tiêu thật" khi có giao dịch ở **≥ 30 ngày khác nhau** trong cửa sổ **90 ngày** *(config)* **và** độ phủ dữ liệu không `poor` (SAFE-23) |
| S-12 | Chữ "an toàn" chỉ dùng khi S-03 đã thỏa; phải xem được cách tính; số dư còn lại không được gọi là "có thể chi" khi chưa đủ điều kiện (SAFE-19, 20, 21) |

## 6. Hoàn tiền và đảo giao dịch (BR-RF)

| Mã | Quy tắc |
|---|---|
| R1 | Chỉ khoản **chi đã xác nhận**, chưa bị đảo, không phải cho vay/mượn mới nhận hoàn/đảo (RF-01) |
| R2 | **Tổng hoàn ≤ số tiền khoản gốc** (`REFUND_EXCEEDS_ORIGINAL`); hai khoản hoàn đồng thời được chặn bằng khóa dòng khoản gốc (RF-02) |
| R3 | **Đảo giao dịch** phải bằng **đúng** số tiền gốc và khoản gốc chưa được hoàn phần nào (`REVERSAL_AMOUNT_MISMATCH`); hoàn một phần thì chọn hoàn tiền |
| R4 | Khoản hoàn chỉ là **tiền vào**, không trỏ vào chính nó; hoàn không có khoản gốc phải mang danh mục chi (không phải thu nhập/cho vay) (RF-09) |
| R5 | Khoản hoàn đã liên kết: khóa danh mục, đổi số tiền thì kiểm lại R2; hoàn trừ vào chi gốc, **không tính là thu nhập** |
| R6 | Phần còn hoàn được `= max(0, gốc − đã hoàn)`; khoản đã đảo thì 0 |

## 7. Chuyển ví nội bộ và phí (BR-TRF)

| Mã | Quy tắc |
|---|---|
| F1 | Hai thông báo ra/vào ghép thành một chuyển ví khi tiền vào đến sau tiền ra **≤ 30 phút**, cho lệch đồng hồ **2 phút** *(config)* |
| F2 | **Phí** = chênh lệch ra − vào, phải thỏa **cả hai**: `≤ 20.000 đ` và `≤ 2%` số tiền chuyển *(config)*. Phí tạo thành khoản chi riêng (danh mục `other`); tổng tài sản giảm đúng bằng phí (BR-TRF-07, 08) |
| F3 | Chuyển ví **không vào thói quen chi linh hoạt**, không thành thu nhập định kỳ (BR-TRF-11) |
| F4 | Bỏ gợi ý "không phải chuyển ví" chỉ tắt gợi ý, không đổi số liệu; chuyển có chia sẻ nhóm thì không đổi được (`TRANSFER_SHARED_NOT_ALLOWED`) |

## 8. Trùng lặp giao dịch (BR-DUP)

| Mã | Quy tắc |
|---|---|
| D1 | Cùng người dùng, **cùng chiều, cùng số tiền**, chưa xóa/gộp, không phải `Transfer`, không có quan hệ hoàn: là ứng viên trùng (DUP-03, 12) |
| D2 | Cửa sổ trùng: **10 phút** cho khoản cùng ví/cùng nơi nhận; **5 phút** cho dedup nghiệp vụ *(config)*; cửa sổ riêng theo cặp nguồn |
| D3 | Có `balance_after` ở cả hai bản cùng provider: **số dư bằng → cùng sự kiện, khác → loại**; thiếu số dư thì theo DUP-03 (DUP-05) |
| D4 | Tối đa **3** ứng viên, xếp hạng; hệ thống **không âm thầm bỏ**, mà hỏi người dùng (DUP-02, 04, 06) |
| D5 | Khoản nghi trùng vẫn nằm trong số dư cho tới khi người dùng quyết; gộp thì giữ một bản và tính lại số dư, ngân sách (DUP-09, 12) |

## 9. Khoản định kỳ, trả góp, dự báo dòng tiền

| Mã | Quy tắc |
|---|---|
| P1 | Số tiền khoản định kỳ `1 ≤ số tiền ≤ 100 tỷ`; các lần cùng khoản lệch nhau tối đa **10%** *(config)* |
| P2 | Chu kỳ nhận diện: tháng 25–35 ngày, tuần 6–8 ngày. Thấy **2** lần lặp thì đề xuất, **3** lần thì tự ghi nhận (vẫn sửa/hủy được) |
| P3 | Dự báo xa tối đa **90 ngày**; học thói quen chi trong **90 ngày**; dưới **30 ngày** có giao dịch thì độ tin cậy thấp |
| P4 | Dự phòng mặc định 5% thu nhập; người dùng tự đặt `ReserveCents` và `LowBalanceThresholdCents` trong `0 … 100 tỷ` |
| P5 | Dự báo theo danh mục dùng **3** tháng trọn vẹn gần nhất, cần ≥ **2** tháng mới đủ tin cậy; "thay đổi nhiều" khi lệch ≥ **20%** so với tháng trước |
| P6 | **Bất thường:** chi ≥ **300%** trung vị của danh mục (≥ **500%** thì gửi thông báo mức cao); cần ≥ 5 mẫu theo danh mục, ≥ 3 theo người nhận; khoản **dưới 200.000 đ** không bao giờ bị coi là bất thường; đã xác nhận "bình thường" thì khoản tới **125%** không báo lại. Không chặn giao dịch (BR-66) |
| P7 | Đánh giá mua (`PurchaseCheck`): số tiền `0 < x ≤ 100 tỷ`; khi độ phủ dữ liệu `poor` chỉ hạ độ tin cậy xuống thấp và thêm câu cảnh báo, **không đổi số** (BR-LH-08) |
| P8 | Độ phủ dữ liệu: `good ≥ 85%`, `partial ≥ 60%`, dưới đó là `poor` *(config)* |

## 10. Sổ vay / cho vay (BR-DEBT, BR-23)

| Mã | Quy tắc |
|---|---|
| L1 | `remaining = gốc (Σ giải ngân) − đã trả (Σ trả)`. Trạng thái `open` / `settled` (trả hết gốc) / `written_off` |
| L2 | Giao dịch gắn vào khoản vay đổi danh mục sang **"Cho vay / Mượn"**, không phải chi/thu; số tiền khi tạo từ giao dịch có sẵn phải **bằng đúng** số tiền giao dịch (`LOAN_AMOUNT_MISMATCH`) |
| L3 | Sửa gốc: gốc mới **không nhỏ hơn đã trả** (`LOAN_PRINCIPAL_BELOW_PAID`); trả vượt gốc → `DEBT_OVERPAID` |
| L4 | **Trả kèm lãi:** phần trả vượt gốc còn lại được nhận nếu phần vượt `≤ lãi tạm tính + 10.000 đ` *(config)*; phần vượt thành giao dịch riêng (đi vay: chi "Lãi vay"; cho vay: thu "Tiền lãi") |
| L5 | Lãi tạm tính là lãi đơn theo ngày trên gốc còn lại, **chỉ để tham khảo**; dự báo, gợi ý, nhắc hạn, Agent dùng gốc còn lại, không cộng lãi |
| L6 | Xóa nợ (`write-off`) không tạo giao dịch, không đổi số dư |
| L7 | Dự báo/chi an toàn chỉ trừ khoản **đi vay** đến hạn và quá hạn; khoản cho vay không cộng vào thu |
| L8 | Push nhắc hạn **không có tên người, không có số tiền** (đi qua FCM, hiện trên màn khóa): nhắc trước **3** ngày, quá hạn nhắc lại mỗi **7** ngày, tối đa **3** lần. Agent `get_debts` không trả tên người |
| L9 | Gợi ý gắn giao dịch vào khoản vay trong **72 giờ** từ lúc tạo, tối đa 3 gợi ý |

## 11. Quỹ và ngân sách nhóm (BR-FUND)

| Mã | Quy tắc |
|---|---|
| Q1 | Hạn mức/mục tiêu nhóm `0 < x ≤ 100 tỷ`; tiền góp mục tiêu nhóm `> 0` |
| Q2 | Số dư quỹ = **Σ các dòng** (bất biến, có test đồng thời); tối đa **3** quỹ mỗi nhóm |
| Q3 | Quỹ chỉ lưu trữ khi số dư bằng **0**; nhóm chỉ xóa khi mọi quỹ đã lưu trữ và quyết toán (`GROUP_FUND_NOT_SETTLED`) |
| Q4 | Dòng quỹ **không là chi/thu cá nhân** ở bất cứ đâu (BR-FUND-08); chi từ quỹ được đếm vào ngân sách nhóm; không ai sửa số tiền dòng của người khác |
| Q5 | Quỹ âm thì gửi push cảnh báo (BR-FUND-16) |

## 12. QR chuyển khoản, khảo sát, gói đăng ký

| Mã | Quy tắc |
|---|---|
| Y1 | QR chuyển: số tiền `≤ MaxAmount` *(config, mặc định 100 tỷ; chỉnh được 1.000 → 1.000 tỷ)* và `≤ 100 tỷ` |
| Y2 | Khảo sát đầu vào: câu trả lời số tiền `0 ≤ x ≤ 100 tỷ`; câu có tùy chọn thì không kèm số tiền |
| Y3 | Giá và biên giá thị trường (vàng, xăng): có khoảng giá hợp lệ `Min/Max` và `MaxChangePercent` *(config)*; giá ngoài khoảng hoặc nhảy quá ngưỡng thì bị loại. Vàng: `10.000 – 60.000 đ` cho nhóm rẻ và `50 – 500 triệu` cho vàng miếng, chỉ vàng miếng SJC |

## 13. Giá trị mặc định hay dùng (tra nhanh)

| Hạng mục | Giá trị |
|---|---|
| Trần mọi số tiền | 100.000.000.000 đ |
| Ngưỡng ngân sách T1 / T2 | 70% / 90% |
| Dự phòng mặc định | 5% thu nhập |
| Phí chuyển ví tối đa | 20.000 đ **và** 2% |
| Cửa sổ ghép chuyển ví | 30 phút (+2 phút lệch giờ) |
| Cửa sổ nghi trùng | 5 phút (nghiệp vụ) / 10 phút (cùng ví) |
| Bất thường | ≥ 300% trung vị; cao ≥ 500%; bỏ qua < 200.000 đ |
| Dung sai lãi khi trả nợ | 10.000 đ |
| Dung sai số tiền khoản định kỳ | 10% |
| Đủ dữ liệu | ≥ 30 ngày có giao dịch / 90 ngày |
| Hạn mức đề xuất | làm tròn lên 10.000 đ |

---

## 14. Chỗ code đang lệch so với BR gốc (không phải rule "đã áp dụng đúng")

- **BR-56/59:** không có `Paused`; góp mục tiêu vượt phần còn lại bị chặn (G3, G4).
- **BR-58:** góp mục tiêu không phải Internal Transfer, không có Adjustment Log.
- **BR-63:** chưa có thông báo "dưới 14 ngày chỉ tham khảo"; code dùng ngưỡng 7 ngày cho run-rate.
- **BR-65:** job cảnh báo dự báo chạy 08:00, không phải 22:00.
- **BR-45:** chưa ràng buộc tổng ngân sách ≤ thu nhập.
- **BR-17:** ngưỡng auto-commit cố định 0,85 (`OneTapThreshold`), người dùng không chỉnh.
- **BR-34/35/36:** phí, lãi, cashback chưa là loại sự kiện riêng; phí chỉ có khi chuyển ví (F2).
- **Lỗi để sau (01/12):** dự báo v3 trừ tiền nhà hai lần khi khoản định kỳ thiếu `counterparty_key`.

## 15. Nguồn

- Code: `FinMate.Application/Common/MoneyLimits.cs`, `Admin/SystemConfig/SystemConfigDocument.cs`, `Transactions/Refunds/RefundPolicy.cs`, `Transactions/TransactionDateRule.cs`, `SavingGoals/GoalFeasibilityCalculator.cs`, `Budgets/*`, `SafeSpend/*`, `Forecasting/*`.
- Tài liệu: `docs/business-rules/chi-an-toan.md`, `danh-gia-br-dong-tien.md`, `docs/loans-api.md`, `docs/forecast-cashflow-api.md`, `docs/superpowers/plans/2026-11-1*`, `BR_vs_Code_Report.md`.
