# Trợ lý làm thêm việc trên app — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Trợ lý làm được thêm 7 lệnh chat (mục tiêu, định kỳ, chuyển ví, giao dịch cũ), gợi ý thêm 3 nút sau phân tích, và áp dụng cả một kế hoạch bằng một lần bấm.

**Architecture:** Lệnh chat đi khuôn có sẵn: `ai-service` `item_parser.py` đọc câu → `ChatItem` → app `_applyNamed`/`_presentItem` tìm đối tượng của CHÍNH người dùng và gọi API sẵn có (hoàn tác được thì làm ngay kèm "Hoàn tác", không hoàn tác được thì thẻ xác nhận). Nút đề xuất do code công cụ agent (backend) sinh từ bằng chứng của nó; gói kế hoạch là danh sách chỉ số nút backend gửi kèm, app chạy lần lượt và tự hoàn tác khi lỗi.

**Tech Stack:** ai-service Python 3.11 FastAPI; backend ASP.NET Core 9; app Flutter (Riverpod).

**Spec:** `docs/superpowers/specs/2026-12-03-assistant-app-actions-design.md`

**Repo:** backend + ai-service ở `E:\Ki 9\Model AI\FinMate_BE` (nhánh `dev/tuan`); app ở `E:\Ki 9\Capstone_Project\FinMate_FE` (nhánh `dev/tuan`).

## Global Constraints

- Từ vựng, mẫu câu, câu hỏi lại: `ai-service/app/data/intent_cues.json` (lists/patterns/replies/thresholds). Không thêm từ khoá vào code (`test_no_vocabulary_in_code.py` kiểm).
- Con số cấu hình: system config (`AgentSettings`); câu chữ trên nút/bằng chứng: `AgentTexts.Catalog` (admin sửa qua `agent.texts`).
- Số tiền và ngày chỉ do luật đọc câu hoặc code công cụ tính, không do LLM. Mọi số trên nút có bằng chứng trong lượt đó (`EvidenceIds`).
- Không thêm API backend cho lệnh chat; app chỉ gọi API sẵn có của chính người dùng.
- Tên người của khoản vay không vào kết quả công cụ agent (Phase 90).
- Tìm đối tượng: 0 → báo không thấy; đúng 1 → làm; >1 → liệt kê, không làm gì.
- Góp tiền, huỷ mục tiêu, xoá giao dịch: thẻ xác nhận trước. Các lệnh khác: làm ngay + "Hoàn tác".
- Không đặt tên người dùng/email vào bất cứ đâu. Không đọc `.env`.
- Chỉ chạy test phần đã sửa; chạy rộng phải hỏi user. Rebuild stack 8080 phải hỏi. **Commit chỉ khi user bảo**, add từng đường dẫn.

**Lệnh test:**
- ai-service: `MSYS_NO_PATHCONV=1 docker run --rm -v "E:/Ki 9/Model AI/FinMate_BE/ai-service:/src" -w /src --entrypoint python finmate_be-ai-service -m pytest <file> -q`
- backend (từ `backend/`): `dotnet test FinMate.Tests --filter "FullyQualifiedName~<Class>"`
- app (từ `FinMate_FE/`): `flutter test <file>`

## Review Focus

1. "chuyển khoản cho An 500k" (chi cho người khác) vẫn là ghi giao dịch, không thành lệnh chuyển ví → test ở Task 7.
2. "sửa khoản phở hôm qua thành 60k" không được ghi thêm giao dịch "phở 60k" → test ở Task 8.
3. Tên khớp 2 mục tiêu / 2 giao dịch → liệt kê, không đổi gì → test ở Task 9 và 10.
4. Gói có chỉ số nút ngoài danh sách hoặc nút không áp dụng được → app bỏ qua gói, nút lẻ vẫn chạy → test ở Task 12.
5. Gói lỗi ở bước 2 → bước 1 được hoàn tác, thẻ báo lý do → test ở Task 12.

---

## Phần B — Nút đề xuất mới

### Task 1: Nút "Tạo quỹ khẩn cấp" (runway, stress_test)

