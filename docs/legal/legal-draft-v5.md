# Bản nháp Điều khoản và Chính sách quyền riêng tư, phiên bản 5

**Trạng thái: NHÁP để người phụ trách pháp lý duyệt. Không xuất bản khi còn dấu ngoặc vuông `[...]`.** Người soạn không phải luật sư; bản này chỉ phản ánh những gì hệ thống làm đến ngày 2026-12-07 và đánh dấu mọi chỗ cần người có thẩm quyền điền hoặc xác nhận.

Cách nạp vào hệ thống: file `legal-draft-v5.sections.json` có đúng dạng `termsSections` / `privacySections` của `PUT /api/v1/ops/legal/draft` (`ManageLegalDocuments`); chỉ Admin xuất bản. Xuất bản tạo phiên bản mới và hỏi lại đồng ý của mọi người dùng.

---

## A. Tóm tắt (mục đầu của Chính sách, hiện ở màn đồng ý)

1. FinMate ghi chép và dự báo; không giữ và không chuyển tiền. FinMate không bao giờ hỏi mật khẩu hay mã OTP ngân hàng.
2. Dữ liệu tài chính và câu trả lời khảo sát được lưu trên máy chủ FinMate để đồng bộ và khôi phục khi bạn đổi máy.
3. Thông báo ngân hàng: chỉ đọc ứng dụng bạn chọn và chỉ khi bạn bật quyền. Nội dung gốc được xóa sau 90 ngày.
4. Gửi cho bên thứ ba: ảnh hóa đơn tới Google Cloud Vision (chưa che thông tin cá nhân, không lưu ảnh); tên món đã bỏ số tiền và nhãn ẩn danh từ khảo sát tới dịch vụ AI; khi bạn bật AI, nội dung chuyển khoản trong thông báo ngân hàng (có thể chứa tên người khác, đã bỏ số tiền và cụm về sức khỏe) để nhận diện người chuyển hoặc người nhận; khi bạn hỏi trợ lý AI, câu hỏi cùng số liệu liên quan cũng được gửi. Khi bạn đã bật AI, nhân viên hỗ trợ có thể gửi nguyên văn tiêu đề và tin nhắn trong yêu cầu hỗ trợ (của bạn và của nhân viên, có thể có tên, số tiền, số tài khoản hay chi tiết giao dịch) tới dịch vụ AI để được gợi ý câu trả lời; FinMate không gắn thêm email, tên hay mã người dùng của bạn. [CẦN NGƯỜI PHỤ TRÁCH PHÁP LÝ XÁC NHẬN: ý về gợi ý trả lời hỗ trợ bằng AI.]
5. FinMate không bán dữ liệu, không quảng cáo, và không dùng dữ liệu của bạn để huấn luyện mô hình trừ khi bạn bật.
6. Bạn có thể xem, xuất, sửa, xóa dữ liệu và rút lại đồng ý trong Cá nhân.

**Quan trọng:** các điểm trên không nằm trong app. Chúng là **mục đầu của Chính sách** (`privacySections[0]`, tiêu đề "Tóm tắt") và do admin quản lý; màn đồng ý trong app chỉ hiển thị Chính sách và Điều khoản lấy từ máy chủ (mục đầu của Chính sách mở sẵn) và gửi đúng số phiên bản của văn bản đó khi người dùng đồng ý. Tùy chọn **Đóng góp dữ liệu ẩn danh** (mặc định tắt) là công tắc riêng. Việc có tách tùy chọn **Phân loại món chi bằng AI** hay không do người phụ trách pháp lý quyết (mục D.2, dòng 4).

---

## B. Điều khoản sử dụng

### 1. Về FinMate

FinMate là ứng dụng giúp bạn ghi chép thu chi, theo dõi ngân sách, mục tiêu và khoản vay, đồng thời đưa ra dự báo và gợi ý quản lý tiền cá nhân. Dịch vụ do [TÊN ĐƠN VỊ CUNG CẤP] ([ĐỊA CHỈ]) cung cấp. Khi tạo tài khoản và dùng FinMate, bạn đồng ý với các điều khoản này và Chính sách quyền riêng tư. Dịch vụ dành cho người từ đủ [ĐỘ TUỔI TỐI THIỂU] tuổi.

### 2. Tài khoản của bạn

