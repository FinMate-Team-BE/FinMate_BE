# Đánh giá 38 business rule dòng tiền với FinMate hiện tại

Ngày 30/11/2026. Đối chiếu bằng cách **đọc code** backend (nhánh `dev/tuan`) và tìm kiếm trong app Flutter. Chưa chạy thử từng quy tắc trên máy. Chưa sửa code nào cho đợt đánh giá này.

## 1. Tóm tắt

| Kết quả | Số quy tắc | Mã BR |
|---|---|---|
| Đã có | 17 | 03, 07, 08, 09, 10, 11, 22, 24, 25, 26, 27, 29, 31, 32, 33, 34, 38 |
| Có một phần | 10 | 01, 02, 05, 06, 19, 20, 23, 30, 35, 37 |
| FinMate cố ý làm khác | 2 | 04, 28 |
| Chưa có | 3 | 12, 21, 36 |
| Ngoài phạm vi (kinh doanh) | 6 | 13–18 |

Phần dòng tiền cốt lõi (phân biệt thu chi thật với tiền chỉ đổi chỗ, hoàn tiền, chuyển ví, sổ vay, chống trùng) đã làm kỹ. Chỗ thiếu lớn nhất là **tài sản ròng**, và **lãi khi trả nợ** đang tính chưa đúng.

## Cập nhật 30/11/2026: đã làm đợt 1

Các bảng bên dưới ghi trạng thái **trước** đợt 1. Sau đợt 1 (trên `dev/tuan`, chưa triển khai):

- **BR-23:** ghi trả hoặc gắn giao dịch vào khoản vay đều khai được phần lãi (`interestCents`, xem [loans-api.md](../loans-api.md)). Còn thiếu: khai lãi khi xác nhận nháp kèm khoản vay.
- **BR-37 (và BR-02):** server chỉ nhận ngày từ 01/01/2000 tới hết ngày mai (giờ VN) cho tạo, sửa, chuyển khoản, hoàn tiền và sổ vay.
- **BR-30:** lỗi chi âm ở `period-summary` đã được test xác nhận và đã sửa. Tab Quý vẫn chưa có (đợt 2).

## Cập nhật 30/11/2026: đã làm đợt 2

Đã gộp vào `dev/tuan`, **chưa triển khai** và chưa xem thử trên điện thoại.

- **BR-19, 20, 21:** `GET /api/v1/me/net-worth` và màn Tài sản ròng ([net-worth-api.md](../net-worth-api.md)). Tính mọi ví; không cộng mục tiêu tiết kiệm, quỹ nhóm, lãi chưa trả. Khoản nợ ghi cả ở sổ vay lẫn trả góp chỉ trừ một lần khi khớp đúng một kỳ trả góp (và đúng hạn) hoặc khớp toàn bộ số còn lại. Chưa có tài sản khác (sổ tiết kiệm, vàng, bất động sản) và thẻ tín dụng.
- **BR-12:** `savingRatePercent` ở báo cáo tháng và theo kỳ; không có thu thì null (app hiện N/A).
- **BR-05, 06:** `cashFlow.totalInflowCents`, `totalOutflowCents`; vào − ra = `netCents`. Không cần migration.
- **BR-30:** thêm tab Quý. **Còn mở:** server so với khoảng liền trước dài bằng quý đang xem (giống tab Năm) nên không phải lúc nào cũng đúng quý lịch trước, dù nhãn ghi "so với quý trước". Tab Quý và Năm chỉ xem kỳ hiện tại.

## 2. Từng quy tắc

### Giao dịch và dòng tiền

