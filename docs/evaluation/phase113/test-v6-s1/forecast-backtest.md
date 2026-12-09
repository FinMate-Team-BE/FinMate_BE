# Backtest dự báo số dư — mô hình `mean_dow_income_sumband_survey_v6`

> Tệp do `FinMate.Backtest` sinh ra, không sửa tay. Dữ liệu là **dữ liệu tổng hợp**, không có dữ liệu người dùng thật.
> Chế độ duy nhất của tầng 1 là **đáp án**: mô hình được biết đúng các khoản định kỳ (chỉ với thông tin trước mốc), nên đây là **cận trên** của độ chính xác.

## Tái lập

| Mục | Giá trị |
|---|---|
| Commit | `167cc1b928b1` |
| SDK / runtime | SDK 9.0.321, .NET 9.0.23, X64 |
| Đặc tả bộ sinh | v2.0 (`docs/evaluation/forecast-backtest-generator-spec.md`) |
| Hạt gốc | 20261128 |
| Người gốc | 5 hồ sơ × 20 hạt giống |
| Bước mốc | 1 ngày, từ 2025-07-01 tới 2026-06-30 |
| Tham số `forecast` | phiên bản 0, SHA-256 `5327d41420ab1379` |
| Phương pháp mô hình | `mean_dow_income_sumband_survey_v6` (cấu hình `forecast.method`) |
| Thế giới / dòng kết quả | 1300 / 42081 |
| Kịch bản | K6, K10 |
| Khảo sát giả (đặc tả §10, giả định) | b = -0,25, σ = 0,50, bảng quy đổi ×1,00 |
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
| K6 người dùng mới | 7 | 3.588.801 đ (6200) | 3.588.801 đ (6200) | — |
| K6 người dùng mới | 14 | 5.278.363 đ (6200) | 5.278.363 đ (6200) | — |
| K6 người dùng mới | 30 | 9.073.781 đ (6200) | 9.073.781 đ (6200) | — |
| K10 người mới theo tuổi dữ liệu | 7 | 4.060.712 đ (7827) | 4.060.712 đ (7827) | — |
| K10 người mới theo tuổi dữ liệu | 14 | 6.435.230 đ (7827) | 6.435.230 đ (7827) | — |
| K10 người mới theo tuổi dữ liệu | 30 | 11.813.768 đ (7827) | 11.813.768 đ (7827) | — |

Mốc bị ảnh hưởng: đoạn [T, T+h] chứa một ngày sự kiện của kịch bản (với K6: mọi mốc 14–75 ngày sau ngày bắt đầu). So với đối chứng: MAE kịch bản / MAE đối chứng − 1 trên cùng (người, mốc, tầm).

## 3. Theo hồ sơ (K0 đối chứng, tầm 14, chế độ đáp án)

| Hồ sơ | n | MAE mô hình | Thiên lệch | % quy mô | Tốt hơn B-hold | Tốt hơn B-mean30 | Tốt hơn B-naive | Trong dải |
|---|---|---|---|---|---|---|---|---|

## 4. Theo mức tin cậy mô hình tự báo (chế độ đáp án, tầm 14, mọi kịch bản gộp theo từng kịch bản)

| Kịch bản | Tin cậy | n | MAE | % quy mô |
|---|---|---|---|---|
| K0 đối chứng | normal | 0 | — | — |
| K0 đối chứng | low | 0 | — | — |
| K6 người dùng mới | normal | 4474 | 4.584.168 đ | 63,7% |
| K6 người dùng mới | low | 1726 | 7.077.800 đ | 98,3% |

## 5. Dải thận trọng–lạc quan theo tầm (chế độ đáp án, mọi hồ sơ)

Dải của engine (Phase 97, `NetFlowBand`) = dự kiến ± 0,6745·σ_L, σ_L² = σ²L + σ²L²/n, với σ² là phương sai phần dư của dòng tiền linh hoạt ròng mỗi ngày (thu linh hoạt − chi linh hoạt) quanh mức trung bình theo thứ, L = số ngày tính cả hôm nay, n = số ngày lịch sử; khoản cho vay đến hạn chỉ cộng vào đường lạc quan. Dưới `minHistoryDays` engine giữ dải cũ (cộng P75/P25 chi theo từng ngày). Dải P25–P75 đúng nghĩa sẽ chứa khoảng 50%.