**Files:**
- Create: `backend/FinMate.Application/Agent/Tools/EmergencyFund.cs`
- Modify: `backend/FinMate.Application/Agent/Tools/RunwayTool.cs`, `StressTestTool.cs` (constructor thêm `ISavingGoalRepository goals, ISystemConfigProvider config`)
- Modify: `backend/FinMate.Application/Agent/Actions/SuggestedAction.cs` (`SuggestedActionDto` thêm tham số cuối `string? Name = null`)
- Modify: `backend/FinMate.Application/Admin/SystemConfig/SystemConfigDocument.cs` (`AgentSettings`), `SystemConfigDocumentValidator.cs`
- Modify: `backend/FinMate.Application/Agent/AgentTexts.cs`
- Test: `backend/FinMate.Tests/Unit/Application/Agent/ResilienceTests.cs` (sửa chỗ `new RunwayTool(` và `new StressTestTool(`), thêm `EmergencyFundTests.cs`

**Interfaces:**
- Produces: `AgentSettings.EmergencyFundMonths` (int, mặc định 3, 0 = tắt, validator 0–12); `AgentSettings.EmergencyFundHorizonMonths` (int, mặc định 12, validator 1–60).
- Produces: `static class EmergencyFund { static async Task Add(GoalInputs inputs, long runwayMonths, ToolContext context, ISavingGoalRepository goals, AgentSettings settings, IReadOnlyDictionary<string,string> texts, List<Evidence> evidence, List<SuggestedActionDto> actions, CancellationToken ct) }`.
- Produces: `SuggestedActionDto.Name` — tên mục tiêu cho thẻ `create_goal`; null = app dùng tên mặc định.
- Texts mới: `emergency_goal_name` = "Quỹ khẩn cấp"; `emergency_target` = "Quỹ khẩn cấp bằng {months} tháng chi tiêu cao" (slots `months`); `action_emergency_goal` = "Tạo quỹ khẩn cấp {amount} trong {duration}" (slots `amount`, `duration`).

- [ ] **Step 1: Viết test hỏng** trong `EmergencyFundTests`:
  - `Runway_BelowSetting_AddsEmergencyGoalCard`: số dư 20.000.000, chi Q90 10.000.000 (runway 2 tháng), `EmergencyFundMonths=3` → có đúng 1 action `Kind == "create_goal"`, `AmountVnd == 30_000_000`, `Name == "Quỹ khẩn cấp"`, `Date` = hôm nay (giờ VN) + 12 tháng dạng `yyyy-MM-dd`, `EvidenceIds == ["emergency_target"]`, và evidence `emergency_target` có `Value == 30_000_000`.
  - `Runway_AtOrAboveSetting_NoCard`: runway 3 tháng → không có action.
  - `Runway_ActiveGoalWithSameName_NoCard`: repository trả 1 mục tiêu Active tên "Quỹ khẩn cấp" → không có action.
  - `Runway_SettingZero_NoCard`.
  - `StressTest_BelowSetting_AddsSameCard`: cùng dữ liệu, qua `StressTestTool` → action giống test đầu.
- [ ] **Step 2: Chạy** `dotnet test FinMate.Tests --filter "FullyQualifiedName~EmergencyFundTests"` → FAIL (chưa có kiểu/tham số).
- [ ] **Step 3: Cài đặt.** Số tiền = `EmergencyFundMonths × inputs.SpendQ90`, làm tròn LÊN tới bội 1.000. So tên mục tiêu theo chuỗi `emergency_goal_name` sau khi `Trim()` và so không phân biệt hoa thường (`StringComparison.OrdinalIgnoreCase`). `RunwayTool`/`StressTestTool` trả `ToolResult.Ok(evidence, actions)` khi có action. Runway của stress_test dùng `Resilience.RunwayMonths(inputs.Balance, inputs.SpendQ90)` như `RunwayTool`. Sửa chỗ khởi tạo cũ trong `ResilienceTests` truyền mock rỗng.
- [ ] **Step 4: Chạy** filter `EmergencyFundTests|ResilienceTests|SystemConfig` → PASS.
- [ ] **Step 5: Commit** (khi user bảo): `feat(agent): emergency-fund goal card after runway and stress test`.

### Task 2: Nút "Đặt hạn mức" sau so sánh chi tiêu

**Files:**
- Modify: `backend/FinMate.Application/Agent/Tools/CompareSpendingTool.cs` (constructor thêm `ISystemConfigProvider config` để đọc texts)
- Modify: `backend/FinMate.Application/Agent/AgentTexts.cs`
- Test: `backend/FinMate.Tests/Unit/Application/Agent/CompareSpendingToolTests.cs`

