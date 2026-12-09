# Phase 113 — backtest v6 so với v3, tập phát triển

Đặc tả bộ sinh 2.0 (`docs/evaluation/forecast-backtest-generator-spec.md`), mọi lựa chọn và tiêu chí chốt ở commit `9aed87ec`, trước dòng code đầu tiên.
Hạt 20261127 (tập phát triển). **Tập kiểm tra (20261128) chưa chạy.**

## Các lượt

| Thư mục | Mô hình | Kịch bản | Khảo sát (b, σ, bảng) | p liên kết tay |
|---|---|---|---|---|
| `dev-v3` | v3 | K0–K6, K5h, K10–K14 | −0,10; 0,30; ×1 | 0,5 |
| `dev-v6` | v6 | như trên | −0,10; 0,30; ×1 | 0,5 |
| `dev-v6-s1` | v6 | K6, K10 | −0,25; 0,50; ×1 | 0,5 |
| `dev-v6-s2` | v6 | K6, K10 | +0,15; 0,30; ×1 | 0,5 |
| `dev-v6-s3` | v6 | K6, K10 | −0,10; 0; ×1 | 0,5 |
| `dev-v6-s4` | v6 | K6, K10 | −0,10; 0,30; ×0,8 | 0,5 |
| `dev-v6-s5` | v6 | K6, K10 | −0,10; 0,30; ×1,2 | 0,5 |
| `dev-v6-s6` | v6 | K12 | −0,10; 0,30; ×1 | 0 |

`pair-*.md`: `--compare-pair dev-v3 <lượt>`, tiêu chí đặc tả §13.

## Kiểm tất định

- Lượt mặc định (K0–K6, K5h, v3): 5 CSV giống từng byte `phase97/dev-after-review` (`cmp`).
- `dev-v3` bỏ dòng K10–K14: 5 CSV giống từng byte `phase97/dev-after-review`.
- Test ghim SHA-256 của lượt nhỏ (`BacktestGoldenTests`), lấy trên `main` @ 1b2d2ea7.
- v6 = v3 từng dòng trên K0–K5h (balance, band, flexible, income, effects, peruser). Trên K6, v6 chỉ khác v3 ở mốc thiếu lịch sử không ngân sách (`CohortTests`).

## Kết quả theo tiêu chí

- **C1 (đủ lịch sử) không đạt**, 45/234 ô.
  - K11, K12, K13: MAE của v6 tốt hơn nhiều (gộp hồ sơ, tầm 14: −9,4%, −9,4%, −4,0%), nhưng tỉ lệ nằm trong dải đổi quá 2 điểm. Ví dụ K11 tầm 7: 60,5% → 48,1%, đúng bằng mức của K0. Tiêu chí lấy giá trị tuyệt đối nên giảm cũng tính là trượt.
  - Freelancer ở K11–K13, tầm 7 và 14: MAE của v6 kém hơn (cận trên +3,8% đến +1,2%).
  - K14, tầm 30: family và small_trader có |thiên lệch| tăng +3,8% và +2,0% quy mô.
  - K0–K6, K5h, K10: hiệu đúng 0.
- **C2 (tầm 14):**

  | Kịch bản | Kết luận | Hiệu MAE (CI) |
  |---|---|---|
  | K10 | kém hơn | +6,3% (+2,6% – +11,2%) |
  | K11 | tốt hơn | −9,4% |
  | K12 | tốt hơn | −9,4% |
  | K13 | tốt hơn | −4,0% |
  | K14 | tốt hơn | −0,2% (−0,3% – −0,1%) |

- **C3 (thiếu lịch sử) không đạt** cho cả K6 và K10, ở mọi tầm và mọi phương án nhạy S1–S5.
  - Gộp hồ sơ, tầm 14: K6 +9,9% (CI +3,0% – +19,7%); K10 +8,5% (+3,2% – +15,2%).
  - Hồ sơ tệ nhất: family +27% và small_trader +22–23% (K6, tầm 14).
- **C4 (K10, tầm 14, không ngân sách):**
  - Tuổi 0: v6 ≈ v3 = B0 (hiệu −0,4%).
  - Tuổi 7–21: v6 kém v3 từ +27% tới +50%, và kém cả B0.
  - Tuổi 30: v6 kém v3 +13,9%.
  - Tuổi 35–60: bằng nhau.
- **Kết luận chung:** v6 không đạt trên tập phát triển.

## Vì sao (đã kiểm, không phải lỗi bộ sinh)

- **Nhánh khảo sát chiếu chi linh hoạt thấp.** Bias chi linh hoạt K10 tầm 14 là −30,4% với v6, so với −25,0% với v3. Chẩn đoán tạm (không commit) trên K10 thế giới 3:
  - Engine dùng đúng mức "khảo sát − chi cố định" (BR-SAFE-16).
  - Khoảng trả lời rất thô: người chi thật 10–13 triệu, khai thấp 10%, thường rơi vào B (7,5 triệu).
  - Trừ 4–5 triệu chi cố định thì còn 2–3 triệu cho chi linh hoạt, trong khi chi thật 7–9 triệu. Sai số của khoảng dồn hết vào phần còn lại.
- **Tiểu thương:** T theo quyết định 2 không gồm tiền nhập hàng, nhưng tiền nhập hàng vẫn là chi thật, nên thiếu hụt lớn nhất.
- **Khoản gửi tiết kiệm và góp quỹ** là khoản định kỳ chi ra trong chế độ đáp án. Engine trừ chúng khỏi mức khảo sát, dù T (quyết định 2) không gồm chúng.
- **K11–K13:** v3 không nhận ra lần trả không ghi người nhận, nên vừa chiếu khoản đó vừa tính nó vào chi linh hoạt (tính hai lần). v6 khớp bằng luật 3 (cùng danh mục, đúng số tiền, trong cửa sổ) nên trở về đúng mức của K0.
- **K12 = K11 từng đồng, và S6 (p = 0) cũng vậy.** Liên kết trả không thêm gì, vì luật 3 đã bắt được lần trả đúng số tiền. Thiết kế này không đo được giá trị của liên kết. Liên kết chỉ có ích khi số tiền đổi (K13), mà K13 không có liên kết.
- **K14:** lần mua trùng làm v6 mất ít. Nhưng v3 lại tính hai lần khoản gửi xe không ghi người nhận, nên tổng thể v6 vẫn hơn một chút.

Không có lỗi thật ở bộ sinh, nên đặc tả giữ 2.0 và không chỉnh tham số nào.
