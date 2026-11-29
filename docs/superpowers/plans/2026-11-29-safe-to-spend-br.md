# Kế hoạch triển khai: Chi an toàn theo BR-SAFE

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Mọi nơi hiện "chi an toàn" dùng một phép tính theo BR-SAFE v1.0: từ thu nhập trừ nghĩa vụ và tiết kiệm, chặn theo tiền thật, không dùng khảo sát.

**Architecture:** Phép tính là hàm thuần trong `Application/SafeSpend/`. `SafeSpendService` gom dữ liệu có sẵn (khoản định kỳ, sổ vay, mục tiêu, ví, giao dịch) rồi gọi hàm thuần. `/me/spendable` và `/forecast/spendable` lấy số từ dịch vụ này. Dữ liệu mới duy nhất là trạng thái người dùng đã xác nhận từng nhóm chi.

**Tech Stack:** ASP.NET Core 9, EF Core, xUnit + FluentAssertions + Moq, Testcontainers; Flutter (repo `E:\Ki 9\Capstone_Project\FinMate_FE`).

**Spec:** `docs/business-rules/chi-an-toan.md` (v1.0). Đọc cả hai file.

## Global Constraints

- Tiền là `long` đồng. Phép chia là phép chia nguyên của C#. Ngày theo giờ Việt Nam (`VietnamTime`).
- Công thức: `F = A − B − C − D − E`; ngân sách tổng: `G = min(F; ngân sách − B − C − D)`.
- Đủ dữ liệu: ≥ `forecast.minHistoryDays` ngày có giao dịch trong `forecast.historyWindowDays` trước hôm nay **và** độ phủ không `poor`.
- Còn một nhóm B–E chưa xác nhận, hoặc không có A: không API nào trả số "an toàn".
- Chi an toàn không dùng khảo sát (BR-SAFE-01). Tỷ lệ và hệ số cấu hình lấy từ cấu hình admin đã có, không viết cứng.
- Repository lọc theo `userId`; `userId` chỉ lấy từ JWT. Không log số tiền.
- **Commit chỉ khi chủ dự án đồng ý.** Hai repo đang có thay đổi chưa commit của các lần sửa trước (S1, F1, F9, F10, F11): hỏi để commit riêng trước Task 1.
- Backend test: `cd backend && dotnet test FinMate.Tests/FinMate.Tests.csproj --filter "<lọc>"`. App: `flutter test <đường dẫn>`.

## Review Focus

1. Hóa đơn định kỳ trả sớm hoặc đổi giá: không được trừ hai lần (C và S). Test ở Task 3.
2. Một khoản trả góp có cả trong sổ vay lẫn khoản định kỳ: chỉ trừ một lần. Test ở Task 2.
3. Ngày cuối tháng, chưa biết kỳ lương, tháng sau có hóa đơn ngày 1: trần chỉ tính tới cuối tháng, nên cách tính phải hiện rõ `Binding` và số ngày. Test ở Task 5.
4. Người nói "tôi không có" rồi sau đó thêm khoản định kỳ: khoản mới phải được trừ ngay. Test ở Task 4.
5. App cũ (chưa cập nhật) đọc API mới: khi chưa đủ khai báo phải ẩn số, không rơi về phép tính tại máy. Test ở Task 6 và 8.

## Quyết định kỹ thuật cần người duyệt xem (spec không nói tới)

| # | Quyết định trong kế hoạch | Lý do |
|---|---|---|
| K1 | Khoản định kỳ chiều ra có `TotalOccurrences` là **trả góp** (nhóm B); còn lại chu kỳ tuần/tháng là C, năm là D | Model không có cờ "trả góp" |
| K2 | Coi là trùng khi khoản đi vay có gốc còn lại **bằng đúng** số tiền một kỳ trả góp và hạn cách kỳ đó không quá cửa sổ `RecurringSchedule.PaymentWindow`: trừ một lần, gắn cảnh báo `possible_duplicate_debt` | BR-SAFE-04 yêu cầu trừ một lần; chưa có liên kết giữa hai bảng. Không khớp thì trừ cả hai (thiên về thận trọng) |
| K3 | Mục tiêu không có hạn đóng góp 0 vào "số cần góp mỗi tháng" | Không tính được mức tháng |
| K4 | Giao dịch người dùng loại khỏi dự báo **vẫn** tính vào S | Tiền đã chi thật |
| K5 | `/me/spendable.spendableCents` (thu nhập − đã chi − để dành) giữ nguyên, vẫn dùng cho "tác động kế hoạch tháng" khi đánh giá mua | Không phải con số "an toàn" |
| K6 | BR-SAFE-16 viết `L = khảo sát − (C + D)`, không trừ B. Người có trả góp có thể đã gộp nó vào câu trả lời khảo sát | Làm đúng luật; muốn trừ B thì sửa luật trước |

