# API dự báo dòng tiền — `/api/v1/forecast/cashflow`

> Tạo ở Phase 97 (2026-11-27). Trước đó hợp đồng chỉ nằm ở `docs/REQUIREMENTS.md` FR-FCST-01…03. Tài liệu này mô tả trường trả về và cách tính ba đường.
> Thay đổi Phase 97 chỉ **thêm** trường; không trường nào bị đổi tên hay bỏ.

## Endpoint

| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| `GET` | `/api/v1/forecast/cashflow?accountId=&to=` | `accountId` bỏ trống = mọi ví được tính; `to` mặc định cuối tháng (còn < 7 ngày thì cuối tháng sau), tối đa `forecast.maxHorizonDays` |
| `POST` | `/api/v1/forecast/cashflow/scenario` | Như trên, thêm 1–`forecast.maxScenarioItems` khoản giả định; không lưu gì |

> **Business rule:** cách tính "chi an toàn" và dự báo tiết kiệm được quy định ở [business-rules/chi-an-toan.md](business-rules/chi-an-toan.md) (BR-SAFE, đã áp dụng vào code, chưa triển khai).

## Trường trả về (`CashflowForecastDto`)

| Trường | Kiểu | Nghĩa |
|---|---|---|
| `from`, `to` | ngày | Kỳ dự báo; `from` là hôm nay (giờ VN) |
| `startBalanceCents` | int64 | Tổng số dư các ví trong phạm vi lúc gọi |
| `endBalanceCents`, `endLowBalanceCents`, `endHighBalanceCents` | int64 | Số dư cuối kỳ trên ba đường |
| `lowestDay`, `lowestBalanceCents` | ngày, int64 | Ngày có số dư dự kiến thấp nhất |
| `confidence` | `low` / `normal` | `low` khi chi linh hoạt chưa đủ `forecast.minHistoryDays` ngày lịch sử |
| `basis` | `history` / `budget` / `survey` / `average` / `none` | Cơ sở của chi linh hoạt. `survey` = mức chi người dùng chọn trong khảo sát ban đầu, chỉ để tham khảo |
| `incomeBasis` | `history` / `average` / `none` / null | **Phase 97.** Cơ sở của thu không định kỳ; null nếu không chiếu |
| `method` | `mean_dow_income_sumband_v3` / `mean_dow_income_sumband_survey_v6` | Phương pháp đã dùng để tính (`forecast.method` lúc tính). Ảnh chụp đo độ chính xác lấy nhãn từ đây |
| `days[]` | | Từng ngày, xem dưới |
| `mainCauses[]` | | Tối đa 3 khoản **ra** lớn nhất (định kỳ, khoản vay, chi hằng ngày); không gồm khoản thu |
| `dataCoverage`, `undatedLoans`, `unlinkedLoanTransactions` | | Như trước (Phase 84, 90) |

`days[]` (`CashflowDayDto`):

| Trường | Nghĩa |
|---|---|
| `date` | Ngày |
| `expectedBalanceCents`, `lowBalanceCents`, `highBalanceCents` | Số dư cuối ngày trên đường dự kiến / thận trọng / lạc quan |
| `flexibleSpendCents` | Chi linh hoạt dự kiến của ngày (đường dự kiến), đã trừ phần chi hôm nay |
| `irregularIncomeCents` | **Phase 97.** Thu không định kỳ dự kiến của ngày (đường dự kiến), đã trừ phần nhận hôm nay; 0 nếu không có |
| `events[]` | Khoản định kỳ, khoản vay, kịch bản rơi vào ngày đó (`kind`, `label`, `amountCents` có dấu, `optimisticOnly`) |

## Cách tính (phương pháp theo cấu hình `forecast.method`)