**Interfaces:**
- Texts mới: `compare_limit` = "Chi trung bình mỗi tháng của nhóm {category} kỳ trước" (slot `category`); `action_compare_limit` = "Đặt hạn mức {category} {limit}/tháng (bằng kỳ trước)" (slots `category`, `limit`).

- [ ] **Step 1: Test hỏng:**
  - `BiggestRise_AddsBudgetLimitCard`: months=1, kỳ trước ăn uống 3.000.000 / mua sắm 1.000.000, kỳ này ăn uống 5.000.000 / mua sắm 1.200.000 → đúng 1 action `set_budget_limit`, `CategorySlug == "food"` (slug trong dữ liệu test), `AmountVnd == 3_000_000`, `EvidenceIds == ["compare_limit"]`; evidence `compare_limit` có `Value == 3_000_000`.
  - `Months3_LimitIsMonthlyAverage`: months=3, kỳ trước nhóm tăng mạnh nhất 9.100.000 → `AmountVnd == 3_033_000` (chia 3, làm tròn XUỐNG bội 1.000).
  - `NoCategoryRose_NoCard`: mọi nhóm giảm → không action.
  - `RiseFromZero_NoCard`: nhóm tăng mạnh nhất có kỳ trước = 0 → không action (không có mức cũ để đặt).
- [ ] **Step 2: Chạy** filter `CompareSpendingToolTests` → FAIL.
- [ ] **Step 3: Cài đặt.** Nhóm được chọn = nhóm có `Now − Before` dương lớn nhất, slug khác rỗng, `Before > 0`; hoà thì slug nhỏ hơn (Ordinal). Sửa hai chỗ `new CompareSpendingTool(` trong test.
- [ ] **Step 4: Chạy** lại → PASS.
- [ ] **Step 5: Commit** (khi user bảo): `feat(agent): budget-limit card for the category that rose most`.

### Task 3: Nút "Ghi trả nợ" sau xem khoản vay

**Files:**
- Modify: `backend/FinMate.Application/Agent/Forecasting/IFinancialDataSource.cs` (`LoanVnd` thêm tham số ĐẦU `Guid Id`), `RepositoryFinancialDataSource.cs`, và mọi nguồn dữ liệu khác tạo `LoanVnd` (tìm `new LoanVnd(`, gồm bộ nhớ của agent_eval nếu có)
- Modify: `backend/FinMate.Application/Agent/Tools/GetLoansTool.cs` (constructor thêm `ISystemConfigProvider config`)
- Modify: `backend/FinMate.Application/Agent/Actions/SuggestedAction.cs` (hằng `RepayLoan = "repay_loan"`, doc: `TargetId` = id khoản vay, `AmountVnd` = số còn nợ, chỉ để hiện)
- Modify: `backend/FinMate.Application/Agent/AgentTexts.cs`
- Test: `backend/FinMate.Tests/Unit/Application/Agent/GetLoansToolTests.cs`

**Interfaces:**
- Produces: `SuggestedActionKinds.RepayLoan = "repay_loan"`.
- Texts mới: `action_repay_loan` = "Ghi trả khoản nợ còn {amount}" (slot `amount`). Không có tên người.

- [ ] **Step 1: Test hỏng:**
  - `BorrowLoan_AddsRepayCardForSoonestDue`: 2 khoản `Borrow` (hạn 10/01 còn 2.000.000, hạn 05/01 còn 1.000.000) và 1 khoản `Lend` → đúng 1 action `repay_loan`, `TargetId` = id khoản hạn 05/01, `AmountVnd == 1_000_000`, `EvidenceIds` = id bằng chứng `loan_N` của khoản đó; `Title` không chứa tên người nào.
  - `OnlyLendLoans_NoCard`.
- [ ] **Step 2: Chạy** filter `GetLoansToolTests` → FAIL.
- [ ] **Step 3: Cài đặt.** Chọn khoản `Borrow` có `RemainingVnd > 0`, hạn sớm nhất (không hạn xếp cuối), trong các khoản đã liệt kê. Sửa các chỗ `new GetLoansTool(` và `new LoanVnd(` trong test.
- [ ] **Step 4: Chạy** filter `GetLoansToolTests|Agent` → PASS.
- [ ] **Step 5: Commit** (khi user bảo): `feat(agent): repay-loan card for the soonest debt`.

### Task 4: App hiểu tên mục tiêu và nút trả nợ

