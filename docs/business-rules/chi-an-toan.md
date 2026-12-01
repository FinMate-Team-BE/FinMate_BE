# Business rule: Chi an toàn và dự báo tiết kiệm (BR-SAFE)

| | |
|---|---|
| **Phiên bản** | 1.3 |
| **Ngày** | 30/11/2026 |
| **Trạng thái** | Chủ dự án đã chốt 5 quyết định (mục 9). Đã áp dụng vào code, **chưa triển khai** (mục 11) |
| **Phạm vi** | Chi tiêu cá nhân. Không áp dụng cho quỹ và ngân sách nhóm |

## 1. Hai con số phải tách riêng

| Con số | Trả lời | Căn cứ |
|---|---|---|
| **Chi an toàn** | Được chi tối đa bao nhiêu | Thu nhập trừ nghĩa vụ và tiết kiệm. **Không dùng khảo sát** |
| **Chi dự kiến** | Sẽ chi bao nhiêu, còn dư bao nhiêu | Chi tiêu thật; chưa đủ thì tạm dùng khảo sát |

**BR-SAFE-01.** Mức người dùng thường chi (khảo sát) không bao giờ được dùng làm mức họ được chi.

**BR-SAFE-02.** Mọi nơi hiện "chi an toàn" (trang chủ, widget, Ngân sách, Kế hoạch, Dự báo, đánh giá mua, agent) dùng **một** phép tính. Không nơi nào tự tính lại.

## 2. Bước 1: Quỹ sinh hoạt tự do của tháng (F)

> **F = A − B − C − D − E**

Tiền là số nguyên đồng. Phép chia làm tròn xuống. "Tháng" là tháng dương lịch theo giờ Việt Nam.

| Ký hiệu | Khoản | Nguồn trong FinMate | Quy tắc |
|---|---|---|---|
| **A** | Thu nhập thực nhận của tháng | `users.monthly_income_cents`; không có thì khoản thu định kỳ; không có nữa thì thu không đều mức thận trọng | BR-SAFE-03 |
| **B** | Trả nợ trong tháng | Khoản đi vay đến hạn trong tháng (kể cả quá hạn) trong sổ vay; khoản định kỳ trả góp | BR-SAFE-04 |
| **C** | Chi cố định | Khoản định kỳ chiều ra, chu kỳ tuần hoặc tháng, đang `Active` | BR-SAFE-05 |
| **D** | Khoản không đều, quy về tháng | Khoản định kỳ chu kỳ năm | BR-SAFE-06 |
| **E** | Tiết kiệm | Mục tiêu đang chạy; tỷ lệ để dành của phương pháp chính | BR-SAFE-07 |

**BR-SAFE-03 (thu nhập).** A là tiền **thực nhận**. Người có thu nhập không ổn định thì lấy số **nhỏ hơn** giữa thu nhập đã khai và mức thận trọng tính từ lịch sử (khi có lịch sử). Không có nguồn nào thì không tính được.

**BR-SAFE-04 (trả nợ).** Chỉ tính gốc còn lại của khoản **đi vay** có hạn đến hết tháng. Khoản cho vay không được cộng vào A. Khoản vay không có hạn không tính, nhưng phải nhắc người dùng đặt hạn. Một lần trả có cả trong sổ vay lẫn khoản định kỳ thì chỉ trừ một lần, ở cả B và phần "Phải trả" của trần (BR-SAFE-14), theo **một luật ghép chung** (`RepaymentMatcher`): mỗi khoản đi vay đến hạn, xét theo hạn tăng dần, ghép với **một** lần đến hạn chưa ghép của khoản trả góp có đúng số tiền và có cửa sổ trả quanh **ngày đến hạn gốc** của lần đó (sớm 3 ngày với khoản tuần, 14 ngày với khoản tháng, 60 ngày với khoản năm; trễ tới `forecast.overdueGraceDays`) chứa hạn khoản vay; ưu tiên lần gần hạn nhất, và lần đó không ghép được lần nữa. Khoản vay không ghép được là một lần trả riêng và được cộng. B xét các lần đến hạn trong tháng; trần xét các lần chi trước kỳ thu nhập kế tiếp. Lần quá hạn bị dời sang ngày mai trên dự báo vẫn ghép theo ngày gốc.

