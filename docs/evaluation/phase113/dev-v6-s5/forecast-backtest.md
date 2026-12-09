# Backtest dự báo số dư — mô hình `mean_dow_income_sumband_survey_v6`

> Tệp do `FinMate.Backtest` sinh ra, không sửa tay. Dữ liệu là **dữ liệu tổng hợp**, không có dữ liệu người dùng thật.
> Chế độ duy nhất của tầng 1 là **đáp án**: mô hình được biết đúng các khoản định kỳ (chỉ với thông tin trước mốc), nên đây là **cận trên** của độ chính xác.

## Tái lập

| Mục | Giá trị |
|---|---|
| Commit | `7c95dc347c7a` |
| SDK / runtime | SDK 9.0.321, .NET 9.0.23, X64 |
| Đặc tả bộ sinh | v2.0 (`docs/evaluation/forecast-backtest-generator-spec.md`) |
| Hạt gốc | 20261127 |
| Người gốc | 5 hồ sơ × 20 hạt giống |
| Bước mốc | 1 ngày, từ 2025-07-01 tới 2026-06-30 |
| Tham số `forecast` | phiên bản 0, SHA-256 `5327d41420ab1379` |
| Phương pháp mô hình | `mean_dow_income_sumband_survey_v6` (cấu hình `forecast.method`) |
| Thế giới / dòng kết quả | 1300 / 42147 |
| Kịch bản | K6, K10 |
| Khảo sát giả (đặc tả §10, giả định) | b = -0,10, σ = 0,30, bảng quy đổi ×1,20 |
| Liên kết trả đánh dấu tay (đặc tả §11, giả định) | p = 0,50 |

Cùng image SDK, cùng hạt, cùng tham số → cùng tệp này từng byte (S4).

## Tóm tắt

| # | Kết quả |
|---|---|
| 1 | Tầm 7 ngày: không có dữ liệu. |
| 2 | Tầm 14 ngày: không có dữ liệu. |
| 3 | Tầm 30 ngày: không có dữ liệu. |
| 4 | Hồ sơ stable_worker: không có dữ liệu. |
| 5 | Hồ sơ freelancer: không có dữ liệu. |
| 6 | Hồ sơ student: không có dữ liệu. |
| 7 | Hồ sơ family: không có dữ liệu. |
| 8 | Hồ sơ small_trader: không có dữ liệu. |
| 9 | Chi linh hoạt: không có dữ liệu. |
| 10 | Dải thận trọng–lạc quan (P25–P75 của tổng dòng tiền linh hoạt ròng, NetFlowBand), chế độ đáp án, K0 đối chứng: tỉ lệ số dư thật nằm trong dải — . Một dải P25–P75 đúng nghĩa của tổng sẽ chứa khoảng 50%. |

CI 95% lấy bằng bootstrap theo người gốc (1.000 lần). "Tốt hơn X%" = 1 − MAE mô hình / MAE baseline; âm là kém hơn.

## 1. Số dư theo tầm và phương pháp (K0 đối chứng, chế độ đáp án, mọi hồ sơ)

| Tầm | Phương pháp | n | MAE | Trung vị | Thiên lệch | % quy mô | Mô hình tốt hơn |
|---|---|---|---|---|---|---|---|

Thiên lệch = trung bình (dự kiến − thực tế); âm là dự báo thấp hơn thực tế. % quy mô = MAE / trung bình |số dư thực tế − số dư lúc dự báo|.

## 2. Theo kịch bản (chế độ đáp án, mọi hồ sơ, mô hình)

| Kịch bản | Tầm | MAE cả năm (n) | MAE mốc bị ảnh hưởng (n) | So với đối chứng cùng mốc |
|---|---|---|---|---|
| K6 người dùng mới | 7 | 3.839.360 đ (6200) | 3.839.360 đ (6200) | — |
| K6 người dùng mới | 14 | 6.007.969 đ (6200) | 6.007.969 đ (6200) | — |
| K6 người dùng mới | 30 | 10.818.352 đ (6200) | 10.818.352 đ (6200) | — |
| K10 người mới theo tuổi dữ liệu | 7 | 4.183.734 đ (7849) | 4.183.734 đ (7849) | — |
| K10 người mới theo tuổi dữ liệu | 14 | 6.724.832 đ (7849) | 6.724.832 đ (7849) | — |
| K10 người mới theo tuổi dữ liệu | 30 | 12.321.852 đ (7849) | 12.321.852 đ (7849) | — |

