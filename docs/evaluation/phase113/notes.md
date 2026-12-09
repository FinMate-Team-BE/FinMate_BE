# Phase 113 — backtest v6 so với v3

Đặc tả bộ sinh 2.0 (`docs/evaluation/forecast-backtest-generator-spec.md`). Mọi lựa chọn và tiêu chí đã chốt ở commit `9aed87ec`, trước dòng code đầu tiên.

| Tập | Hạt | Ghi chú |
|---|---|---|
| Phát triển | 20261127 | |
| Kiểm tra | 20261128 | Chạy **đúng một lần**, cho mọi mô hình và phương án, trên mã ở `167cc1b9`. Giữa dev và test không sửa gì. |

## Kết luận

**v6 (`mean_dow_income_sumband_survey_v6`) không đạt, trên cả tập phát triển lẫn tập kiểm tra.**

- Giữ v3 (`mean_dow_income_sumband_v3`) làm mặc định.
- Không bật v6, không nhập `agent.surveySpendEstimate` (`docs/ops-runbook.md`).
- Hai tập cho cùng kết luận ở mọi tiêu chí: trượt C1, trượt C3 cho cả K6 và K10, và kết luận C2 giống nhau ở tầm quyết định 14.

## Các lượt

Có hai bộ thư mục giống nhau về tham số: `dev-*` (hạt 20261127) và `test-*` (hạt 20261128).

| Lượt | Mô hình | Kịch bản | Khảo sát (b, σ, bảng) | p liên kết tay |
|---|---|---|---|---|
| `v3` | v3 | K0–K6, K5h, K10–K14 | −0,10; 0,30; ×1 | 0,5 |
| `v6` | v6 | như trên | −0,10; 0,30; ×1 | 0,5 |
| `v6-s1` | v6 | K6, K10 | −0,25; 0,50; ×1 | 0,5 |
| `v6-s2` | v6 | K6, K10 | +0,15; 0,30; ×1 | 0,5 |
| `v6-s3` | v6 | K6, K10 | −0,10; 0; ×1 | 0,5 |
| `v6-s4` | v6 | K6, K10 | −0,10; 0,30; ×0,8 | 0,5 |
| `v6-s5` | v6 | K6, K10 | −0,10; 0,30; ×1,2 | 0,5 |
| `v6-s6` | v6 | K12 | −0,10; 0,30; ×1 | 0 |

`pair-dev-*.md` và `pair-test-*.md` là kết quả của `--compare-pair <tập>-v3 <lượt>`, chấm theo tiêu chí ở đặc tả §13.

## Kiểm tất định

| Kiểm | Dev | Test |
|---|---|---|
| Lượt v3 bỏ dòng K10–K14, so với Phase 97 (`cmp`, 5 CSV) | giống từng byte `phase97/dev-after-review` | giống từng byte `phase97/test-after-review` (balance 2881, band 577, effects 25, flexible 1729, income 433 dòng) |
| v6 = v3 từng dòng trên K0–K5h (balance, band, flexible, income, effects, peruser) | đúng | đúng |
| S6 (p = 0) = v6 trên K12, mọi CSV | đúng | đúng |
| Sai số từng người: K12 = K11 | đúng | đúng |

- Lượt mặc định của dev (K0–K6, K5h) cũng giống từng byte Phase 97.
- `BacktestGoldenTests` ghim SHA-256 của một lượt nhỏ, lấy trên `main` @ 1b2d2ea7.

## Kết quả theo tiêu chí, dev và test

### C1 — đủ lịch sử, không được kém hơn ở mọi ô đủ mẫu

| | Dev | Test |
|---|---|---|
| Số ô trượt (trên 234) | 45 | 53 |
| Kết luận | **không đạt** | **không đạt** |
| K0–K6, K5h, K10 | hiệu đúng 0 | hiệu đúng 0 |
| K11, K12 (gộp hồ sơ): MAE ở tầm 7 / 14 / 30 | −6,0% / −9,4% / −14,7% | −7,1% / −10,6% / −15,8% |
| K11, K12: trượt vì | độ đổi tỉ lệ trong dải > 2 điểm | như dev |
| K13 (gộp hồ sơ), tầm 14 | −4,0%; trượt dải ở tầm 7 và 14, đạt ở tầm 30 | −4,0%; như dev |
| Freelancer K11–K13, tầm 7 và 14 (MAE kém hơn thật) | +3,3% / +1,1% (K11, K12) | +3,8% / +1,9% (K11, K12) |
| K14 trượt | family và small_trader ở tầm 30 (thiên lệch) | freelancer ở cả ba tầm (+0,1% đến +0,3%); family tầm 30 (+0,5%, thiên lệch +3,7%); student tầm 30 (dải +2,3 điểm) |