| BR | Kết quả | FinMate đang làm | Còn thiếu hoặc khác |
|---|---|---|---|
| 01 Phân loại | Một phần | Ba loại `Debit`, `Credit`, `Transfer`. Vay, cho vay, trả nợ nhận ra qua danh mục `loan` và sổ vay (chiều đi vay/cho vay × giải ngân/trả) | Không phải 6 loại riêng. Tiền vay về mà người dùng không gắn `loan` thì bị tính là **thu nhập** |
| 02 Kiểm tra số tiền | Một phần | Số tiền > 0 và có trần; ví phải thuộc người dùng; loại hợp lệ | Server **không kiểm ngày giao dịch** (xem BR-37) |
| 03 Trạng thái | Đã có | `Draft` và `Confirmed`; chỉ `Confirmed` vào số dư, báo cáo | Không có `Cancelled`, `Failed`: nháp bị bỏ thì xóa. Với sổ cá nhân vậy là đủ |
| 04 Số dư tài khoản | Làm khác | Số dư lưu sẵn, cộng trừ theo từng giao dịch. Thông báo ngân hàng mới nhất có số dư thì **lấy số ngân hàng** | Không lưu số dư đầu kỳ nên không kiểm lại được công thức. **Không có chức năng điều chỉnh, đối soát số dư** (ví tiền mặt lệch thì không sửa được bằng một bút toán rõ ràng) |
| 05, 06 Tổng tiền vào, ra | Một phần | `cashFlow` tách vay vào/ra, quỹ nhóm, chuyển ví (khi xem một ví), cùng thu và chi | Không có sẵn hai con số **tổng vào** và **tổng ra** |
| 07 Dòng tiền thuần | Đã có | `cashFlow.netCents` tính thẳng từ biến động số dư; xem mọi ví thì chuyển nội bộ bù về 0 | |
| 08 Chuyển nội bộ | Đã có | `Transfer` không vào thu chi; ràng buộc ở cơ sở dữ liệu | Nên sửa luật: **phí chuyển** là khoản chi thật, nên tổng tài sản giảm đúng bằng phí |

### Thu chi

| BR | Kết quả | FinMate đang làm | Còn thiếu hoặc khác |
|---|---|---|---|
| 09 Tổng thu | Đã có | Loại vay mượn, chuyển ví, hoàn tiền, cặp đảo | Phụ thuộc việc gắn đúng `loan` (BR-01) |
| 10 Tổng chi | Đã có | Loại chuyển ví, cho vay, trả gốc; lãi tách ra thì vào chi | Xem lỗ hổng lãi ở BR-23 |
| 11 Thu nhập còn lại | Đã có | Báo cáo trả thu − chi | |
| 12 Tỷ lệ tiết kiệm | **Chưa có** | Không thấy trường hay màn hình nào | Đủ dữ liệu để thêm ngay. Khác với khoản "tiết kiệm E" của chi an toàn: E là kế hoạch, BR-12 là kết quả thật |

### Doanh thu và lợi nhuận (BR-13 đến 18): đề xuất không đưa vào

FinMate là tài chính **cá nhân**. Hệ thống không có đơn bán hàng, chiết khấu, hàng trả lại, giá vốn hay thuế kinh doanh, nên không có nguồn dữ liệu cho cả 6 công thức. Nếu muốn phục vụ hộ kinh doanh thì đó là một phân hệ riêng. Trong tài liệu đồ án nên ghi "ngoài phạm vi".

### Tài sản và nợ

| BR | Kết quả | FinMate đang làm | Còn thiếu hoặc khác |
|---|---|---|---|
| 19 Tổng tài sản | Một phần | Cộng số dư ví (ngân hàng, ví điện tử, tiền mặt); khoản cho vay có trong sổ vay | Không có sổ tiết kiệm, đầu tư, bất động sản. **Không được cộng mục tiêu tiết kiệm**: góp mục tiêu chỉ ghi sổ, tiền vẫn nằm trong ví |
| 20 Tổng nợ | Một phần | Gốc còn lại của khoản đi vay; số còn lại ước tính của khoản trả góp | Chưa có tổng gộp. **Không có loại tài khoản thẻ tín dụng**, nên chi bằng thẻ và dư nợ thẻ không được theo dõi |
| 21 Tài sản ròng | **Chưa có** | | Làm được từ dữ liệu đang có |
| 22 Dư nợ gốc | Đã có | Gốc và đã trả lưu trên khoản vay, có ràng buộc đã trả ≤ gốc | |
| 23 Tách gốc và lãi | **Một phần, có lỗ hổng** | Chỉ tách lãi khi số trả **vượt** gốc còn lại và nằm trong lãi tạm tính. Lãi trả đi vào chi, lãi nhận vào thu | Trả góp ngân hàng hằng kỳ (gốc + lãi, nhỏ hơn dư nợ) bị **tính toàn bộ là gốc**. Dư nợ giảm nhanh hơn thật và chi phí lãi bị mất. Không có ô nhập phần lãi (`LoanEntryInput` chỉ có số tiền) |
| 24 Khoản phải thu | Đã có | Gốc cho vay − đã thu, theo từng khoản và tổng "người khác nợ tôi"; có xóa nợ | |