Mốc bị ảnh hưởng: đoạn [T, T+h] chứa một ngày sự kiện của kịch bản (với K6: mọi mốc 14–75 ngày sau ngày bắt đầu). So với đối chứng: MAE kịch bản / MAE đối chứng − 1 trên cùng (người, mốc, tầm).

## 3. Theo hồ sơ (K0 đối chứng, tầm 14, chế độ đáp án)

| Hồ sơ | n | MAE mô hình | Thiên lệch | % quy mô | Tốt hơn B-hold | Tốt hơn B-mean30 | Tốt hơn B-naive | Trong dải |
|---|---|---|---|---|---|---|---|---|

## 4. Theo mức tin cậy mô hình tự báo (chế độ đáp án, tầm 14, mọi kịch bản gộp theo từng kịch bản)

| Kịch bản | Tin cậy | n | MAE | % quy mô |
|---|---|---|---|---|
| K0 đối chứng | normal | 0 | — | — |
| K0 đối chứng | low | 0 | — | — |
| K6 người dùng mới | normal | 4479 | 5.471.664 đ | 68,4% |
| K6 người dùng mới | low | 1721 | 7.403.733 đ | 94,3% |

## 5. Dải thận trọng–lạc quan theo tầm (chế độ đáp án, mọi hồ sơ)

Dải của engine (Phase 97, `NetFlowBand`) = dự kiến ± 0,6745·σ_L, σ_L² = σ²L + σ²L²/n, với σ² là phương sai phần dư của dòng tiền linh hoạt ròng mỗi ngày (thu linh hoạt − chi linh hoạt) quanh mức trung bình theo thứ, L = số ngày tính cả hôm nay, n = số ngày lịch sử; khoản cho vay đến hạn chỉ cộng vào đường lạc quan. Dưới `minHistoryDays` engine giữ dải cũ (cộng P75/P25 chi theo từng ngày). Dải P25–P75 đúng nghĩa sẽ chứa khoảng 50%.

| Kịch bản | Tầm | n | Tỉ lệ nằm trong dải | Rộng trung bình | Rộng trung vị |
|---|---|---|---|---|---|
| K6 người dùng mới | 7 | 6200 | 42,7% (CI 95%: 39,2% – 46,0%) | 4.693.343 đ | 1.673.022 đ |
| K6 người dùng mới | 14 | 6200 | 42,0% (CI 95%: 38,2% – 45,8%) | 7.306.015 đ | 2.481.544 đ |
| K6 người dùng mới | 30 | 6200 | 40,1% (CI 95%: 36,3% – 44,1%) | 12.742.638 đ | 4.190.245 đ |
| K10 người mới theo tuổi dữ liệu | 7 | 7849 | 28,9% (CI 95%: 25,4% – 32,3%) | 3.592.501 đ | 624.568 đ |
| K10 người mới theo tuổi dữ liệu | 14 | 7849 | 29,5% (CI 95%: 25,7% – 33,5%) | 6.143.571 đ | 1.063.920 đ |
| K10 người mới theo tuổi dữ liệu | 30 | 7849 | 30,1% (CI 95%: 25,8% – 34,2%) | 11.783.331 đ | 1.954.500 đ |

Theo hồ sơ (K0 đối chứng):

| Hồ sơ | Tầm | n | Tỉ lệ nằm trong dải | Rộng trung bình |
|---|---|---|---|---|

## 6. Chi linh hoạt (K0 đối chứng, chế độ đáp án, mọi hồ sơ)

| Tầm | Phương pháp | n | WAPE | Thiên lệch | MAPE (n, bị loại) |
|---|---|---|---|---|---|