**Files:**
- Modify: `FinMate_FE/lib/features/assistant/domain/agent_answer.dart` (`AgentSuggestedAction` thêm `name`, hằng `repayLoan = 'repay_loan'`, `canApply` cho `repayLoan` = `targetId != null`)
- Modify: `FinMate_FE/lib/features/assistant/presentation/controllers/assistant_controller.dart` (`_actionRunner`; tham số constructor mới `openLoan`; provider truyền `openLoan: (id) => <router của app>.push('/planning/loans/$id')`)
- Test: `FinMate_FE/test/features/assistant/agent_card_test.dart`

**Interfaces:**
- Consumes: JSON `suggestedActions[].name`, kind `repay_loan` (Task 1, 3).
- Produces: `final void Function(String loanId)? openLoan;` trên `AssistantController`.

- [ ] **Step 1: Test hỏng:**
  - `create_goal có name thì tạo mục tiêu đúng tên`: action `create_goal` `name: 'Quỹ khẩn cấp'` → hàm `createGoal` giả nhận `name == 'Quỹ khẩn cấp'`.
  - `create_goal không name giữ tên mặc định 'Mục tiêu tiết kiệm'`.
  - `repay_loan mở khoản vay và nút vẫn bấm lại được`: `openLoan` giả nhận đúng id; sau khi bấm, `applied` KHÔNG chứa chỉ số đó.
- [ ] **Step 2: Chạy** `flutter test test/features/assistant/agent_card_test.dart` → FAIL.
- [ ] **Step 3: Cài đặt.** `GoalDraft.name = a.name ?? 'Mục tiêu tiết kiệm'`, `nameIsDefault = a.name == null`. `repay_loan` chỉ gọi `openLoan`, không thêm vào `applied` (người dùng ghi số tiền ở màn khoản vay).
- [ ] **Step 4: Chạy** lại → PASS.
- [ ] **Step 5: Commit** (khi user bảo, repo FE): `feat(assistant): goal name and repay-loan card`.

---

## Phần A — Lệnh chat mới

**Hợp đồng chung (Task 5–8 tạo, Task 9–10 dùng):**
- `ItemDraft` (`item_parser.py`) và `ChatItem` (`schemas/chat.py`, `api/v1/chat.py`) thêm: `target_name: str | None` (chuyển ví: ví đích; `name` là ví nguồn), `date_from: date | None`, `date_to: date | None` (giao dịch: khoảng ngày tìm), `deadline: date | None` (mục tiêu: hạn mới).
- Kind mới: `goal`, `transaction`, `transfer`.
- Operation mới: `contribute_named` (goal), `reschedule_named` (goal, `deadline`), `pause_named`, `resume_named` (recurring), `recategorize_named` (transaction, `category_slug`), `transfer` (kind transfer). `update_named`/`delete_named` nay dùng được cho `goal` (đổi số tiền mục tiêu / huỷ) và `transaction` (đổi số tiền / xoá).
- `intent_cues.json`: bỏ "giao dịch" và "mục tiêu" khỏi `item_named_exclude_words` (giữ "danh mục", "tài khoản").
- Test ai-service: thêm vào `ai-service/tests/unit/test_item_parser.py`, và một test đi qua `/chat/parse` trong `test_chat_api.py` cho mỗi kind mới để kiểm trường trên dây.

### Task 5: Đọc lệnh mục tiêu (ai-service)

**Files:** `ai-service/app/services/item_parser.py`, `app/schemas/chat.py`, `app/api/v1/chat.py`, `app/data/intent_cues.json`, `app/services/goal_parser.py` (đổi `_parse_deadline` thành hàm công khai `parse_deadline(norm, now)`, giữ tên cũ trỏ sang nếu nơi khác dùng)

**Interfaces:**
- Lists mới: `item_goal_kind_words` ["mục tiêu"], `item_contribute_verbs` ["góp", "bỏ", "thêm", "nạp", "để dành", "dồn"], `item_contribute_links` ["vào", "cho"], `item_reschedule_verbs` ["dời", "lùi", "đổi hạn", "gia hạn", "kéo dài"]. Patterns `item_kind_goal`, `item_contribute`, `item_reschedule` (folded, như các `item_*` khác).