### Ngân sách, định kỳ, hoàn tiền

| BR | Kết quả | FinMate đang làm | Còn thiếu hoặc khác |
|---|---|---|---|
| 25 Ngân sách còn lại | Đã có | Hạn mức − chi thực của danh mục trong kỳ | Chỉ có kỳ **tháng** |
| 26 Tỷ lệ sử dụng | Đã có | App hiện "% đã dùng" | Hạn mức bắt buộc > 0 nên không xảy ra trường hợp N/A |
| 27 Cảnh báo | Đã có | Hai ngưỡng và vượt mức, chạy ngay khi có giao dịch; nháp không tính | |
| 28 Giao dịch định kỳ | Làm khác | Chu kỳ tuần, tháng, năm. **Không tự tạo giao dịch**: khi tiền thật đi qua thì khớp vào kỳ đó | Không có chu kỳ ngày. Nên **sửa luật** thay vì sửa hệ thống: tự tạo giao dịch sẽ trùng với thông báo ngân hàng |
| 29 Hoàn tiền | Đã có | Liên kết khoản gốc, trừ vào danh mục gốc, không phải thu nhập | FinMate cho phép hoàn tiền **không có khoản gốc** (khi người dùng không tìm được); luật của bạn bắt buộc liên kết |

### Phân tích, báo cáo

| BR | Kết quả | FinMate đang làm | Còn thiếu hoặc khác |
|---|---|---|---|
| 30 Báo cáo theo kỳ | Một phần | App có Ngày, Tuần, Tháng, Năm | Thiếu **Quý** (API nhận khoảng ngày bất kỳ nên chỉ cần thêm ở app). **Nghi lỗi:** báo cáo tháng chặn tổng chi không âm, còn `period-summary` (Ngày, Tuần, Năm) cộng thẳng, nên ngày chỉ có hoàn tiền có thể ra **chi âm** |
| 31 Chi theo danh mục | Đã có | Số tiền và phần trăm từng danh mục | Chỉ theo tháng |
| 32 Tăng trưởng | Đã có | % đổi của chi và thu; kỳ trước bằng 0 thì không tính | Chưa tính cho phần chênh lệch thu − chi |
| 33 Số dư dự báo | Đã có, kỹ hơn luật | Cộng thu định kỳ và không định kỳ; trừ hóa đơn, khoản vay **và chi sinh hoạt hằng ngày**; không đếm lại khoản đã trả | **Nên sửa luật.** Công thức viết đúng như BR-33 bỏ sót chi sinh hoạt chưa lên lịch, nên số dư dự báo cao giả. Đây cùng loại lỗi với con số "chi an toàn 8.500.000 ₫/ngày" ngày 29/11 |

### Toàn vẹn dữ liệu

| BR | Kết quả | FinMate đang làm | Còn thiếu hoặc khác |
|---|---|---|---|
| 34 Chống trùng | Đã có | App gửi mã chống trùng khi tạo giao dịch; thông báo ngân hàng so theo nội dung; khoản nghi trùng được hỏi Gộp hay Không trùng | |
| 35 Đảo giao dịch | Một phần | Có đảo giao dịch; xóa là **xóa mềm**; không cho xóa khoản chi đã có hoàn tiền | Chỉ đảo được **khoản chi**. Người dùng vẫn xóa được giao dịch đã xác nhận (dữ liệu còn trong DB nhưng không hiện). Với sổ cá nhân, giữ xóa mềm là hợp lý; nên nới luật |
| 36 Tiền tệ | **Chưa có** | Chỉ VND; giao dịch không có cột tiền tệ | Không thấy code nhận ra ngoại tệ trong thông báo. **Chưa chạy thử** thông báo ghi USD sẽ bị đọc thành gì |
| 37 Ngày giao dịch | Một phần | Báo cáo dùng ngày giao dịch, tách khỏi ngày tạo | Validator tạo, sửa, chuyển khoản **không có luật nào cho ngày**: theo code, thiếu ngày sẽ thành năm 0001, và ngày xa trong tương lai vẫn được nhận. App có giới hạn ở ô chọn ngày, server thì không |
| 38 Nhất quán dữ liệu | Đã có | Một lần lưu cho mọi thay đổi liên quan, khóa chống ghi đè, ràng buộc ở cơ sở dữ liệu | |