**BR-SAFE-05 (chi cố định).** Khoản hằng tháng tính đúng số tiền; khoản hằng tuần quy đổi `số tiền × 52 ÷ 12`. Tính cả kỳ đã trả và kỳ chưa trả trong tháng. Khoản đã nằm ở B không tính lại ở C.

**BR-SAFE-06 (khoản không đều).** Khoản hằng năm tính `số tiền ÷ 12` mỗi tháng. Khoản không đều chưa có trong hệ thống (quý, một lần) cần người dùng khai (xem BR-SAFE-25).

**BR-SAFE-07 (tiết kiệm).**
`E = lớn nhất của (tổng số cần góp mỗi tháng của các mục tiêu đang chạy; A × tỷ lệ để dành của phương pháp; số đã góp trong tháng)`.
Không cộng hai nguồn đầu để tránh trừ trùng. Áp dụng cho **mọi** kiểu phương pháp. Tỷ lệ lấy từ các khóa trong `agent.savingParamKeys` (admin cấu hình). Không có mục tiêu và phương pháp không có tỷ lệ thì dùng số người dùng khai.

**BR-SAFE-08 (thiếu tiền).** F < 0 thì không hiện mức chi an toàn; báo tháng này thiếu `−F` và chỉ rõ khoản nào lớn nhất.

## 3. Điều kiện: phải biết đủ các khoản trừ

**BR-SAFE-09.** Mỗi nhóm **B, C, D, E** có một trong ba trạng thái:

| Trạng thái | Nghĩa |
|---|---|
| `unknown` | Chưa khai. **Không được coi là 0** |
| `none` | Người dùng xác nhận "tôi không có" |
| `declared` | Có dữ liệu |

Nhóm có sẵn dữ liệu trong hệ thống được coi là `declared`, nhưng người dùng vẫn phải xác nhận danh sách đã đủ.

**BR-SAFE-10.** Còn nhóm nào `unknown`, hoặc không có A, thì **không** đưa con số gọi là "an toàn". Hiện lời nhắc bổ sung và liệt kê nhóm còn thiếu.

## 4. Bước 2: Chia theo ngày

Ký hiệu: `N` = số ngày của tháng; `R` = số ngày còn lại kể cả hôm nay; `S` = **chi sinh hoạt** đã ghi trong tháng, trước hôm nay.

**BR-SAFE-11 (định nghĩa S).** S là chi ròng **không gồm**: lần trả khoản định kỳ (dùng cùng bộ lọc với dự báo, `RecurringPaymentFilter`), trả nợ và cho vay, chuyển khoản nội bộ, góp mục tiêu; khoản hoàn tiền được trừ lại. Nếu không loại, chi cố định bị trừ hai lần (một lần ở C, một lần ở S). Hiện `GetDebitTotalAsync` (nguồn của chi an toàn) đã loại khoản vay mượn và chuyển khoản nội bộ nhưng **chưa** loại lần trả khoản định kỳ.

**BR-SAFE-26 (nhận ra lần trả khoản định kỳ).** Một giao dịch là lần trả của một khoản (nên không vào S và không vào thói quen chi tiêu) khi thỏa **một** trong ba:

1. **Đã liên kết:** có dòng còn hiệu lực trong `recurring_item_payments` trỏ tới khoản đó (người dùng đánh dấu đã trả, hoặc hệ thống đã khớp). Khoản đã huỷ không còn nằm ở C thì lần trả của nó vẫn tính vào S.
2. **Cùng người nhận:** tên cửa hàng trên giao dịch trùng tên người nhận của khoản (luật cũ).
3. **Khoản không ghi người nhận:** giao dịch cùng chiều, **cùng danh mục**, **đúng số tiền**, nằm trong cửa sổ trả quanh một kỳ đến hạn. Mỗi kỳ nhận tối đa một giao dịch; kỳ đã có liên kết thì không nhận thêm. Khoản không có danh mục thì không áp dụng.

Luật 3 cố ý chặt: lệch số tiền hoặc khác danh mục thì coi là chi thường; khi đó người dùng đánh dấu "đã trả" để dùng luật 1. Rủi ro còn lại: một khoản mua khác trùng cả danh mục, số tiền và thời gian sẽ bị coi là lần trả nếu kỳ đó chưa có lần trả nào.