> **Chọn phương pháp (2026-12-01):** `forecast.method` nhận `mean_dow_income_sumband_v3` (**mặc định**, đã backtest ở Phase 97) hoặc `mean_dow_income_sumband_survey_v6` (chưa backtest). Dưới v3, dự báo số dư **không** dùng mức chi từ khảo sát và chỉ nhận lần trả khoản định kỳ theo người nhận (không có luật liên kết / danh mục của BR-SAFE-26). Chi an toàn (`/me/spendable`, `/forecast/spendable`) luôn dùng BR-SAFE-26, không phụ thuộc cờ này. Bản chụp đo độ chính xác ghi đúng phương pháp đang chọn; báo cáo `/ops/forecast-accuracy` mặc định đo phương pháp đang chọn. Đổi qua `/api/v1/ops/forecast-config` (Staff soạn, OpsManager duyệt).
>
> Các ghi chú v4–v6 dưới đây mô tả phần v6 thêm vào so với v3.

> `v6` khác `v5` ở cách nhận lần trả khoản định kỳ (BR-SAFE-26 trong [chi-an-toan.md](business-rules/chi-an-toan.md)): giao dịch đã có liên kết trả cũng được loại khỏi thói quen; khoản **không ghi người nhận** nhận tối đa một giao dịch mỗi kỳ nếu cùng chiều, cùng danh mục, đúng số tiền và nằm trong cửa sổ trả (lần đến hạn đó cũng được coi là đã trả).

> `v4` giống `mean_dow_income_sumband_v3` (Phase 97 tầng 2), chỉ khác khi thiếu lịch sử: thêm mức chi khảo sát (`agent.surveySpendEstimate`, admin cấu hình) đứng sau ngân sách và trước trung bình ít dữ liệu.
>
> `v5` khác `v4` đúng một chỗ: chi hằng ngày lấy từ khảo sát đã trừ chi cố định và khoản năm quy theo tháng (BR-SAFE-16), vì khoản định kỳ đã nằm riêng trên đường dự báo. Không còn lại gì thì không dùng khảo sát.

**Khi chưa đủ chi tiêu thật** (`basis` khác `history`):

- `POST /forecast/purchase-check` không trả `maxAffordableCents`; kết luận không bao giờ là `fits_plan`, nhưng nguy cơ thiếu tiền vẫn được báo. Cảnh báo `low_confidence` nói rõ căn cứ. Công cụ agent `simulate_purchase` gửi thêm bằng chứng `prelim_note` (app hiện thành ghi chú cố định) khi căn cứ là `survey` hoặc `none`.
- `GET /me/spendable` trả `safeTodayCents`, `safeTodayBasis` (`plan` / `incomplete` / `shortfall` / `no_income`) và `safeSpend`: toàn bộ cách tính theo BR-SAFE (thu nhập, bốn khoản trừ, tiền tự do, chi sinh hoạt đã ghi, trần số dư, mức đang chặn, `monthRemainingCents` = phần còn lại của tháng tính từ đầu ngày (BR-SAFE-27), mức ngày không vượt phần chia đều cả tháng (BR-SAFE-12), nhóm còn thiếu, tiết kiệm dự kiến, cảnh báo). Chỉ `plan` mới có số; khảo sát không bao giờ tham gia số này. Khai các nhóm chi bằng `GET/PUT /api/v1/me/cost-declarations` (`{ confirmed: ["debt","fixed","irregular","saving"], savingAmountCents }`, thay toàn bộ).
- `GET /forecast/spendable` (và `/scenario`): `spendableCents` giữ công thức cũ (số dư + thu dự kiến − khoản phải trả − mục tiêu − dự phòng), **không** trừ chi hằng ngày. `perDayCents` không vượt `safeTodayCents` ở trên (âm tính là 0), và là 0 khi không có số; `perDayBasis` mang cùng giá trị với `safeTodayBasis`, `enoughHistory` cho biết đủ chi tiêu thật chưa. App chỉ gọi số tổng là "Có thể chi" khi `perDayBasis = plan` và `enoughHistory`. Khoản chi giả định trong kịch bản làm đổi số tổng nhưng không đổi mức chi an toàn.