| Kịch bản | Tầm | n | Tỉ lệ nằm trong dải | Rộng trung bình | Rộng trung vị |
|---|---|---|---|---|---|
| K6 người dùng mới | 7 | 6200 | 38,7% (CI 95%: 35,7% – 42,0%) | 4.093.956 đ | 1.452.639 đ |
| K6 người dùng mới | 14 | 6200 | 39,4% (CI 95%: 35,5% – 43,4%) | 6.390.813 đ | 2.160.220 đ |
| K6 người dùng mới | 30 | 6200 | 38,3% (CI 95%: 33,9% – 42,7%) | 11.180.533 đ | 3.695.959 đ |
| K10 người mới theo tuổi dữ liệu | 7 | 7827 | 27,1% (CI 95%: 23,5% – 30,8%) | 3.412.654 đ | 609.648 đ |
| K10 người mới theo tuổi dữ liệu | 14 | 7827 | 28,7% (CI 95%: 24,9% – 32,6%) | 5.853.382 đ | 1.008.570 đ |
| K10 người mới theo tuổi dữ liệu | 30 | 7827 | 29,4% (CI 95%: 25,8% – 33,4%) | 11.249.369 đ | 1.810.750 đ |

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
| K10 người mới theo tuổi dữ liệu | 7 | affected | 7827 | 62,3% (CI 95%: 51,3% – 75,7%) | -15,3% |
| K10 người mới theo tuổi dữ liệu | 7 | all | 7827 | 62,3% (CI 95%: 51,4% – 77,0%) | -15,3% |
| K10 người mới theo tuổi dữ liệu | 14 | affected | 7827 | 53,9% (CI 95%: 44,4% – 65,6%) | -15,6% |
| K10 người mới theo tuổi dữ liệu | 14 | all | 7827 | 53,9% (CI 95%: 45,2% – 65,9%) | -15,6% |
| K10 người mới theo tuổi dữ liệu | 30 | affected | 7827 | 49,1% (CI 95%: 40,0% – 60,7%) | -16,1% |
| K10 người mới theo tuổi dữ liệu | 30 | all | 7827 | 49,1% (CI 95%: 40,9% – 59,0%) | -16,1% |
| K6 người dùng mới | 7 | affected | 6200 | 53,0% (CI 95%: 40,5% – 69,0%) | -6,4% |
| K6 người dùng mới | 7 | all | 6200 | 53,0% (CI 95%: 40,6% – 68,5%) | -6,4% |
| K6 người dùng mới | 14 | affected | 6200 | 40,4% (CI 95%: 30,6% – 52,5%) | -7,1% |
| K6 người dùng mới | 14 | all | 6200 | 40,4% (CI 95%: 29,5% – 52,4%) | -7,1% |
| K6 người dùng mới | 30 | affected | 6200 | 31,9% (CI 95%: 23,3% – 42,3%) | -7,6% |
| K6 người dùng mới | 30 | all | 6200 | 31,9% (CI 95%: 23,6% – 41,8%) | -7,6% |

Thu không định kỳ = khoản thu không phải khoản thu định kỳ của đáp án, không vay, không hoàn. Thiên lệch âm: mô hình chiếu ít hơn thực tế. Trước Phase 97 mô hình không chiếu khoản nào (thiên lệch −100%).

## 6c. Theo nhóm lịch sử (chế độ đáp án, tầm 14, mọi hồ sơ)

Thiếu lịch sử: dưới `forecast.minHistoryDays` ngày có giao dịch trong cửa sổ lịch sử, do harness đếm như nhau cho mọi mô hình (đặc tả 2.0 §13). Tốt hơn baseline = 1 − ΣMAE mô hình / ΣMAE baseline, CI bootstrap theo người.

| Kịch bản | Nhóm | n | MAE mô hình | Tốt hơn B-hold | Tốt hơn B0 | Trong dải |
|---|---|---|---|---|---|---|
| K6 người dùng mới | thiếu | 1726 | 7.077.800 đ | 1,7% (CI 95%: -20,3% – 19,6%) | -16,2% (CI 95%: -38,7% – 2,2%) | 30,5% |
| K6 người dùng mới | đủ | 4474 | 4.584.168 đ | 36,3% (CI 95%: 27,6% – 45,1%) | 27,5% (CI 95%: 19,8% – 35,0%) | 42,8% |
| K10 người mới theo tuổi dữ liệu | thiếu | 5401 | 7.289.558 đ | -4,1% (CI 95%: -21,7% – 10,5%) | -18,7% (CI 95%: -35,0% – -4,1%) | 22,8% |
| K10 người mới theo tuổi dữ liệu | đủ | 2426 | 4.533.239 đ | 34,0% (CI 95%: 24,7% – 42,6%) | 24,2% (CI 95%: 16,4% – 33,0%) | 41,7% |

**K10 theo tuổi dữ liệu × ngân sách.** Tuổi 0 đọc chủ yếu theo cột B-hold và B0 (đặc tả 2.0 §13, C4).