Bạn cần cung cấp thông tin đúng, tự giữ bí mật mật khẩu và mã xác thực, và báo cho chúng tôi ngay khi nghi ngờ tài khoản bị lạm dụng. FinMate không bao giờ hỏi mật khẩu hay mã OTP ngân hàng của bạn. Nếu ai nhân danh FinMate hỏi các thông tin này, đó là lừa đảo.

### 3. FinMate không giữ và không chuyển tiền

FinMate chỉ ghi chép và phân tích. Chúng tôi không giữ tiền của bạn, không thay bạn chuyển hay nhận tiền. Chức năng quét mã QR chỉ mở ứng dụng ngân hàng của bạn; bạn tự kiểm tra và xác nhận giao dịch trong ứng dụng ngân hàng. Quỹ chung và sổ vay nợ trong FinMate chỉ là sổ ghi chép, không phải tài khoản thanh toán.

### 4. Số liệu tự động và gợi ý chỉ để tham khảo

Giao dịch lấy từ thông báo ngân hàng, ảnh hóa đơn, giọng nói hoặc tin nhắn được máy đọc tự động và có thể sai hoặc thiếu. Hãy kiểm tra các giao dịch ở mục "Chờ duyệt" trước khi xác nhận.
Dự báo, số "chi an toàn", kế hoạch tháng và câu trả lời của trợ lý AI là ước tính dựa trên dữ liệu bạn có trên FinMate. Nếu thiếu thông báo hoặc dữ liệu chưa đủ thì kết quả kém chính xác.
Đây không phải lời khuyên đầu tư, thuế, pháp lý hay dịch vụ tư vấn tài chính chuyên nghiệp. Bạn tự quyết định và chịu trách nhiệm về quyết định của mình.

### 5. Nhóm và quỹ chung

Khi bạn chủ động chia sẻ giao dịch vào nhóm, số tiền, nơi chi, ghi chú và tên của bạn hiện với các thành viên khác trong nhóm. Nếu bạn rời nhóm, phần đã chia sẻ vẫn còn trong nhóm. Người quản lý nhóm có thể thêm, xóa thành viên và các mục chung theo quyền của họ. Việc trả tiền giữa các thành viên diễn ra ngoài FinMate; FinMate không đảm bảo các thành viên sẽ trả nhau.

### 6. Hỗ trợ khách hàng

Khi bạn gửi yêu cầu hỗ trợ, nhân viên chỉ xem dữ liệu tài chính của bạn nếu bạn đồng ý cho từng yêu cầu cụ thể, trong thời gian giới hạn, và mọi lần xem đều được ghi nhật ký. Nhân viên chỉ tạo giao dịch nháp; giao dịch chỉ có hiệu lực khi bạn xác nhận. Khi bạn đã bật xử lý bằng AI, nhân viên có thể dùng AI để tóm tắt yêu cầu và gợi ý câu trả lời; dữ liệu được gửi và cách tắt nêu ở Chính sách quyền riêng tư, mục 4(d) và mục 6. [CẦN NGƯỜI PHỤ TRÁCH PHÁP LÝ XÁC NHẬN]

### 7. Quy tắc sử dụng

Bạn không được dùng FinMate vào mục đích trái pháp luật, cố truy cập dữ liệu của người khác, làm ảnh hưởng hoạt động của hệ thống (dò quét, gửi yêu cầu hàng loạt), hoặc dùng dữ liệu của FinMate để xâm hại người khác. Chúng tôi có thể hạn chế hoặc khóa tài khoản khi phát hiện vi phạm hoặc vì lý do an ninh.

### 8. Tạm ngưng, chấm dứt và xóa tài khoản

Bạn có thể xuất dữ liệu và yêu cầu xóa tài khoản bất cứ lúc nào trong mục Cá nhân. Thời gian xóa nằm trong Chính sách quyền riêng tư. Chúng tôi có thể tạm ngưng dịch vụ để bảo trì hoặc khi có sự cố; trường hợp dự kiến kéo dài, chúng tôi sẽ thông báo trước trong khả năng có thể.

### 9. Giới hạn trách nhiệm

[CẦN PHÁP LÝ SOẠN HOẶC DUYỆT] Trong phạm vi pháp luật cho phép, chúng tôi không chịu trách nhiệm về thiệt hại gián tiếp phát sinh khi bạn dựa vào số liệu tự động, dự báo hoặc gợi ý mà chưa kiểm tra, hoặc từ sự cố ngoài tầm kiểm soát hợp lý (mất mạng, lỗi của ngân hàng, ngân hàng đổi định dạng thông báo). Điều này không loại trừ trách nhiệm mà pháp luật không cho phép loại trừ.

