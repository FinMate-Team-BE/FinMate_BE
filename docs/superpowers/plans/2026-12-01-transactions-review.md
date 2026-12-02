# Review "Giao dịch + số dư" (Greptile, PR #53 và #54): đối chiếu và phân loại

Ngày 2026-12-01. Chỉ review, **chưa sửa code**. Mọi nhận xét đều đã được đối chiếu với code trên `origin/main` (`8ebcec23`, đã gồm PR #49 và #51). Tài liệu này không có số tiền, tên hay dữ liệu thật nào; số trong các kịch bản là số minh hoạ.

## Hai PR chỉ để review

| PR | Base ← head | Nội dung | File | Dòng (không test, không `*.Designer.cs`, không tài liệu) |
|---|---|---|---|---|
| #53 "1a: Ghi tiền và số dư" | `review/txn-money-base` ← `review/txn-money-head` | tạo (tay, chat, giọng nói, hoá đơn, câu tự nhiên, thông báo ngân hàng + job thử lại), xác nhận (`ApplyToBalanceAsync`, `bank_balance_as_of` qua `FinancialAccount.BankBalanceCovers`), sửa, xoá; `FinancialAccounts`; `TransactionRepository`, `FinancialAccountRepository`, cấu hình EF của hai bảng; `RetryingMoneyHandlers` (decorator `Retrying*` / `RowLocked*`); hai controller | 84 | 6.833 |
| #54 "1b: Liên kết giữa giao dịch" | `review/txn-links-base` ← `review/txn-links-head` | `Refunds/*`, `CreateRefundCommandHandler`, `RelatedTransactionCommands`; `Duplicates/*`, `MergeTransactionsCommand`, `NotDuplicateCommand`; `Transfers/*`, `CreateTransferCommandHandler`, `ConvertToTransferCommand`, `NotTransferCommand`; snapshot gộp; `LoanLinkSync`, `LoanTransactionLink` | 29 | 3.744 |

Cây của nhánh head trùng `origin/main` ở cả hai PR. Không PR nào vượt 8.000 dòng nên không phải tách tiếp.

Ghi chú phạm vi:
- **Không có endpoint "từ chối" hay "khôi phục" giao dịch riêng.** Từ chối một nháp là `DELETE /transactions/{id}`. Khôi phục duy nhất là `POST /transactions/{id}/restore-from-fund` (quỹ nhóm).
- **`ApplyToBalanceAsync` là một hàm private** trong `ConfirmTransactionCommandHandler.cs:264-283`. Ngoài hàm này, chỉ có `FinancialAccount.BankBalanceCovers` (`FinancialAccount.cs:32-33`) đọc mốc `BankBalanceAsOf`. Hàm đó được gọi ở `ConvertToTransferCommand.cs:163`, `MergeTransactionsCommand.cs:368`, `LoanLinkSync.cs:91` và trong chính handler xác nhận. **Chỉ handler xác nhận ghi mốc** (`:278`); sửa, xoá, gộp và chuyển đổi không bao giờ dời hay xoá mốc.

Các chỗ đổi `financial_accounts.balance_cents` nằm ngoài hai PR (đã ghi trong mô tả PR #53):
- `Groups/Funds/GroupFundPersonalLink.cs:36-43` (`ApplyBalance`, qua `TransferLegs`), gọi từ `GroupFundEntryService.cs:174-176` và `GroupFundEntryService.Change.cs:190`. Còn `GroupFundMath.cs:24` đổi số dư của **quỹ**, không phải ví.
- `Loans/LoanTransactionLink.cs:110` (`Build`), gọi từ `LoanService.cs:221-228, 262, 305-313` và `LoanLinkSync.cs:89-91`.
- `Infrastructure/Persistence/Seed/DemoUserSeeder.cs:91` (chỉ dữ liệu demo).
- Khoản định kỳ (`Forecasting/RecurringPaymentSync.cs`) chỉ gắn giao dịch có sẵn và **không** đổi số dư.

## Nhận xét của Greptile

Greptile chạy hai lượt trên mỗi PR: review bảo mật và review code.
- **#53:** 3 nhận xét bảo mật và 10 nhận xét review code. Một cặp trùng nhau (trần số tiền), gom còn 12 lỗi: G1–G12.
- **#54:** 4 nhận xét review code và 4 nhận xét bảo mật. Hai cặp trùng nhau, gom còn 5 lỗi: G13–G17.

Cột "Mức (Greptile)" ghi mức Greptile đặt; nếu hai lượt đặt khác nhau thì ghi theo thứ tự review code / bảo mật. Hai lỗi mình tự tìm ra trước khi Greptile trả kết quả trùng với G6 và G11; phần mình bổ sung được ghi ngay trong dòng đó.

Có **hai câu trong phần "What was checked" bị sai**:
1. Câu "mọi id ví, danh mục, giao dịch... đều được kiểm lại theo user id" (bảo mật #53 và #54) sai với ví mới khi sửa một **nháp**. Xem TP1.
2. Câu "mọi đường hoàn tác khác đều hỏi `BankBalanceCovers` trước (gộp, chuyển ví, `LoanLinkSync`)" (G1) chỉ đúng một phần. Gộp (`MoveMoneyAsync`, `MergeIntoTransferAsync`) chỉ hỏi hàm này cho bản còn là **nháp**: một bản đã xác nhận mà số ngân hàng đã gồm vẫn bị coi như đã cộng hoặc trừ ví, và G13, G14 là hệ quả. Chuyển đổi (`TransferConversion`) thì **đúng**: xem đính chính bên dưới.

### PR #53: ghi tiền và số dư

| # | Mức (Greptile) | Mức (sau đối chiếu) | File:dòng | Kịch bản | Kết luận | Cách sửa nhỏ nhất |
|---|---|---|---|---|---|---|
| G1 (bảo mật, 4748478903) | P1 | **P1** | `DeleteTransactionCommandHandler.cs:89-95` (vế số dư), `:182` (xoá khoản hoàn) | Ví 1.000.000. Xác nhận thông báo 10:00 (chi 200.000, ngân hàng báo còn 800.000): ví lấy 800.000, mốc 10:00. Thông báo 09:55 (chi 100.000) đến trễ, được xác nhận: số ngân hàng đã gồm nên ví không đổi, đúng. Xoá giao dịch 09:55: vòng hoàn tác cộng lại 100.000, ví thành 900.000 trong khi ngân hàng vẫn báo 800.000 | **Đúng.** Số ngân hàng là sự thật cho mọi sự kiện trước mốc. Xoá một dòng không đổi được tiền thật: nếu dòng đó thật thì ngân hàng vẫn gồm nó, nếu đọc sai thì ngân hàng vẫn không có nó. Bổ sung hai điều Greptile không nói: (a) chính **giao dịch tạo mốc** (`TransactedAt == BankBalanceAsOf`) không được `BankBalanceCovers` coi là đã gồm (so sánh `<`), nên xoá nó cũng lệch đúng bằng số tiền của nó; (b) giao dịch nhập tay đã xác nhận **trước** khi ví lấy số ngân hàng cũng đã bị số ngân hàng "nuốt", xoá nó cũng lệch, nhưng trường hợp này không phân biệt được bằng dữ liệu hiện có | Hoàn tác số dư chỉ khi giao dịch **không** nằm trong số ngân hàng đã lấy, dùng cùng một vị từ cho xác nhận, sửa, xoá, gộp, chuyển đổi. Vị từ phải gồm cả giao dịch tạo mốc: lưu `bank_balance_transaction_id` cạnh `bank_balance_as_of` (cũng cần cho G6) |
| G2 (bảo mật, 4748479286) | P1 | **P1** | `UpdateTransactionCommandHandler.cs:181-195` | Giao dịch ngân hàng 100.000 lúc 09:55, đã xác nhận và nằm trong số ngân hàng (mốc 10:00, ví 800.000). Sửa số tiền thành 90.000: hoàn +100.000, áp −90.000, ví thành 810.000 dù không có tiền nào di chuyển. Dòng 194 còn ghi đè `BalanceAfterCents` (số ngân hàng báo) bằng số dư tính ra | **Đúng.** Sửa số tiền là việc bình thường: AI đọc sai số tiền nhưng số dư đúng, nên lúc xác nhận ví vẫn đúng nhờ lấy số ngân hàng, rồi người dùng sửa số tiền lại làm ví lệch. Chuyển một giao dịch đã gồm sang ví khác thì ví cũ được cộng trả dù ngân hàng vẫn gồm sự kiện đó | Như G1: bỏ qua cả hoàn lẫn áp cho vế số dư mà số ngân hàng đã gồm; ngân sách vẫn hoàn và áp như cũ. Không ghi đè `BalanceAfterCents` của dòng do ngân hàng báo |
| G3 (bảo mật 4748479577 + review code 4748515725) | P2 / P2 | **P2** | `AnalyzeNotificationCommandHandler.cs:183` (chỉ kiểm `> 0`); `RetryFailedNotificationJob.cs:108`; `ConfirmTransactionCommandHandler.cs:126-127, 277, 282` | Nội dung thông báo do điện thoại của chính người dùng gửi lên, nên người dùng tự gửi được "chi 200 tỷ". Nháp 200 tỷ được tạo, xác nhận là trừ ví; số dư ngân hàng báo (cũng không giới hạn) được lấy làm số dư ví. Hai khoản thu `long.MaxValue` không kèm số dư thì phép cộng không kiểm tràn làm ví quay về số âm | **Đúng.** Cũng đúng là `transactions.amount_cents` không có CHECK. AI đọc nhầm số tài khoản thành số tiền cũng đi đường này. Chỉ hỏng dữ liệu của chính người đó, nên P2 | Chặn `0 < AmountCents ≤ MoneyLimits.MaxAmountCents` lúc tạo nháp (cả job thử lại) và lúc xác nhận; bỏ qua số dư ngân hàng ngoài `[0, MaxAmountCents]`. Thêm CHECK ở DB để đóng mọi đường |
| G4 (review code, 4748515643) | P1 | **P2** | `UpdateTransactionCommandHandler.cs:207-217` | (a) Theo Greptile: nháp chi 100, ngân hàng báo còn 900; sửa số tiền thành 200 rồi xác nhận thì ví lấy 900 thay vì 800. (b) Nháp N1 10:00 (còn 900) vẫn là nháp, N2 11:00 (còn 850) đã xác nhận, mốc 11:00. Sửa ngày N1 thành 12:00 rồi xác nhận: N1 không được coi là đã gồm, không có giao dịch nào sau 12:00, nên ví lấy 900 thay vì 850 | **Đúng một phần.** (a) **sai**: số dư là sự thật ngân hàng báo cho sự kiện đó. Người dùng sửa số tiền vì AI đọc sai thì 900 vẫn đúng, còn 800 mới sai. (b) **đúng**: số dư cũ được coi là mới nhất chỉ vì ngày bị đổi. Sửa ngày một nháp là chuyện có thật (mẫu chỉ có ngày ra 00:00, xem G6), nhưng cần thêm một thông báo mới hơn đã xác nhận, nên P2 | Khi đổi `TransactedAt` của nháp do ngân hàng báo, xoá `BalanceAfterCents` (giống khi đổi ví), hoặc lưu thời điểm gốc của ngân hàng riêng và dùng nó cho mốc. Đổi số tiền hay chiều thì giữ số dư |
| G5 (review code, 4748515660) | P1 | **P2** | `UpdateTransactionCommandHandler.cs:207-212`; `FinancialAccount.cs:32-33` | Chuyển một nháp ngân hàng 11:00 từ ví A sang ví B; B có mốc 12:00. Xác nhận: `BankBalanceCovers` của B coi nó đã gồm, nên B không bị trừ | **Đúng một phần.** Lý do hay gặp nhất để chuyển là thông báo bị gán nhầm giữa hai tài khoản **cùng ngân hàng** (cùng `PackageName`). Khi đó số dư của B lúc 12:00 thật sự đã gồm sự kiện này, và bỏ qua là **đúng**. Chỉ sai khi B là ví của **ngân hàng khác**: số của B không thể gồm sự kiện của ngân hàng A. Ví tiền mặt không có mốc nên không dính | `BankBalanceCovers` thêm điều kiện package của giao dịch (lấy từ log thông báo) trùng package của ví; hoặc coi nháp đã chuyển sang ví khác package là không do ngân hàng của ví đó báo |
| G6 (review code, 4748515669; mình tự tìm ra trước) | P1 | **P1** | `ConfirmTransactionCommandHandler.cs:268-279`; `FinancialAccount.cs:32-33` (`<`); `TransactionRepository.cs:166-170` (`>`); `ai-service/app/utils/text_utils.py:286-296` | Hai thông báo cùng `TransactedAt`: N1 chi 100.000 còn 900.000, N2 chi 50.000 còn 850.000. Xác nhận N2 trước: ví 850.000, mốc T. Xác nhận N1: không được coi là đã gồm (`T < T` sai), không có giao dịch nào **sau** T (`>`), nên ví lấy 900.000. Ví hơn thật 50.000 cho tới lần lấy số ngân hàng sau | **Đúng.** Mình bổ sung lý do vì sao chuyện này **hay gặp**: thời điểm giao dịch lấy từ chữ của ngân hàng, giây là tuỳ chọn (`_TIME`), và mẫu `dmy` chỉ có ngày nên mọi giao dịch trong ngày ra 00:00. Hai giao dịch cùng phút (tiền + phí, hai lần chuyển liên tiếp) đều trùng | Khi trùng thời điểm thì phân định bằng thứ tự thật: lưu id giao dịch tạo mốc và so `ReceivedAt` của log thông báo, hoặc chỉ lấy số ngân hàng khi `balanceAfter` khớp `số dư hiện tại + delta`. Làm cùng G1 vì cùng chạm vị từ "đã gồm" |
| G7 (review code, 4748515675) | P1 | **P2** | `AnalyzeNotificationCommandHandler.cs:101-109, 137-150`; `NotificationLogConfiguration.cs:49-50` (index `(user_id, content_hash)` **không** unique) | Hai lần gửi cùng một thông báo **cùng lúc**: cả hai qua chốt tra hash, cả hai tạo log và nháp. Không có số dư ngân hàng thì xác nhận cả hai trừ ví hai lần | **Đúng một phần.** Cuộc đua có thật vì index không unique. Nhưng log `Pending` được lưu **trước** lời gọi AI (tới 35 giây), và chốt tra hash nhận cả `Pending` (`NotificationLogRepository.cs:17-24`). Nên trường hợp hay gặp (app hết thời gian chờ rồi gửi lại trong lúc AI đang chạy) đã được chặn. Chỉ còn cửa sổ vài mili giây giữa lúc tra và lúc lưu log. Hai nháp đó vẫn hiện cho người dùng xem trước khi xác nhận | Unique index `(user_id, content_hash) WHERE status <> 'ignored'`; bắt vi phạm và trả log của lượt thắng |
| G8 (review code, 4748515687) | P1 | **P2** | `AnalyzeNotificationCommandHandler.cs:377-385` (`ComputeContentHash` làm tròn phút) | Hai giao dịch thật giống hệt nhau trong cùng một phút (cùng tiêu đề, cùng nội dung, không mã tham chiếu, không số dư): lần sau bị coi là gửi lại, không tạo giao dịch nào. Ví thiếu một khoản | **Đúng**, nhưng là đánh đổi đã chọn có ghi lại (CLAUDE.md Phase 14). Hầu hết thông báo ngân hàng có số dư hoặc mã giao dịch nên nội dung khác nhau. Sẽ trúng với ví điện tử không ghi số dư khi trả hai lần cùng số tiền trong một phút | Gửi một id ổn định của thông báo từ app (Android có `StatusBarNotification.key` + `postTime`) và dùng nó làm khoá chống gửi lại thay cho hash làm tròn phút. Cần sửa cả app |
| G9 (review code, 4748515697) | P2 | **P2** | `AnalyzeNotificationCommandHandler.cs:137-150`; `RetryFailedNotificationJob.cs:39`, `NotificationLogRepository.cs:36` (chỉ chọn `Failed`) | Server dừng sau khi lưu log `Pending` và trước khi có kết quả AI (deploy, OOM). App gửi lại thì nhận lại log `Pending` mà không có gì chạy lại; job thử lại chỉ lấy `Failed`. Giao dịch đó mất | **Đúng.** Lỗi AI và hết thời gian chờ đã được chuyển sang `Failed` trong `AnalyzeOrMarkFailedAsync`; chỉ việc tiến trình chết giữa chừng mới để lại `Pending` | Job thử lại nhận cả `Pending` cũ hơn N phút, nhận việc bằng `UPDATE … WHERE status = 'pending'` để không tạo nháp hai lần |
| G10 (review code, 4748515707) | P1 | **P2** | `CreateManualTransactionCommandHandler.cs:146-153`; `BudgetPeriodService.cs:55` (cộng delta rồi chặn ở 0) và `:96-100` (tính lại = `max(0, ròng)`) | Tháng 5 ghi một khoản hoàn 200.000 cho món mua tháng 4, chưa chi gì trong tháng 5: kỳ tháng 5 tính lại thành `max(0, −200.000) = 0`. Thêm một khoản chi 100.000 tháng 5 cùng danh mục: delta làm kỳ thành 100.000, trong khi quy tắc chi ròng (BR-RF-06) cho ra `max(0, 100.000 − 200.000) = 0` | **Đúng.** Cảnh báo ngân sách bắn sớm hơn thật. Cũng đúng với xác nhận, sửa, xoá (cùng `ApplyDeltaAsync`) và với ngân sách nhóm. Đây là ngân sách, không phải số dư ví, nên P2. Phase 81 đã biết vấn đề chặn ở 0 nhưng chỉ đổi sang tính lại cho đường hoàn tiền | Với kỳ có khoản hoàn trong đó, mọi đường thường cũng tính lại kỳ thay vì cộng delta. Đơn giản nhất: `ApplyDeltaAsync` tự tính lại khi kỳ có hoàn (một truy vấn `EXISTS`) |
| G11 (review code, 4748515717; mình tự tìm ra trước) | P1 | **P1** | `Program.cs:1161-1164` (job chỉ chốt **hôm qua**, 00:05 VN); `GetMonthlySummaryQueryHandler.cs:94-97` (ngày đã chốt đọc từ `daily_summaries`); `IDailySummaryRefresher` chỉ được gọi ở nhánh hoàn của xác nhận, sửa (`:315`), xoá; không được gọi ở `CreateManualTransactionCommandHandler`, `CreateTransferCommandHandler` | Xoá một khoản chi 100.000 của hôm qua (đã chốt): ví và ngân sách được hoàn, nhưng báo cáo tháng vẫn đọc 100.000 từ bảng chốt. Job đêm không chạy lại ngày cũ | **Đúng.** Mình bổ sung trường hợp **hằng ngày**: thông báo lúc 22:00 được xác nhận sáng hôm sau, sau 00:05, thì ngày hôm qua đã chốt mà thiếu khoản đó. Báo cáo tháng thiếu khoản chi đó mãi mãi (cơ cấu danh mục tính trực tiếp nên không bị, xem đính chính). Cũng vậy khi ghi tay một khoản quên ghi hôm qua | Sau khi lưu, gọi `IDailySummaryRefresher.RefreshAsync(userId, {ngày cũ, ngày mới})` ở năm handler trên (hàm này đã bỏ qua hôm nay và tự nuốt lỗi). `TransactionBudgetDelta.InvalidateSummaryAsync` đã được gọi đúng những chỗ đó, nên gom vào cùng chỗ |
| G12 (review code, 4748515738) | P1 | **P2** | `DeleteFinancialAccountCommandHandler.cs:24-35`; `AnalyzeNotificationCommandHandler.cs` (tạo nháp không chạm ví) | Xoá ví đọc "không có giao dịch", rồi một thông báo chèn nháp vào ví đó trước khi lệnh xoá mềm lưu. Tạo nháp không ghi vào ví nên `xmin` không bắt được. Nháp trỏ vào ví đã xoá: xác nhận trả 404 (`GetByIdAsync` lọc `deleted_at`), và nháp biến khỏi danh sách | **Đúng.** Cần xoá ví và nhận thông báo của chính ví đó trong cùng một khoảnh khắc. Người dùng thường tắt theo dõi trước khi xoá, nên rất hiếm | Trong lệnh xoá ví: khoá dòng ví `FOR UPDATE` rồi mới kiểm; trong đường tạo nháp: đọc ví bằng `FOR SHARE`. Hoặc một trigger DB chặn chèn giao dịch vào ví đã xoá |

### PR #54: liên kết giữa giao dịch

| # | Mức (Greptile) | Mức (sau đối chiếu) | File:dòng | Kịch bản | Kết luận | Cách sửa nhỏ nhất |
|---|---|---|---|---|---|---|
| G13 (review code, 4748490626) | P1 | **P1** | `MergeTransactionsCommand.cs:352-371` | Khoản chi tay 100.000 ở ví tiền mặt (đã xác nhận, tiền mặt 900.000). Thông báo ngân hàng của cùng khoản đó vẫn là nháp, và một thông báo mới hơn đã dời mốc của ví ngân hàng qua nó (ví ngân hàng 900.000, đã gồm khoản này). Gộp: bên thắng là bản đã xác nhận (`MergePolicy.cs:39-44`), ví đích là ví của bên ngân hàng (`:145`). Tiền mặt được trả +100.000 (thành 1.000.000, đúng), ví ngân hàng bị trừ −100.000 (thành 800.000, sai) vì `inBankBalance` chỉ xét khi bên thắng là nháp (`:367`) | **Đúng.** Trường hợp hay gặp: trả bằng thẻ nhưng ghi nhầm vào tiền mặt, rồi gộp với thông báo | Tính "đã gồm" theo **bên ngân hàng** (dù bên thắng là bản nào), dùng chung vị từ của G1: bên ngân hàng đã nằm trong số ngân hàng thì ví đích không bị áp nữa |
| G14 (review code 4748490633 + bảo mật 4748497088) | P1 / P1 | **P1** | `MergeTransactionsCommand.cs:246-259` (`MergeIntoTransferAsync`) | Ví ngân hàng có 1.000.000. Ghi tay chuyển 500.000 sang ví điện tử (ví ngân hàng còn 500.000). Thông báo "chi 520.000, còn 480.000" đến, bị nghi trùng với chuyển khoản. Người dùng xác nhận thông báo: không có giao dịch nào sau nó nên ví lấy 480.000 (đúng). Gộp vào chuyển khoản: `:248` hoàn khoản −520.000 chưa từng được áp (+520.000), `:259` trừ phí 20.000, ví còn 980.000, hơn ngân hàng 500.000 | **Đúng** khi thông báo đã được xác nhận bằng cách lấy số ngân hàng. Nếu chuyển khoản ghi tay có ngày **sau** thông báo thì lúc xác nhận ví chỉ trừ 520.000 như thường, và gộp ra đúng 480.000. Nhánh phí của bản nháp đã nằm trong số ngân hàng chỉ đúng một phần: nó trừ phí lần hai khi chuyển khoản ghi tay đã được xác nhận **trước** lần lấy số ngân hàng, còn ghi sau thì không. Chuyển đổi (`TransferConversion`) **không** dính lỗi này, xem đính chính | Như G1: không hoàn vế thông báo khi nó nằm trong số ngân hàng (kể cả khi nó là giao dịch tạo mốc); không trừ phí khi số ngân hàng đã gồm nó |
| G15 (review code 4748490644 + bảo mật 4748497954) | P1 / P2 | **P2** | `LoanLinkSync.cs:181-184`, gọi ở `MergeTransactionsCommand.cs:197` **trước** `MoveMoneyAsync` (`:202`) | Bên thắng là khoản chi ngân hàng 110.000 đã xác nhận (đã trừ đủ 110.000). Bên thua là bản trùng đã gắn khoản vay, đã tách thành gốc 100.000 + giao dịch lãi 10.000. Ví 780.000 sau cả ba khoản trừ. `MergeAsync` hạ bên thắng xuống 100.000 rồi `MoveMoneyAsync` mới hoàn `Signed(survivor)` = +100.000 thay vì +110.000. Kết quả 880.000 thay vì 890.000 | **Đúng.** Chỉ xảy ra khi bên thắng đã xác nhận và bên thua là bản gắn khoản vay có tách lãi. Bên thắng còn là nháp thì không hoàn gì, chỉ áp phần gốc, và ra đúng. Chú thích ở `:194` ("TRƯỚC khi chuyển số dư") cho thấy thứ tự này là cố ý, nhưng không tính tới bên thắng đã xác nhận. Cần một chuỗi khá hiếm, nên P2 | Chụp `Signed(survivor)` (số tiền, loại, ví) trước `MergeAsync` và dùng số đó để hoàn trong `MoveMoneyAsync` |
| G16 (review code 4748490647 + bảo mật 4748498446) | P1 / P2 | **P2** | `RelatedTransactionCommands.cs:69-81`; `Program.cs:859-860` (link/unlink chỉ có `Retrying*`, không có `RowLocked*`) | Hai `PUT /transactions/{id}/related` cùng lúc cho **cùng một khoản tiền vào**, `Reversal`, với hai khoản gốc A và B khác nhau (cùng số tiền). Cả hai qua chốt `:69` trước khi khoá; mỗi lượt khoá một khoản gốc khác nhau; `AttachAsync` đặt `IsReversed = true` cho cả A lẫn B. Khoản tiền vào chỉ trỏ tới bản lưu sau, bản còn lại bị đánh dấu đảo vĩnh viễn và rơi khỏi chi tiêu | **Đúng.** Dòng khoản tiền vào không bị khoá, và `transactions` không có row version. Cùng lỗ hổng: link hoặc unlink chạy song song với xoá hay sửa khoản tiền vào (hai đường đó có khoá dòng, link thì không). Cần hai thao tác gần như đồng thời, nên P2 | Khoá cả hai dòng bằng `RunWithTransactionsLockedAsync([transactionId, originalId])` (thứ tự id tăng dần, như gộp), hoặc thêm `RowLocked*` cho link/unlink, rồi kiểm lại `RelatedTransactionId` sau khi khoá |
| G17 (bảo mật, 4748497525) | P2 | **P2** | `DuplicateMatcher.cs:202-216` | Hai tài khoản cùng ngân hàng (cùng `PackageName`). A trả 200.000 còn 300.000; 10 phút sau B trả 200.000 cũng còn 300.000. `CompareBalances` không so ví nên kết luận "cùng một sự kiện", và thông báo của B bị bỏ, không tạo nháp nào | **Đúng.** `AccountId` chỉ dùng để xếp hạng (`:119`). Cần trùng cả số tiền, số dư sau và thời gian trong cửa sổ ở hai tài khoản khác nhau, nên rất hiếm | Trả `SameEvent` chỉ khi `subject.AccountId == other.AccountId` |

## 10 mục kiểm

| Mục | Greptile | Đối chiếu của mình | Kết luận |
|---|---|---|---|
| 1. Mọi đường đổi số dư | Lỗi G1 (xoá), G2 (sửa), G13, G14 (gộp), G15 (gộp + khoản vay) | Mình kiểm từng đường. **An toàn** (áp đúng một lần, cùng lượt `SaveChanges` với bản ghi, hoàn đúng): tạo tay (`CreateManual…:111`), chuyển ví tay (`CreateTransfer…:80-82`), tạo hoàn (`CreateRefund…:105`), xác nhận nháp khi chưa có mốc, xác nhận hoàn (`:250`), sửa hoặc xoá một giao dịch **không** nằm trong số ngân hàng, quỹ nhóm (`GroupFundPersonalLink.ApplyBalance`, qua `TransferLegs`), khoản vay (`LoanTransactionLink.Build`), lãi tách lúc xác nhận (`LoanLinkSync.cs:89-91` có hỏi `BankBalanceCovers`), chuyển đổi khi các vế còn là nháp, khoản định kỳ (không đổi số dư). **Có lỗi:** xoá, sửa, gộp, gộp vào chuyển ví khi một vế **đã xác nhận** và nằm trong số ngân hàng; xác nhận hai thông báo cùng thời điểm theo thứ tự ngược | **Có lỗi** (G1, G2, G6, G13, G14, G15) |
| 2. Đồng thời | Báo **an toàn** (xmin + khoá dòng + thử lại). Lỗi G7, G12, G16 | Đồng ý phần lớn. Ví, kỳ ngân sách, mục tiêu, quỹ, khoản vay có `xmin`; xác nhận, sửa, xoá khoá dòng giao dịch (`RowLocked*`); hoàn tiền khoá dòng khoản gốc; gộp và chuyển đổi khoá hai dòng theo id tăng dần; `EfConcurrencyRetry` thử lại khi mất cập nhật và khi deadlock (40P01), có `ChangeTracker.Clear()`. Hai lượt xác nhận hai thông báo cùng ví cùng lúc thì một lượt dính `xmin`, chạy lại và thấy mốc mới: an toàn. Thiếu: link/unlink không khoá dòng khoản tiền vào (G16); hai lần gửi cùng thông báo (G7); xoá ví đua với tạo nháp (G12) | **Có lỗi** (G7, G12, G16) |
| 3. `bank_balance_as_of` | Lỗi G1, G2, G4, G5, G6 | Mình kiểm từng tình huống được hỏi. Thông báo đến **không theo thứ tự**: an toàn nếu khác thời điểm, **sai nếu cùng thời điểm** (G6). **Sửa, xoá** giao dịch đã gồm hoặc giao dịch tạo mốc: sai (G1, G2). **Nhập tay có ngày trước mốc**: được cộng hoặc trừ như thường (`IsBankReported` false), đúng thiết kế. **Chuyển nháp sang ví khác**: `BalanceAfterCents` bị xoá (`Update…:207-210`), đúng; còn vấn đề "đã gồm" ở ví khác ngân hàng (G5). **Sửa ngày nháp**: số dư cũ có thể đè số mới (G4). **Chuyển giao dịch đã xác nhận sang ví khác**: G2. **Xoá giao dịch tạo mốc**: mốc ở lại, ví lệch đúng bằng số tiền (G1 bổ sung a). Ngoài lúc xác nhận, mốc không bao giờ được dời hay xoá | **Có lỗi** (G1, G2, G4, G5, G6) |
| 4. Idempotency | Báo **an toàn** (unique index `(user_id, client_request_id)`). Lỗi G7, G8 (thông báo) | Đồng ý là giao dịch tay không bị ghi hai lần. Nhưng `POST /transactions` và `/transactions/transfer` chỉ kiểm `GetByClientRequestIdAsync` **trước** khi ghi. Hai lần gửi cùng lúc thì lần sau vi phạm unique index, mà `EfConcurrencyRetry` chỉ bắt hai index của kỳ ngân sách và quỹ (`EfConcurrencyRetry.cs:58`), nên trả **500** thay vì 200 phát lại (TP3). Chat và voice có khoá Redis (`ClientRequestReplay`); hoàn tiền kiểm lại sau khi khoá | **Có lỗi** (G7, G8, TP3) |
| 5. IDOR | Báo **an toàn** | **Sai một chỗ.** Sửa một **nháp** không kiểm ví mới có thuộc người gọi không (TP1). Các chỗ khác đúng: tạo, xác nhận, sửa giao dịch đã xác nhận, chuyển ví, hoàn tiền (câu khoá lọc `user_id`), gộp, chuyển đổi, khoản vay (`GetOwnedAsync`), danh mục (`UserId is null or == caller`), nhóm (`IGroupAccessService`). `HasConfirmedAfterAsync` và `HasAnyForAccountAsync` chỉ lọc theo ví, không theo user (`TransactionRepository.cs:160-170`). Hiện chúng an toàn vì ví đã được kiểm chủ trước khi gọi, nhưng TP1 biến chúng thành chỗ rò | **Có lỗi** (TP1) |
| 6. Số tiền | Lỗi G3. #54 báo **an toàn** (hoàn bị chặn bởi khoản gốc) | Đồng ý. Tay, chat (đi qua `CreateManual`), sửa, chuyển ví: `> 0` và ≤ 100 tỷ. Hoàn: ≤ khoản gốc. Phí chuyển ví: `0 ≤ phí ≤ MaxFee` và theo phần trăm. Thông báo và job thử lại: không có trần (G3). Hoá đơn chỉ trả nháp để app gửi lại qua `POST /transactions`. Loại và dấu tiền đúng ở mọi đường mình đọc. Tràn int64 khi cộng: không thể với số đã chặn trần (cần khoảng 92 triệu dòng 100 tỷ), chỉ có thể qua G3 | **Có lỗi** (G3) |
| 7. Hoàn tiền | #54 báo **an toàn** (vượt hoàn bị chặn dưới khoá). Lỗi G16, G10 (ngân sách) | Đồng ý. Vượt hoàn: chặn dưới khoá khoản gốc, ở cả tạo, xác nhận và sửa. Hoàn của hoàn: chặn (khoản gốc phải là `Debit`). Khác kỳ: tính lại kỳ qua `RefundLedger`, nhưng các khoản chi thường sau đó lại cộng delta lên kỳ đã chặn ở 0 (G10). Xoá khoản gốc còn hoàn đã xác nhận: 409 `HAS_REFUNDS`; nháp trỏ tới nó chỉ mất liên kết. Sửa số tiền hoặc loại của khoản gốc có hoàn: 409. Đảo: phải bằng đúng số gốc và chưa hoàn phần nào | **Có lỗi** (G10, G16) |
| 8. Chuyển giữa ví | Lỗi G14 | Mình kiểm: tạo chuyển ví thì hai vế cùng một lượt lưu, chặn ví nguồn âm. Sửa một chuyển ví thì hoàn hình dạng cũ ở cả hai ví rồi áp hình dạng mới (`Update…:181-195`). Không đổi được thường ↔ chuyển ví. Xoá thì hoàn cả hai vế (`TransferLegs`). Phí là một khoản chi `other` riêng, khoá bằng `DeterministicGuid.V5`. Chuyển đổi giữ bất biến BR-TRF-07 cho cả vế nháp lẫn vế đã xác nhận (đính chính bên dưới). Chỉ gộp vào chuyển ví tay là sai | **Có lỗi** (G14) |
| 9. Dữ liệu dẫn xuất | Lỗi G10 (ngân sách), G11 (`daily_summaries`) | Cache `BudgetSummary`, sổ nhóm, quỹ, khoản vay, định kỳ, cảnh báo dự báo: đi theo ở mọi đường mình đọc. Ngân sách lệch sau một khoản hoàn khác tháng (G10). `daily_summaries` không được chốt lại khi xác nhận, sửa, xoá, tạo tay hay chuyển ví có ngày đã chốt (G11) | **Có lỗi** (G10, G11) |
| 10. Log | Báo **an toàn** | Đồng ý. Mọi `Log*` trong 113 file chỉ ghi tên kiểu exception hoặc hằng số; không có số tiền, ghi chú, tên cửa hàng | **An toàn** |

## Lỗi tự phát hiện (Greptile bỏ sót)

| # | Mức | File:dòng | Kịch bản | Cách sửa nhỏ nhất |
|---|---|---|---|---|
| TP1 (tự phát hiện) | **P1** (IDOR ghi; điều kiện là biết UUID ví) | `UpdateTransactionCommandHandler.cs:207-213` (nháp: gán `FinancialAccountId` mà không đọc ví); `DeleteFinancialAccountCommandHandler.cs:24` + `TransactionRepository.cs:160-163` (không lọc user); `TransactionConfiguration.cs:224-235` (FK `Restrict`); `FinancialAccountConfiguration.cs:71-74` (user → ví `Cascade`); `UserHardDeleter.cs:92` | Kẻ tấn công `PATCH /transactions/{nháp của mình}` với `financialAccountId` = ví của nạn nhân. Không có kiểm tra nào, vì chỉ đường đã xác nhận mới đọc ví qua `GetByIdAsync(…, userId)`. Hệ quả: (1) nạn nhân không xoá được ví đó (409 `HAS_TRANSACTIONS`); (2) **xoá cứng tài khoản của nạn nhân thất bại**: xoá user cascade sang ví, FK `Restrict` từ giao dịch của kẻ tấn công chặn lại, `DataDeletionJob` lỗi mỗi đêm, và yêu cầu xoá theo luật (Phase 98) bị trễ hạn. Xác nhận nháp đó thì 404 nên không chạm tiền. UUID ví không lộ qua API cho người khác (mình đã kiểm DTO nhóm), nên cần một nguồn lộ khác | Đầu `SaveAsync`, luôn `GetByIdAsync(command.FinancialAccountId, userId)` (và `CounterAccountId` nếu có), kể cả khi là nháp. Thêm `userId` vào `HasAnyForAccountAsync` / `HasConfirmedAfterAsync` |
| TP2 (tự phát hiện) | P2 | `ConfirmTransactionCommandHandler.cs:162-216`; `RetryingMoneyHandlers.cs:102-106` | Decorator `RowLocked*` mở DB transaction **bao ngoài** handler, nên `UpdateAsync` của handler chỉ `SaveChanges`, chưa commit. Push ngân sách, hộp thư "Biến động", phản hồi AI và ghi override danh mục đều chạy **trước** commit. Nếu một bước sau đó lỗi (ví dụ ghi override vi phạm unique khi hai lượt cùng lúc), cả lượt rollback, kể cả số dư, nhưng push đã gửi. Không mất tiền và không nhân đôi (bấm lại thì áp một lần), nhưng trái quy tắc "push sau khi lưu" ở CLAUDE.md (Phase 11). Xoá cũng vậy | Đưa phần sau lưu ra ngoài decorator (handler trả về một hàm chạy sau commit, như `UpdateTransactionCommandHandler` đã làm), hoặc để decorator gọi phần đó sau `CommitAsync` |
| TP3 (tự phát hiện) | P2 | `CreateManualTransactionCommandHandler.cs:86-94`; `CreateTransferCommandHandler.cs:45-53`; `EfConcurrencyRetry.cs:58` | App gửi lại hàng đợi offline hai lần gần như cùng lúc với cùng `clientRequestId`: lần sau vi phạm unique index và trả 500 thay vì 200 kèm giao dịch cũ. App có thể coi là lỗi và giữ mục đó trong hàng đợi; lần gửi sau thì được 200. Không nhân đôi tiền | Bắt unique violation của index `client_request_id` trong hai handler, đọc lại bản đã lưu và trả `AlreadyExisted: true`; hoặc dùng `ClientRequestReplay.BeginAsync` như chat |
| TP4 (tự phát hiện) | P2 | `TransactionRepository.cs:166-170` | `HasConfirmedAfterAsync` coi **mọi** giao dịch đã xác nhận có ngày sau là lý do không lấy số ngân hàng, kể cả khoản ghi tay có ngày trong tương lai gần. Một khoản ghi tay "ngày mai" chặn việc tự sửa số dư theo ngân hàng cho tới khi qua ngày đó. Không sai tiền (vẫn cộng trừ như thường), chỉ mất khả năng tự sửa | Khi quyết định số ngân hàng có còn mới nhất không, chỉ xét giao dịch do ngân hàng báo; hoặc ghi là giới hạn đã biết |

## Đề xuất

- **P0:** không có. Không tìm thấy đường nào để một người dùng **bất kỳ** sửa tiền hay dữ liệu của người khác. TP1 là IDOR ghi thật nhưng cần biết UUID ví của nạn nhân.
- **P1, sửa trước, mỗi lỗi một test đỏ trước:**
  - **Nhóm "số ngân hàng đã gồm" (G1, G2, G6, G13, G14; G4 và G5 nên làm cùng):** một vị từ duy nhất cho câu hỏi "vế này đã nằm trong số dư lấy từ ngân hàng chưa". Vị từ phải gồm giao dịch tạo mốc (lưu id của nó) và có cách phân định khi trùng thời điểm. Xác nhận, sửa, xoá, gộp, gộp vào chuyển ví và chuyển đổi đều phải hỏi vị từ đó **cho cả bản đã xác nhận** (chuyển đổi đang đúng, chỉ cần chuyển sang vị từ chung). Cần chủ sản phẩm chốt quy tắc (câu hỏi 1).
  - G11: chốt lại `daily_summaries` sau mỗi thao tác chạm ngày đã chốt. Sửa nhỏ, ảnh hưởng hằng ngày.
  - TP1: kiểm chủ ví khi sửa nháp, và lọc `userId` trong hai hàm của repository.
- **P2 nên sửa luôn vì nhỏ:** G3 (trần 100 tỷ trên đường thông báo + CHECK ở DB), G7 (unique index cho hash thông báo), G9 (job thử lại nhận cả `Pending` bị bỏ dở), G10 (tính lại kỳ ngân sách có hoàn), G15 (chụp số tiền trước `MergeAsync`), G16 (khoá dòng khoản tiền vào khi link/unlink), G17 (so ví ở `SameEvent`), TP3 (500 → 200 khi gửi lại trùng lúc).
- **P2 ghi "giới hạn đã biết" hoặc để phase sau:** G8 (cần id thông báo ổn định từ app), G12 (xoá ví đua với tạo nháp), TP2 (việc sau lưu chạy trước commit), TP4 (khoản ghi tay ngày tương lai chặn việc lấy số ngân hàng).

Cần chủ sản phẩm quyết:
1. **Quy tắc số dư sau khi đã lấy số ngân hàng.** Đề xuất: mọi sự kiện **do ngân hàng báo** có thời điểm ≤ mốc (gồm giao dịch tạo mốc) không bao giờ còn đổi số dư ví, dù xoá, sửa số tiền, chuyển ví hay gộp; ví chỉ đổi lại ở lần lấy số ngân hàng sau. Giao dịch nhập tay đã bị số ngân hàng "nuốt" thì giữ hành vi hiện tại (xoá vẫn đổi ví), ghi là giới hạn đã biết, vì không phân biệt được bằng dữ liệu hiện có.
2. G6: phân định trùng thời điểm bằng thứ tự nhận thông báo, hay bằng kiểm tra `balanceAfter` khớp `số dư hiện tại + delta`?
3. TP1: có cần rà dữ liệu thật tìm giao dịch trỏ tới ví của user khác trước khi vá không? Đề xuất một truy vấn chỉ đọc, chỉ đếm số dòng, không xuất dữ liệu.
4. G8: có muốn app gửi id ổn định của thông báo (cần sửa `FinMate_FE_Mobile`) không, hay giữ hash làm tròn phút và ghi là giới hạn?

PR #53, #54 và bốn nhánh `review/txn-money-base`, `review/txn-money-head`, `review/txn-links-base`, `review/txn-links-head` vẫn giữ nguyên: chưa merge, chưa đóng, chưa xoá.

## Quyết định (chủ sản phẩm, 2026-12-01)

1. **Quy tắc số dư sau khi đã lấy số ngân hàng.** Sự kiện **do ngân hàng báo** có thời điểm ≤ mốc (gồm giao dịch tạo mốc) không bao giờ còn đổi số dư ví: xoá, sửa số tiền, chuyển ví, gộp, gộp vào chuyển ví, chuyển đổi. Giao dịch nhập tay đã bị số ngân hàng "nuốt" giữ hành vi hiện tại và được ghi là giới hạn đã biết. Runbook và tài liệu API ghi rõ: số ngân hàng sai thì sửa bằng điều chỉnh số dư thủ công.
2. **Trùng thời điểm (G6)** phân định theo thứ tự nhận thông báo. Mốc so theo cặp (`TransactedAt`, thời điểm nhận của log thông báo); lưu thêm id giao dịch tạo mốc.
3. **TP1:** chạy truy vấn **chỉ đếm** trên DB demo/staging: giao dịch có `financial_account_id` thuộc user khác với `user_id` của giao dịch, và tương tự với `counter_account_id`. Chỉ báo số dòng, không xuất dữ liệu.
4. **G8:** không sửa app; ghi là giới hạn đã biết.

Thứ tự làm, trên nhánh `fix/transactions-review`:
- **Bước A** (TDD, mỗi lỗi một commit): TP1, G11.
- **Bước B:** thiết kế vị từ "số ngân hàng đã gồm" (mục bên dưới), dừng chờ duyệt rồi mới code.

## Bước A: đã làm (2026-12-01)

| Lỗi | Commit | Thay đổi | Test (đỏ trước, xanh sau) |
|---|---|---|---|
| TP1 | `e5318786` | `UpdateTransactionCommandHandler.SaveAsync` luôn đọc ví mới và ví đích qua `GetByIdAsync(id, userId)`, kể cả khi là nháp. `HasAnyForAccountAsync` / `HasConfirmedAfterAsync` nhận thêm `userId` và lọc theo nó | `TransactionCrossUserAccountTests` (4): sửa nháp sang ví người khác → 404, nháp giữ ví cũ, ví nạn nhân vẫn xoá được; nháp chuyển ví với ví đích của người khác → 404; một dòng lạc của người khác không chặn chủ ví xoá ví; một dòng đã xác nhận, có ngày sau, của người khác không chặn ví lấy số ngân hàng |
| G11 | `6f1021fb` | `TransactionBudgetDelta.AfterWriteAsync` (xoá cache tóm tắt ngân sách và gọi `IDailySummaryRefresher.RefreshAsync` cho ngày cũ và ngày mới) thay cho `InvalidateSummaryAsync` ở xác nhận, sửa, xoá, tạo tay; chuyển ví gọi phần chốt lại ngày | `DailySummaryAfterWriteTests` (5): xoá, xác nhận, sửa số tiền + dời ngày, ghi tay lùi ngày, chuyển ví lùi ngày. Mỗi test so dòng chốt với dòng tính lại từ đầu; báo cáo tháng ra đúng số; cơ cấu danh mục ra đúng |

Đã chạy: các lớp liên quan cộng toàn bộ Unit, **3525/3525** xanh. Bộ đầy đủ chưa chạy (để cuối việc, theo quy ước).

**TP1, truy vấn chỉ đếm:** máy này không có Postgres demo hay staging nào đang chạy, và mình không có thông tin truy cập staging, nên **chưa chạy**. Câu lệnh để chạy (chỉ trả về hai con số):

```sql
SELECT
  (SELECT count(*) FROM transactions t JOIN financial_accounts a ON a.id = t.financial_account_id WHERE a.user_id <> t.user_id) AS wrong_wallet,
  (SELECT count(*) FROM transactions t JOIN financial_accounts a ON a.id = t.counter_account_id   WHERE a.user_id <> t.user_id) AS wrong_counter_wallet;
```

## Đính chính báo cáo (phát hiện khi làm bước A và B)

- **Chuyển đổi (`TransferConversion`) đúng, không có lỗi.** `Deltas` coi mọi vế "đã xác nhận hoặc đã gồm" là đang tác động lên ví và trừ đi đúng phần đó khỏi đích. Với một vế đã xác nhận mà số ngân hàng đã gồm (xác nhận không động ví), đích của ví đó là −số tiền, trừ phần "đang tác động" −số tiền, ra **0**: ví không đổi, đúng như quy tắc. Bản đầu của báo cáo ghi sai là `TransferConversion.cs:88` có cùng gốc với G14.
- **Cơ cấu danh mục không đọc `daily_summaries`** (`GetCategoryBreakdownQueryHandler.cs:31` tính trực tiếp). G11 chỉ làm sai báo cáo tháng.
- **`TransactionConfirmationEffects`** (đăng ký ở `Program.cs:528`) không được ai dùng. Nó cộng/trừ ví mà không hỏi `BankBalanceCovers`, nên nên xoá đi để sau này không ai dùng lại nhầm.
- **Không có endpoint điều chỉnh số dư thủ công.** `PATCH /financial-accounts/{id}` chỉ đổi tên, còn số dư chỉ đặt được lúc tạo ví. Quyết định 1 cần một đường như vậy: xem câu hỏi Q1 ở mục dưới.

## Vị từ "số ngân hàng đã gồm" (bước B: thiết kế, chưa code)

### Mục tiêu

Một vị từ duy nhất trả lời câu hỏi: **"sự kiện ngân hàng này đã nằm trong số dư ví lấy từ ngân hàng chưa"**. Mọi đường đổi số dư hỏi vị từ đó **tại thời điểm thao tác** (không phải lúc xác nhận). Nếu câu trả lời là "đã gồm" thì thao tác không đổi số dư ví theo vế đó, theo đúng Quyết định 1.

### Cột mới

| Bảng | Cột | Kiểu | Ghi khi | Ý nghĩa |
|---|---|---|---|---|
| `transactions` | `bank_transacted_at` | `timestamptz NULL` | lúc tạo nháp từ thông báo (`AnalyzeNotificationCommandHandler`, `RetryFailedNotificationJob`); **không bao giờ sửa** | Thời điểm giao dịch ngân hàng báo. Người dùng sửa `transacted_at` (cho báo cáo) thì cột này vẫn giữ nguyên, nên mốc không trôi theo (G4) |
| `transactions` | `bank_received_at` | `timestamptz NULL` | như trên, lấy `notification_logs.received_at` | Thứ tự nhận thông báo, dùng để phân định khi trùng thời điểm (G6, Quyết định 2) |
| `transactions` | `bank_package_name` | `text NULL` | như trên, lấy `notification_logs.package_name` | Ngân hàng nào báo (G5) |
| `financial_accounts` | `bank_balance_received_at` | `timestamptz NULL` | cùng lúc ghi `bank_balance_as_of` | Nửa sau của mốc dạng cặp |
| `financial_accounts` | `bank_balance_transaction_id` | `uuid NULL`, không FK | cùng lúc | Giao dịch tạo mốc (Quyết định 2). Dùng để chẩn đoán, và làm đường lui cho các dòng cũ thiếu `bank_received_at` |

Ba cột của `transactions` được **sao chép** ở mọi chỗ đã chuyển `notification_log_id` sang bên thắng (`MergeTransactionsCommand.cs:479-483`, `ConvertToTransferCommand.cs:308-312`) và sang giao dịch lãi tách ra (`LoanLinkSync.cs:89-91`, vì lãi tách mang `Source` của giao dịch gốc nên đã là "do ngân hàng báo"). Nên có một hàm duy nhất `BankEvent.CopyTo(from, to)` để không chỗ nào sao thiếu một cột.

Đọc từ cột trên `transactions` thay vì join `notification_logs` mỗi lần, vì hai lý do: giao dịch lãi tách không có log; và vị từ khi đó là hàm thuần trên `Transaction` + `FinancialAccount`, không đường nào có thể quên `Include`.

**Migration + backfill** (một migration, chạy trong transaction):
1. Thêm 5 cột.
2. `UPDATE transactions t SET bank_transacted_at = COALESCE(ai.transacted_at, t.transacted_at), bank_received_at = n.received_at, bank_package_name = n.package_name FROM notification_logs n LEFT JOIN ai_results ai ON ai.notification_log_id = n.id WHERE t.notification_log_id = n.id`. Lấy thời điểm của AI (thời điểm gốc), lùi về `transacted_at` khi không có.
3. Giao dịch lãi tách: chép ba cột từ giao dịch gốc qua `loan_repayments.interest_transaction_id`.
4. Ví đã có `bank_balance_as_of`: chọn giao dịch đã xác nhận, do ngân hàng báo, của ví đó, có `bank_transacted_at = bank_balance_as_of` và `balance_after_cents = balance_cents`, lấy cái có `bank_received_at` lớn nhất, rồi điền `bank_balance_transaction_id` và `bank_balance_received_at`. Không tìm được thì để NULL: vị từ lui về so sánh nghiêm `<` như hiện nay (hành vi cũ, không tệ hơn).
5. Trước khi thêm `CHECK (source <> 'notification' OR bank_transacted_at IS NOT NULL)`, đếm số dòng vi phạm trên staging. Nếu còn dòng `notification` không có log (dữ liệu cũ) thì bỏ CHECK và ghi giới hạn.

### Định nghĩa

```
Khoá sự kiện của giao dịch t:   K(t) = (t.bank_transacted_at, t.bank_received_at)
Mốc của ví w:                   A(w) = (w.bank_balance_as_of, w.bank_balance_received_at)

Covers(w, t) =
      t.IsBankReported                                  // nguồn notification, hoặc đã gộp một thông báo
  AND t.FinancialAccountId == w.Id                       // chỉ vế nguồn (xem giới hạn: vế đích của Transfer)
  AND w.bank_balance_as_of IS NOT NULL
  AND SamePackage(w, t)                                  // G5
  AND ( t.Id == w.bank_balance_transaction_id
        OR K(t) ≤ A(w)  so theo thứ tự từ điển, khi đủ cả hai nửa
        OR t.bank_transacted_at < w.bank_balance_as_of   khi thiếu một nửa received_at (dòng cũ) )

SamePackage(w, t) = t.bank_package_name IS NULL OR w.PackageName IS NULL OR t.bank_package_name == w.PackageName
```

- **Dùng `≤` chứ không `<`**: khoá bằng nhau nghĩa là cùng một thông báo (cùng thời điểm giao dịch, cùng thời điểm nhận tính tới phần nghìn giây). Đó là chính giao dịch tạo mốc, hoặc giao dịch lãi tách ra từ nó. Cả hai đều đã nằm trong số ngân hàng.
- **Thông báo "mới hơn" để lấy số ngân hàng** (thay `HasConfirmedAfterAsync`): có một giao dịch đã xác nhận, chưa xoá, của cùng user, chạm ví (vế nguồn hoặc đích), với `(COALESCE(bank_transacted_at, transacted_at), COALESCE(bank_received_at, '-infinity')) > K(t)`. Giao dịch nhập tay không có `received_at`, nên khi trùng thời điểm nó **không** được coi là mới hơn, giống hành vi hiện nay.
- **Lấy số ngân hàng** khi: `t.Source == Notification`, `BalanceAfterCents` nằm trong `[0, MaxAmountCents]` (gộp luôn sửa G3), không `Covers`, và không có giao dịch nào "mới hơn". Khi đó ghi cả ba: `as_of = t.bank_transacted_at`, `received_at = t.bank_received_at`, `transaction_id = t.Id`.
- Mốc chỉ **tiến lên**: không đường nào lùi hay xoá mốc (trừ trường hợp chuyển giao dịch tạo mốc sang ví khác, ở bảng dưới).
- Vị từ nằm trên `FinancialAccount` (thay `BankBalanceCovers`), cùng chỗ với hàm `Adopt(t)` ghi mốc. Một test kiến trúc cấm đọc `BankBalanceAsOf` ngoài hai hàm này.

### Từng đường: hỏi ở đâu, cho vế nào, kết quả

Ký hiệu: **δ(t)** = +số tiền nếu là tiền vào, −số tiền nếu là tiền ra. **"Đã tác động" của t** = `t` đã xác nhận **và** không `Covers` → δ(t); ngược lại → 0. Ngân sách luôn hoàn và áp như hiện nay, không phụ thuộc vị từ.

| Đường | Hỏi vị từ ở đâu / cho vế nào | Kết quả số dư |
|---|---|---|
| Xác nhận (`ApplyToBalanceAsync`) | `Covers(ví, t)` | Đã gồm → không đổi. Không gồm và lấy được số ngân hàng → `Adopt`. Còn lại → +δ(t) |
| Xác nhận làm khoản hoàn (`ConfirmAsRefundAsync`) | như trên | như trên |
| Xác nhận kèm khoản vay có tách lãi | `Covers(ví, gốc)` cho giao dịch lãi (`moveBalance`), rồi `ApplyToBalanceAsync` cho phần gốc | Như hiện nay; lãi chép khoá sự kiện của gốc nên sau này `Covers` trả lời đúng cho nó |
| Sửa số tiền / chiều | `Covers(ví cũ, t trước khi sửa)` | Đã gồm → không hoàn, không áp, **không ghi đè `BalanceAfterCents`**. Không gồm → hoàn δ cũ, áp δ mới (như hiện nay) |
| Sửa ngày | như trên | Đã gồm → không đổi; vị từ đọc `bank_transacted_at` (không đổi) nên vẫn "đã gồm" sau khi sửa. Nháp ngân hàng bị sửa ngày: giữ `BalanceAfterCents`, vì mốc đọc thời điểm ngân hàng chứ không đọc ngày đã sửa (đây là sửa cho G4) |
| Chuyển ví (giao dịch đã xác nhận) | `Covers(ví cũ, t)` cho vế cũ; `Covers(ví mới, t với FinancialAccountId = ví mới)` cho vế mới | Vế cũ: đã gồm → ví cũ không đổi, ngược lại hoàn δ. Vế mới: đã gồm (cùng package, trước mốc ví mới) → không áp, ngược lại áp δ. **Giao dịch tạo mốc bị chuyển đi**: ví cũ giữ nguyên số, và mốc của ví cũ được **xoá** (ba cột về NULL), vì số đó thật ra là của ví khác; người dùng sửa bằng điều chỉnh tay (Q1) |
| Chuyển ví (nháp) | không đổi số dư. Lúc xác nhận ở ví mới thì hỏi `Covers(ví mới, t)`, có điều kiện package (G5) | Như hàng xác nhận |
| Xoá (thường, Transfer có quỹ) | `Covers(ví, t)` cho vế nguồn; vế đích của Transfer không bao giờ "đã gồm" (giới hạn) | Đã gồm → vế nguồn không đổi; ngược lại hoàn như hiện nay. Xoá giao dịch tạo mốc: không đổi, mốc ở lại (Quyết định 1) |
| Xoá khoản hoàn (`DeleteRefundAsync`) | `Covers(ví, khoản hoàn)` | Đã gồm → không đổi; ngược lại −số tiền |
| Gộp (`MoveMoneyAsync`) | "đã tác động" cho bên thua và bên thắng **trước** khi đổi trường; `Covers(ví đích, bên thắng sau khi nhận khoá sự kiện của bên ngân hàng)` cho vế đích | Hoàn "đã tác động" của mỗi bên (không hoàn nếu đã gồm). Áp vào ví đích: 0 nếu bên ngân hàng đã gồm, ngược lại δ(bên thắng). Bỏ điều kiện "bên thắng là nháp" ở `:367` (G13). Chụp số tiền và loại **trước** `LoanLinkSync.MergeAsync` (G15) |
| Gộp vào chuyển ví (`MergeIntoTransferAsync`) | "đã tác động" của thông báo; `Covers(ví nguồn, thông báo)` cho phí | Hoàn "đã tác động" của thông báo (0 nếu đã gồm). Phí: thông báo đã gồm → **không** trừ phí (số ngân hàng đã gồm cả tiền chuyển lẫn phí); ngược lại trừ phí như hiện nay (G14) |
| Chuyển đổi (`TransferConversion`) | `Covers` cho từng vế (thay `CoveredByBank` chỉ cho nháp) | Giữ công thức hiện tại: "đang tác động" = đã xác nhận **hoặc** đã gồm. Hiện đã đúng; chỉ đổi sang vị từ chung |
| Liên kết khoản vay lúc sửa / xoá (`LoanLinkSync.OnUpdatingAsync`, `OnDeletingAsync`) | không đổi số dư (handler sửa / xoá làm việc đó) | Không đổi |
| Quỹ nhóm, khoản định kỳ, tạo tay, tạo chuyển ví, tạo hoàn | không hỏi (không phải giao dịch do ngân hàng báo) | Như hiện nay |

### G4 và G5: đề xuất

- **G4: lưu thời điểm gốc của ngân hàng riêng** (`bank_transacted_at`), không xoá `BalanceAfterCents`. Xoá số dư thì mất khả năng tự sửa số dư theo ngân hàng chỉ vì người dùng sửa giờ cho đúng. Lưu riêng thì cả báo cáo (đọc `transacted_at`) lẫn mốc (đọc `bank_transacted_at`) đều đúng.
- **G5: lấy package rẻ.** Mọi giao dịch do ngân hàng báo đều có `notification_log_id` (gộp và chuyển đổi chuyển nó sang bên thắng), và log có `package_name`. Lưu sẵn vào `bank_package_name` lúc tạo, rồi `SamePackage` vào vị từ. Package NULL ở một bên thì không loại trừ, để dòng cũ giữ hành vi cũ.

### Test bằng con số

Ví bắt đầu 1.000.000 nếu không ghi khác. "Mốc" ghi dạng (thời điểm, giờ nhận).

| # | Đường | Kịch bản | Kỳ vọng |
|---|---|---|---|
| T1 (G6) | Xác nhận | N1 (10:00, nhận 10:00:05, chi 100.000, còn 900.000), N2 (10:00, nhận 10:00:40, chi 50.000, còn 850.000). Xác nhận N2 rồi N1 | Sau N2: 850.000, mốc (10:00, 10:00:40, N2). Sau N1: vẫn 850.000 (khoá N1 < mốc) |
| T2 (G6) | Xác nhận | Như T1, xác nhận N1 rồi N2 | 900.000 rồi 850.000, mốc chuyển sang N2 |
| T3 | Xác nhận | Hai thông báo cùng thời điểm, cùng giờ nhận (không thể xảy ra với hai thông báo thật, nhưng có thể với dữ liệu cũ thiếu giờ nhận): dòng cũ thiếu `received_at` | Lui về so `<` nghiêm: hành vi như hiện nay (ghi rõ trong test là giới hạn) |
| T4 | Xác nhận | Nháp tay 09:00 chi 100.000 sau khi ví đã lấy 800.000 lúc 10:00 | 700.000 (nhập tay không bao giờ "đã gồm", Quyết định 1) |
| T5 (G4) | Sửa ngày nháp + xác nhận | N1 (10:00, còn 900.000) là nháp; N2 (11:00, chi 50.000, còn 850.000) đã xác nhận → 850.000. Sửa ngày N1 thành 12:00 rồi xác nhận | Vẫn 850.000; `transacted_at` của N1 là 12:00, `bank_transacted_at` vẫn 10:00 |
| T6 (G5) | Chuyển nháp + xác nhận | Ví A (package VCB), ví B (package TCB, mốc 12:00, 1.000.000). Nháp từ A lúc 11:00 chi 100.000, chuyển sang B, xác nhận | B = 900.000 (khác package nên không "đã gồm") |
| T7 (G5) | như T6 | B cùng package VCB | B = 1.000.000 |
| T8 (G1) | Xoá | N10 (10:00, chi 200.000, còn 800.000) xác nhận → 800.000. N955 (09:55, chi 100.000) xác nhận → 800.000. Xoá N955 | 800.000 |
| T9 (G1a) | Xoá | Như T8, xoá N10 (giao dịch tạo mốc) | 800.000; mốc giữ nguyên |
| T10 | Xoá | Tay chi 50.000 lúc 11:00 → 950.000; N (10:00, chi 100.000, còn 900.000) xác nhận khi đã có giao dịch mới hơn → 850.000 (không lấy số ngân hàng, không mốc). Xoá N | 950.000 (không "đã gồm" nên hoàn như cũ) |
| T11 | Xoá khoản hoàn | Thông báo tiền vào 300.000 (còn 1.300.000) xác nhận làm khoản hoàn và trở thành mốc. Xoá khoản hoàn | 1.300.000 |
| T12 | Xoá lãi tách | Trả nợ 110.000 từ thông báo (còn 890.000), xác nhận kèm khoản vay → gốc 100.000 + lãi 10.000, ví lấy 890.000. Xoá giao dịch lãi | 890.000 |
| T13 (G2) | Sửa số tiền | Như T8 sau khi xác nhận N955; sửa số tiền N955 thành 90.000 | 800.000; `BalanceAfterCents` của N955 không đổi |
| T14 | Sửa chiều | Như T13, đổi N955 thành tiền vào | 800.000 |
| T15 | Sửa ngày | Như T13, đổi ngày N955 sang 12:00 | 800.000 |
| T16 | Chuyển ví | Như T13, chuyển N955 sang ví tiền mặt (500.000, không mốc) | Ví ngân hàng 800.000; tiền mặt 400.000 |
| T17 | Chuyển ví giao dịch tạo mốc | Chuyển N10 (giao dịch tạo mốc) sang ví tiền mặt | Ví ngân hàng 800.000, mốc về NULL; tiền mặt −200.000 |
| T18 | Sửa khi không gồm | Như T10, sửa số tiền N thành 120.000 | 830.000 (hoàn +100.000, áp −120.000, như cũ) |
| T19 (G13) | Gộp | Tiền mặt 1.000.000, ghi tay chi 100.000 → 900.000. Ví ngân hàng: thông báo của cùng khoản đó là nháp; thông báo mới hơn lấy số 900.000 (đã gồm khoản này). Gộp | Tiền mặt 1.000.000; ngân hàng 900.000 |
| T20 | Gộp | Ví ngân hàng lấy 800.000 lúc 10:00. Ghi tay chi 100.000 lúc 09:50 (ghi **sau** lần lấy số) → 700.000. Thông báo 09:50 của cùng khoản xác nhận → đã gồm → 700.000. Gộp | 800.000 |
| T21 (G15) | Gộp + khoản vay | Ví 1.000.000. Thông báo chi 110.000 xác nhận không lấy số (đã có giao dịch mới hơn) → 890.000. Bản trùng gắn khoản vay, tách gốc 100.000 + lãi 10.000, xác nhận → 780.000. Gộp, bên thắng là thông báo | 890.000 |
| T22 (G14) | Gộp vào chuyển ví | Ngân hàng 1.000.000; ghi tay chuyển 500.000 sang ví điện tử → 500.000. Thông báo "chi 520.000, còn 480.000" xác nhận, lấy số → 480.000. Gộp | Ngân hàng 480.000; ví điện tử +500.000; không có khoản phí mới |
| T23 | Gộp vào chuyển ví | Như T22 nhưng thông báo xác nhận khi chuyển khoản tay có ngày sau nó (không lấy số) → −20.000. Gộp | Ngân hàng 480.000; khoản phí 20.000 được tạo |
| T24 | Gộp vào chuyển ví | Như T22 nhưng thông báo còn là nháp, không gồm. Gộp | Ngân hàng 480.000; khoản phí 20.000 được tạo |
| T25 | Chuyển đổi (bảo vệ hành vi đúng hiện tại) | Ví A lấy 800.000 từ thông báo chi 200.000 (đã xác nhận, là mốc). Ví B có thông báo tiền vào 200.000 là nháp. Ghép cặp | A 800.000; B +200.000 |
| T26 | Xác nhận + khoản vay | Thông báo trả nợ 110.000 nằm trong số ngân hàng; xác nhận kèm khoản vay có lãi 10.000 | Ví không đổi; giao dịch lãi mang khoá sự kiện của gốc (`Covers` = true) |

Mỗi hàng là một test đỏ trước khi sửa; T25 và T10/T18/T23/T24 là test bảo vệ hành vi đúng hiện có, nên phải xanh cả trước lẫn sau. T1–T7 có bản unit (vị từ thuần) và bản tích hợp; phần còn lại là tích hợp.

### Rủi ro và chỗ có thể sinh lỗi mới

1. **Thiếu sao chép khoá sự kiện ở một đường tạo / chuyển giao dịch ngân hàng.** Thiếu thì giao dịch đó rơi về nhánh "dòng cũ" (`<` nghiêm theo `bank_transacted_at` = NULL → không bao giờ "đã gồm") và lỗi cũ quay lại lặng lẽ. Chặn: `BankEvent.CopyTo` duy nhất; CHECK ở DB nếu dữ liệu cho phép (bước 5 của backfill); test kiến trúc cấm gán `NotificationLogId` ngoài các hàm đã duyệt.
2. **Backfill sai mốc** (chọn nhầm giao dịch tạo mốc). Điều kiện chọn khắt khe, không chắc thì để NULL, và hành vi khi NULL đúng bằng hiện nay. Đếm trên staging trước: số ví có mốc, số ví điền được id.
3. **Quy tắc mới cố ý làm số dư khác "tổng sổ"**: sau khi xoá một giao dịch đã gồm, ví ≠ số đầu + Σ giao dịch còn lại. Đây chính là Quyết định 1, nhưng mọi chỗ đang ngầm giả định số dư bằng tổng sổ sẽ lệch: dựng lại số dư trong dự báo (`GetRawTransactionsAsync`), kiểm tra tính nhất quán nếu có, xuất dữ liệu. Phải rà các chỗ đó và ghi vào tài liệu API.
4. **Vế đích của Transfer không bao giờ "đã gồm".** Một chuyển ví đã gộp thông báo tiền vào ở ví đích (ví đích đã lấy số ngân hàng có gồm khoản đó): xoá chuyển ví thì ví đích vẫn bị trừ. Muốn đúng cần khoá sự kiện thứ hai cho vế đích. Đề xuất ghi là giới hạn, vì chuyển ví ghi tay rồi gộp cả hai chiều là đường hiếm.
5. **Nhập tay bị "nuốt"** vẫn đổi số dư khi xoá hay gộp (Quyết định 1, giới hạn đã biết). T20 cho thấy nếu nhập tay **sau** lần lấy số thì kết quả đúng; nếu **trước** thì gộp làm ví cao hơn ngân hàng đúng bằng số tiền đó.
6. **Chuyển giao dịch tạo mốc sang ví khác** xoá mốc ví cũ: các nháp cũ hơn của ví cũ, khi xác nhận sau đó, sẽ được cộng/trừ lại như thường (không còn mốc che), dù số dư hiện tại (số của ví khác) đã sai sẵn. Hiếm (thông báo gán nhầm ví), và cần điều chỉnh tay.
7. **Hiệu năng**: truy vấn "có giao dịch mới hơn" so theo cặp có `COALESCE`. Cần index `(financial_account_id, status, bank_transacted_at)` hoặc chấp nhận quét theo ví (mỗi ví vài nghìn dòng).
8. **Đồng thời**: hai lượt lấy số ngân hàng trên cùng ví đã bị `xmin` của ví bắt (ba cột mốc ghi cùng dòng); lượt thua chạy lại và thấy mốc mới. Không đổi so với hiện nay.
9. **G3 gộp vào**: chặn số dư ngân hàng ngoài `[0, MaxAmountCents]` lúc lấy số; chặn số tiền ở đường tạo nháp làm riêng (một commit P2).

### Câu hỏi cần chủ sản phẩm quyết trước khi code

- **Q1. Điều chỉnh số dư thủ công chưa tồn tại.** Đề xuất: `POST /financial-accounts/{id}/balance-adjustments { targetBalanceCents, note }`. Đường này ghi số dư mới, xoá mốc ngân hàng (ba cột về NULL, để thông báo sau lấy số lại từ đầu) và ghi một dòng audit; không tạo giao dịch, nên không là chi hay thu ở báo cáo nào. Phương án khác là tạo một giao dịch "điều chỉnh" loại `Transfer` không ví đích, nhưng như vậy sẽ hiện trong sổ và xuất dữ liệu. Chọn phương án nào?
- **Q2. Vế đích của Transfer** (rủi ro 4): ghi giới hạn, hay thêm khoá sự kiện thứ hai ngay trong đợt này?
- **Q3. Rủi ro 3**: chấp nhận số dư khác tổng sổ, và ghi vào `docs/` (API ví + runbook)?

## Quyết định lượt 2 (chủ sản phẩm, 2026-12-01)

Thiết kế vị từ được duyệt.
- **Q1:** làm `POST /financial-accounts/{id}/balance-adjustments`.
- **Q2:** vế đích của chuyển ví ghi là giới hạn đã biết.
- **Q3:** chấp nhận số dư khác tổng sổ, và rà mọi chỗ giả định ngược lại (kết quả ở mục dưới).
- Xoá `TransactionConfirmationEffects`.

## Bước C: đã làm (2026-12-01)

| Việc | Commit | Ghi chú |
|---|---|---|
| 1. Migration `AddBankEventKey` (5 cột) + backfill bước 1–4 | `4bc9aeb4` | Test trên DB ở trạng thái `main` có thông báo, có ví đã có mốc (`AddBankEventKeyMigrationTests`); bỏ backfill thì test đỏ. **Bước 5 (CHECK nguồn notification phải có khoá) bỏ**: các helper của test tích hợp chèn thẳng giao dịch nguồn notification không có log, nên đếm trên DB test ra khác 0. Ghi là giới hạn |
| 2. `BankEvent` (Stamp / CopyKey / DetachLog / AttachLog / In) | `5f85aef5` | Gắn ở đường tạo nháp và job thử lại; gộp và chuyển đổi chép khoá trước khi tính số dư; lãi tách chép khoá của gốc (`LoanLinkSync`, `LoanService`); phí chuyển ví chép khoá của chiều tiền ra (`40ac4247`). Test kiến trúc cấm gán `NotificationLogId` hay ba cột khoá ngoài `BankEvent` |
| 3. `FinancialAccount.Covers` / `Adopt` / `ClearBankAnchor` / `ReleaseAnchorOf` + `HasConfirmedNewerAsync` + index `ix_transactions_account_bank_event` | `17b72f0a` | Unit T1–T7 (`FinancialAccountCoversTests`). Test kiến trúc: chỉ `FinancialAccount` đọc và ghi ba cột mốc. Số dư ngân hàng ngoài `[0, 100 tỷ]` không được lấy |
| 4. Áp vị từ cho từng đường | `40ac4247` | `BankCoverageTests` T1, T2, T4–T6, T8–T26. Chạy trên code trước khi sửa: T10, T18, T20, T23, T24, T25 xanh (cùng T1, T2, T5, T6, sửa ở bước 3); T8, T9, T11–T14, T16, T17, T19, T21, T22, T26 đỏ đúng con số dự kiến. Sau khi sửa: tất cả xanh |
| 5. G3: trần 100 tỷ ở đường thông báo, job thử lại, xác nhận (`TRANSACTION_AMOUNT_TOO_LARGE`) + CHECK `chk_transactions_amount_range` | `21abe963` | CHECK thêm `NOT VALID` (dòng cũ chưa kiểm, dòng mới có); VALIDATE sau khi đếm trên DB thật |
| Xoá `TransactionConfirmationEffects` | `abc1955c` | |
| 6. Điều chỉnh số dư (Q1) | `77c0a3d1` | `BalanceAdjustmentTests` (10). Tài liệu `docs/financial-accounts-api.md` (quy tắc số dư, endpoint, "Báo nhóm Flutter"), runbook "số dư ví không khớp ngân hàng" |
| 7. TP3 | `d535f954` | Unique của `client_request_id` thành lỗi thử lại được; lần thử lại trả bản đã lưu |
| 7. G17 | `b946431a` | Thêm điều kiện cùng ví. **Không xảy ra được với dữ liệu hiện tại**: `uq_financial_accounts_user_package` cho mỗi người một ví cho mỗi app ngân hàng |
| 7. G16 | `b2c09de3` | Thêm `RowLockedLink/Unlink`; test đua bắt được lỗi ngay lượt đầu trên code cũ |
| 7. G9 | `7c1ad2e7` | Job thử lại nhận log `Pending` cũ hơn 10 phút; log đã có nháp thì chỉ đóng; xoá kết quả AI cũ trước khi ghi lại |
| 7. G7 | `4779fc58` | Unique `uq_notification_logs_user_content_hash` (trừ Ignored); migration tách bản trùng cũ, không xoá log nào; code cũ trên index mới ra 500 trong test đua |
| 7. G10 | `bcaba049` | Cột `budget_periods.net_spent_cents` (NULL = chưa biết), chỉ đường tính lại (có hoàn) ghi; sửa cả ngân sách cá nhân lẫn nhóm |

Khác với thiết kế đã duyệt (đã cân nhắc, ghi lại để duyệt):
- **G14, dòng phí:** thông báo đã gồm thì dòng "Phí giao dịch" **vẫn được tạo** (là chi tiêu thật, báo cáo phải thấy) nhưng không trừ ví. Thiết kế ghi "không trừ phí"; T22 kiểm cả hai điều.
- **T7 (cùng package, ví khác) không dựng được**: `uq_financial_accounts_user_package`. Nhánh thiếu package của vị từ có unit test. G5 vì vậy chỉ còn ca "khác ngân hàng" (T6).
- **T20 xanh cả trước lẫn sau**: khi nhập tay có ngày **sau** lần lấy số, code cũ cũng ra đúng 800.000 do hai lỗi bù nhau. Test giữ lại để bảo vệ.
- **T21 dựng qua "không trùng"**: nháp đang nghi trùng không gắn khoản vay được (`LoanPolicy.IsEligible`), nên ca G15 chỉ xảy ra khi người dùng bấm "không trùng", gắn khoản vay, rồi lại gộp. Vẫn là P2.
- **G10 không lưu số ròng cho mọi kỳ**: kỳ của tháng cũ được tạo lười với gốc 0, nên "số ròng" của nó không đúng; chặn ở 0 sau mỗi delta đang che đúng trường hợp đó.
- **`note` của điều chỉnh số dư**: lượt 3 quyết định bỏ hẳn trường này khỏi API (không nhận, không lưu); audit chỉ ghi ví, số dư cũ, số dư mới.

## Q3: những chỗ ngầm giả định "số dư = tổng sổ"

| Chỗ | Có giả định không | Ảnh hưởng của quy tắc mới |
|---|---|---|
| Dự báo dòng tiền (`ForecastService.cs:139, 258`, `CashflowEngine`) | **Không.** Điểm xuất phát là số dư ví hiện tại (`a.BalanceCents`), rồi chiếu tới bằng thói quen và khoản định kỳ. Không dựng lại số dư từ giao dịch | **Không bị ảnh hưởng**, và còn đúng hơn: số dư khởi đầu bám số ngân hàng thay vì bị lệch sau mỗi lần xoá/sửa |
| Dựng số dư quá khứ của dự báo (`GetRawTransactionsAsync`) | Chỉ dùng ở `ForecastAccuracyService.FillActualsAsync` | Xem dòng dưới |
| Độ chính xác dự báo (`ForecastAccuracyService.cs:106-115`) | **Có.** "Số thực tế" = số dư lúc chụp + Σ dòng tiền giao dịch trong cửa sổ | **Bị ảnh hưởng, chỉ ở số đo nội bộ** (trang Ops, không hiện cho người dùng). Ba nguồn lệch: lấy số ngân hàng trong cửa sổ (có từ trước), xoá/sửa một giao dịch đã gồm (mới), điều chỉnh số dư (mới, không có giao dịch). Đề xuất về sau: chụp số dư ví lúc tới hạn thay vì cộng giao dịch. Ghi vào TASKS |
| Backtest (`FinMate.Backtest`) | Có, nhưng trên dữ liệu tổng hợp | **Không bị ảnh hưởng**: thế giới tổng hợp không có thông báo, không có mốc ngân hàng |
| Kiểm tra nhất quán | **Không có** job nào đối chiếu số dư ví với tổng sổ (chỉ có đối soát thanh toán thuê bao) | Không có gì để sửa |
| Xuất dữ liệu | CSV giao dịch **không** có cột số dư; gói ZIP xuất `balanceCents` của ví và giao dịch riêng rẽ, không có chỗ nào tính lại | Không sai; người dùng tự cộng giao dịch trong bảng tính sẽ không khớp số dư ví. Đã ghi trong `docs/financial-accounts-api.md`. Ba cột khoá sự kiện, hai cột mốc và `net_spent_cents` **không** được đưa vào gói (dữ liệu kỹ thuật, không phải nội dung người dùng nhập) |
| Báo cáo tháng, cơ cấu danh mục, ngân sách | Tính từ giao dịch, không đọc số dư ví | Không bị ảnh hưởng |
| Tài sản ròng, chi tiêu an toàn, kiểm tra trước khi mua, cảnh báo số dư thấp | Đọc số dư ví | Không bị ảnh hưởng (dùng số dư làm sự thật) |
| `DemoUserSeeder.cs:91` | Đặt số dư = số đầu + Σ giao dịch | Chỉ dữ liệu demo, không có thông báo; đúng |

## Giới hạn đã biết (cũng ghi ở TASKS Phase 103)

- Vế **đích** của chuyển ví không bao giờ "đã gồm" (Q2).
- Nhập tay đã xác nhận **trước** lần lấy số ngân hàng bị "nuốt": xoá hay gộp nó vẫn đổi ví (Quyết định 1). Sửa bằng điều chỉnh tay.
- Mốc cũ không tìm lại được giao dịch tạo mốc (backfill để NULL) dùng so sánh nghiêm như trước; chuyển giao dịch tạo mốc cũ sang ví khác không bỏ mốc.
- CHECK "giao dịch nguồn notification phải có khoá sự kiện" (`chk_transactions_bank_event_key`) thêm ở lượt 3 dạng `NOT VALID`, sau khi helper test được sửa và migration điền khoá = `transacted_at` cho dòng cũ không có log.
- `chk_transactions_amount_range` là `NOT VALID` cho tới khi VALIDATE trên DB thật.
- Kỳ ngân sách cũ đã bị chặn ở 0 với số ròng âm thật (trước bản này) vẫn sai cho tới lần tính lại sau (bất kỳ thao tác hoàn nào chạm kỳ đó).
- G8 (hai giao dịch giống hệt trong cùng phút), G12 (xoá ví đua với tạo nháp), TP2 (việc sau lưu chạy trước commit), TP4 (khoản nhập tay ngày tương lai chặn việc lấy số ngân hàng): không sửa.
- Độ chính xác dự báo đo "số thực tế" bằng tổng giao dịch (mục Q3).

## Những đường tạo ra dòng "do ngân hàng báo" (PR #55, trước ultrareview)

`IsBankReported` không phải cột: nó là `source = 'notification'` hoặc `merged_sources` chứa `'notification'`. Mọi đường làm một dòng thành "do ngân hàng báo":

| Đường | Ghi khoá sự kiện | Ghi chú |
|---|---|---|
| Nháp từ thông báo (`AnalyzeNotificationCommandHandler`) | `BankEvent.Stamp` | |
| Job thử lại (`RetryFailedNotificationJob`) | `BankEvent.Stamp` | |
| Gộp (`MergeTransactionsCommand`, `merged_sources`) | `BankEvent.CopyKey` (bên bị gộp → bên giữ lại) | Bên nào mang `notification` đều đã có khoá (CHECK), nên bên giữ lại luôn có khoá |
| Gộp vào chuyển ví tay (`MergeIntoTransferAsync`, `merged_sources`) | `BankEvent.UseKeyOf` chỉ khi thông báo là **tiền ra** | **Không gọi** khi chỉ thông báo tiền vào được gộp: chuyển ví thành "do ngân hàng báo" mà không có khoá, **cố ý** (vế nguồn chưa được ngân hàng nguồn báo; không có khoá thì không bao giờ "đã gồm") |
| Chuyển đổi (`ConvertToTransferCommand`, `merged_sources`) | `BankEvent.UseKeyOf` (chiều tiền ra) cho cặp; chuyển một chiều giữ khoá của chính nó | Chuyển một chiều **tiền vào** giữ khoá của ví nhận, **cố ý** (CHECK đòi khoá trên dòng nguồn notification); ví nguồn có mốc luôn khác package nên không bao giờ "đã gồm" |
| Lãi tách khi gắn khoản vay (`LoanLinkSync`, `LoanService` khi gắn giao dịch có sẵn) | `BankEvent.CopyKey` (từ phần gốc) | Lãi mang `source` của phần gốc |
| Dòng phí chuyển ví (`TransferFee.Build`) | `BankEvent.CopyKey` (từ chiều tiền ra) | Phí mang `source` của chiều tiền ra |
| Tạo tay, chat, giọng nói, hoá đơn, hỗ trợ, quỹ nhóm, khoản vay kèm ví, seed demo | Không cần | Không bao giờ ra `source = 'notification'` (validator chặn), không ghi `merged_sources` |
| SePay, nhập dữ liệu | Không áp dụng | SePay chỉ ghi đơn thuê bao; không có đường nhập giao dịch |

Câu đếm (chỉ đọc) trên DB đã deploy. Kết quả **khác 0 là có thể đúng**: đó là các chuyển ví mới chỉ gộp thông báo tiền vào. Câu thứ hai tách theo loại để phân biệt:

```sql
SELECT count(*) FROM transactions
WHERE (source = 'notification' OR 'notification' = ANY(merged_sources)) AND bank_transacted_at IS NULL AND deleted_at IS NULL;

SELECT transaction_type, source, count(*) FROM transactions
WHERE (source = 'notification' OR 'notification' = ANY(merged_sources)) AND bank_transacted_at IS NULL AND deleted_at IS NULL
GROUP BY 1, 2;
-- Mong đợi: chỉ có dòng ('transfer', 'manual'). Một dòng source = 'notification' nào ở đây là lỗi (CHECK chk_transactions_bank_event_key phải chặn nó).
```

## Giới hạn còn lại sau PR #55 (ghi để làm ở PR riêng)

- **Một khoá cho hai vế của chuyển ví.** Transfer mang đúng một khoá sự kiện: khoá của thông báo tiền ra nếu đã gộp, nếu không thì của thông báo tiền vào. Vị từ hỏi cả hai vế và phân biệt bằng package (mỗi user một ví sống cho mỗi package, `uq_financial_accounts_user_package`). Khi cả hai chiều đều đã được ngân hàng báo (chuyển đổi cặp, hoặc gộp đủ hai thông báo vào chuyển ví tay) và ví ĐÍCH đã lấy số từ thông báo tiền vào, sửa số tiền hay xoá chuyển ví vẫn tính lại ví đích. Test đánh dấu Skip: `BankCoverageTests.PairConversion_EditingTheAmount_LeavesBothAnchoredWallets`, `PairConversion_Deleting_LeavesBothAnchoredWallets`. Sửa: thêm khoá thứ hai cho vế đích (ba cột `counter_bank_*`), chép từ thông báo tiền vào ở chuyển đổi và gộp.
- **Rủi ro ngoài phạm vi: một app ngân hàng, hai tài khoản → số dư nhảy.** Mỗi user chỉ một ví theo dõi được một package, nên mọi thông báo của app dồn vào ví đó. Nếu app gửi thông báo của hai tài khoản (ví dụ tài khoản thanh toán và tài khoản tiết kiệm trong cùng app VCB), ví lấy số dư của tài khoản nào báo sau cùng, nên số dư nhảy qua lại. Muốn sửa phải phân biệt tài khoản trong nội dung thông báo (ví dụ số tài khoản rút gọn) và cho nhiều ví cùng package; khi đó phải xem lại vị từ (dựa trên bất biến một package, một ví).


## Vị từ Covers (bản cuối)

`FinancialAccount.Covers(w, t)`, trả lời "sự kiện ngân hàng của `t` đã nằm trong số dư ví `w` lấy từ ngân hàng chưa". Một quy tắc, không phân biệt vế nguồn / vế đích:

```
Covers(w, t) =  t.bank_transacted_at IS NOT NULL
             ∧  t.bank_package_name IS NOT NULL ∧ w.package_name IS NOT NULL ∧ t.bank_package_name = w.package_name
             ∧  t do ngân hàng báo (source = 'notification' hoặc merged_sources chứa 'notification')
             ∧  w là một vế của t (t.financial_account_id = w.id ∨ t.counter_account_id = w.id)
             ∧  w có mốc (bank_balance_as_of IS NOT NULL)
             ∧  ( t.id = w.bank_balance_transaction_id
                ∨ hết(khoảng(t.bank_transacted_at)) ≤ đầu(khoảng(w.bank_balance_as_of))                    -- chắc chắn sớm hơn
                ∨ ( khoảng(t) chồng khoảng(mốc)                                                              -- không chắc
                    ∧ t.bank_received_at ≤ w.bank_balance_received_at ) )                                    -- cả hai lúc nhận có giá trị

khoảng(x), giờ Việt Nam, nửa mở:  đúng 00:00:00 → cả ngày;  giây (và phần lẻ) = 0 → cả phút;  còn lại → một điểm
```

**Cập nhật 2026-12-02 (Greptile PR #55):** so theo khoảng thay vì so điểm, vì ngân hàng có khi chỉ ghi ngày hoặc phút (ai-service dựng thành 00:00:00 hoặc giây 0). Bắt đầu sau khi khoảng của mốc kết thúc → không gồm. Một quy tắc cho mọi mốc; mốc điều chỉnh tay là một điểm (`AnchorAtAdjustment` thêm 1 µs khi rơi đúng giây 0). Với giờ có giây (mọi test cũ) kết quả giống hệt bản trước: T1–T26, T22b, Path1_*, test ZaloPay và T7 xanh, không đổi kỳ vọng.

**Bất biến dựa vào:** mỗi user có tối đa một ví **sống** cho mỗi package: unique index `uq_financial_accounts_user_package` trên `(user_id, package_name)` lọc `package_name IS NOT NULL AND deleted_at IS NULL` (`FinancialAccountConfiguration.cs`). Package của ví chỉ lấy từ provider lúc tạo và không đổi được; `provider_configs.package_name` cũng duy nhất. Test giữ bất biến: `WalletPackageUniquenessTests`. Nhờ đó package của khoá chỉ ra đúng một ví, nên điều kiện cùng package vừa chọn đúng vế của một chuyển ví, vừa loại sự kiện của ngân hàng khác. Bỏ ràng buộc này thì phải xem lại vị từ.

**Vì sao không điền package từ ví cho dòng cũ:** migration `RequireBankEventKeyOnNotifications` điền `bank_transacted_at = transacted_at` cho dòng notification cũ không có log nhưng **để package null**. Dòng đó có thể đã được chuyển sang ví khác sau khi tạo; điền package của ví hiện tại có thể khiến nó thành "đã gồm" nhầm ở ví đó. Để null thì dòng không bao giờ "đã gồm", tức giữ đúng hành vi trước PR (xoá/sửa vẫn đổi ví). Test: `BankCoverageTests.ALegacyNotificationRowWithoutAPackage_IsNeverCovered_EditingItAppliesTheDifference`.

Câu đếm chỉ đọc trên DB đã deploy (số dòng có khoá nhưng không có package, tức các dòng cũ không log ở trên):

```sql
SELECT count(*) FROM transactions WHERE bank_transacted_at IS NOT NULL AND bank_package_name IS NULL AND deleted_at IS NULL;
```

## Ultrareview PR #55 (2026-12-01)

Chạy trên nhánh tạm `review-head/pr55` → `review-base/pr55` (cây giống hệt `fix/transactions-review` ở `5a59d621`). 8 phát hiện, đối chiếu với code rồi chủ sản phẩm quyết.

| # | Phát hiện | Kết luận | Xử lý |
|---|---|---|---|
| F1 | Gộp thông báo tiền ra vào chuyển ví tay, thông báo đã nằm trong số ngân hàng: không hoàn vế nguồn của chuyển ví | Đúng một phần | Không sửa: giới hạn "nhập tay bị nuốt" (dưới) |
| F2 | Gộp thường: nhập tay đã bị số ngân hàng nuốt vẫn được hoàn, ví cao hơn ngân hàng | Đúng | Không sửa: cùng giới hạn |
| F3 | Điều chỉnh số dư xoá mốc → xác nhận nháp cũ hơn ghi đè số vừa đặt | Đúng, P1 | Điều chỉnh đặt mốc = (lúc điều chỉnh, lúc điều chỉnh), không id giao dịch; `Covers` không đổi (`15a0c6f8`) |
| F4 | Chốt lại `daily_summaries` chạy trong transaction khoá dòng; upsert đọc-rồi-thêm đua nhau ra 23505 và làm hỏng transaction | Đúng | `INSERT … ON CONFLICT DO UPDATE`; trong `RunWith*Locked` thì hoãn tới sau commit (`AfterCommitQueue`), lỗi chỉ ghi loại exception (`4edd5d45`) |
| F5 | Job thử lại nhận mọi log Pending, kể cả log đã mất nội dung sau 90 ngày | Đúng | Chỉ log trong `notifications.retryMaxAgeHours` (mặc định 48, 1–720); cũ hơn đóng lại `abandoned_too_old`, không gửi AI (`67b15534`) |
| F6 | `SumConfirmedSpendAsync`, `SumSharedSpendAsync` không còn ai gọi | Đúng | Xoá (`ca9e5162`) |
| F7 | `ix_transactions_account_bank_event` chỉ dùng được cột đầu | Đúng | Migration mới `BankEventExpressionIndexes`: hai index theo `COALESCE(bank_transacted_at, transacted_at)` (vế nguồn, vế đích); truy vấn tách hai câu + cận `>=`; test EXPLAIN (`ce5c55ee`) |
| F8 | Hai index trùng cột trên `notification_logs` | Đúng một phần (index cũ còn phục vụ log Ignored) | Cùng migration: thu hẹp index cũ về `WHERE status = 'ignored'` (`ce5c55ee`) |

### Giới hạn "nhập tay bị nuốt" (F1, F2)

Code không biết một khoản nhập tay đã xác nhận có nằm trong số ngân hàng hay không: điều đó phụ thuộc nó được xác nhận **trước** hay **sau** lần ví lấy số ngân hàng, và dữ liệu hiện có không ghi lần lấy số xảy ra lúc nào. Mỗi đường gộp vì vậy phải chọn một giả định, và giả định nào cũng sai ở một trong hai thứ tự.

Ví dụ: ví đang có số ngân hàng B, sự kiện ngân hàng D (đã gồm trong B theo mốc), khoản nhập tay M cùng tiền với D.

| Đường | Thứ tự | `main` | PR #55 |
|---|---|---|---|
| Gộp thường (`MoveMoneyAsync`, F2): M đã xác nhận giữ lại, thông báo D là nháp | M xác nhận **trước** khi lấy số (bị nuốt) | Đúng (hoàn M rồi áp lại M: ví không đổi) | **Sai**: hoàn M, áp 0 → ví cao hơn ngân hàng đúng bằng M |
| | M xác nhận **sau** khi lấy số | Sai: ví thấp hơn ngân hàng đúng bằng M | Đúng (hoàn M, áp 0 → ví = B) |
| Gộp vào chuyển ví tay (`MergeIntoTransferAsync`, F1): chuyển ví tay T, thông báo tiền ra D = T + phí đã xác nhận | T ghi **trước** khi lấy số (bị nuốt, T22) | Sai: ví cao hơn ngân hàng đúng bằng T | Đúng (không hoàn D, không trừ phí) |
| | T ghi **sau** khi lấy số | Đúng (cộng lại D, trừ phí → ví = B) | **Sai**: ví thấp hơn ngân hàng đúng bằng T |

Cả hai đường PR #55 đều đổi chiều so với `main`: đúng ở thứ tự `main` sai và ngược lại. Với F1 đây là **regression có chủ đích**: PR chọn giả định "đã nằm trong số ngân hàng" để mọi đường dùng chung một vị từ `Covers`. F2 cũng đổi chiều như vậy (bảng trên, đọc từ `origin/main` `MoveMoneyAsync`: survivor đã xác nhận thì hoàn rồi áp lại đúng số đó). Chưa đo được thứ tự nào hay gặp hơn. Người dùng sửa bằng điều chỉnh số dư tay (sau F3 điều chỉnh đặt mốc mới nên không bị nháp cũ ghi đè).

**Hướng sửa tận gốc (PR sau, cùng "khoá thứ hai"):** ghi thời điểm server lấy số ngân hàng trên ví (`bank_balance_adopted_at`, đặt ở `Adopt` và ở điều chỉnh tay). Một khoản nhập tay được xác nhận (cần thêm thời điểm xác nhận cho nháp) **trước** `bank_balance_adopted_at` và có thời điểm giao dịch không sau mốc thì đã bị nuốt (tác động 0); còn lại là đã trừ ví. Hai đường gộp, xoá và sửa dùng chung câu hỏi đó, nên F1, F2 và giới hạn "xoá nhập tay bị nuốt vẫn đổi ví" cùng được sửa. Dòng cũ không có thời điểm lấy số giữ hành vi hiện tại.

### Đo F1/F2 (2026-12-02)

Bốn test trong `SwallowedManualEntryMergeTests` (để Skip "đo F1/F2, chờ quyết định"), kỳ vọng là số đúng (ví = số ngân hàng). Chạy trên PR #55 (`0452eaff`) và trên `origin/main` (`8ebcec23`, worktree tạm, chép thêm helper `BankBalanceApi`).

| Đường | Khoản nhập tay xác nhận | PR #55 | `origin/main` |
|---|---|---|---|
| `MoveMoneyAsync` (F2) | trước khi ví lấy số | ✗ 950.000 (cao hơn ngân hàng 100.000) | ✓ 850.000 |
| `MoveMoneyAsync` (F2) | sau khi ví lấy số | ✓ 800.000 | ✗ 700.000 (thấp hơn 100.000) |
| `MergeIntoTransferAsync` (F1) | trước khi ví lấy số (= T22) | ✓ 490.000 | ✗ 990.000 (cao hơn 500.000) |
| `MergeIntoTransferAsync` (F1) | sau khi ví lấy số | ✗ 195.000 (thấp hơn 400.000) | ✓ 595.000 |

Hai bên là ảnh gương: không bên nào đúng cả bốn.

**Có mốc thời gian xác nhận không:** không. `transactions` không có cột thời điểm xác nhận (`Transaction.cs`: chỉ `TransactedAt`, `BankTransactedAt`, `BankReceivedAt`, `CreatedAt`, `UpdatedAt`, …). Xác nhận nháp chỉ đặt `Status` và `UpdatedAt` (`ConfirmTransactionCommandHandler.cs:139-140`, `:252-253`), và mọi lần sửa sau đó ghi đè `UpdatedAt`. Khoản tạo thẳng `Confirmed` có `CreatedAt = UpdatedAt = now` (`CreateManualTransactionCommandHandler.cs:129-135`, `CreateTransferCommandHandler.cs:98-106`), nên với riêng chúng `CreatedAt` là lúc xác nhận; với nháp được xác nhận sau thì không có. Ví cũng không ghi lúc lấy số: `bank_balance_as_of` là giờ ngân hàng của sự kiện, không phải giờ server. Sửa tận gốc cần cả hai cột: `transactions.confirmed_at` và `financial_accounts.bank_balance_adopted_at`.

## Greptile PR #55, lượt sau ultrareview (2026-12-02)

| Nhận xét | Kết luận | Xử lý |
|---|---|---|
| 4757268434: gộp hai dòng ngân hàng không trừ ví nhờ khoá đã gồm của bên bị gộp, nhưng bên giữ lại giữ khoá chưa gồm của nó; xoá nó cộng lại 100.000 | Đúng (test mở rộng tới bước xoá: 1.000.000 thay vì 900.000) | Bên giữ lại nhận khoá đã quyết định không trừ (`BankEvent.KeepCoveredKey`) (`c6b25bd2`) |
| 4757268457: mốc điều chỉnh là giờ chính xác, thông báo chỉ ghi ngày hay phút bị đọc thành sớm hơn nên bị nuốt | Đúng (test (a), (b) đỏ; (c) xanh cả trước lẫn sau, giữ hành vi) | So theo khoảng, một quy tắc cho mọi mốc (`fd352ec8`) |

Kèm theo: test EXPLAIN của F7 dựng bảng tạm chỉ mang index đang kiểm (chép định nghĩa từ `pg_indexes`), seqscan tắt, nên không phụ thuộc việc planner chọn index; đỏ khi bỏ điều kiện `>=` (`e42e703e`).

## Greptile PR #55, nhận xét 4759660272 và thử hướng B (2026-12-02)

**Một hàm thứ tự sự kiện ngân hàng** (`bdd9f0e3`). `Covers` đã so theo khoảng nhưng `HasConfirmedNewerAsync` (kiểm trước khi lấy số ngân hàng) vẫn so timestamp thô trong SQL: xác nhận thông báo 10:00:30 rồi một thông báo chỉ ghi ngày cùng ngày, nhận sau, thì `Covers` cho qua (trừ tiền) nhưng câu SQL coi 10:00:30 mới hơn 00:00 nên không lấy số mới (T27: 850.000 thay vì 800.000). Giờ `BankEventOrder.Compare` (Domain) là hàm duy nhất: khoảng theo độ chính xác, chồng nhau thì so lúc nhận, thiếu lúc nhận thì `Unknown`. `Covers` = `Before` hoặc `Same`; "có giao dịch đã xác nhận mới hơn" = có ứng viên `After`. SQL chỉ lọc ứng viên cùng ví bằng cận dưới `đầu khoảng − 1 ngày` (vẫn qua index biểu thức, test EXPLAIN giữ), rồi so từng ứng viên bằng chính hàm đó trong C#.

Grep mọi chỗ so `bank_transacted_at` / `bank_received_at` / mốc trong `Domain`, `Application`, `Infrastructure`, `API` (bỏ migration): chỉ có hai, `FinancialAccount.Covers` và `TransactionRepository.HasConfirmedNewerAsync` (gọi từ `ConfirmTransactionCommandHandler.cs:283`); cả hai đã chuyển. `Adopt` không so gì. Migration `AddBankEventKey` chọn mốc bằng SQL lúc backfill; nó đã chạy nên giữ nguyên. Hệ quả cần biết: một dòng không có lúc nhận (nhập tay) chồng khoảng với thông báo (ví dụ nhập tay 10:00:30 và thông báo chỉ ghi ngày) giờ là `Unknown`, không chặn việc lấy số; trước đây so thô thì nhập tay 10:00:30 chặn. Với giờ có giây thì kết quả như cũ. Test vị từ không đổi kỳ vọng; T28 (thông báo cũ hơn thật, có nhập tay mới hơn, không lấy số) xanh cả trước lẫn sau.

**Hướng B cho F1/F2: thử, dừng.** Yêu cầu: `MoveMoneyAsync` về hành vi main, `MergeIntoTransferAsync` giữ nguyên; hai test thứ tự "trước" phải xanh. Hai cách đã thử (chạy `SwallowedManualEntryMergeTests` bỏ Skip + `BankCoverageTests` + mọi lớp `Merge*`):

| Cách | Hai test "trước" | Test cũ đỏ |
|---|---|---|
| H: cặp đã gồm thì phần nhập tay đã tác động lên chính ví đích coi như bị nuốt (không hoàn, không trừ lại) | xanh | **T20** (700.000 thay vì 800.000) |
| Main nguyên văn (hoàn đủ số mọi bản đã xác nhận; chỉ bỏ trừ khi cả hai còn nháp; vị từ cũ thay bằng `Covers`) | xanh | **T19** (G13, 750.000 thay vì 850.000), **T21** (G15, 880.000 thay vì 890.000) |

T20 là thứ tự "sau" của F2 với thông báo đã xác nhận; main ra đúng T20 chỉ vì hoàn số tiền của thông báo đã gồm (chưa từng trừ), cùng kiểu lỗi G13/G14. Không có cách nào cho cả "trước" xanh mà giữ T19, T20, T21 khi chưa có `confirmed_at` + `bank_balance_adopted_at`. Đã hoàn nguyên; chờ chủ sản phẩm quyết.

**Quyết định (chủ sản phẩm, 2026-12-02): (b) giữ nguyên code ở PR #55.** PR sửa G13, G15 và T20; đổi lại, gộp thường ở thứ tự "nhập tay xác nhận trước khi ví lấy số" làm ví cao hơn ngân hàng đúng bằng số tiền nhập tay, tự đúng lại khi xác nhận thông báo kế tiếp có số dư, hoặc người dùng điều chỉnh số dư. Sửa tận gốc ở PR sau (`transactions.confirmed_at` + `financial_accounts.bank_balance_adopted_at`, gộp chung "khoá thứ hai cho chuyển ví"); 4 test đo để Skip với lý do đó. Greptile thêm một nhận xét P2 (`HasConfirmedNewerAsync` đọc hết ứng viên sau cận dưới, không dừng sớm): không sửa ở PR #55 theo quyết định này, đưa vào cùng PR sau.

Cập nhật 2026-12-02: `MergeIntoTransfer_TransferRecordedBeforeTheBankBalance_EndsAtTheBankBalance` xanh trên PR #55 nên bỏ Skip; chỉ ba test đỏ còn Skip.