- [ ] **Step 1: Test hỏng** (`now` = 03/12/2026):
  - "góp 500k vào mục tiêu mua xe" → `ItemDraft(kind="goal", amount=500_000, name="mua xe", operation="contribute_named")`.
  - "đổi mục tiêu mua xe thành 60 triệu" → `kind="goal", amount=60_000_000, name="mua xe", operation="update_named"`.
  - "dời mục tiêu mua xe tới tháng 12/2027" → `kind="goal", operation="reschedule_named", name="mua xe", deadline=date(2027,12,31)`.
  - "huỷ mục tiêu mua xe" → `kind="goal", operation="delete_named", name="mua xe"`.
  - "góp 500k vào mục tiêu" (không tên) → `ItemResult(None, <reply item_goal_ask_name>)`.
  - "mục tiêu mua xe của tôi đến đâu rồi" → `parse_item` trả None (câu hỏi tiến độ vẫn sang agent).
  - "tạo mục tiêu mua xe 50 triệu trong 1 năm" → `parse_item` trả None (vẫn là `create_goal` cũ).
- [ ] **Step 2: Chạy** → FAIL.
- [ ] **Step 3: Cài đặt** `_goal(nfc, norm, now) -> ItemResult | None` gọi trước `_named` trong `parse_item`; reply mới `item_goal_ask_name` = "Bạn muốn làm với mục tiêu nào? Nói tên mục tiêu giúp mình nhé." trong `replies`. Tên = phần còn lại sau khi bỏ động từ/từ nối/từ "mục tiêu"/số tiền/hạn (dùng `_leftover`).
- [ ] **Step 4: Chạy** test module + `test_no_vocabulary_in_code.py` + `test_chat_api.py` → PASS.
- [ ] **Step 5: Commit** (khi user bảo): `feat(chat): contribute to, change and cancel a goal by name`.

### Task 6: Tạm dừng / bật lại khoản định kỳ (ai-service)

**Files:** `item_parser.py`, `intent_cues.json`

**Interfaces:** Lists mới `item_pause_verbs` ["tạm dừng", "dừng", "ngưng", "tạm ngưng"], `item_resume_verbs` ["bật lại", "tiếp tục", "mở lại", "chạy lại"]; patterns `item_pause`, `item_resume`.

- [ ] **Step 1: Test hỏng:**
  - "tạm dừng khoản Netflix" → `kind="recurring", name="Netflix", operation="pause_named"`.
  - "bật lại gói Spotify" → `kind="recurring", name="Spotify", operation="resume_named"`.
  - "thôi" → không thành `pause_named` (giữ hành vi huỷ ý định cũ).
  - "dừng ăn vặt 200k" → không phải pause (có số tiền) — `parse_item` không trả `pause_named`.
- [ ] **Step 2: Chạy** → FAIL. **Step 3:** thêm nhánh vào `_named` (pause/resume không có số tiền; kind recurring nếu có từ định kỳ, không thì `any` và app chỉ tìm trong khoản định kỳ). **Step 4:** PASS. **Step 5: Commit** (khi user bảo): `feat(chat): pause and resume a recurring item by name`.

### Task 7: Chuyển tiền giữa ví của mình (ai-service)

**Files:** `item_parser.py`, `intent_cues.json`

**Interfaces:** Lists mới `item_transfer_verbs` ["chuyển", "rút", "nạp"], `item_transfer_from` ["từ"], `item_transfer_to` ["sang", "qua", "vào"]; pattern `item_transfer`. Kết quả `ItemDraft(kind="transfer", amount, name=<ví nguồn>, target_name=<ví đích>, operation="transfer")`.

- [ ] **Step 1: Test hỏng:**
  - "chuyển 2 triệu từ tiền mặt sang Vietcombank" → `name="tiền mặt", target_name="Vietcombank", amount=2_000_000`.
  - "rút 500k từ MoMo về tiền mặt" → None, vì "về" không có trong `item_transfer_to` (admin thêm từ nếu muốn, không sửa code).
  - **Review Focus 1:** "chuyển khoản cho An 500k" → `parse_item` trả None và `parse_chat` (hàm vào của `transaction_parser`) vẫn trả intent ghi giao dịch như trước.
  - "chuyển 2 triệu sang Vietcombank" (thiếu ví nguồn) → `ItemResult(None, <reply item_transfer_ask_wallets>)`.
- [ ] **Step 2–4:** FAIL → cài `_transfer(nfc, norm)` gọi trước `_loan` trong `parse_item`; reply `item_transfer_ask_wallets` = "Bạn chuyển từ ví nào sang ví nào? Ví dụ: chuyển 2 triệu từ tiền mặt sang Vietcombank." → PASS.
- [ ] **Step 5: Commit** (khi user bảo): `feat(chat): move money between the user's own wallets`.