MAPE chỉ tính trên mốc có chi linh hoạt thực tế ≥ 100.000 đ.

## 6b. Thu không định kỳ (chế độ đáp án, mọi hồ sơ có thu không định kỳ)

| Kịch bản | Tầm | Cửa sổ | n | WAPE | Thiên lệch |
|---|---|---|---|---|---|
| K10 người mới theo tuổi dữ liệu | 7 | affected | 7849 | 64,7% (CI 95%: 52,7% – 78,7%) | -15,8% |
| K10 người mới theo tuổi dữ liệu | 7 | all | 7849 | 64,7% (CI 95%: 52,6% – 79,7%) | -15,8% |
| K10 người mới theo tuổi dữ liệu | 14 | affected | 7849 | 57,2% (CI 95%: 46,4% – 69,3%) | -15,8% |
| K10 người mới theo tuổi dữ liệu | 14 | all | 7849 | 57,2% (CI 95%: 47,0% – 70,5%) | -15,8% |
| K10 người mới theo tuổi dữ liệu | 30 | affected | 7849 | 51,2% (CI 95%: 42,3% – 62,8%) | -16,7% |
| K10 người mới theo tuổi dữ liệu | 30 | all | 7849 | 51,2% (CI 95%: 42,1% – 61,8%) | -16,7% |
| K6 người dùng mới | 7 | affected | 6200 | 54,2% (CI 95%: 40,1% – 70,1%) | -3,9% |
| K6 người dùng mới | 7 | all | 6200 | 54,2% (CI 95%: 40,6% – 69,8%) | -3,9% |
| K6 người dùng mới | 14 | affected | 6200 | 44,8% (CI 95%: 33,8% – 58,0%) | -4,9% |
| K6 người dùng mới | 14 | all | 6200 | 44,8% (CI 95%: 32,4% – 58,5%) | -4,9% |
| K6 người dùng mới | 30 | affected | 6200 | 37,6% (CI 95%: 26,9% – 51,0%) | -6,0% |
| K6 người dùng mới | 30 | all | 6200 | 37,6% (CI 95%: 27,1% – 50,2%) | -6,0% |

Thu không định kỳ = khoản thu không phải khoản thu định kỳ của đáp án, không vay, không hoàn. Thiên lệch âm: mô hình chiếu ít hơn thực tế. Trước Phase 97 mô hình không chiếu khoản nào (thiên lệch −100%).

## 6c. Theo nhóm lịch sử (chế độ đáp án, tầm 14, mọi hồ sơ)

Thiếu lịch sử: dưới `forecast.minHistoryDays` ngày có giao dịch trong cửa sổ lịch sử, do harness đếm như nhau cho mọi mô hình (đặc tả 2.0 §13). Tốt hơn baseline = 1 − ΣMAE mô hình / ΣMAE baseline, CI bootstrap theo người.

| Kịch bản | Nhóm | n | MAE mô hình | Tốt hơn B-hold | Tốt hơn B0 | Trong dải |
|---|---|---|---|---|---|---|
| K6 người dùng mới | thiếu | 1721 | 7.403.733 đ | 5,7% (CI 95%: -12,9% – 22,0%) | -4,9% (CI 95%: -23,0% – 10,1%) | 34,3% |
| K6 người dùng mới | đủ | 4479 | 5.471.664 đ | 31,6% (CI 95%: 19,3% – 42,3%) | 22,0% (CI 95%: 8,2% – 32,1%) | 44,9% |
| K10 người mới theo tuổi dữ liệu | thiếu | 5354 | 7.474.327 đ | -3,4% (CI 95%: -20,5% – 12,7%) | -20,0% (CI 95%: -34,8% – -5,4%) | 24,1% |
| K10 người mới theo tuổi dữ liệu | đủ | 2495 | 5.116.497 đ | 31,1% (CI 95%: 20,8% – 40,9%) | 19,4% (CI 95%: 11,3% – 27,7%) | 41,2% |

**K10 theo tuổi dữ liệu × ngân sách.** Tuổi 0 đọc chủ yếu theo cột B-hold và B0 (đặc tả 2.0 §13, C4).