Ở K11, K12 tầm 7, tỉ lệ trong dải đổi 60,5% → 48,1% ở dev và 60,5% → 48,6% ở test. Xem thêm mục "Nhận xét".

### C2 — "tốt hơn" theo kịch bản, tầm 14 (quyết định)

| Kịch bản | Dev | Test |
|---|---|---|
| K10 | +6,3% (+2,5% – +11,3%), kém hơn | +3,9% (+0,9% – +8,0%), kém hơn |
| K11 | −9,4% (−12,9% – −6,5%), tốt hơn | −10,6% (−14,5% – −7,5%), tốt hơn |
| K12 | −9,4% (−13,1% – −6,5%), tốt hơn | −10,6% (−14,7% – −7,5%), tốt hơn |
| K13 | −4,0% (−5,6% – −2,6%), tốt hơn | −4,0% (−5,7% – −2,6%), tốt hơn |
| K14 | −0,2% (−0,3% – −0,1%), tốt hơn | −0,1% (−0,3% – −0,0%), tốt hơn |

Khác biệt duy nhất nằm ngoài tầm quyết định: K14 tầm 7 là "tốt hơn" ở dev nhưng "không kém hơn" ở test (CI chạm +0,0%).

### C3 — thiếu lịch sử: gộp hồ sơ, cận trên ≤ +1%; từng hồ sơ ≤ +5%

| Gộp hồ sơ | Dev, tầm 7 / 14 / 30 | Test, tầm 7 / 14 / 30 |
|---|---|---|
| K6 | +8,1% / +9,9% / +13,2% | +4,4% / +6,6% (CI +0,3% – +15,8%) / +7,5% |
| K10 | +5,8% / +8,5% / +11,0% | +3,8% / +5,0% (CI +1,0% – +9,9%) / +5,8% |
| Kết luận | **không đạt** cả K6 và K10 | **không đạt** cả K6 và K10 |

Theo hồ sơ, tầm 14, các ô vượt +5%:

| Tập | K6 | K10 |
|---|---|---|
| Dev | family +26,8%, small_trader +23,2%, stable_worker +14,5% | small_trader +22,0%, family +9,3% |
| Test | stable_worker +85,6%, small_trader +13,0%, family +7,2% | stable_worker +30,5%, small_trader +9,6% |

- Student tốt hơn ở cả hai tập: K6 −15,7% / −24,8%.
- Hồ sơ tệ nhất đổi giữa hai tập, nhưng kết luận C3 không đổi:
  - stable_worker K10: +2,0% (đạt) ở dev, +30,5% (trượt) ở test.
  - family K10: +9,3% (trượt) ở dev, +3,5% (đạt) ở test.
- Thiên lệch chi linh hoạt ở tầm 14 (gộp hồ sơ):

  | Tập | K6, v3 → v6 | K10, v3 → v6 |
  |---|---|---|
  | Dev | −7,6% → −11,9% | −25,0% → −30,4% |
  | Test | −8,2% → −11,3% | −29,0% → −30,8% |

### C4 — K10 theo tuổi dữ liệu × ngân sách, tầm 14 (chỉ báo cáo)

| Tuổi | Ngân sách | Dev: v6 so với v3 | Test: v6 so với v3 | Test: v6 tốt hơn B0 |
|---|---|---|---|---|
| 0 | không | −0,4% | −8,6% (−20,5% – +3,5%) | +8,6% |
| 7 | không | +27,1% | +21,9% | −3,3% |
| 14 | không | +46,5% | +25,0% | +0,2% |
| 21 | không | +49,7% | +32,0% | +5,7% |
| 30 | không | +13,9% | +17,3% | +15,5% |
| 35, 60 | không | ≈ 0 | ≈ 0 | |
| mọi tuổi | có | 0 | 0 | |