### Task 8: Sửa / đổi nhóm / xoá giao dịch cũ (ai-service)

**Files:** `item_parser.py`, `intent_cues.json` (list `item_transaction_kind_words` ["giao dịch"]; pattern `item_kind_transaction`; link nhóm `item_recategorize_links` ["sang nhóm", "vào nhóm", "qua nhóm"]; threshold `item_transaction_lookup_days` = 7)

**Interfaces:** Kind `transaction` khi câu có từ "giao dịch" HOẶC có mốc ngày (`dates.parse_when`) và không có từ loại ngân sách/vay/định kỳ. `date_from`/`date_to` = ngày đó; không có ngày → `today − item_transaction_lookup_days` … `today`.

- [ ] **Step 1: Test hỏng** (`now` = 03/12/2026 10:00 giờ VN):
  - "sửa khoản phở hôm qua thành 60k" → `kind="transaction", name="phở", amount=60_000, operation="update_named", date_from=date_to=date(2026,12,2)`.
  - **Review Focus 2:** cùng câu qua `parse_chat` → intent `create_item` với `item.kind == "transaction"`, KHÔNG có giao dịch mới nào trong kết quả.
  - "đổi khoản grab sáng nay sang nhóm đi lại" → `operation="recategorize_named", name="grab", category="transport"` (slug do `category_from_text`), `date_from=date_to=date(2026,12,3)`.
  - "xoá giao dịch cà phê" → `operation="delete_named", name="cà phê", date_from=date(2026,11,26), date_to=date(2026,12,3)`.
  - "xoá khoản Netflix" (không ngày, không "giao dịch") → vẫn `kind="any"` như cũ.
- [ ] **Step 2–4:** FAIL → mở rộng `_named` → PASS. Chạy thêm toàn bộ test hiện có của `transaction_parser` vì nhánh này đứng trước ghi giao dịch.
- [ ] **Step 5: Commit** (khi user bảo): `feat(chat): edit, recategorise or delete a past transaction by name and day`.

### Task 9: App làm lệnh mục tiêu và định kỳ

**Files:**
- Modify: `FinMate_FE/lib/features/assistant/domain/assistant_models.dart` (`ChatItemDraft`: hằng `goal`, `transaction`, `transfer`; trường `targetName`, `dateFrom`, `dateTo`, `deadline`; `fromJson`)
- Modify: `assistant_controller.dart`: `NamedItem` thêm hàm tuỳ chọn `contribute`, `reschedule`, `pause`, `resume`, `recategorize` (mỗi hàm trả câu báo kết quả, `Future<String> Function(...)`), và `undoOf` không cần — hoàn tác ghi ở chỗ gọi như `_applyNamed` đang làm. `_findNamedItems` thêm nhánh `goal` (mục tiêu đang hoạt động, so `_nameMatches(goal.title, said)`) và `recurring` có `pause`/`resume`. `_applyNamed` xử lý operation mới.
- Test: `FinMate_FE/test/features/assistant/chat_items_test.dart`

**Interfaces:**
- Consumes: hợp đồng chung của Phần A.
- Dùng: `planningControllerProvider.notifier.contributeToGoal(id, cents)`, `.updateGoal(id:, name:, targetCents:, deadline:)`, `.cancelGoal(id)`; `recurringItemsRepositoryProvider.pause(id)` / `.resume(id)`.

- [ ] **Step 1: Test hỏng:**
  - `contribute_named hỏi xác nhận rồi mới góp`: 1 mục tiêu khớp → thẻ `needsConfirm`, câu hỏi chứa số tiền và tên; chưa gọi `contributeToGoal`; xác nhận → gọi đúng 1 lần.
  - `update_named mục tiêu làm ngay và hoàn tác về số cũ`.
  - `reschedule_named đổi hạn, hoàn tác về hạn cũ`.
  - `delete_named mục tiêu hỏi xác nhận rồi gọi cancelGoal`.
  - `pause_named làm ngay, hoàn tác gọi resume`.
  - **Review Focus 3:** `2 mục tiêu khớp tên thì liệt kê, không gọi API nào`.
