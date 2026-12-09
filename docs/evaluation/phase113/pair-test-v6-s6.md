# So cặp `mean_dow_income_sumband_survey_v6` (test-v6-s6) với `mean_dow_income_sumband_v3` (test-v3)

> Tệp do `FinMate.Backtest --compare-pair` sinh ra, không sửa tay. Tiêu chí ở `docs/evaluation/forecast-backtest-generator-spec.md` §13, chốt trước khi chạy.
> Hiệu MAE = ΣMAE ứng viên / ΣMAE gốc − 1 trên cùng (người, thế giới, mốc, tầm); âm là ứng viên tốt hơn. CI 95% bootstrap theo người gốc. Ô dưới 20 cặp: chưa đủ mẫu.

| Lượt | Tham số |
|---|---|
| gốc: test-v3 | Commit: `167cc1b928b1`<br>Đặc tả bộ sinh: v2.0 (`docs/evaluation/forecast-backtest-generator-spec.md`)<br>Hạt gốc: 20261128<br>Người gốc: 5 hồ sơ × 20 hạt giống<br>Kịch bản: K0, K1, K2, K3, K4, K5, K5h, K6, K10, K11, K12, K13, K14<br>Khảo sát giả (đặc tả §10, giả định): b = -0,10, σ = 0,30, bảng quy đổi ×1,00<br>Liên kết trả đánh dấu tay (đặc tả §11, giả định): p = 0,50 |
| ứng viên: test-v6-s6 | Commit: `167cc1b928b1`<br>Đặc tả bộ sinh: v2.0 (`docs/evaluation/forecast-backtest-generator-spec.md`)<br>Hạt gốc: 20261128<br>Người gốc: 5 hồ sơ × 20 hạt giống<br>Kịch bản: K12<br>Khảo sát giả (đặc tả §10, giả định): b = -0,10, σ = 0,30, bảng quy đổi ×1,00<br>Liên kết trả đánh dấu tay (đặc tả §11, giả định): p = 0,00 |

Kịch bản so: K12. Cặp khớp: 109500 (người × thế giới × mốc × tầm); số dư thực tế và tập mốc giống hệt ở cả hai lượt.

## C1 — đủ lịch sử: ứng viên không được kém hơn

Đạt khi cận trên CI của hiệu MAE ≤ +1,0%, |đổi tỉ lệ trong dải| ≤ 2,0 điểm, |thiên lệch| tăng ≤ 1,0% quy mô.