- **Chi linh hoạt:** trung bình theo thứ trong tuần của 90 ngày gần nhất (ngày không chi = 0), không gồm lần trả của khoản định kỳ, chuyển khoản, vay/mượn, khoản hoàn, khoản bị loại khỏi dự báo. Thiếu lịch sử thì lần lượt: ngân sách tháng, mức chi khảo sát, trung bình đang có, 0.
- **Thu không định kỳ:** trung bình theo thứ của các khoản thu cùng loại lọc, không phải lần trả của khoản thu định kỳ (FR-FCST-13a). Thiếu lịch sử: mức phẳng.
- **Lần trả của khoản định kỳ** (loại khỏi cả hai thói quen trên): giao dịch khớp khoản trong dung sai số tiền, **hoặc** giao dịch cùng người trả/nhận, cùng chiều, nằm trong cửa sổ ngày quanh một kỳ đến hạn (tháng: hạn − 14 tới hạn + ân hạn), mỗi kỳ đúng một giao dịch, bất kể số tiền. Nhờ vậy lương hay hóa đơn đổi giá không bị đếm hai lần; thưởng, dự án lẻ hay mua thêm của cùng người ngoài cửa sổ (hoặc cùng cửa sổ khi kỳ đó đã có lần trả) vẫn là linh hoạt.
- **Đường dự kiến** = số dư + sự kiện + thu không định kỳ − chi linh hoạt (chi nhân hệ số ngày lễ nếu có).
- **Đường thận trọng / lạc quan** (`lowBalanceCents` / `highBalanceCents`): khoảng P25–P75 của số dư cuối ngày, tính từ phân phối của **tổng** dòng tiền linh hoạt ròng (thu không định kỳ − chi linh hoạt) từ hôm nay tới ngày đó: dự kiến ∓ 0,6745 × σ_L, với σ_L² = σ²·L + σ²·L²/n (σ² là phương sai của phần dư theo ngày quanh trung bình theo thứ, n là số ngày lịch sử, L là số ngày tính từ hôm nay). Khoản cho vay đến hạn chỉ cộng vào đường lạc quan. Nghĩa là khoảng một nửa số trường hợp số dư thật rơi trong dải (backtest tập phát triển: 45–48%).
- **Thiếu lịch sử** (dưới `forecast.minHistoryDays` ngày có giao dịch): giữ cách của tầng 1, tức chi theo P75/P25 từng ngày (với nhánh ngân sách / trung bình thì không có độ rộng) và thu thận trọng = 0, lạc quan = mức phẳng.
- Khoản thu định kỳ đã quá hạn mà chưa thấy tiền không được chiếu.

So với tầng 1 (`mean_dow_income_v2`): dải hẹp đi nhiều với người thu chi đều (lương cố định ở tầm 30: 4,5 → 1,5 triệu) và rộng ra nhiều với người thu không đều (freelancer ở tầm 14: 10,7 → 20,6 triệu), vì giờ nó đo bất định của cả thu lẫn chi.

## Báo nhóm app

Không bắt buộc sửa gì. Có thể hiện dòng "thu dự kiến" từ `irregularIncomeCents` và nhãn cho `incomeBasis`. Với người thu không đều (freelancer, tiểu thương), số dư dự báo sẽ cao hơn trước (gần thực tế hơn); cảnh báo số dư thấp và kết luận "Mua món này có ổn không?" có thể đổi theo.

Từ tầng 2, nếu app có chú thích cho vùng thận trọng–lạc quan, nên ghi là "khoảng một nửa khả năng số dư nằm trong vùng này". Kết luận "Mua món này có ổn không?" dùng đường thận trọng, nên với người thu chi đều nó sẽ bớt khắt khe ở tầm dài, còn với người thu không đều thì khắt khe hơn.

`POST /forecast/purchase-check` có thêm một dòng trong `lines`: "Thu nhập không định kỳ (ước tính)", nguồn `estimated`, bằng tổng `irregularIncomeCents` trong kỳ (chỉ hiện khi lớn hơn 0). Cấu trúc `lines` không đổi.