### 10. Thay đổi điều khoản

Khi điều khoản hoặc chính sách thay đổi, chúng tôi hiển thị bản mới trong ứng dụng và hỏi lại sự đồng ý của bạn. Nếu không đồng ý bản mới, bạn có thể xuất dữ liệu và xóa tài khoản.

### 11. Luật áp dụng và liên hệ

Điều khoản này theo pháp luật Việt Nam. Thắc mắc và khiếu nại xin gửi [EMAIL LIÊN HỆ] hoặc [ĐỊA CHỈ]. Tranh chấp được giải quyết theo [CƠ CHẾ GIẢI QUYẾT TRANH CHẤP].

---

## C. Chính sách quyền riêng tư

### Tóm tắt

- FinMate ghi chép và dự báo; không giữ và không chuyển tiền. FinMate không bao giờ hỏi mật khẩu hay mã OTP ngân hàng.
- Dữ liệu tài chính và câu trả lời khảo sát được lưu trên máy chủ FinMate để đồng bộ và khôi phục khi bạn đổi máy.
- Thông báo ngân hàng: chỉ đọc ứng dụng bạn chọn và chỉ khi bạn bật quyền. Nội dung gốc được xóa sau 90 ngày.
- Gửi cho bên thứ ba: ảnh hóa đơn tới Google Cloud Vision (chưa che thông tin cá nhân, không lưu ảnh); tên món đã bỏ số tiền và nhãn ẩn danh từ khảo sát tới dịch vụ AI; khi bạn bật AI, nội dung chuyển khoản trong thông báo ngân hàng (có thể chứa tên người khác, đã bỏ số tiền và cụm về sức khỏe) để nhận diện người chuyển hoặc người nhận; khi bạn hỏi trợ lý AI, câu hỏi cùng số liệu liên quan cũng được gửi. Khi bạn đã bật AI, nhân viên hỗ trợ có thể gửi nguyên văn tiêu đề và tin nhắn trong yêu cầu hỗ trợ (của bạn và của nhân viên, có thể có tên, số tiền, số tài khoản hay chi tiết giao dịch) tới dịch vụ AI để được gợi ý câu trả lời; FinMate không gắn thêm email, tên hay mã người dùng của bạn. [CẦN NGƯỜI PHỤ TRÁCH PHÁP LÝ XÁC NHẬN: ý về gợi ý trả lời hỗ trợ bằng AI.]
- FinMate không bán dữ liệu, không quảng cáo, và không dùng dữ liệu của bạn để huấn luyện mô hình trừ khi bạn bật.
- Bạn có thể xem, xuất, sửa, xóa dữ liệu và rút lại đồng ý trong Cá nhân.

### 1. Ai xử lý dữ liệu của bạn

[TÊN ĐƠN VỊ] ([ĐỊA CHỈ]) quyết định mục đích và cách xử lý dữ liệu cá nhân của bạn trong FinMate. Đầu mối về dữ liệu cá nhân: [HỌ TÊN HOẶC BỘ PHẬN], [EMAIL]. Chính sách này áp dụng theo quy định pháp luật Việt Nam về bảo vệ dữ liệu cá nhân [DẪN CHIẾU VĂN BẢN ĐÃ XÁC NHẬN].

### 2. Dữ liệu chúng tôi thu thập

- Tài khoản: email, tên hiển thị, mật khẩu (lưu dạng đã băm). Nếu đăng nhập bằng Google: email và tên do Google cung cấp.
- Dữ liệu tài chính bạn nhập hoặc xác nhận: ví, giao dịch, ngân sách, mục tiêu, khoản vay, khoản định kỳ, nhóm.
- Câu trả lời khảo sát và các số bạn khai (thu nhập, chi tiêu).
- Thông báo từ ứng dụng ngân hàng và ví điện tử: chỉ các ứng dụng bạn chọn theo dõi, và chỉ khi bạn bật quyền đọc thông báo. Chúng tôi không đọc tin nhắn hay thông báo khác.
- Ảnh hóa đơn và giọng nói bạn gửi để ghi giao dịch.
- Thông tin thiết bị: mã cài đặt, hãng máy, phiên bản ứng dụng, mã nhận thông báo đẩy, trạng thái quyền đọc thông báo (để báo khi việc đọc bị gián đoạn).
- Yêu cầu hỗ trợ: nội dung và ảnh bạn gửi.
- Nhật ký bảo mật: các thao tác quan trọng như đăng nhập, đổi mật khẩu, xóa tài khoản, để phát hiện lạm dụng.

