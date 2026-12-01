# Ví và số dư: API

Dành cho nhóm Flutter và web admin. Mọi route nằm dưới `/api/v1`, cần JWT, trả về envelope chung `{success, data, error, meta}`. Tài liệu này mô tả **quy tắc số dư** (review 2026-12-01) và endpoint **điều chỉnh số dư thủ công**; các route ví khác (`GET/POST/PATCH/DELETE /financial-accounts`, `/monitoring`, `/balance`, `/providers`) không đổi.

## Số dư ví được tính thế nào

- Số dư là con số được **cộng/trừ dần** theo từng giao dịch đã xác nhận (tạo tay, xác nhận nháp, sửa, xoá, gộp, chuyển ví, khoản vay, quỹ nhóm). Nháp không động tới số dư.
- **Lấy số ngân hàng.** Khi xác nhận một thông báo ngân hàng có ghi số dư, và đó là sự kiện mới nhất của ví, ví lấy luôn số dư ngân hàng báo (tự sửa mọi sai lệch trước đó). Ví nhớ **mốc**: thời điểm ngân hàng báo, lúc điện thoại nhận thông báo, và giao dịch đã tạo mốc. Hai thông báo cùng thời điểm thì thông báo nhận sau là mới hơn. Số dư ngân hàng ngoài khoảng `[0, 100 tỷ]` không bao giờ được lấy.
- **Sự kiện ngân hàng đã nằm trong số dư lấy từ ngân hàng thì không thao tác nào đổi số dư ví theo nó nữa**: xoá, sửa số tiền, đổi chiều, đổi ngày, chuyển sang ví khác, gộp, gộp vào chuyển ví, chuyển đổi thành chuyển ví. Lý do: xoá hay sửa một dòng không đổi được tiền thật ngân hàng đã báo. Ví chỉ đổi lại ở lần lấy số ngân hàng sau, hoặc khi người dùng điều chỉnh tay.
  - "Đã nằm trong" nghĩa là: giao dịch **có khoá sự kiện ngân hàng mang đúng package của ví** (không có khoá hoặc không có package thì không bao giờ "đã nằm trong"; một chuyển ví mang khoá của thông báo tiền ra nếu đã gộp, nếu không thì của thông báo tiền vào), do ngân hàng báo (nguồn thông báo, hoặc đã gộp một thông báo), ví đó là ví nguồn hoặc ví đích, cùng app ngân hàng, và xảy ra trước hoặc đúng bằng mốc (gồm chính giao dịch tạo mốc, phần lãi và phí tách ra từ nó). Thời điểm so là thời điểm ngân hàng báo, không phải ngày người dùng đã sửa. Ngân hàng có khi chỉ ghi ngày hoặc chỉ tới phút, nên mỗi thời điểm được hiểu là một khoảng (đúng 00:00:00 → cả ngày, giây 0 → cả phút, còn lại → một điểm, giờ Việt Nam): hết trước khoảng của mốc → đã nằm trong; bắt đầu sau → chưa; chồng nhau → thông báo nhận trước hoặc cùng lúc với thông báo tạo mốc (hoặc với lúc điều chỉnh) mới là đã nằm trong.
  - **Giao dịch nhập tay không bao giờ "đã nằm trong"**: ngân hàng không xác nhận nó. Nhập tay có ngày trước mốc vẫn cộng/trừ ví như thường.
  - Chuyển **giao dịch tạo mốc** sang ví khác: ví cũ giữ nguyên số và bỏ mốc (số đó thật ra là của ví khác); người dùng điều chỉnh tay nếu cần.
- **Vì vậy số dư ví có thể khác tổng các giao dịch** (số đầu + Σ giao dịch còn lại), ví dụ sau khi xoá một giao dịch ngân hàng đã báo. Đây là chủ ý: số dư theo ngân hàng, lịch sử theo người dùng. App không được tự tính lại số dư từ danh sách giao dịch.