Lý do thêm (30/11/2026): trên dữ liệu thử, khoản "tiền nhà" không ghi người nhận bị trừ ở C rồi trừ tiếp ở S, làm chi an toàn về 0 sai (trái tiêu chí nghiệm thu 2).

**BR-SAFE-12 (mức của ngày, đổi 30/11/2026).** Áp dụng cho **mọi** người dùng, đủ hay chưa đủ dữ liệu:

`Mức ngày = nhỏ nhất của (F ÷ N; (F − S) ÷ R)`

- Vế `F ÷ N` giữ mức một ngày không vượt phần chia đều cho cả tháng: tiền chưa chi (hoặc chưa ghi) của những ngày trước **không dồn** vào cuối tháng.
- Vế `(F − S) ÷ R` hạ mức khi đã chi nhiều, và giữ cho phần đã chi vượt vẫn ra số âm.
- Kết quả âm thì hiện 0 kèm thông báo đã vượt bao nhiêu.
- Mức của ngày được tính từ đầu ngày, không tụt theo khoản chi trong ngày.

**BR-SAFE-13 (đã gộp vào BR-SAFE-12).** Trước 30/11/2026 công thức này chỉ áp dụng khi chưa đủ dữ liệu; người đủ dữ liệu dùng `(F − S) ÷ R`. Lý do đổi: ngày cuối tháng toàn bộ phần chưa chi dồn vào một ngày (trên dữ liệu thử: 3.872.000 đ cho ngày 30/11, trong khi phần chia đều là 333.333 đ), và chữ "an toàn hôm nay" khiến người dùng hiểu đó là mức chi bình thường của một ngày. Điểm đánh đổi: ngày nào tiết kiệm được thì mức các ngày sau cũng không tăng quá `F ÷ N`. Định nghĩa "đủ chi tiêu thật" (BR-SAFE-23) vẫn dùng cho chi dự kiến (BR-SAFE-16) và BR-SAFE-21.

**BR-SAFE-27 (còn lại của tháng).** Cạnh mức ngày, khi có số "an toàn" và `F − S ≥ 0`, hiện riêng một dòng `Còn lại của tháng = F − S` (tính từ đầu ngày; có ngân sách tổng thì F đọc là G). Dòng này không được gọi là "an toàn" hay "nên chi".

## 5. Bước 3: Chặn theo tiền thật

**BR-SAFE-14.**
`Trần = (Số dư − Phải trả trước kỳ thu nhập kế tiếp − Tiết kiệm chưa cất − Dự phòng) ÷ Số ngày tới kỳ thu nhập kế tiếp`

- **Số dư:** tổng ví có bật "tính vào dự báo".
- **Phải trả:** khoản định kỳ chiều ra và khoản đi vay đến hạn trước kỳ thu nhập kế tiếp, kể cả quá hạn.
- **Tiết kiệm chưa cất:** `lớn nhất của (0; E − số đã góp trong tháng)`.
- **Dự phòng:** số người dùng đặt (`users.forecast_reserve_cents`), không đặt thì `forecast.reservePercentOfIncome` (mặc định 5%) × thu nhập.
- **Kỳ thu nhập kế tiếp:** lần thu định kỳ tới; không biết thì cuối tháng.

**BR-SAFE-15.** `Chi an toàn hôm nay = nhỏ nhất của (kết quả bước 2; lớn nhất của (0; Trần))`. Kết quả bước 2 âm thì giữ số âm.

## 6. Bước 4: Chi dự kiến và dự báo tiết kiệm

**BR-SAFE-16 (chi sinh hoạt dự kiến, L).** Đủ dữ liệu thì học từ lịch sử chi sinh hoạt. Chưa đủ thì `L = mức khảo sát − (C + D)`, chỉ để tham khảo. L ≤ 0 hoặc không có khảo sát thì không dự báo.

Lý do: câu khảo sát hỏi **tổng** chi mỗi tháng. Đem cả số đó làm chi hằng ngày rồi cộng thêm khoản định kỳ sẽ tính chi cố định hai lần. Phép trừ này là giả định, vì khảo sát không tách khoản cố định.