- Tuổi 0 có hướng khác giữa hai tập: dev hòa, test v6 tốt hơn 8,6%. CI ở test vẫn chứa 0, và C4 không có ngưỡng nên kết luận không đổi.
- Tuổi 7–30 ở cả hai tập: v6 kém v3 rõ (CI không chứa 0). Đây là các tuổi mà v3 đã bắt đầu dùng dữ liệu thật, còn v6 vẫn dùng khảo sát.

### K14 — v6 thua gốc bao nhiêu

| Tập | Tầm 7 | Tầm 14 | Tầm 30 |
|---|---|---|---|
| Dev | −0,1% | −0,2% | −0,2% |
| Test | −0,1% | −0,1% | −0,2% |

Gộp lại, v6 không thua. Thua nhỏ chỉ ở từng hồ sơ: family và small_trader tầm 30 ở dev; freelancer mọi tầm và family tầm 30 ở test.

### Phương án nhạy (S1–S6)

| Phương án | C3 K6, tầm 14 (dev / test) | C3 K10, tầm 14 (dev / test) | C1 (chỉ K6, K10) |
|---|---|---|---|
| S1 (b −0,25, σ 0,5) | +10,3% / +9,3% | +9,5% / +6,8% | đạt / đạt |
| S2 (b +0,15) | +6,2% / +6,7% | +7,5% / +4,2% | đạt / đạt |
| S3 (σ = 0) | +11,0% / +7,2% | +7,6% / +4,5% | đạt / đạt |
| S4 (bảng ×0,8) | +12,1% / +7,6% | +9,5% / +5,3% | đạt / đạt |
| S5 (bảng ×1,2) | +7,8% / +7,5% | +8,5% / +5,9% | đạt / đạt |
| S6 (p = 0, K12) | giống hệt v6 trên K12 ở cả hai tập | | |

- C3 trượt ở mọi phương án, trên cả hai tập.
- Ngay cả khi người dùng khai cao (S2) hay bảng quy đổi cao hơn 20% (S5), v6 vẫn kém v3 ở nhóm thiếu lịch sử.

## Vì sao

Đã kiểm. Đây không phải lỗi bộ sinh, nên đặc tả giữ bản 2.0.

- **Nhánh khảo sát chiếu chi linh hoạt thấp.** Engine làm đúng BR-SAFE-16: chi sinh hoạt = mức quy đổi của đáp án − chi cố định − khoản không đều. Nhưng đáp án rất thô.
  - Chẩn đoán tạm (không commit) trên K10 thế giới 3: người chi thật 10–13 triệu mỗi tháng, khai thấp 10%, thường rơi vào khoảng B (7,5 triệu).
  - Trừ 4–5 triệu chi cố định thì còn 2–3 triệu, trong khi chi linh hoạt thật là 7–9 triệu.
  - Phép trừ dồn toàn bộ sai số của khoảng trả lời vào phần còn lại, nên sai số tương đối của chi linh hoạt lớn hơn nhiều so với sai số của mức khai.
- **Tiểu thương thiếu hụt nặng nhất.** Theo quyết định 2, mức khai không gồm tiền nhập hàng, nhưng tiền nhập hàng vẫn là chi thật.
- **Gửi tiết kiệm và góp quỹ bị trừ thừa.** Đây là các khoản định kỳ chi ra, nên engine trừ chúng khỏi mức khai, dù người trả lời không tính chúng (quyết định 2).
- **K11–K13: vì sao v6 tốt hơn ở MAE.**
  - v3 không nhận ra lần trả của khoản không ghi người nhận, nên vừa chiếu khoản đó, vừa tính nó vào chi linh hoạt (tính hai lần).
  - v6 nhận bằng luật 3 của BR-SAFE-26 (cùng danh mục, đúng số tiền, trong cửa sổ), nên K11, K12 trở về đúng mức K0.
  - Ở K13, giá đổi +25%, nên luật đúng-số-tiền chỉ bắt được trước tháng đổi giá.
- **K14: lần mua trùng làm v6 mất ít.** Nhưng v3 tính hai lần khoản gửi xe không ghi người nhận, nên gộp lại v6 vẫn hơn một chút.

## Nhận xét

**Dải ở K11–K13.** C1 trượt ở K11–K13 vì tỉ lệ nằm trong dải đổi quá 2 điểm. Ví dụ K11 tầm 7: 60,5% → 48,6% ở test.