- [ ] **Step 2: Chạy** `flutter test test/features/assistant/chat_items_test.dart` → FAIL.
- [ ] **Step 3: Cài đặt.** Câu báo "không thấy" đổi theo kind (mục tiêu / khoản định kỳ), không còn cố định "ngân sách, khoản định kỳ hay khoản vay nợ" khi kind là `goal`. Xác nhận góp tiền và huỷ mục tiêu dùng lại `_pendingDelete`-kiểu map và `ItemCardStatus.needsConfirm`.
- [ ] **Step 4: Chạy** lại + `assistant_controller_test.dart` → PASS.
- [ ] **Step 5: Commit** (khi user bảo, repo FE): `feat(assistant): goal and recurring commands from chat`.

### Task 10: App làm lệnh chuyển ví và giao dịch cũ

**Files:** `assistant_controller.dart` (nhánh `transfer` trong `_presentItem` hoặc dispatch `ChatAction.item`; nhánh `transaction` trong `_findNamedItems`), test `chat_items_test.dart`

**Interfaces:**
- Dùng: `accountsRepositoryProvider` (danh sách ví), `transactionRepositoryProvider.transferInternal(amountCents:, fromAccountId:, toAccountId:, date:)`, `.getTransactions(fromDate:, toDate:, limit:)`, `.updateDraft(...)` (PATCH `/transactions/{id}`; nếu backend từ chối giao dịch đã xác nhận thì thêm `updateTransaction` gọi cùng PATCH với các trường đang có của giao dịch), `.deleteTransaction(id)`.

- [ ] **Step 1: Test hỏng:**
  - `transfer khớp đúng 1 ví mỗi đầu thì chuyển ngay, hoàn tác xoá giao dịch chuyển`.
  - `transfer tên ví không khớp hoặc khớp 2 ví thì hỏi lại, không gọi API`.
  - `update_named giao dịch: tìm trong khoảng ngày, khớp mô tả hoặc tên nơi bán, đổi số tiền, hoàn tác về số cũ`.
  - `recategorize_named đổi nhóm theo slug sang nhóm của người dùng, hoàn tác về nhóm cũ`.
  - `delete_named giao dịch hỏi xác nhận rồi mới xoá`.
  - **Review Focus 3:** `2 giao dịch khớp thì liệt kê (ngày + số tiền), không đổi gì`.
- [ ] **Step 2–4:** FAIL → cài → PASS. Lấy tối đa 100 giao dịch trong khoảng ngày (một trang, `limit: 100`); quá 100 thì chỉ xét trang đầu và nói rõ "trong 100 giao dịch gần nhất".
- [ ] **Step 5: Commit** (khi user bảo, repo FE): `feat(assistant): wallet transfers and past-transaction edits from chat`.

---

## Phần C — Áp dụng cả kế hoạch

### Task 11: Backend gửi gói kế hoạch

**Files:**
- Modify: `backend/FinMate.Application/Agent/Actions/SuggestedAction.cs` (`SuggestedActionDto` thêm `string? BundleKey = null` sau `Name`; chữ ký cuối: `(..., string? TargetId = null, string? Name = null, string? BundleKey = null)`)
- Modify: `backend/FinMate.Application/Agent/Dtos/AgentAnswerDto.cs` (thêm `AgentBundleDto(string Title, IReadOnlyList<int> ActionIndexes)` và trường cuối `IReadOnlyList<AgentBundleDto> Bundles`; mọi chỗ khác tạo `AgentAnswerDto` truyền `[]`)
- Modify: `backend/FinMate.Application/Agent/AgentOrchestrator.cs` (dựng `Bundles` SAU `DistinctBy`/`Take`)
- Modify: `GoalPlanTool.cs` (thêm thẻ `create_goal` theo hạn có cắt giảm `n`, số tiền = mục tiêu, hạn = hôm nay + `n` tháng, `BundleKey = "goal_cut"`; thẻ hạn mức cắt giảm cũng `BundleKey = "goal_cut"`), `PlanBudgetTool.cs` (mọi `set_budget_limit` `BundleKey = "plan_budget"`)
- Modify: `AgentTexts.cs`: `bundle_goal_cut` = "Áp dụng cả kế hoạch: tạo mục tiêu và đặt hạn mức", `bundle_plan_budget` = "Đặt tất cả hạn mức"
- Test: `ManagementToolsTests.cs`, `PlanBudgetToolTests.cs`, `AgentOrchestratorTests.cs`; tài liệu `docs/agent-api.md`

**Interfaces:**
- Produces: JSON `bundles: [{ "title": string, "actionIndexes": [int] }]` cạnh `suggestedActions`; chỉ số là vị trí trong `suggestedActions` đã gửi.