### 3. Chúng tôi dùng dữ liệu để làm gì

Để ghi chép và phân loại giao dịch; tính số dư, ngân sách, dự báo và số "chi an toàn"; gợi ý cách quản lý tiền theo khảo sát của bạn; gửi nhắc nhở và cảnh báo; hỗ trợ khi bạn yêu cầu; giữ an toàn hệ thống.
Chúng tôi không bán dữ liệu của bạn và không dùng nó để quảng cáo. Chúng tôi không dùng dữ liệu của bạn để huấn luyện mô hình trừ khi bạn bật tùy chọn đóng góp dữ liệu (mục 6).

### 4. Dữ liệu được gửi cho bên thứ ba

FinMate dùng một số nhà cung cấp để vận hành. Mỗi bên chỉ nhận phần dữ liệu cần cho việc của họ:
- Google Cloud Vision (đọc chữ trên hóa đơn): ảnh hóa đơn được gửi nguyên bản, chưa che thông tin cá nhân. FinMate không lưu ảnh gốc; chỉ phần chữ đọc được dùng để tạo giao dịch.
- Dịch vụ AI bên thứ ba (Google Gemini; khi Gemini quá tải có thể dùng OpenRouter và nhà cung cấp mô hình do OpenRouter chọn), cho bốn việc:
  (a) Phân loại món chi: tên món và cụm sản phẩm trên hóa đơn, tin nhắn, giọng nói, đã bỏ số tiền. Kết quả phân loại của từng tên món được nhớ trên máy chủ FinMate, không gắn với tài khoản của bạn. Chúng tôi không gửi cho việc này giá tiền, tổng hóa đơn, ảnh, âm thanh, thông tin tài khoản hay danh tính của bạn; khoản thu nhập, chuyển tiền và chi cho người khác cũng không được gửi; thuốc và đồ y tế không bao giờ được gửi.
  Nhận diện người chuyển hoặc người nhận: khi thông báo ngân hàng không ghi riêng tên người chuyển hoặc người nhận, phần nội dung chuyển khoản (do người chuyển gõ, có thể chứa tên của người khác) được gửi để tìm tên đó. Trước khi gửi, FinMate bỏ số tiền và mọi chuỗi có chữ số, che thông tin nhận dạng tìm được, và không gửi nếu nội dung có cụm về sức khỏe; không gửi cả thông báo, số dư hay số tài khoản. Tên do AI trả chỉ được dùng khi có nguyên văn trong nội dung đã gửi. Việc này chỉ diễn ra khi bạn bật AI, và bạn tắt được trong Cá nhân.
  (b) Gợi ý cách quản lý tiền: một bộ nhãn đặc điểm ẩn danh suy ra từ câu trả lời khảo sát (ví dụ "thu nhập không đều"), không kèm email, tên hay số tiền.
  (c) Trợ lý AI: câu hỏi bạn gõ cùng các số liệu tài chính liên quan cần để trả lời (ví dụ số dư, thu nhập, khoản phải trả). Bạn có thể không dùng trợ lý AI.
  [CẦN BỘ PHẬN KỸ THUẬT XÁC NHẬN: trường nào chính xác được gửi ở (c), nhà cung cấp dự phòng, và chế độ không lưu/không huấn luyện của từng nhà cung cấp.]
  (d) Gợi ý trả lời yêu cầu hỗ trợ: khi bạn đã bật AI, nhân viên đang xử lý yêu cầu hỗ trợ của bạn có thể bấm để AI tóm tắt yêu cầu và gợi ý một câu trả lời. Khi đó FinMate gửi tiêu đề yêu cầu (tối đa 120 ký tự), tin nhắn đầu tiên của bạn và tối đa 10 tin nhắn gần nhất giữa bạn và nhân viên (mỗi tin tối đa 2.000 ký tự). Không gửi ghi chú nội bộ của nhân viên hay ảnh đính kèm, và FinMate không gắn thêm email, tên hay mã người dùng của bạn. Nhưng nội dung tin nhắn của bạn và của nhân viên được gửi nguyên văn, chưa che thông tin cá nhân, nên có thể có tên, số tiền, số tài khoản hay chi tiết giao dịch nếu trong tin nhắn có những thông tin đó. Gợi ý chỉ dành cho nhân viên: nhân viên tự đọc, sửa và tự gửi câu trả lời; không có gì được gửi cho bạn tự động.
  [CẦN NGƯỜI PHỤ TRÁCH PHÁP LÝ XÁC NHẬN: câu chữ mục (d) và việc dùng chung công tắc AI ở mục 6 cho gợi ý trả lời hỗ trợ.]