| Kịch bản | Hồ sơ | Tầm | Cặp | MAE gốc | MAE ứng viên | Hiệu MAE (CI 95%) | Trong dải gốc → ứng viên | |thiên lệch| tăng / quy mô | Kết quả |
|---|---|---|---|---|---|---|---|---|---|
| K12 | all | 7 | 36500 | 3.301.618 đ | 3.066.725 đ | -7,1% (-10,4% – -4,5%) | 60,5% → 48,6% | -18,8% | không đạt |
| K12 | all | 14 | 36500 | 4.868.750 đ | 4.352.208 đ | -10,6% (-14,7% – -7,3%) | 51,8% → 45,8% | -25,8% | không đạt |
| K12 | all | 30 | 36500 | 8.080.179 đ | 6.804.939 đ | -15,8% (-21,1% – -11,6%) | 39,8% → 45,1% | -47,2% | không đạt |
| K12 | stable_worker | 7 | 7300 | 1.364.292 đ | 830.701 đ | -39,1% (-41,7% – -36,6%) | 64,4% → 43,7% | -20,1% | không đạt |
| K12 | stable_worker | 14 | 7300 | 2.136.554 đ | 1.045.915 đ | -51,0% (-54,6% – -47,5%) | 47,6% → 43,2% | -28,2% | không đạt |
| K12 | stable_worker | 30 | 7300 | 3.914.669 đ | 1.445.569 đ | -63,1% (-68,3% – -58,4%) | 24,8% → 43,1% | -108,3% | không đạt |
| K12 | freelancer | 7 | 7300 | 7.582.864 đ | 7.868.001 đ | +3,8% (+3,1% – +4,3%) | 64,6% → 54,0% | -12,5% | không đạt |
| K12 | freelancer | 14 | 7300 | 11.418.241 đ | 11.635.713 đ | +1,9% (+1,1% – +2,8%) | 53,1% → 44,4% | -16,0% | không đạt |
| K12 | freelancer | 30 | 7300 | 18.590.433 đ | 18.551.691 đ | -0,2% (-1,6% – +1,1%) | 51,2% → 48,8% | -23,5% | không đạt |
| K12 | student | 7 | 7300 | 1.738.473 đ | 1.510.279 đ | -13,1% (-14,7% – -11,5%) | 66,6% → 62,9% | -22,3% | không đạt |
| K12 | student | 14 | 7300 | 2.795.153 đ | 2.379.367 đ | -14,9% (-16,4% – -13,3%) | 57,3% → 60,2% | -30,4% | không đạt |
| K12 | student | 30 | 7300 | 5.179.423 đ | 4.416.094 đ | -14,7% (-16,2% – -13,2%) | 31,8% → 52,1% | -48,6% | không đạt |
| K12 | family | 7 | 7300 | 3.028.770 đ | 2.390.438 đ | -21,1% (-23,8% – -18,3%) | 55,5% → 35,7% | -20,0% | không đạt |
| K12 | family | 14 | 7300 | 4.062.823 đ | 2.930.323 đ | -27,9% (-32,2% – -23,1%) | 50,7% → 34,2% | -28,5% | không đạt |
| K12 | family | 30 | 7300 | 6.567.608 đ | 3.880.044 đ | -40,9% (-47,6% – -33,4%) | 40,4% → 33,5% | -93,2% | không đạt |
| K12 | small_trader | 7 | 7300 | 2.793.692 đ | 2.734.206 đ | -2,1% (-3,7% – -1,0%) | 51,2% → 46,7% | -18,7% | không đạt |
| K12 | small_trader | 14 | 7300 | 3.930.978 đ | 3.769.724 đ | -4,1% (-6,7% – -2,1%) | 50,3% → 46,8% | -25,9% | không đạt |
| K12 | small_trader | 30 | 7300 | 6.148.762 đ | 5.731.298 đ | -6,8% (-11,0% – -3,1%) | 50,5% → 47,8% | -29,5% | không đạt |

Bảng in mọi ô gộp hồ sơ và mọi ô từng hồ sơ không đạt. Ô đủ mẫu: 18; không đạt: 18.

## C2 — "tốt hơn" theo từng kịch bản K10–K14 (mọi mốc, gộp hồ sơ)

Tầm 14 quyết định: cận trên CI < 0 → tốt hơn; ≤ +1% → không kém hơn; còn lại → kém hơn. Tầm 7 và 30 để tham khảo.

| Kịch bản | Tầm | Cặp | MAE gốc | MAE ứng viên | Hiệu MAE (CI 95%) | Kết luận |
|---|---|---|---|---|---|---|
| K12 | 7 | 36500 | 3.301.618 đ | 3.066.725 đ | -7,1% (-10,3% – -4,4%) | tốt hơn |
| K12 | 14 (quyết định) | 36500 | 4.868.750 đ | 4.352.208 đ | -10,6% (-14,7% – -7,5%) | tốt hơn |
| K12 | 30 | 36500 | 8.080.179 đ | 6.804.939 đ | -15,8% (-20,9% – -11,6%) | tốt hơn |

## Kết luận theo tiêu chí

| Tiêu chí | Kết quả |
|---|---|
| C1 — đủ lịch sử, không kém hơn ở mọi ô đủ mẫu | không đạt (18/18 ô) |
| v6 đạt trên tập này (C1 và C3 cho cả K6, K10) | không xét (lượt này không chạy đủ kịch bản) |