## 3. Đề xuất theo thứ tự

### Đợt 1: sửa chỗ có thể làm sai số tiền

| # | Việc | BR | Cỡ việc (ước lượng) |
|---|---|---|---|
| 1 | Cho nhập phần **lãi** khi ghi trả nợ (gốc + lãi = số trả); lãi thành khoản chi hoặc thu riêng | 23, 10 | Vừa: API, sổ vay, màn ghi trả. Không nhập thì giữ cách cũ |
| 2 | Server kiểm ngày giao dịch: bắt buộc có, không quá hôm nay + 1, không quá cũ | 37, 02 | Nhỏ |
| 3 | Xác nhận lỗi chi âm ở `period-summary` bằng test, rồi dùng chung phép cộng với báo cáo tháng | 30 | Nhỏ |

### Đợt 2: thêm tính năng từ dữ liệu đã có

| # | Việc | BR | Cỡ việc |
|---|---|---|---|
| 4 | Màn **Tài sản ròng**: số dư ví + người khác nợ tôi − tôi đang nợ − trả góp còn lại. Không cộng mục tiêu tiết kiệm; khoản vay trùng kỳ trả góp chỉ tính một lần (dùng lại cách chống trùng của chi an toàn) | 19, 20, 21 | Vừa |
| 5 | **Tỷ lệ tiết kiệm** trong Báo cáo; thu bằng 0 thì hiện N/A | 12 | Nhỏ |
| 6 | Hiện **tổng tiền vào, tổng tiền ra** cạnh dòng tiền | 05, 06 | Nhỏ |
| 7 | Thêm tab **Quý** | 30 | Nhỏ |

### Đợt 3: cần thiết kế trước

| # | Việc | BR | Ghi chú |
|---|---|---|---|
| 8 | **Điều chỉnh số dư** bằng một bút toán riêng, không tính là thu hay chi | 04 | Cần quyết định cách hiện trong báo cáo và dòng tiền |
| 9 | **Thẻ tín dụng** như một khoản nợ | 20 | Việc lớn: chi bằng thẻ là chi phí, trả thẻ là chuyển tiền, không phải chi lần hai |
| 10 | Nhận ra thông báo **ngoại tệ** và để nháp hỏi số tiền VND | 36 | Chạy thử trước. Không đề xuất làm đa tiền tệ đầy đủ |

### Không đề xuất làm

BR-13 đến 18; đa tiền tệ có tỷ giá; tự tạo giao dịch định kỳ; tài khoản đầu tư và bất động sản (nếu cần cho tài sản ròng, bắt đầu bằng một ô "tài sản khác" nhập tay).

## 4. Chỗ nên chỉnh trong tài liệu business rule của bạn

| BR | Đề xuất chỉnh |
|---|---|
| 03 | Trạng thái là Nháp và Đã xác nhận; bỏ nháp = xóa |
| 04 | Số dư ngân hàng báo (khi mới nhất) là nguồn đúng; công thức dùng để đối chiếu |
| 08 | Tổng tài sản không đổi, **trừ phí chuyển** |
| 28 | Giao dịch định kỳ là **dự kiến**, được khớp với giao dịch thật; không tự tạo |
| 29 | Hoàn tiền nên liên kết khoản gốc; cho phép không liên kết khi không xác định được, vẫn không phải thu nhập |
| 33 | `Số dư dự báo = Số dư hiện tại + Thu dự kiến − Chi đã lên lịch − Chi sinh hoạt dự kiến` |
| 35 | Cho phép xóa mềm; bắt buộc dùng đảo giao dịch khi ngân hàng đảo lệnh |
| Mới | Thêm luật **chi an toàn** đã có ở [chi-an-toan.md](chi-an-toan.md): bộ 38 luật hiện chưa có |

## 5. Giới hạn của đánh giá này

- Dựa trên đọc code và tìm kiếm. Ba điểm **chưa chạy thử để xác nhận**: chi âm ở `period-summary` (BR-30), server nhận ngày thiếu hoặc ngày tương lai (BR-37), và thông báo ngoại tệ (BR-36).
- Không soát phần tài chính nhóm và trang quản trị.
- "Cỡ việc" là ước lượng, chưa lập kế hoạch chi tiết.
