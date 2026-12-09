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
| Thế giới / dòng kết quả | 100 / 109500 |
| Kịch bản | K12 |
| Khảo sát giả (đặc tả §10, giả định) | b = -0,10, σ = 0,30, bảng quy đổi ×1,00 |
| Liên kết trả đánh dấu tay (đặc tả §11, giả định) | p = 0,00 |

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
| K12 K11 + liên kết trả | 7 | 3.293.181 đ (36500) | 3.293.181 đ (36500) | — |
| K12 K11 + liên kết trả | 14 | 4.672.955 đ (36500) | 4.672.955 đ (36500) | — |
| K12 K11 + liên kết trả | 30 | 7.269.081 đ (36500) | 7.269.081 đ (36500) | — |

Mốc bị ảnh hưởng: đoạn [T, T+h] chứa một ngày sự kiện của kịch bản (với K6: mọi mốc 14–75 ngày sau ngày bắt đầu). So với đối chứng: MAE kịch bản / MAE đối chứng − 1 trên cùng (người, mốc, tầm).

## 3. Theo hồ sơ (K0 đối chứng, tầm 14, chế độ đáp án)

| Hồ sơ | n | MAE mô hình | Thiên lệch | % quy mô | Tốt hơn B-hold | Tốt hơn B-mean30 | Tốt hơn B-naive | Trong dải |
|---|---|---|---|---|---|---|---|---|

## 4. Theo mức tin cậy mô hình tự báo (chế độ đáp án, tầm 14, mọi kịch bản gộp theo từng kịch bản)

| Kịch bản | Tin cậy | n | MAE | % quy mô |
|---|---|---|---|---|
| K0 đối chứng | normal | 0 | — | — |
| K0 đối chứng | low | 0 | — | — |
| K6 người dùng mới | normal | 0 | — | — |
| K6 người dùng mới | low | 0 | — | — |

## 5. Dải thận trọng–lạc quan theo tầm (chế độ đáp án, mọi hồ sơ)

Dải của engine (Phase 97, `NetFlowBand`) = dự kiến ± 0,6745·σ_L, σ_L² = σ²L + σ²L²/n, với σ² là phương sai phần dư của dòng tiền linh hoạt ròng mỗi ngày (thu linh hoạt − chi linh hoạt) quanh mức trung bình theo thứ, L = số ngày tính cả hôm nay, n = số ngày lịch sử; khoản cho vay đến hạn chỉ cộng vào đường lạc quan. Dưới `minHistoryDays` engine giữ dải cũ (cộng P75/P25 chi theo từng ngày). Dải P25–P75 đúng nghĩa sẽ chứa khoảng 50%.

| Kịch bản | Tầm | n | Tỉ lệ nằm trong dải | Rộng trung bình | Rộng trung vị |
|---|---|---|---|---|---|
| K12 K11 + liên kết trả | 7 | 36500 | 48,1% (CI 95%: 45,8% – 50,2%) | 4.781.492 đ | 2.464.481 đ |
| K12 K11 + liên kết trả | 14 | 36500 | 46,2% (CI 95%: 44,1% – 48,4%) | 6.788.302 đ | 3.571.868 đ |
| K12 K11 + liên kết trả | 30 | 36500 | 45,3% (CI 95%: 43,1% – 47,3%) | 10.500.007 đ | 5.776.708 đ |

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
| K12 K11 + liên kết trả | 7 | affected | 36500 | 52,7% (CI 95%: 39,4% – 68,5%) | -0,8% |
| K12 K11 + liên kết trả | 7 | all | 36500 | 52,7% (CI 95%: 38,1% – 68,2%) | -0,8% |
| K12 K11 + liên kết trả | 14 | affected | 36500 | 40,8% (CI 95%: 30,3% – 53,4%) | -0,9% |
| K12 K11 + liên kết trả | 14 | all | 36500 | 40,8% (CI 95%: 30,4% – 54,0%) | -0,9% |
| K12 K11 + liên kết trả | 30 | affected | 36500 | 30,9% (CI 95%: 21,9% – 40,8%) | -1,0% |
| K12 K11 + liên kết trả | 30 | all | 36500 | 30,9% (CI 95%: 22,9% – 40,3%) | -1,0% |

Thu không định kỳ = khoản thu không phải khoản thu định kỳ của đáp án, không vay, không hoàn. Thiên lệch âm: mô hình chiếu ít hơn thực tế. Trước Phase 97 mô hình không chiếu khoản nào (thiên lệch −100%).

## 6c. Theo nhóm lịch sử (chế độ đáp án, tầm 14, mọi hồ sơ)

Thiếu lịch sử: dưới `forecast.minHistoryDays` ngày có giao dịch trong cửa sổ lịch sử, do harness đếm như nhau cho mọi mô hình (đặc tả 2.0 §13). Tốt hơn baseline = 1 − ΣMAE mô hình / ΣMAE baseline, CI bootstrap theo người.

| Kịch bản | Nhóm | n | MAE mô hình | Tốt hơn B-hold | Tốt hơn B0 | Trong dải |
|---|---|---|---|---|---|---|
| K12 K11 + liên kết trả | đủ | 36500 | 4.672.955 đ | 36,6% (CI 95%: 27,0% – 46,9%) | 26,0% (CI 95%: 19,1% – 33,6%) | 46,2% |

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