| Tuổi (ngày) | Ngân sách | n | MAE mô hình | MAE B-hold | MAE B0 | Tốt hơn B-hold | Tốt hơn B0 |
|---|---|---|---|---|---|---|---|
| 0 | tất cả | 1200 | 6.341.600 đ | 6.753.092 đ | 6.166.043 đ | 6,1% (CI 95%: -5,8% – 16,6%) | -2,8% (CI 95%: -11,7% – 5,7%) |
| 0 | không | 480 | 5.947.564 đ | 7.607.602 đ | 6.433.127 đ | 21,8% (CI 95%: 9,2% – 34,1%) | 7,5% (CI 95%: -2,5% – 17,3%) |
| 0 | có | 720 | 6.604.292 đ | 6.183.418 đ | 5.987.988 đ | -6,8% (CI 95%: -25,8% – 9,0%) | -10,3% (CI 95%: -23,5% – 2,9%) |
| 7 | tất cả | 1166 | 8.515.684 đ | 7.143.859 đ | 6.214.120 đ | -19,2% (CI 95%: -41,0% – 0,3%) | -37,0% (CI 95%: -56,3% – -17,7%) |
| 7 | không | 466 | 7.025.790 đ | 8.039.841 đ | 6.516.097 đ | 12,6% (CI 95%: -12,6% – 32,8%) | -7,8% (CI 95%: -30,5% – 12,0%) |
| 7 | có | 700 | 9.507.528 đ | 6.547.391 đ | 6.013.090 đ | -45,2% (CI 95%: -83,0% – -13,3%) | -58,1% (CI 95%: -89,0% – -30,6%) |
| 14 | tất cả | 1149 | 7.752.961 đ | 7.187.221 đ | 6.276.801 đ | -7,9% (CI 95%: -26,8% – 10,3%) | -23,5% (CI 95%: -42,1% – -6,2%) |
| 14 | không | 460 | 6.857.287 đ | 8.095.624 đ | 6.514.900 đ | 15,3% (CI 95%: -4,6% – 32,4%) | -5,3% (CI 95%: -24,2% – 12,9%) |
| 14 | có | 689 | 8.350.944 đ | 6.580.740 đ | 6.117.837 đ | -26,9% (CI 95%: -58,9% – 1,4%) | -36,5% (CI 95%: -63,7% – -11,6%) |
| 21 | tất cả | 1127 | 7.477.844 đ | 7.065.209 đ | 6.151.312 đ | -5,8% (CI 95%: -25,3% – 12,3%) | -21,6% (CI 95%: -39,1% – -4,7%) |
| 21 | không | 454 | 6.274.624 đ | 7.826.855 đ | 6.231.553 đ | 19,8% (CI 95%: 1,2% – 37,6%) | -0,7% (CI 95%: -22,6% – 18,3%) |
| 21 | có | 673 | 8.289.526 đ | 6.551.409 đ | 6.097.183 đ | -26,5% (CI 95%: -59,1% – -0,4%) | -36,0% (CI 95%: -60,4% – -12,5%) |
| 30 | tất cả | 1100 | 5.501.309 đ | 6.773.797 đ | 5.859.853 đ | 18,8% (CI 95%: 7,8% – 30,0%) | 6,1% (CI 95%: -3,3% – 15,6%) |
| 30 | không | 440 | 5.091.959 đ | 7.478.711 đ | 5.703.777 đ | 31,9% (CI 95%: 16,9% – 46,0%) | 10,7% (CI 95%: -3,9% – 25,4%) |
| 30 | có | 660 | 5.774.209 đ | 6.303.855 đ | 5.963.903 đ | 8,4% (CI 95%: -7,0% – 24,2%) | 3,2% (CI 95%: -10,8% – 16,6%) |
| 35 | tất cả | 1083 | 4.709.746 đ | 6.884.071 đ | 5.894.658 đ | 31,6% (CI 95%: 20,8% – 41,7%) | 20,1% (CI 95%: 11,7% – 29,2%) |
| 35 | không | 433 | 4.029.105 đ | 7.624.891 đ | 5.783.238 đ | 47,2% (CI 95%: 32,7% – 61,3%) | 30,3% (CI 95%: 14,7% – 44,7%) |
| 35 | có | 650 | 5.163.158 đ | 6.390.571 đ | 5.968.882 đ | 19,2% (CI 95%: 6,4% – 31,6%) | 13,5% (CI 95%: 3,8% – 23,5%) |
| 60 | tất cả | 1002 | 4.332.890 đ | 6.925.280 đ | 6.053.958 đ | 37,4% (CI 95%: 27,0% – 47,5%) | 28,4% (CI 95%: 20,0% – 37,2%) |
| 60 | không | 401 | 4.057.277 đ | 8.185.743 đ | 6.264.661 đ | 50,4% (CI 95%: 35,4% – 64,1%) | 35,2% (CI 95%: 23,0% – 49,3%) |
| 60 | có | 601 | 4.516.785 đ | 6.084.273 đ | 5.913.373 đ | 25,8% (CI 95%: 13,1% – 38,7%) | 23,6% (CI 95%: 11,4% – 35,7%) |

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