- Google (đăng nhập bằng Google): cung cấp email và tên cho FinMate.
- Firebase Cloud Messaging (Google): mã thiết bị để gửi thông báo đẩy.
- Brevo: gửi email xác thực, đặt lại mật khẩu và thông báo.
- [NHÀ CUNG CẤP MÁY CHỦ, QUỐC GIA]: nơi lưu trữ dữ liệu.
- Thành viên nhóm: những giao dịch bạn chủ động chia sẻ vào nhóm.
- Cơ quan nhà nước có thẩm quyền, khi pháp luật yêu cầu.

### 5. Chuyển dữ liệu ra nước ngoài

Một số nhà cung cấp ở mục 4 (Google, OpenRouter và các nhà cung cấp mô hình) xử lý dữ liệu ngoài Việt Nam. [CẦN PHÁP LÝ: nêu quốc gia, căn cứ pháp lý và việc đánh giá tác động chuyển dữ liệu ra nước ngoài theo quy định.]

### 6. Lựa chọn của bạn về AI và dữ liệu

Bạn có thể tắt AI trong Cá nhân (một công tắc cho cả phân loại món chi, nhận diện người chuyển hoặc người nhận, và gợi ý trả lời yêu cầu hỗ trợ ở mục 4(d)); khi đó FinMate vẫn dùng bình thường và chỉ dùng quy tắc có sẵn. Với yêu cầu hỗ trợ, nhân viên tự đọc và tự trả lời; việc xử lý yêu cầu của bạn không bị ảnh hưởng. [CẦN NGƯỜI PHỤ TRÁCH PHÁP LÝ XÁC NHẬN]
Tùy chọn "Đóng góp dữ liệu ẩn danh để cải thiện mô hình" mặc định tắt. Khi bạn bật, FinMate lưu chữ trên hóa đơn đã ẩn thông tin cá nhân cùng danh mục bạn chọn (không lưu ảnh) để cải thiện mô hình. Bạn tắt lúc nào cũng được; khi rút lại, dữ liệu đã đóng góp được xóa [XÁC NHẬN VỚI BỘ PHẬN KỸ THUẬT].

### 7. Thời gian lưu dữ liệu

- Tài khoản và dữ liệu tài chính: đến khi bạn xóa tài khoản.
- Nội dung gốc thông báo ngân hàng (có số tiền, số dư): 90 ngày rồi xóa; giao dịch đã tạo vẫn giữ.
- Ảnh hóa đơn và bản ghi âm: không lưu.
- Tệp xuất dữ liệu: tự xóa sau 72 giờ.
- Ảnh trong yêu cầu hỗ trợ: 30 ngày.
- Lịch sử trạng thái đọc thông báo của thiết bị: 90 ngày.
- Bản chụp phục vụ hoàn tác khi gộp hoặc chuyển giao dịch: 365 ngày.
- Nhật ký lỗi kỹ thuật: 30 ngày.
- Nhật ký bảo mật và kiểm toán: [THỜI HẠN — CẦN XÁC ĐỊNH].
[Các mốc trên là giá trị mặc định của hệ thống; phải khớp cấu hình đang chạy khi xuất bản.]

### 8. Quyền của bạn

Bạn có quyền: biết và xem dữ liệu của mình; nhận bản sao (Cá nhân → Sao lưu, xuất và nhập dữ liệu); sửa dữ liệu; xóa dữ liệu và tài khoản; rút lại sự đồng ý (AI, đóng góp dữ liệu); phản đối hoặc yêu cầu hạn chế xử lý; khiếu nại. Bạn thực hiện trong ứng dụng hoặc gửi yêu cầu tới [EMAIL]. Chúng tôi phản hồi trong thời hạn pháp luật quy định [CẦN XÁC NHẬN SỐ NGÀY] và có thể cần xác minh bạn là chủ tài khoản.