Giới hạn đã biết:
- Vế **đích** của một chuyển ví không bao giờ được coi là "đã nằm trong" (chỉ vế nguồn mang khoá sự kiện). Xoá một chuyển ví đã gộp thông báo tiền vào ở ví đích thì ví đích vẫn bị trừ.
- Giao dịch nhập tay đã xác nhận **trước** lần lấy số ngân hàng bị số đó "nuốt": xoá hay gộp nó sau đó vẫn đổi ví. Người dùng sửa bằng điều chỉnh tay.

## `POST /financial-accounts/{id}/balance-adjustments`: điều chỉnh số dư thủ công

Đặt số dư ví về đúng số thật (số ngân hàng sai, hoặc một giao dịch nhập tay đã bị số ngân hàng "nuốt").

Body:

| Trường | Kiểu | Bắt buộc | Ràng buộc |
|---|---|---|---|
| `targetBalanceCents` | long | có | Số dư mới, đơn vị đồng, từ −100 tỷ đến 100 tỷ (âm được, ví dụ thẻ tín dụng) |

Không có trường ghi chú: endpoint không nhận và không lưu chữ tự do nào (trường lạ trong body bị bỏ qua).

Hành vi:
- Không tạo giao dịch nào, nên không là chi hay thu ở báo cáo, ngân sách, dự báo thói quen.
- Ghi số dư mới, **dời mốc số dư ngân hàng tới thời điểm điều chỉnh**: mọi sự kiện ngân hàng không muộn hơn lúc điều chỉnh coi như đã gồm trong số vừa đặt (xác nhận một nháp cũ sau đó không đổi số này); thông báo mới hơn lấy số ngân hàng như thường. Ghi audit `FinancialAccount.BalanceAdjusted` với ví, số dư cũ, số dư mới. Ba việc vào DB cùng một lần lưu.
- Kích hoạt kiểm tra cảnh báo dự báo (số dư thấp) như sau mọi giao dịch.
- Chỉ chủ ví gọi được; ví của người khác hoặc đã xoá trả 404.
- Giới hạn tần suất theo người dùng: mặc định 5 lần/phút (`RATE_LIMIT_BALANCE_ADJUSTMENT_PER_MINUTE`), vượt thì 429.

Trả về `200` với `FinancialAccountDto` (giống `PATCH /financial-accounts/{id}`).

Lỗi:

| HTTP | `error.code` | Khi nào |
|---|---|---|
| 400 | `VALIDATION_ERROR` | `targetBalanceCents` thiếu, `null`, gõ sai tên, hoặc ngoài ±100 tỷ. Thiếu trường **không** bao giờ được hiểu là 0; muốn đặt 0 thì gửi rõ `0` |
| 404 | `NOT_FOUND` | Ví không có, đã xoá, hoặc của người khác |
| 409 | `CONCURRENT_UPDATE` | Ví đang được ghi ở request khác và đã thử lại 3 lần không được (hiếm) |
| 429 | | Vượt giới hạn tần suất |

## Lỗi mới ở xác nhận giao dịch

| HTTP | `error.code` | Khi nào |
|---|---|---|
| 422 | `TRANSACTION_AMOUNT_TOO_LARGE` | Nháp cũ có số tiền ngoài (0, 100 tỷ], tạo trước khi đường thông báo có trần. Nháp mới vượt trần không còn được tạo |

## Báo nhóm Flutter

- **Màn điều chỉnh số dư ở chi tiết ví**: một ô số dư mới (cho nhập âm), **không có ô ghi chú**, gọi `POST /financial-accounts/{id}/balance-adjustments` với `{ targetBalanceCents }`, cập nhật số dư từ `data.balanceCents`. Gợi ý đặt nút "Số dư không khớp ngân hàng?" ở chi tiết ví.
- **Không tự tính số dư từ danh sách giao dịch**: sau khi xoá hoặc sửa một giao dịch ngân hàng đã báo, số dư có thể không đổi. Luôn đọc lại số dư từ API.
- Xác nhận nháp có thể trả `422 TRANSACTION_AMOUNT_TOO_LARGE` (chỉ nháp cũ): hiện thông báo và gợi ý xoá nháp.