**BR-SAFE-17 (dự báo tiết kiệm).** `Dự kiến để dành = E + (F − L)`

- L < F: để dành được nhiều hơn kế hoạch.
- L > F: phần để dành **giảm** đúng bằng phần chi vượt; phải cảnh báo.
- Kết quả âm: dự báo thiếu tiền.

> Bản này sửa lại cách nói trong lần trao đổi đầu (`E + phần F chưa dùng`): cách đó không thể hiện được việc chi vượt làm giảm tiết kiệm.

**BR-SAFE-18.** Dự kiến để dành và L dựa trên khảo sát luôn ghi "tham khảo".

## 7. Ngôn từ trên giao diện

**BR-SAFE-19.** Chỉ dùng chữ "an toàn" cho kết quả của BR-SAFE-15 khi BR-SAFE-10 đã thỏa.

**BR-SAFE-20.** Cạnh con số phải xem được cách tính: A, B, C, D, E, F, S, số ngày, và mức nào đang chặn (bước 2 hay trần số dư).

**BR-SAFE-21.** Số dư còn lại (như `spendableCents` của `/forecast/spendable`) không được gọi là "có thể chi" khi BR-SAFE-10 chưa thỏa hoặc chưa đủ chi tiêu thật.

## 8. Ví dụ (số giả định, đã kiểm bằng máy)

A = 17.000.000; B = 2.000.000; C = 5.000.000; D = 6.000.000/năm ÷ 12 = 500.000; E = 3.000.000
**F = 6.500.000.** Tháng 30 ngày.

| # | Tình huống | Phép tính | Kết quả |
|---|---|---|---|
| V1 | Người mới, chưa chi | min(6.500.000 ÷ 30; 6.500.000 ÷ R), với mọi R ≤ 30 | **216.666** mỗi ngày |
| V2 | Đủ dữ liệu, ngày 11, S = 2.600.000, R = 20 | (6.500.000 − 2.600.000) ÷ 20 | **195.000** |
| V3 | Ghi thiếu, ngày 21, S = 5.000.000, R = 10 | min(216.666; 150.000) | **150.000** |
| V4 | Ngày 29, S = 7.000.000, R = 2 | (6.500.000 − 7.000.000) ÷ 2 | −250.000, hiện **0** và "đã vượt" |
| V5 | Trần số dư: số dư 4.000.000; phải trả 1.500.000; tiết kiệm chưa cất 1.000.000; dự phòng 850.000; còn 10 ngày | (4.000.000 − 1.500.000 − 1.000.000 − 850.000) ÷ 10 = 65.000; min(216.666; 65.000) | **65.000** |
| V6 | L = 5.000.000 | 3.000.000 + 1.500.000 | để dành **4.500.000** |
| V7 | L = 7.500.000 | 3.000.000 − 1.000.000 | để dành **2.000.000**, cảnh báo |
| V8 | L = 10.000.000 | 3.000.000 − 3.500.000 | **thiếu 500.000** |
| V10 | Đủ dữ liệu, còn 2 ngày, S = 2.000.000 | min(216.666; (6.500.000 − 2.000.000) ÷ 2 = 2.250.000) | **216.666**, kèm "Còn lại của tháng 4.500.000" |

## 9. Quyết định đã chốt (29/11/2026)

Chủ dự án chốt cả 5 theo đề xuất. Các quyết định dưới đây là một phần của luật.

**BR-SAFE-22 (ngân sách tổng, QĐ1).** Người dùng có ngân sách tổng tháng thì ngân sách là trần chi của cả tháng. Vì ngân sách đếm mọi khoản chi, quỹ dùng ở bước 2 là
`G = nhỏ nhất của (F; ngân sách tổng − B − C − D)`.
Không có ngân sách tổng thì `G = F`. Ở mục 4, `F` được đọc là `G`. `F`, `E` và dự báo tiết kiệm (mục 6) không đổi theo ngân sách. G < 0 xử lý như BR-SAFE-08, và nói rõ là ngân sách không đủ cho các khoản bắt buộc.