### 9. Khi bạn xóa tài khoản

Tài khoản bị khóa ngay và bạn bị đăng xuất khỏi mọi thiết bị. Dữ liệu cá nhân của bạn được xóa vĩnh viễn trong [SỐ NGÀY THEO CẤU HÌNH HỆ THỐNG — hiện đặt tạm 20 ngày kể từ lúc yêu cầu]. Nếu bạn đổi ý, hãy liên hệ [EMAIL] để được xem xét hủy yêu cầu trước thời điểm xóa.
Những phần còn lại sau khi xóa: phần bạn đã chia sẻ vào quỹ chung của nhóm được giữ lại và hiển thị là "Thành viên cũ" [XÁC NHẬN cách xử lý các giao dịch chia sẻ khác]; một số nhật ký bảo mật không chứa nội dung tài chính được giữ theo mục 7.

### 10. Bảo mật

Dữ liệu giữa ứng dụng và máy chủ được mã hóa khi truyền (HTTPS). Mật khẩu được lưu dạng băm. Khóa kết nối của nhà cung cấp được mã hóa khi lưu. Nhân viên chỉ truy cập dữ liệu theo phân quyền, và mọi truy cập vào dữ liệu của khách hàng đều được ghi nhật ký. Không hệ thống nào an toàn tuyệt đối. Khi có sự cố ảnh hưởng dữ liệu của bạn, chúng tôi thông báo theo quy định pháp luật [QUY TRÌNH VÀ THỜI HẠN THÔNG BÁO — CẦN XÁC ĐỊNH].

### 11. Trẻ em

FinMate không dành cho người dưới [ĐỘ TUỔI TỐI THIỂU] tuổi. Nếu phát hiện tài khoản của người dưới độ tuổi này, chúng tôi sẽ [CÁCH XỬ LÝ — CẦN XÁC ĐỊNH].

### 12. Thay đổi chính sách và liên hệ

Khi chính sách thay đổi, chúng tôi hiển thị bản mới trong ứng dụng và xin lại sự đồng ý của bạn. Liên hệ về dữ liệu cá nhân: [EMAIL], [ĐỊA CHỈ].

---

## D. Việc cần người phụ trách pháp lý và kỹ thuật quyết trước khi xuất bản

### D.1 Phải điền (các chỗ trong ngoặc vuông)
Tên và địa chỉ đơn vị, đầu mối và email về dữ liệu cá nhân, độ tuổi tối thiểu, cơ chế giải quyết tranh chấp, nhà cung cấp máy chủ và quốc gia, thời hạn giữ nhật ký kiểm toán, thời hạn phản hồi yêu cầu của chủ dữ liệu, quy trình thông báo sự cố dữ liệu, dẫn chiếu văn bản luật.