| Tuổi (ngày) | Ngân sách | n | MAE mô hình | MAE B-hold | MAE B0 | Tốt hơn B-hold | Tốt hơn B0 |
|---|---|---|---|---|---|---|---|
| 0 | tất cả | 1200 | 6.653.862 đ | 7.241.494 đ | 6.332.855 đ | 8,1% (CI 95%: -5,3% – 20,8%) | -5,1% (CI 95%: -15,9% – 5,5%) |
| 0 | không | 468 | 6.729.972 đ | 7.932.442 đ | 6.495.244 đ | 15,2% (CI 95%: -5,7% – 33,7%) | -3,6% (CI 95%: -20,8% – 14,0%) |
| 0 | có | 732 | 6.605.201 đ | 6.799.740 đ | 6.229.033 đ | 2,9% (CI 95%: -14,5% – 20,9%) | -6,0% (CI 95%: -18,3% – 7,0%) |
| 7 | tất cả | 1170 | 8.558.746 đ | 6.971.620 đ | 5.981.459 đ | -22,8% (CI 95%: -45,2% – 0,3%) | -43,1% (CI 95%: -62,1% – -24,0%) |
| 7 | không | 457 | 7.850.772 đ | 7.645.173 đ | 6.033.204 đ | -2,7% (CI 95%: -36,3% – 25,7%) | -30,1% (CI 95%: -60,6% – -3,9%) |
| 7 | có | 713 | 9.012.524 đ | 6.539.903 đ | 5.948.293 đ | -37,8% (CI 95%: -72,9% – -5,7%) | -51,5% (CI 95%: -80,9% – -23,4%) |
| 14 | tất cả | 1155 | 8.042.535 đ | 7.277.958 đ | 6.289.179 đ | -10,5% (CI 95%: -29,6% – 9,0%) | -27,9% (CI 95%: -46,5% – -10,1%) |
| 14 | không | 451 | 7.465.124 đ | 7.770.441 đ | 6.127.672 đ | 3,9% (CI 95%: -26,0% – 31,0%) | -21,8% (CI 95%: -55,0% – 9,5%) |
| 14 | có | 704 | 8.412.439 đ | 6.962.460 đ | 6.392.645 đ | -20,8% (CI 95%: -47,6% – 3,5%) | -31,6% (CI 95%: -56,0% – -10,4%) |
| 21 | tất cả | 1133 | 7.550.334 đ | 7.274.031 đ | 6.313.050 đ | -3,8% (CI 95%: -22,1% – 13,3%) | -19,6% (CI 95%: -36,1% – -4,3%) |
| 21 | không | 441 | 6.864.589 đ | 7.599.916 đ | 6.283.617 đ | 9,7% (CI 95%: -17,5% – 32,3%) | -9,2% (CI 95%: -33,6% – 13,7%) |
| 21 | có | 692 | 7.987.348 đ | 7.066.350 đ | 6.331.808 đ | -13,0% (CI 95%: -38,5% – 10,5%) | -26,1% (CI 95%: -47,9% – -7,0%) |
| 30 | tất cả | 1100 | 5.812.112 đ | 7.519.210 đ | 6.418.084 đ | 22,7% (CI 95%: 10,4% – 35,4%) | 9,4% (CI 95%: -1,6% – 20,2%) |
| 30 | không | 429 | 5.089.003 đ | 8.064.590 đ | 6.298.984 đ | 36,9% (CI 95%: 20,6% – 53,0%) | 19,2% (CI 95%: 5,8% – 31,9%) |
| 30 | có | 671 | 6.274.428 đ | 7.170.525 đ | 6.494.230 đ | 12,5% (CI 95%: -5,7% – 30,0%) | 3,4% (CI 95%: -14,3% – 16,8%) |
| 35 | tất cả | 1085 | 5.103.672 đ | 7.490.492 đ | 6.321.147 đ | 31,9% (CI 95%: 20,5% – 42,1%) | 19,3% (CI 95%: 11,8% – 27,4%) |
| 35 | không | 424 | 4.290.115 đ | 7.861.323 đ | 6.260.953 đ | 45,4% (CI 95%: 30,6% – 58,6%) | 31,5% (CI 95%: 19,6% – 44,3%) |
| 35 | có | 661 | 5.625.530 đ | 7.252.622 đ | 6.359.758 đ | 22,4% (CI 95%: 9,6% – 35,9%) | 11,5% (CI 95%: 1,9% – 21,4%) |
| 60 | tất cả | 1006 | 4.980.491 đ | 7.297.467 đ | 6.211.137 đ | 31,8% (CI 95%: 20,2% – 42,9%) | 19,8% (CI 95%: 9,3% – 30,2%) |
| 60 | không | 393 | 4.272.200 đ | 7.630.631 đ | 6.122.382 đ | 44,0% (CI 95%: 26,6% – 59,4%) | 30,2% (CI 95%: 13,9% – 46,4%) |
| 60 | có | 613 | 5.434.583 đ | 7.083.873 đ | 6.268.039 đ | 23,3% (CI 95%: 8,1% – 37,9%) | 13,3% (CI 95%: 0,0% – 26,4%) |

