# Gửi mật khẩu tạm qua email khi Admin thêm người dùng — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Admin bấm "Thêm người dùng" thì người đó nhận ngay email có mật khẩu, đăng nhập được luôn và bị buộc đổi mật khẩu ở lần đầu.

**Architecture:** Backend sinh mật khẩu tạm, chỉ gửi vào email, lưu hạn dùng ở một cột `TemporaryPasswordExpiresAt` (khác null = phải đổi). Token mang claim `pwd_change`; middleware chặn mọi API khác cho tới khi đổi xong. Web admin và app chuyển thẳng sang màn đổi mật khẩu.

**Tech Stack:** .NET 9, EF Core + PostgreSQL, React + TS (FinMate_Admin), Flutter (FinMate_FE).

**Spec:** yêu cầu trong chat ngày 2026-12-24 (không có file spec riêng).

## Global Constraints

- Mật khẩu tạm: 14 ký tự, sinh bằng `RandomNumberGenerator`, có đủ chữ hoa, chữ thường, số; bỏ ký tự dễ nhầm `0 O 1 l I`.
- Hạn dùng: 72 giờ, hằng `TemporaryPassword.Lifetime`.
- Mật khẩu tạm chỉ tồn tại trong nội dung email: không trả về API, không ghi log, không vào audit.
- Mật khẩu mới ≥ 8 ký tự và khác mật khẩu hiện tại.
- Gửi email lỗi: tài khoản vẫn tạo (giữ hành vi cũ), Admin được báo người đó dùng "Quên mật khẩu".

## Review Focus

1. Bộ gửi email chế độ dev (nếu in nội dung ra console) làm lộ mật khẩu trong log: không in thân thư loại này.
2. Người đăng nhập mật khẩu tạm rồi đóng app trước khi đổi: mở lại (refresh token) vẫn phải bị buộc đổi.
3. Nhân viên bật xác thực hai lớp: phải làm được OTP rồi mới tới màn đổi mật khẩu, không bị middleware chặn vòng.
4. Email đã tồn tại: không gửi thư, không đổi mật khẩu của tài khoản đang có.
5. Người được mời đăng nhập bằng Google thay vì mật khẩu tạm: vẫn thấy màn đổi mật khẩu và đổi được bằng mật khẩu trong thư.

---

### Task 1: Cột mới và tạo tài khoản gửi mật khẩu (BE)

**Files:**
- Modify: `backend/FinMate.Domain/Entities/User.cs`, `backend/FinMate.Application/Admin/Commands/CreateAdminUserCommandHandler.cs`, `backend/FinMate.Application/Auth/Otp/OtpMessages.cs`
- Create: `backend/FinMate.Application/Auth/TemporaryPassword.cs`, `backend/FinMate.Infrastructure/Persistence/Migrations/20261224000000_AddTemporaryPasswordExpiry.cs`
- Test: `backend/FinMate.Tests/Integration/Controllers/AdminTemporaryPasswordTests.cs`

**Interfaces:**
- Produces: `User.TemporaryPasswordExpiresAt : DateTimeOffset?`; `TemporaryPassword.New() : string`; `TemporaryPassword.Lifetime : TimeSpan`; `OtpMessages.AccountCreatedByAdmin(string roleLabel, string password)`.

- [ ] **Step 1:** Viết test `Create_SendsAPasswordThatMatchesTheStoredHash`: bắt thư bằng email sender giả; hash đã lưu khớp mật khẩu trong thư; `TemporaryPasswordExpiresAt` cách hiện tại 72 giờ (±1 phút); phản hồi API không chứa mật khẩu.
- [ ] **Step 2:** Viết test `Create_WithAnExistingEmail_SendsNothing`: 409, không có thư nào, hash cũ giữ nguyên.
- [ ] **Step 3:** Chạy `dotnet test backend/FinMate.Tests --filter "FullyQualifiedName~AdminTemporaryPassword"` — Expected: FAIL.
- [ ] **Step 4:** Thêm cột, migration (`timestamptz` cho phép null, tài khoản cũ = null), bộ sinh mật khẩu, sửa handler và nội dung thư (email đăng nhập, mật khẩu tạm, hạn 72 giờ, yêu cầu đổi ngay).
- [ ] **Step 5:** Chạy lại lệnh trên — Expected: PASS. Commit.

### Task 2: Đăng nhập, buộc đổi, đổi mật khẩu (BE)