### D.2 Điểm không nhất quán đã thấy trong hệ thống
| # | Hiện trạng | Hướng xử lý |
|---|---|---|
| 1 | Văn bản đang công bố (phiên bản 4, 4 mục điều khoản + 4 mục chính sách) là chữ tạm, ngắn hơn nhiều so với những gì hệ thống thật sự làm | Thay bằng bản 5 sau khi duyệt |
| 2 | ~~Chữ pháp lý viết cứng trong app~~ **Đã sửa (2026-12-04):** màn đồng ý và màn đọc văn bản chỉ hiển thị văn bản máy chủ trả; app không còn bản dự phòng, và gửi đúng số phiên bản của văn bản vừa hiển thị khi đồng ý | Xong |
| 3 | **Trợ lý AI gửi câu hỏi cùng số liệu tài chính (số dư, thu nhập...) cho nhà cung cấp mô hình bên thứ ba**, mà văn bản cũ chỉ nói về việc gửi tên món. Tài liệu kỹ thuật ghi "người dùng đã chấp nhận ở bước chính sách quyền riêng tư" | Đã nêu ở mục 4(c) bản 5; cần xác nhận chính xác các trường được gửi |
| 4 | Đồng ý bản 2 trở đi đồng thời **bật** phân loại bằng AI (gộp chung), người dùng chỉ tắt được sau trong Cá nhân | Pháp lý quyết: giữ gộp, hay tách thành tùy chọn riêng ngay màn đồng ý |
| 5 | Câu trả lời khảo sát chuyển thành nhãn ẩn danh gửi AI để gợi ý phương pháp; từ 2026-11-01 không còn bước xin đồng ý riêng | Đã nêu ở mục 4(b) |
| 6 | Ảnh hóa đơn gửi nguyên bản cho Google Cloud Vision; dự án ghi đây là quyết định còn mở | Đã nêu ở mục 4; cần đánh giá chuyển dữ liệu ra nước ngoài (mục 5) |
| 7 | Màn xóa tài khoản trong app ghi "30 ngày", còn backend dùng thời hạn cấu hình (mặc định tạm khoảng 17–20 ngày) | App đọc `accountDeletion` từ `/app-config`, không ghi cứng (chưa làm) |
| 8 | Các mốc thời hạn xử lý yêu cầu dữ liệu (2 ngày làm việc để xác nhận, 10/20/10 ngày) là giá trị tạm, chưa đối chiếu điều khoản cụ thể | Người phụ trách pháp lý xác nhận rồi mới nêu trong văn bản |
| 9 | Nhật ký kiểm toán được giữ sau khi xóa tài khoản | Đã nêu ở mục 9; cần quyết thời hạn giữ |
| 10 | Bản 4 cũ có các câu "tiêu chuẩn quốc tế", "TLS 1.3" không chứng minh được | Đã bỏ ở bản 5; chỉ nêu điều kiểm chứng được |
| 11 | Tiêu đề và mô tả của công tắc "Đóng góp dữ liệu ẩn danh" vẫn là chữ trong app (mô tả chức năng của công tắc, không phải văn bản chính sách) | Quyết: để trong app hay lấy từ máy chủ |
| 12 | **Gửi dữ liệu của người thứ ba (tên trong nội dung chuyển khoản) cho AI.** Từ 2026-12-07 lớp nhận diện người chuyển/người nhận đã bật ở mọi môi trường (chủ dự án quyết): nội dung chuyển khoản do người chuyển gõ, có thể chứa họ tên người thứ ba (không phải người dùng FinMate, không đồng ý gì), được gửi cho Gemini khi người dùng đã bật AI. Đã bỏ số tiền, chuỗi có chữ số và cụm sức khỏe. Bản đang công bố (4) chưa nói tới việc này | Pháp lý quyết: căn cứ xử lý dữ liệu của người thứ ba, có cần nêu thêm ở mục 5 (chuyển ra nước ngoài), hay tắt lại cho tới khi xuất bản bản 5 (đổi `NOTIFICATION_AI_COUNTERPARTY_ENABLED` trong `docker-compose.yml`) |
| 13 | **Trợ lý gợi ý trả lời yêu cầu hỗ trợ gửi nội dung yêu cầu cho AI** (tiêu đề, tin đầu của khách, tối đa 10 tin gần nhất; không ghi chú nội bộ, không ảnh). Trước 2026-12-09 việc này không kiểm đồng ý AI của khách; từ Phase 114 chỉ chạy khi khách đang bật AI, tắt thì nhân viên tự trả lời. Nội dung không được che số tài khoản, số điện thoại khách tự gõ (việc che đang mở, quyết chung với luồng chat) | Đã nêu ở mục 4(d) và 6; pháp lý xác nhận việc dùng chung công tắc AI và câu chữ. **Đề xuất:** khi xuất bản bản 5 thì nâng `ConsentVersions.Ai` (đang là 3) để mọi người đồng ý AI lại với câu chữ mới; người đã chủ động tắt AI vẫn giữ tắt. Tới lúc đó trợ lý vẫn dùng đồng ý AI bản 3, cùng loại khoảng hở với dòng 12 |

### D.3 Tính năng đang tắt, văn bản chưa viết
Gói trả phí (SePay), cảnh báo thị trường đang tắt trong cấu hình. Khi bật phải **bổ sung mục riêng và xuất bản phiên bản mới**: thanh toán gói (SePay là bên nhận dữ liệu), cảnh báo thị trường.

### D.4 Cách nạp và xuất bản
1. Điền các chỗ trống; chạy kiểm tra không còn dấu ngoặc vuông.
2. Nạp `legal-draft-v5.sections.json` vào bản nháp qua `PUT /ops/legal/draft` (cần `ManageLegalDocuments`); Admin xuất bản.
3. Xuất bản tạo phiên bản mới và **hỏi lại đồng ý của mọi người dùng**. App đã đọc số phiên bản từ máy chủ nên không cần phát hành app mới để đồng ý bản mới.