## File

| File | Việc |
|---|---|
| Tạo `backend/FinMate.Application/SafeSpend/SafeSpendCalculator.cs` | Công thức bước 1–4, hàm thuần |
| Tạo `.../SafeSpend/SafeSpendComponents.cs` | Dựng B, C, D, E và S từ dữ liệu, hàm thuần |
| Tạo `.../SafeSpend/SafeSpendService.cs` | Gom dữ liệu, trả `SafeSpendDto` |
| Tạo `.../SafeSpend/CostDeclarationService.cs` | Đọc/ghi trạng thái xác nhận |
| Tạo `backend/FinMate.Domain/Entities/UserCostDeclaration.cs` + cấu hình EF + migration | Lưu trạng thái |
| Sửa `GoalPlanningService.cs`, `ForecastService.cs`, `FinanceDtos.cs`, `ForecastAccuracy.cs`, `MyFinanceController.cs`, `Program.cs` | Nối dịch vụ |
| App: tạo `lib/features/safe_spend/`; sửa `home_screen.dart`, `survey_screen.dart`, `app_router.dart`, `planning_controller.dart`, `forecast.dart`, `k1_widget_config_screen.dart` | Hiển thị và khai báo |

---

### Task 1: Phép tính thuần

**Files:** Create `backend/FinMate.Application/SafeSpend/SafeSpendCalculator.cs`; Test `backend/FinMate.Tests/Unit/Application/SafeSpend/SafeSpendCalculatorTests.cs`

**Interfaces (Produces):**

```csharp
public sealed record SafeSpendPlan(long Income, long Debt, long Fixed, long Irregular, long Saving)
{ public long Free => Income - Debt - Fixed - Irregular - Saving; }
public sealed record SafeSpendCash(long Balance, long PayableBeforeIncome, long SavingNotSetAside, long Reserve, int DaysToIncome);
public sealed record SafeSpendInput(SafeSpendPlan Plan, long? TotalBudget, long LivingSpentBeforeToday, bool EnoughHistory,
    int DaysInMonth, int DaysLeft, SafeSpendCash Cash);
public static class SafeSpendBinding { public const string Plan = "plan"; public const string Cash = "cash"; public const string Shortfall = "shortfall"; }
public sealed record SafeSpendResult(long? Today, long Free, long Pool, long CashCap, string Binding, bool LimitedByBudget);

public static class SafeSpendCalculator
{
    public static SafeSpendResult Calculate(SafeSpendInput input);
    public static long? ExpectedLivingFromSurvey(long? surveyMonthly, long fixedCost, long irregular); // null khi không có hoặc ≤ 0
    public static long ExpectedSaving(long saving, long free, long expectedLiving);                      // saving + (free − living)
}
```

- [ ] **Step 1: Viết test lỗi** cho V1–V9. Nền chung: `Plan = (17_000_000, 2_000_000, 5_000_000, 500_000, 3_000_000)`, `DaysInMonth = 30`, tiền mặt rộng (`Balance = 1_000_000_000`, các khoản khác 0, `DaysToIncome = DaysLeft`).