## 7. Bộ sinh dữ liệu giả định gì

Chi tiết đầy đủ ở đặc tả v2.0. Tóm tắt:

- Năm hồ sơ: lương cố định, freelancer thu không đều, sinh viên (trợ cấp + làm thêm + học phí theo kỳ), gia đình (ba ví, một ví không tính vào dự báo, vay, quỹ nhóm, gửi tiết kiệm), tiểu thương (thu hằng ngày, nhập hàng hằng tuần dao động).
- Chi linh hoạt: số lần mỗi ngày theo Poisson, số tiền log-normal (đuôi nặng), hệ số thứ trong tuần, chi tăng 10–30% trong 5 ngày sau ngày nhận tiền lớn, mức chi trôi −1% đến +2% mỗi tháng. Mô hình không biết các hiệu ứng này.
- Khoản định kỳ trả lệch −2 đến +3 ngày; hóa đơn điện tăng theo mùa hè; nước dao động ±15%; 3% khoản mua sắm được hoàn tiền (đủ hoặc một phần).
- Tên nơi chi đôi khi viết hoa / thêm khoảng trắng / bỏ dấu, nhưng không có biến thể kiểu ngân hàng ("EVN HCMC 0123").
- Kịch bản cài vào: chi đột xuất lớn, thu nhập trễ rồi đổi số tiền, bỏ một kỳ hóa đơn, đổi giá (+5% và +25%), Tết 2026 (17/2/2026, nguồn trong đặc tả) có và không khai ngày lễ, người dùng mới.
- Vay, quỹ nhóm, chuyển ví, hoàn tiền dùng đúng loại giao dịch production lưu (Q16); repository giả được kiểm bằng test hợp đồng với Postgres thật.

## 8. Hạn chế

- **Dữ liệu tổng hợp**: con số cho biết mô hình làm gì trên các mẫu hành vi đã nêu, không phải độ chính xác trên người dùng thật.
- **Cỡ mẫu**: 100 người gốc; các mốc của cùng một người tương quan với nhau, nên CI lấy theo người, không theo mốc.
- **Chế độ đáp án là cận trên**: mô hình được biết trước khoản nào là định kỳ. Chế độ phát lại (tự phát hiện định kỳ) thuộc tầng 2, chưa chạy.
- Không có phản hồi người dùng (đánh dấu loại khỏi dự báo, xác nhận bất thường), không có cặp đảo hay liên kết trùng, không có giao dịch nháp chưa xác nhận.
- Mục tiêu tiết kiệm không được đo: khoản góp do bộ sinh tự đặt, đo nó là tự chấm bài.

## 9. Chạy lại

```
cd backend
dotnet run --project FinMate.Backtest -c Release -- --out ../docs/evaluation
```

Chạy trong container `mcr.microsoft.com/dotnet/sdk:9.0` với thư mục gốc repo được mount (như mọi lệnh backend). Không cần Postgres, Redis hay Docker compose.