- Đây là tỉ lệ trở về đúng mức của K0 (48,6%). Ở v3, dải rộng ra vì khoản không ghi người nhận bị tính hai lần, chứ không phải vì v3 tốt hơn.
- Tiêu chí đã chốt tính độ đổi tuyệt đối, và không đổi sau khi thấy số (quyết định ngày 2026-12-09). Vì vậy kết luận C1 vẫn là **trượt**.
- Riêng tiêu chí này không phải lý do chính khiến v6 bị loại. v6 vẫn trượt vì:
  - C3 trượt ở cả hai tập;
  - freelancer ở K11–K13 kém hơn thật về MAE.

## Hạn chế

- **Chưa đo được giá trị riêng của liên kết trả.**
  - K12 = K11 từng đồng ở cả hai tập, và S6 (p = 0) cũng vậy: luật 3 đã bắt được lần trả đúng số tiền, nên liên kết không thêm gì.
  - Liên kết chỉ có ích khi số tiền đổi (như K13), mà K13 không có liên kết.
- **b, σ và bảng A–E là giả định.**
  - Hai nghiên cứu được dẫn chỉ cho hướng: người ta khai chi thấp hơn thật.
  - Không có dữ liệu FinMate về mức khai so với chi thật.
  - Phương án nhạy cho thấy kết luận C3 không đổi khi các giả định này thay đổi trong khoảng đã chọn. Ngoài khoảng đó thì chưa đo.
- **Tiền nhập hàng của tiểu thương.** T được định nghĩa không gồm tiền nhập hàng (quyết định 2). Người dùng thật có thể khai khác.
- **Chỉ chế độ đáp án (oracle) của bậc 1.** Khoản định kỳ là khoản thật của bộ sinh, nên đây là cận trên. Chế độ phát lại chưa có.

## Hệ quả nếu nhập `agent.surveySpendEstimate`

Kiểm kê chỉ đọc, ngày 2026-12-09. Cấu hình này không chỉ dùng cho v6.

| Nơi dùng | Khi nào chạy | Số người dùng thấy | Lệch về phía |
|---|---|---|---|
| `ForecastService.SurveyLivingSpendAsync` → `SafeSpendCalculator.ExpectedLivingFromSurvey` | chỉ khi `forecast.method` = v6, chưa có ngân sách, và thiếu lịch sử | đường số dư `/forecast/cashflow` và kịch bản; purchase-check (chạy trên đường này); cảnh báo `low_balance`; ảnh chụp đo độ chính xác | Chi sinh hoạt ước thấp → số dư chiếu **cao** → purchase-check dễ ra "mua được", cảnh báo số dư thấp đến muộn hoặc không đến. Dưới v3 thì không có tác dụng. |
| `SafeSpendService` (dòng ~201) → `ExpectedSavingCents` (`expectedSavingIsReference = true`) | thiếu lịch sử, mọi phương pháp | `ExpectedSavingCents` không trả thẳng ra app, nhưng `GoalFeasibilityCalculator.Capacity` lấy nó làm khả năng góp: `/saving-goals/feasibility` và `/saving-goals/{id}/progress` (app gọi cả hai) | Tiết kiệm dự kiến = thu nhập − nợ − mức khai (chi cố định và khoản không đều triệt tiêu nhau). Mức khai thấp → khả năng góp **bị thổi phồng** đúng bằng phần khai thiếu → mục tiêu được báo khả thi hơn thật. |
| `PreliminaryCapacityService.SurveySpend` | chưa có tháng chi tiêu nào được ghi, mọi phương pháp | trợ lý: `goal_plan` và `forecast_goal` (căn cứ `survey_spend`) | Khả năng góp = thu nhập − mức khai → **bị thổi phồng**. Kết luận có thể là `tight` thay vì `infeasible`. Không bao giờ ra `feasible`, và luôn kèm ghi chú "tham khảo". |

- Hai chỗ sau trong bảng chạy dưới **mọi** phương pháp. Vì vậy, kể cả khi giữ v3, nhập bảng A–E vẫn làm các số này lạc quan hơn thật.
- Hai nơi chỉ đọc và đối chiếu cấu hình, không tính số: `SystemConfigDocument` / validator và `SurveySeeder` (comment).