```csharp
plan.Free.Should().Be(6_500_000);
Calc(spent: 0, enough: false, daysLeft: 30).Today.Should().Be(216_666);                       // V1
Calc(spent: 0, enough: false, daysLeft: 2).Today.Should().Be(216_666);                        // V1: không dồn
Calc(spent: 2_600_000, enough: true, daysLeft: 20).Today.Should().Be(195_000);                // V2
Calc(spent: 5_000_000, enough: false, daysLeft: 10).Today.Should().Be(150_000);               // V3
Calc(spent: 7_000_000, enough: true, daysLeft: 2).Today.Should().Be(-250_000);                // V4
var v5 = Calc(spent: 0, enough: false, daysLeft: 30, cash: new(4_000_000, 1_500_000, 1_000_000, 850_000, 10));
(v5.Today, v5.CashCap, v5.Binding).Should().Be(((long?)65_000, 65_000L, SafeSpendBinding.Cash));
SafeSpendCalculator.ExpectedSaving(3_000_000, 6_500_000, 5_000_000).Should().Be(4_500_000);   // V6
SafeSpendCalculator.ExpectedSaving(3_000_000, 6_500_000, 7_500_000).Should().Be(2_000_000);   // V7
SafeSpendCalculator.ExpectedSaving(3_000_000, 6_500_000, 10_000_000).Should().Be(-500_000);   // V8
var v9 = Calc(spent: 0, enough: false, daysLeft: 30, budget: 12_000_000);
(v9.Pool, v9.Today, v9.LimitedByBudget).Should().Be((4_500_000L, (long?)150_000, true));
```

Thêm: `F < 0` hoặc `G < 0` → `Today == null`, `Binding == Shortfall`; trần âm → `Today == 0`, `Binding == Cash`; trần không làm mất số âm của V4; `ExpectedLivingFromSurvey(2_500_000, 5_000_000, 0) == null`; `(7_500_000, 5_000_000, 500_000) == 2_000_000`.

- [ ] **Step 2:** Chạy lọc `SafeSpendCalculatorTests`. Mong đợi: lỗi biên dịch vì chưa có kiểu.
- [ ] **Step 3:** Viết `SafeSpendCalculator`. Thứ tự: `Pool` (BR-SAFE-22) → thiếu tiền (08) → chia ngày (12/13) → trần (14) → lấy nhỏ hơn, giữ số âm (15). `Math.Max(1, DaysToIncome)`.
- [ ] **Step 4:** Chạy lại. Mong đợi: PASS.
- [ ] **Step 5:** Commit `feat(safe-spend): BR-SAFE pure calculator` (khi được phép).

### Task 2: Dựng B, C, D, E

**Files:** Create `.../SafeSpend/SafeSpendComponents.cs`; Test `.../SafeSpend/SafeSpendComponentsTests.cs`

**Interfaces:**
- Consumes: `RecurringItem`, `Loan`.
- Produces:

```csharp
public sealed record SafeSpendCosts(long Debt, long Fixed, long Irregular, bool PossibleDuplicateDebt);
public static class SafeSpendComponents
{
    public static SafeSpendCosts MonthlyCosts(IReadOnlyList<RecurringItem> items, IReadOnlyList<Loan> openLoans, DateOnly today);
    public static long Saving(long goalsRequiredPerMonth, long income, long methodPercent, long depositedThisMonth, long declaredAmount);
    public static long Income(long? declared, long recurringInflowMonthly, long? conservativeIrregular, bool variableIncome); // 0 = không có
}
```

- [ ] **Step 1: Test lỗi.**
  - Khoản tuần 300_000 → `Fixed == 1_300_000`; khoản tháng 5_000_000 → cộng đúng 5_000_000; khoản năm 6_000_000 → `Irregular == 500_000`.
  - Khoản có `TotalOccurrences` (tháng, 2_000_000) → vào `Debt`, không vào `Fixed`.
  - Chỉ khoản `Active`, chiều ra; khoản `Completed` **có kỳ trả trong tháng này** vẫn tính (BR-SAFE-05 "kể cả kỳ đã trả"); `Paused`, `Cancelled`, `Suggested` không tính; khoản đã hết hạn trước tháng này không tính.
  - Sổ vay: `Borrow` hạn trong tháng hoặc quá hạn → gốc còn lại vào `Debt`; `Lend`, không hạn, hạn tháng sau → không.
  - K2: vay còn 2_000_000 hạn cách kỳ trả góp 2_000_000 một ngày → `Debt == 2_000_000`, `PossibleDuplicateDebt`; vay còn 2_000_001 → `Debt == 4_000_001`.
  - `Saving(2_000_000, 17_000_000, 20, 0, 0) == 3_400_000`; `(5_000_000, 17_000_000, 20, 6_000_000, 0) == 6_000_000`; không mục tiêu, tỷ lệ 0 → `declaredAmount`.
  - `Income(17_000_000, 0, 12_000_000, true) == 12_000_000`; `(17_000_000, 0, 12_000_000, false) == 17_000_000`; `(null, 9_000_000, null, false) == 9_000_000`; `(null, 0, 12_000_000, false) == 12_000_000`; `(null, 0, null, false) == 0`.