**Files:**
- Modify: `backend/FinMate.Application/Auth/Commands/{Login,RefreshToken,ChangePassword,ResetPassword}CommandHandler.cs`, `ChangePasswordCommandValidator.cs`, `AuthResultDto`, dịch vụ sinh token (nơi thêm claim `OpsClaims.Verified`), `backend/FinMate.API/Program.cs`
- Create: `backend/FinMate.API/Middleware/PasswordChangeRequiredMiddleware.cs`
- Test: cùng file test Task 1

**Interfaces:**
- Consumes: `User.TemporaryPasswordExpiresAt`.
- Produces: `AuthResultDto.MustChangePassword : bool`; claim `pwd_change=1`; lỗi 403 `password_change_required`, 401 `temporary_password_expired`.

- [ ] **Step 1:** Viết test:
  - `TemporaryLogin_ReturnsMustChange_AndVerifiesTheEmail` (đăng nhập được dù hệ thống bắt xác minh email; `EmailVerifiedAt` được đặt).
  - `TemporaryToken_IsRefusedEverywhereElse`: `GET /api/v1/users/me` → 403 `password_change_required`.
  - `RefreshedToken_StillRequiresTheChange`.
  - `ExpiredTemporaryPassword_Is401`.
  - `ChangePassword_ClearsTheFlag_AndRefusesTheSamePassword`.
  - `ResetPassword_AlsoClearsTheFlag`.
  - `StaffWithTwoFactor_CanVerifyOtpBeforeChanging`.
- [ ] **Step 2:** Chạy test — Expected: FAIL.
- [ ] **Step 3:** Token service tự thêm claim khi cột khác null (mọi nơi cấp token đều đúng). Middleware chỉ cho qua `/api/v1/auth/change-password`, `/api/v1/auth/logout`, `/api/v1/auth/refresh`, `/api/v1/ops/auth/*`. Kiểm hạn chỉ sau khi mật khẩu đã khớp. Đổi và đặt lại mật khẩu đặt cột về null.
- [ ] **Step 4:** Chạy test + `--filter "FullyQualifiedName~Auth"` — Expected: PASS. Commit.

### Task 3: Trang admin

**Files:**
- Modify: `FinMate_Admin/src/app/auth/Login.tsx`, `src/app/App.tsx`, `src/app/CorePages.tsx` (`CreateUserDialog`), `src/shared/api.ts`
- Reuse: form đổi mật khẩu đang có ở `src/app/ExtraPages.tsx` (tách thành component dùng chung)

**Interfaces:**
- Consumes: `mustChangePassword`, 403 `password_change_required`.

- [ ] **Step 1:** Đăng nhập (sau OTP nếu có) mà `mustChangePassword` thì chỉ hiện form đổi mật khẩu; đổi xong quay về đăng nhập.
- [ ] **Step 2:** Sửa chữ hộp thoại: "Người được thêm sẽ nhận email có mật khẩu tạm (hạn 72 giờ) và phải đổi ở lần đăng nhập đầu." Thông báo thành công nói theo.
- [ ] **Step 3:** `npm run build` — Expected: thành công. Thử tay trên localhost. Commit.

### Task 4: App

**Files:**
- Modify: `FinMate_FE/lib/features/auth/data/auth_repository.dart`, `lib/features/auth/presentation/controllers/auth_controller.dart`, `lib/routes/app_router.dart`
- Reuse: `lib/features/profile/presentation/screens/change_password_screen.dart`
- Test: `test/features/auth/auth_test.dart`

**Interfaces:**
- Consumes: `mustChangePassword` trong phản hồi đăng nhập và refresh.

- [ ] **Step 1:** Viết test widget "đăng nhập với mustChangePassword thì vào màn đổi mật khẩu, không vào được Home".
- [ ] **Step 2:** Chạy `flutter test test/features/auth` — Expected: FAIL.
- [ ] **Step 3:** Thêm cờ vào trạng thái đăng nhập, router chuyển về màn đổi mật khẩu.
- [ ] **Step 4:** Chạy lại — Expected: PASS. Commit.

## Triển khai

Deploy backend (migration chạy cùng) trước hoặc cùng lúc với web admin và APK. APK cũ không biết cờ này: người dùng thường được mời mà dùng APK cũ sẽ gặp lỗi 403 cho tới khi cập nhật (nhân viên dùng web không bị ảnh hưởng).