**BR-SAFE-23 (đủ chi tiêu thật, QĐ2).** "Đủ chi tiêu thật" khi **cả hai** điều sau đúng: có giao dịch ở ít nhất `forecast.minHistoryDays` (mặc định 30) ngày khác nhau trong `forecast.historyWindowDays`, tính trước hôm nay; **và** độ phủ dữ liệu không ở mức `poor`.

**BR-SAFE-24 (chưa khai đủ, QĐ3 và QĐ5).** Khi BR-SAFE-10 chưa thỏa: không hiện mức mỗi ngày; hiện danh sách nhóm còn thiếu và nút khai nhanh, mỗi nhóm có lựa chọn "tôi không có". Người dùng mới được hỏi ở một bước ngắn sau khảo sát đầu vào, và được phép bỏ qua. Người dùng cũ, hoặc người đã bỏ qua, thấy lời nhắc ở trang chủ.

**BR-SAFE-25 (khoản không đều, QĐ4).** Giai đoạn 1: nhóm D chỉ gồm khoản định kỳ chu kỳ **năm**, tính theo BR-SAFE-06. Khoản quý hoặc một lần chưa được hỗ trợ; trần số dư (BR-SAFE-14) chỉ giữ lại được phần nào khi khoản đó đã có trong dữ liệu và sắp đến hạn. Cách chia theo số tháng còn lại để giai đoạn 2.

| # | Ví dụ bổ sung | Phép tính | Kết quả |
|---|---|---|---|
| V9 | Như V1, có ngân sách tổng 12.000.000 | G = min(6.500.000; 12.000.000 − 2.000.000 − 5.000.000 − 500.000 = 4.500.000); 4.500.000 ÷ 30 | **150.000** |

## 10. Bằng chứng

Truy cập ngày 29/11/2026. **Chưa tìm thấy chuẩn khoa học hay quy định chung** cho "chi an toàn mỗi ngày" trong phạm vi đã tìm. Các nguồn là cách làm của sản phẩm, hướng dẫn thực hành và nghiên cứu về cách hỏi chi tiêu. Đợt tìm này ngắn, không phải tổng quan tài liệu đầy đủ.

Cách đọc: **A** = người viết (trợ lý AI) đọc trực tiếp phần chữ của văn bản gốc; **B** = đọc qua tác nhân phụ tải trang và tóm tắt; **C** = nguồn thứ cấp qua kết quả tìm kiếm. Trước khi trích vào báo cáo đồ án, người trong nhóm nên tự mở lại nguồn mức B và C.