- [ ] **Step 2:** Chạy, thấy lỗi. **Step 3:** Viết. Quy đổi tuần: `amount * 52 / 12`. Cửa sổ trùng dùng `RecurringSchedule.PaymentWindow`. **Step 4:** PASS. **Step 5:** Commit.

### Task 3: Chi sinh hoạt đã ghi (S)

**Files:** Modify `SafeSpendComponents.cs`; Test cùng file Task 2

**Interfaces (Produces):** `public static long LivingSpent(IReadOnlyList<ForecastTransaction> monthToYesterday, IReadOnlyList<RecurringItemView> exclusionItems, ForecastRules rules);`

Nguồn gọi: `IForecastDataRepository.GetTransactionsAsync` (đã trừ hoàn, đã loại chuyển khoản). Loại lần trả định kỳ bằng `RecurringPaymentFilter.For(...)` (trong `Forecasting/RecurringMatcher.cs`), **không** dùng `MatchesAny` đơn lẻ.

- [ ] **Step 1:** Kiểm trong `ForecastDataRepository` xem giao dịch vay mượn (`slug = loan`) và lần trả khoản vay có bị loại không; nếu không, `LivingSpent` hoặc nguồn của nó phải loại với cùng điều kiện như `LoanExclusion.NotLoan`.
- [ ] **Step 2: Test lỗi.** (a) tiền nhà 5_000_000 khớp khoản định kỳ + ăn uống 100_000 → `100_000`; (b) cùng tiền nhà trả sớm 3 ngày và đổi giá 5_200_000 → vẫn `100_000`; (c) giao dịch `ExcludedFromForecast` vẫn được cộng (K4); (d) khoản thu không làm giảm S; (e) khoản vay mượn không cộng.
- [ ] **Step 3–5:** Chạy lỗi → viết → PASS → commit.

### Task 4: Trạng thái xác nhận các nhóm chi

**Files:** Create `Domain/Entities/UserCostDeclaration.cs`, cấu hình EF, repository, `SafeSpend/CostDeclarationService.cs`; Modify `MyFinanceController.cs`, `Program.cs`, `UserHardDeleter`, `PersonalDataReader`; Migration `AddUserCostDeclarations`; Test unit + integration `CostDeclarationControllerTests.cs`

**Interfaces (Produces):**

```csharp
// bảng user_cost_declarations(user_id uuid PK FK users on delete cascade, debt_confirmed bool, fixed_confirmed bool,
//   irregular_confirmed bool, saving_confirmed bool, saving_amount_cents bigint null check (>= 0), updated_at timestamptz)
public static class CostGroups { public const string Debt="debt", Fixed="fixed", Irregular="irregular", Saving="saving"; }
public static class CostGroupStates { public const string Unknown="unknown", None="none", Declared="declared"; }
public sealed record CostDeclarationDto(IReadOnlyDictionary<string,string> Groups, long? SavingAmountCents);
// GET  /api/v1/me/cost-declarations → CostDeclarationDto
// PUT  /api/v1/me/cost-declarations  { confirmed: string[], savingAmountCents: long? } — thay toàn bộ
```

Trạng thái hiệu lực = chưa xác nhận → `unknown`; đã xác nhận và có dữ liệu → `declared`; đã xác nhận và không có dữ liệu → `none`. "Tôi không có" chính là xác nhận khi chưa có dữ liệu, nên dữ liệu thêm sau được trừ ngay.