- [ ] **Step 1: Test hỏng:**
  - Orchestrator: `Bundle_AllMembersSurvive_EmitsBundleWithIndexes` — hai thẻ cùng `BundleKey="goal_cut"` ở vị trí 1 và 3 sau dedup → `Bundles == [("Áp dụng cả kế hoạch: tạo mục tiêu và đặt hạn mức", [1, 3])]`.
  - `Bundle_MemberDroppedByDedupOrTake_NoBundle`.
  - `Bundle_SingleMember_NoBundle`.
  - GoalPlan: mục tiêu chưa khả thi, có cắt giảm → có thẻ `create_goal` với `BundleKey="goal_cut"` và `Date` = hôm nay + n tháng, cùng thẻ hạn mức `goal_cut`; các thẻ kéo dài hạn (`alt_`) không có `BundleKey`.
  - PlanBudget: 3 thẻ hạn mức đều `BundleKey="plan_budget"`.
- [ ] **Step 2–4:** FAIL → cài → filter `AgentOrchestratorTests|ManagementToolsTests|PlanBudgetToolTests|FinMate.Tests.Unit` → PASS.
- [ ] **Step 5:** `BundleKey` chỉ dùng nội bộ: đánh dấu `[JsonIgnore]` để không ra dây. Cập nhật `docs/agent-api.md`: trường `name`, kind `repay_loan`, mảng `bundles`. **Commit** (khi user bảo): `feat(agent): plan bundles applied in one tap`.

### Task 12: App chạy gói, lỗi thì hoàn tác

**Files:**
- Modify: `agent_answer.dart` (`AgentBundle { title, actionIndexes }`, `AgentAnswer.bundles`, parse)
- Modify: `assistant_controller.dart`: `_actionRunner` đổi kiểu trả thành `Future<Future<void> Function()?> Function()?` — việc trả về hàm hoàn tác của chính nó (`create_goal` → `deleteGoal(id)`; `set_budget_limit` → đặt lại hạn mức cũ, hoặc xoá hạn mức nếu trước đó nhóm chưa có; `change_goal_deadline` → đổi lại hạn cũ). Thêm `Future<void> applyAgentBundle(int messageId, int bundleIndex)` và `Future<void> undoAgentBundle(int messageId, int bundleIndex)`.
- Modify: `presentation/widgets/chat_cards.dart` (nút "Áp dụng cả kế hoạch" theo `title` của gói; sau khi xong hiện "Hoàn tác cả gói")
- Test: `agent_card_test.dart`

- [ ] **Step 1: Test hỏng:**
  - `gói 2 việc chạy theo thứ tự, đánh dấu cả hai đã áp dụng`.
  - **Review Focus 5:** `bước 2 lỗi thì hoàn tác bước 1 và hiện lý do; không chỉ số nào bị đánh dấu`.
  - `hoàn tác cả gói gọi hoàn tác theo thứ tự ngược`.
  - **Review Focus 4:** `gói có chỉ số ngoài danh sách hoặc thẻ không canApply thì không hiện nút gói; nút lẻ vẫn bấm được`.
  - `gói chứa thẻ đã áp dụng lẻ thì không hiện nút gói`.
- [ ] **Step 2–4:** FAIL → cài → `flutter test test/features/assistant/agent_card_test.dart test/features/assistant/assistant_controller_test.dart` → PASS.
- [ ] **Step 5: Commit** (khi user bảo, repo FE): `feat(assistant): apply a whole plan in one tap with rollback`.

---

### Task 13: Thử thật và tài liệu

- [ ] **Step 1:** Cập nhật tài liệu chat (`docs/` mục `/chat/parse` hoặc `docs/agent-api.md` phần chat: kind/operation/trường mới) và đánh dấu plan.
- [ ] **Step 2: Hỏi user** trước khi rebuild backend + ai-service trên 8080 (`docker compose build backend ai-service` rồi `up -d --no-deps`).
- [ ] **Step 3:** Thử trên 8080 bằng tài khoản thử (không đăng ký tài khoản mới ở 8080): mỗi lệnh ở Task 5–8 một câu qua `/transactions/chat`, và 1 câu agent cho mỗi nút Task 1–3 và gói Task 11. Ghi kết quả vào `test-reports/2026-12-03-assistant-actions/bao-cao.md`.
- [ ] **Step 4:** Báo user kết quả; thử trên điện thoại do user quyết.
