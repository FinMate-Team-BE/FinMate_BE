# So cặp `mean_dow_income_sumband_survey_v6` (dev-v6-s6) với `mean_dow_income_sumband_v3` (dev-v3)

> Tệp do `FinMate.Backtest --compare-pair` sinh ra, không sửa tay. Tiêu chí ở `docs/evaluation/forecast-backtest-generator-spec.md` §13, chốt trước khi chạy.
> Hiệu MAE = ΣMAE ứng viên / ΣMAE gốc − 1 trên cùng (người, thế giới, mốc, tầm); âm là ứng viên tốt hơn. CI 95% bootstrap theo người gốc. Ô dưới 20 cặp: chưa đủ mẫu.

| Lượt | Tham số |
|---|---|
| gốc: dev-v3 | Commit: `7c95dc347c7a`<br>Đặc tả bộ sinh: v2.0 (`docs/evaluation/forecast-backtest-generator-spec.md`)<br>Hạt gốc: 20261127<br>Người gốc: 5 hồ sơ × 20 hạt giống<br>Kịch bản: K0, K1, K2, K3, K4, K5, K5h, K6, K10, K11, K12, K13, K14<br>Khảo sát giả (đặc tả §10, giả định): b = -0,10, σ = 0,30, bảng quy đổi ×1,00<br>Liên kết trả đánh dấu tay (đặc tả §11, giả định): p = 0,50 |
| ứng viên: dev-v6-s6 | Commit: `7c95dc347c7a`<br>Đặc tả bộ sinh: v2.0 (`docs/evaluation/forecast-backtest-generator-spec.md`)<br>Hạt gốc: 20261127<br>Người gốc: 5 hồ sơ × 20 hạt giống<br>Kịch bản: K12<br>Khảo sát giả (đặc tả §10, giả định): b = -0,10, σ = 0,30, bảng quy đổi ×1,00<br>Liên kết trả đánh dấu tay (đặc tả §11, giả định): p = 0,00 |

Kịch bản so: K12. Cặp khớp: 109500 (người × thế giới × mốc × tầm); số dư thực tế và tập mốc giống hệt ở cả hai lượt.

## C1 — đủ lịch sử: ứng viên không được kém hơn

Đạt khi cận trên CI của hiệu MAE ≤ +1,0%, |đổi tỉ lệ trong dải| ≤ 2,0 điểm, |thiên lệch| tăng ≤ 1,0% quy mô.

| Kịch bản | Hồ sơ | Tầm | Cặp | MAE gốc | MAE ứng viên | Hiệu MAE (CI 95%) | Trong dải gốc → ứng viên | |thiên lệch| tăng / quy mô | Kết quả |
|---|---|---|---|---|---|---|---|---|---|
| K12 | all | 7 | 36500 | 3.503.623 đ | 3.293.181 đ | -6,0% (-9,1% – -3,8%) | 60,5% → 48,1% | -17,9% | không đạt |
| K12 | all | 14 | 36500 | 5.159.598 đ | 4.672.955 đ | -9,4% (-13,2% – -6,7%) | 52,9% → 46,2% | -24,3% | không đạt |
| K12 | all | 30 | 36500 | 8.518.084 đ | 7.269.081 đ | -14,7% (-19,7% – -10,8%) | 40,8% → 45,3% | -47,0% | không đạt |
| K12 | stable_worker | 7 | 7300 | 1.308.466 đ | 814.638 đ | -37,7% (-40,7% – -35,0%) | 64,9% → 42,2% | -19,7% | không đạt |
| K12 | stable_worker | 14 | 7300 | 2.023.383 đ | 983.411 đ | -51,4% (-54,7% – -47,8%) | 49,3% → 43,5% | -27,5% | không đạt |
| K12 | stable_worker | 30 | 7300 | 3.727.640 đ | 1.331.130 đ | -64,3% (-68,0% – -60,5%) | 27,5% → 43,1% | -108,2% | không đạt |
| K12 | freelancer | 7 | 7300 | 8.722.666 đ | 9.007.322 đ | +3,3% (+2,7% – +3,9%) | 61,4% → 51,8% | -14,8% | không đạt |
| K12 | freelancer | 14 | 7300 | 13.104.387 đ | 13.249.648 đ | +1,1% (+0,4% – +1,9%) | 50,7% → 44,3% | -18,7% | không đạt |
| K12 | student | 7 | 7300 | 1.714.456 đ | 1.499.904 đ | -12,5% (-14,1% – -11,0%) | 67,9% → 63,9% | -21,3% | không đạt |
| K12 | student | 14 | 7300 | 2.738.166 đ | 2.349.258 đ | -14,2% (-16,0% – -12,4%) | 60,5% → 62,7% | -28,9% | không đạt |
| K12 | student | 30 | 7300 | 5.020.199 đ | 4.331.072 đ | -13,7% (-15,5% – -12,0%) | 34,4% → 53,7% | -49,9% | không đạt |
| K12 | family | 7 | 7300 | 2.995.589 đ | 2.418.304 đ | -19,3% (-22,1% – -16,4%) | 56,2% → 34,2% | -19,0% | không đạt |
| K12 | family | 14 | 7300 | 3.985.506 đ | 2.975.126 đ | -25,4% (-29,3% – -21,3%) | 52,3% → 32,0% | -26,8% | không đạt |
| K12 | family | 30 | 7300 | 6.482.254 đ | 4.024.457 đ | -37,9% (-43,3% – -31,8%) | 41,6% → 31,8% | -86,2% | không đạt |
| K12 | small_trader | 7 | 7300 | 2.776.935 đ | 2.725.736 đ | -1,8% (-3,0% – -0,8%) | 52,4% → 48,1% | -18,2% | không đạt |
| K12 | small_trader | 14 | 7300 | 3.946.547 đ | 3.807.334 đ | -3,5% (-5,8% – -1,6%) | 51,8% → 48,6% | -25,1% | không đạt |

Bảng in mọi ô gộp hồ sơ và mọi ô từng hồ sơ không đạt. Ô đủ mẫu: 18; không đạt: 16.

## C2 — "tốt hơn" theo từng kịch bản K10–K14 (mọi mốc, gộp hồ sơ)

Tầm 14 quyết định: cận trên CI < 0 → tốt hơn; ≤ +1% → không kém hơn; còn lại → kém hơn. Tầm 7 và 30 để tham khảo.

| Kịch bản | Tầm | Cặp | MAE gốc | MAE ứng viên | Hiệu MAE (CI 95%) | Kết luận |
|---|---|---|---|---|---|---|
| K12 | 7 | 36500 | 3.503.623 đ | 3.293.181 đ | -6,0% (-8,9% – -3,5%) | tốt hơn |
| K12 | 14 (quyết định) | 36500 | 5.159.598 đ | 4.672.955 đ | -9,4% (-13,1% – -6,5%) | tốt hơn |
| K12 | 30 | 36500 | 8.518.084 đ | 7.269.081 đ | -14,7% (-19,7% – -11,0%) | tốt hơn |

## Kết luận theo tiêu chí

| Tiêu chí | Kết quả |
|---|---|
| C1 — đủ lịch sử, không kém hơn ở mọi ô đủ mẫu | không đạt (16/18 ô) |
| v6 đạt trên tập này (C1 và C3 cho cả K6, K10) | không xét (lượt này không chạy đủ kịch bản) |