- [ ] **Step 1: Test lỗi.** Mới tạo: cả 4 `unknown`. Xác nhận `fixed` khi không có khoản nào → `none`; thêm khoản định kỳ → `declared` và `MonthlyCosts` trừ ngay (Review Focus 4). `savingAmountCents` âm → 422. Tên nhóm lạ → 422. Hai người dùng không thấy khai báo của nhau. Xóa cứng người dùng xóa dòng.
- [ ] **Step 2–4:** Chạy lỗi → viết (thêm bảng vào gói xuất dữ liệu cá nhân, theo luật Phase 91) → `dotnet ef migrations add AddUserCostDeclarations --project FinMate.Infrastructure --startup-project FinMate.API` → PASS, gồm test tích hợp.
- [ ] **Step 5:** Commit.

### Task 5: `SafeSpendService`

**Files:** Create `SafeSpend/SafeSpendService.cs`; Modify `SpendableCalculator.cs` (cho phép dùng lại cách xác định kỳ thu nhập), `Program.cs`; Test `.../SafeSpend/SafeSpendServiceTests.cs`

**Interfaces:**
- Consumes: Task 1–4; `IRecurringItemRepository`, `ILoanRepository.ListOpenAsync`, `ISavingGoalRepository`, `IFinancialAccountRepository`, `IForecastDataRepository`, `IUserMethodService`, `ISurveyRepository`, `IDataCoverageService`, `IBudgetRepository`, `ISystemConfigProvider`, `IFinanceSnapshotRepository.GetGoalDepositsAsync`, `GoalFeasibilityCalculator.RequiredPerMonth`. **Không** phụ thuộc `IGoalPlanningService` (tránh vòng phụ thuộc).
- Produces:

```csharp
public static class SafeSpendStatuses { public const string Ok="plan", Incomplete="incomplete", Shortfall="shortfall", NoIncome="no_income"; }
public sealed record SafeSpendDto(string Status, long? TodayCents, IReadOnlyList<string> MissingGroups,
    long IncomeCents, long DebtCents, long FixedCents, long IrregularCents, long SavingCents, long FreeCents, long PoolCents,
    long LivingSpentCents, int DaysInMonth, int DaysLeft, long CashCapCents, int DaysToIncome, string Binding,
    bool EnoughHistory, bool LimitedByBudget, long? ExpectedSavingCents, bool ExpectedSavingIsReference, IReadOnlyList<string> Warnings);
public interface ISafeSpendService { Task<SafeSpendDto> GetAsync(Guid userId, CancellationToken ct = default); }
```

Quy tắc ghép: phải trả trước kỳ thu = khoản định kỳ chiều ra từ `CashflowEngine.RecurringEvents` + `LoanForecast.DueForSpendable`, trong cùng kỳ mà `SpendableCalculator` đang dùng; dự phòng = `ForecastService.Reserve`; tỷ lệ phương pháp = tổng giá trị các khóa `agent.savingParamKeys` của phương pháp chính (tối đa 100); số cần góp mục tiêu tính cho **mọi** kiểu phương pháp. `ExpectedSaving`: đủ dữ liệu → L = trung bình S hằng tháng từ lịch sử (cùng bộ lọc Task 3, `IsReference=false`); chưa đủ → `ExpectedLivingFromSurvey` (`IsReference=true`); không có → null.

- [ ] **Step 1: Test lỗi** (mock repository):
  - Kịch bản lỗi thật: thu 17_000_000, không giao dịch, "hôm nay" = 29/11, 4 nhóm đã xác nhận không có, không phương pháp, ví 28_300_000 → `Status == "plan"`, `TodayCents == 566_666` (17_000_000 ÷ 30), khác 8_500_000.
  - Còn nhóm chưa xác nhận → `incomplete`, `TodayCents == null`, `MissingGroups` đúng tên. Không có thu nhập → `no_income`. F < 0 → `shortfall`.
  - Phương pháp `TrackOnly` có mục tiêu cần 2_000_000/tháng → `SavingCents == 2_000_000`.
  - 30 ngày có giao dịch nhưng độ phủ `poor` → `EnoughHistory == false` (BR-SAFE-23).
  - Ngày cuối tháng, không có thu định kỳ → `DaysToIncome == 1`, `Binding` phản ánh đúng mức đang chặn (Review Focus 3).