| # | Nguồn | Nội dung liên quan | Hỗ trợ cho | Cách đọc | Giới hạn |
|---|---|---|---|---|---|
| S1 | [CFPB: Cash flow budget (servicemembers and veterans)](https://files.consumerfinance.gov/f/documents/cfpb_ymyg-servicemembers-tool_cash-flow-budget.pdf) | Ngân sách theo tuần: số dư đầu kỳ (tiền và tài khoản) + thu − chi (gồm trả nợ, quỹ khẩn cấp, hưu trí, nhà ở và tiện ích...) theo đúng tuần phát sinh; số dư cuối âm là không đủ chi | BR-SAFE-14 | A | Bản cho quân nhân Mỹ; không có mức chi mỗi ngày |
| S2 | [Quicken Simplifi: Understanding your spending plan](https://info.quicken.com/sim/understanding-your-spending-plan) | Bắt đầu từ thu nhập; trừ hóa đơn (gồm tiện ích, trả nợ), chi dự tính, chi khác và mục tiêu tiết kiệm | Bước 1 | B | Tài liệu sản phẩm; trang này không nêu công thức theo ngày hay vùng đệm |
| S3 | [The Penny Hoarder: PocketGuard review](https://www.thepennyhoarder.com/budgeting/pocketguard-review/) | Ví dụ thu 4.500, hóa đơn 2.800, tiết kiệm 400, còn 20 ngày ra khoảng 65 USD/ngày | Bước 1, 2 | C | Bài đánh giá; trang trợ giúp chính thức của PocketGuard đã thử trả HTTP 403. Chia theo ngày còn lại chỉ đúng khi dữ liệu chi đã đủ |
| S4 | [Monzo: What is left to spend](https://monzo.com/help/budgeting-overdrafts-savings/what-is-left-to-spend/) | Số còn được chi có tính các khoản sắp đến hạn | BR-SAFE-14 | B | Mô tả rất ngắn |
| S5 | [YNAB: Sinking funds](https://www.ynab.com/blog/what-is-a-sinking-fund) | Khoản không trả hằng tháng: chi phí chia cho số tháng đến hạn, để dành dần; chưa biết số thì ước lượng rồi chỉnh | BR-SAFE-06, 25 | B | BR-SAFE-06 chia 12 là **đơn giản hóa**, khác cách chia theo số tháng còn lại |
| S6 | [CFPB: Building an emergency fund](https://www.consumerfinance.gov/an-essential-guide-to-building-an-emergency-fund/) | Không đưa mức quỹ khẩn cấp chung; tùy hoàn cảnh | Dự phòng để người dùng chỉnh | B | Không ủng hộ riêng con số 5% |
| S7 | [Crossley & Winter, NBER: Asking Households about Expenditures](https://www.nber.org/chapters/c12666) | Tổng quan: thiết kế hỏi chi tiết theo nhóm thường cho tổng cao hơn hỏi gộp; thử nghiệm Winter (2004) ở Hà Lan cho thấy câu hỏi một lần bị khai thiếu, nhiều ở nhóm thu nhập trung bình; không chắc chia nhỏ luôn tốt hơn | BR-SAFE-01, 16, 18 | A | Không nghiên cứu ở Việt Nam |
| S8 | [Hurd & Rohwedder (2009)](https://pmc.ncbi.nlm.nih.gov/articles/PMC2967775) | Câu hỏi tổng chi trong HRS 1995: trung vị 1.000 USD so với 1.224 USD của khảo sát chi tiết CEX; trung bình 1.252 so với 1.738 | Như S7 | B | Người cao tuổi ở Mỹ; so giữa hai khảo sát, không phải với chi thật |
| S9 | [NSO: KSMS 2024](https://nso.gov.vn/tin-tuc-thong-ke/2025/05/thong-cao-bao-chi-ket-qua-khao-sat-muc-song-dan-cu-nam-2024/) | Chi bình quân đầu người ở thành thị gần 3,8 triệu/tháng; hộ thành thị 3,4 người | Chỉ để tham chiếu | B | Trung bình đầu người; **không dùng trong công thức** |
| S10 | [NSO: KSMS 2025](https://www.nso.gov.vn/wp-content/uploads/2026/07/Thong-cao-bao-chi-ksms2025.pdf) | Thu nhập bình quân đầu người 6,0 triệu/tháng | Chỉ để tham chiếu | A | Không thấy số chi tiêu trong phần chữ trích được |

### Quy tắc nào là lựa chọn thiết kế của FinMate (các nguồn trên không quy định)

| Quy tắc | Lý do chọn |
|---|---|
| BR-SAFE-07 lấy số lớn nhất giữa mục tiêu và tỷ lệ phương pháp | Tránh trừ trùng |
| BR-SAFE-09, 10 ba trạng thái và không hiện số khi thiếu | Khoản chưa khai mà coi là 0 làm mức an toàn cao giả |
| BR-SAFE-13 chia cả tháng khi chưa đủ dữ liệu | Lỗi thật 29/11/2026: lương cả tháng dồn vào 2 ngày cuối ra 8.500.000 ₫/ngày |
| BR-SAFE-15 lấy số nhỏ hơn giữa kế hoạch và trần số dư | Ghép cách tính từ thu nhập (S2) với cách nhìn tiền thật (S1, S4) |
| BR-SAFE-16 khảo sát trừ chi cố định | Tránh tính chi cố định hai lần |
| BR-SAFE-05, 06 hệ số quy đổi tuần và năm | Phép quy đổi trung bình |
| BR-SAFE-22 đến 25 | Quyết định của chủ dự án ngày 29/11/2026 |

## 11. Trạng thái áp dụng (29/11/2026)

Đã áp dụng vào code trên nhánh `dev/tuan` (backend và app). **Chưa triển khai** lên máy chủ đang chạy. Phép tính nằm ở `backend/FinMate.Application/SafeSpend/`; kế hoạch và lý do ở `docs/superpowers/plans/2026-11-29-safe-to-spend-br.md`.

| Khoảng cách cũ | Đã xử lý |
|---|---|
| G1, G2, G3: công thức riêng, dùng khảo sát, không trừ B, C, D | Thay bằng `SafeSpendService`; công thức cũ đã xóa |
| G4: mục tiêu chỉ tính với một số phương pháp | Tính cho mọi phương pháp, cộng tỷ lệ phương pháp và số người dùng khai |
| G5: không có trạng thái chưa khai | Bảng `user_cost_declarations`, `GET/PUT /api/v1/me/cost-declarations` (dữ liệu sai trả 400 `VALIDATION_ERROR`) |
| G6: chi khảo sát tính trùng chi cố định | Dự báo dùng khảo sát trừ (C + D); phương pháp `mean_dow_income_sumband_survey_v5` |
| G7: chưa có dự báo tiết kiệm | `expectedSavingCents`, kèm cờ tham khảo |
| G8: chưa chống trùng sổ vay và trả góp | Trừ một lần khi bằng đúng số tiền và hạn nằm trong cửa sổ trả; cảnh báo `possible_duplicate_debt` |
| G9: `/forecast/spendable` có số mỗi ngày riêng | Không vượt số của phép tính chung; bằng 0 khi không có số |

### Cách hiểu đã chọn khi viết code (luật không nói tới)

- Khoản định kỳ chiều ra có tổng số kỳ là trả góp (nhóm B).
- Mục tiêu không có hạn không đóng góp vào số cần góp mỗi tháng.
- Giao dịch bị loại khỏi dự báo vẫn tính vào S.
- "Thu nhập không ổn định" lấy theo lời người dùng: ghi đè trong hồ sơ, không có thì tín hiệu `income_variable` của khảo sát.
- Dự phòng mặc định tính trên A (thu nhập thực nhận dùng cho phép tính), không phải riêng số tự khai.
- `/me/spendable.spendableCents` giữ nghĩa cũ (thu nhập tự khai − đã chi − để dành), không phải số "an toàn".

### Điểm còn mở

- **BR-SAFE-14, tiền góp mục tiêu:** góp mục tiêu trong FinMate chỉ ghi sổ, không tạo giao dịch nên số dư ví không giảm. Trần đang coi phần đã góp là đã cất ra ngoài. Nếu tiền đó thật ra vẫn nằm trong ví được tính, trần cao hơn thực tế đúng bằng số đã góp trong tháng.
- **K6:** L = khảo sát − (C + D), không trừ B. Người có trả góp có thể đã gộp nó vào câu trả lời khảo sát.

## 12. Tiêu chí nghiệm thu khi áp dụng

1. V1–V9 là test tự động, ra đúng từng đồng.
2. Một hóa đơn định kỳ đã trả không làm mức chi an toàn giảm thêm lần nữa.
3. Còn một nhóm `unknown` thì không API nào trả số gọi là "an toàn".
4. Trang chủ, widget, Ngân sách, Kế hoạch, Dự báo hiện cùng một số mỗi ngày.
5. Kịch bản lỗi thật: thu nhập 17 triệu, không giao dịch, ngày 29/11, không bao giờ ra 8.500.000 ₫.
6. Đổi cách tính dự báo thì đặt tên phương pháp mới trong `ForecastMethods` và cập nhật `forecast-cashflow-api.md`.

## 13. Lịch sử thay đổi

| Phiên bản | Ngày | Nội dung |
|---|---|---|
| 0.1 | 29/11/2026 | Bản đầu: công thức, ví dụ, bằng chứng, khoảng cách so với code, 5 quyết định mở |
| 1.0 | 29/11/2026 | Chủ dự án chốt 5 quyết định: thêm BR-SAFE-22 đến 25 và ví dụ V9 |
| 1.1 | 29/11/2026 | Áp dụng vào code: mục 11 thành trạng thái áp dụng, ghi các cách hiểu đã chọn và điểm còn mở |
| 1.2 | 30/11/2026 | Thêm BR-SAFE-26: nhận ra lần trả theo liên kết, và cho khoản không ghi người nhận |
| 1.3 | 30/11/2026 | Chủ dự án chốt: mức ngày không vượt `F ÷ N` với mọi người dùng (BR-SAFE-13 gộp vào 12); thêm BR-SAFE-27 và ví dụ V10 |