- [ ] **Step 2–5:** Lỗi → viết → PASS → commit.

### Task 6: Nối `/me/spendable` và `/forecast/spendable`

**Files:** Modify `GoalPlanningService.cs`, `FinanceDtos.cs`, `ForecastService.cs`, `MyFinanceController.cs`; Rewrite `SafeTodayTests.cs`; Modify `GoalPlanningServiceTests.cs`, `ForecastServiceTests.cs`

**Interfaces:** Consumes `ISafeSpendService`. Produces: `SpendableDto.SafeTodayCents`/`SafeTodayBasis` = `TodayCents`/`Status`; trường mới `SafeSpend: SafeSpendDto?` (bảng cách tính, BR-SAFE-20). `/forecast/spendable`: `PerDayCents = min(công thức cũ, max(0, TodayCents))`, bằng 0 khi `TodayCents == null`; `PerDayBasis = Status`.

- [ ] **Step 1: Test lỗi:** hai endpoint trả cùng một số mỗi ngày khi công thức cũ cao hơn; `incomplete` → `SafeTodayCents == null` và `PerDayCents == 0`.
- [ ] **Step 2:** Xóa `SafeToday`, `LimitSafeToday`, `SafeTodayWithBasisAsync` và các hằng `SafeBasis*`; thay `SafeTodayTests` bằng test mới. Bỏ ba phụ thuộc tùy chọn đã thêm ở lần sửa F10.
- [ ] **Step 3:** Viết, chạy toàn bộ unit test và các lớp tích hợp `Forecast*`, `FinanceMethods*`, `SavingGoals*`, `PurchaseCheck*`. Mong đợi: PASS; test nào đang chốt hành vi cũ thì sửa kèm lý do.
- [ ] **Step 4:** Commit.

### Task 7: Sửa tính trùng chi cố định ở dự báo (BR-SAFE-16)

**Files:** Modify `ForecastService.cs` (`SurveyMonthlySpendAsync`), `ForecastAccuracy.cs`; Test `ForecastServiceTests.cs`, `ForecastAccuracyReportTests.cs`

- [ ] **Step 1: Test lỗi:** khảo sát 7_500_000, có khoản tiền nhà 5_000_000/tháng và khoản năm 6_000_000 → chi linh hoạt mỗi ngày = `(7_500_000 − 5_500_000) / số ngày của tháng`; khảo sát 2_500_000 với cùng khoản cố định → `Basis != "survey"` và không âm.
- [ ] **Step 2–3:** Dùng `ExpectedLivingFromSurvey(survey, C, D)` với `SafeSpendComponents.MonthlyCosts`. Thêm `ForecastMethods.MeanDowIncomeSumBandSurveyNet = "mean_dow_income_sumband_survey_v5"`, đặt làm `Current`, giữ các tên cũ trong `All`.
- [ ] **Step 4–5:** PASS → commit.

### Task 8: App

**Files:** Create `lib/features/safe_spend/{domain/safe_spend.dart, data/cost_declaration_repository.dart, presentation/screens/cost_setup_screen.dart, presentation/widgets/safe_spend_breakdown_sheet.dart}`; Modify `finance_method.dart`, `home_screen.dart`, `survey_screen.dart` (đi tiếp tới `/cost-setup`, có nút "Để sau"), `app_router.dart`, `planning_controller.dart`, `planning_hub_screen.dart`, `budgets_screen.dart`, `forecast.dart`, `k1_widget_config_screen.dart`; Tests dưới `test/features/safe_spend/`, `dashboard_test.dart`, `forecast_screen_test.dart`

**Interfaces:** Consumes API Task 4 và 6. Chữ trên giao diện:

| `safeTodayBasis` | Trang chủ |
|---|---|
| `plan` | Số + nút "Xem cách tính"; khi `limitedByBudget` thêm "Theo ngân sách bạn đặt"; khi `binding == cash` thêm "Đang giới hạn theo số dư" |
| `incomplete` | "Bổ sung để biết mức chi an toàn:" + tên nhóm thiếu + nút "Khai ngay" |
| `shortfall` | "Tháng này thiếu {số} cho các khoản bắt buộc và tiết kiệm" |
| `no_income` | "Khai thu nhập để biết mức chi an toàn" |

Màn khai: 4 nhóm; mỗi nhóm hiện dữ liệu đang có, nút thêm (mở màn khoản định kỳ, sổ vay, mục tiêu đã có), và công tắc "Tôi không có" (khi trống) hoặc "Danh sách đã đủ" (khi có dữ liệu). Nhóm tiết kiệm có ô nhập số muốn để dành khi chưa có mục tiêu và phương pháp không có tỷ lệ.

- [ ] **Step 1: Test lỗi:** mỗi giá trị `safeTodayBasis` ra đúng chữ trên; `incomplete` không hiện ký tự `₫` trong thẻ; `effectiveDailySafeLimit` **không** dùng phép tính tại máy khi server đã trả `safeTodayBasis` (BR-SAFE-02, Review Focus 5); bảng cách tính hiện đủ A, B, C, D, E, F, S, số ngày, mức chặn; "Để sau" ở màn khai về `/home`.
- [ ] **Step 1b: Test lỗi cho ba yêu cầu còn lại:**
  - BR-SAFE-17, 18: bảng cách tính hiện "Dự kiến để dành {số}"; thêm "(tham khảo)" khi `expectedSavingIsReference`; thêm cảnh báo khi số dự kiến nhỏ hơn `savingCents`; ẩn khi null.
  - BR-SAFE-08: khi `shortfall`, bảng nêu khoản lớn nhất trong B, C, D, E; khi `limitedByBudget` nói ngân sách không đủ cho các khoản bắt buộc.
  - BR-SAFE-21: `forecast.dart` hiện coi mọi `perDayBasis != "history"` là ước tính, nên phải đổi theo giá trị mới: `plan` + `enoughHistory` giữ nhãn "Có thể chi"; mọi trường hợp khác dùng "Còn lại sau khoản phải trả và dự phòng"; `incomplete` / `no_income` / `shortfall` không đưa số mỗi ngày mà hiện lời nhắc tương ứng ở bảng trên. `/forecast/spendable` vì vậy cần thêm `enoughHistory` (thêm vào Task 6).
- [ ] **Step 2:** Kiểm widget Android: `DailySafeSpend.kt` ẩn số khi `safeTodayCents` null; xác nhận bản xem trước `k1` cũng vậy.
- [ ] **Step 3–5:** Viết → `flutter test` toàn bộ PASS, `flutter analyze` không thêm cảnh báo mới → commit.

### Task 9: Nghiệm thu và triển khai

- [ ] **Step 1:** Chạy trọn bộ test backend (cả tích hợp, chạy nền) và app. Ghi số đạt/đỏ.
- [ ] **Step 2:** Đối chiếu 6 tiêu chí ở mục 12 của spec, mỗi tiêu chí chỉ ra test hoặc bằng chứng.
- [ ] **Step 3:** Cập nhật mục 11 và trạng thái của spec, `forecast-cashflow-api.md`, `agent-api.md`, `REQUIREMENTS.md` (BR-03).
- [ ] **Step 4:** **Hỏi chủ dự án** trước khi triển khai. Khi đồng ý: sao lưu 2 DB vào `_backup/db-<ngày>/` → chạy `dotnet ef database update` trên **bản sao** DB (script `--idempotent` đã lỗi cú pháp ngày 29/11) → gắn tag image cũ → rebuild backend → cài APK.
- [ ] **Step 5:** Test trên điện thoại: tài khoản thử thấy "Bổ sung để biết mức chi an toàn"; khai đủ 4 nhóm; kiểm trang chủ, widget, Ngân sách, Kế hoạch, Dự báo cùng một số; đối chiếu bảng cách tính bằng tay.

## Thứ tự và phụ thuộc

Task 1 → 2 → 3 → 4 → 5 → 6 → 7 → 8 → 9. Task 7 chỉ cần Task 1–2 nên có thể làm sớm nếu muốn sửa lỗi tính trùng trước.
