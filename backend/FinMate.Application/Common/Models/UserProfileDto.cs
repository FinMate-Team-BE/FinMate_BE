using FinMate.Domain.Entities;

namespace FinMate.Application.Common.Models;

public record UserProfileDto(
    Guid Id,
    string Email,
    string DisplayName,
    string Role,
    long? MonthlyIncomeCents,
    bool PushEnabled,
    bool BudgetAlertsEnabled,
    bool TermsAccepted,
    bool AiConsentGranted,
    bool TrainingConsentGranted,
    bool SurveyAiConsentGranted = false,
    string OnboardingStatus = "pending",
    bool CommunityConsentGranted = false,
    bool ListenerHealthAlertsEnabled = true,
    int? TermsVersion = null,
    string? FinMateId = null,
    bool LoanRemindersEnabled = true,
    bool HasPassword = false)
{
    /// <param name="termsVersion">Phiên bản Điều khoản hiện hành (từ <c>ILegalVersionProvider</c>).</param>
    public static UserProfileDto From(User user, int termsVersion) => new(
        user.Id,
        user.Email,
        user.DisplayName,
        user.Role.ToString(),
        user.MonthlyIncomeCents,
        user.NotificationPrefs.PushEnabled,
        user.NotificationPrefs.BudgetAlertsEnabled,
        user.HasAcceptedTerms(termsVersion),
        user.AiConsentGranted,
        user.TrainingConsentGranted,
        user.SurveyAiConsentGranted,
        user.OnboardingStatus.ToString().ToLowerInvariant(),
        user.CommunityConsentGranted,
        user.NotificationPrefs.ListenerHealthAlertsEnabled,
        user.TermsVersion,
        user.FinMateId,
        user.NotificationPrefs.LoanRemindersEnabled,
        // Mobile handoff 2026-12-02: chỉ cho app biết xoá tài khoản bằng mật khẩu hay bằng OTP; không nói gì thêm về cách đăng nhập.
        user.PasswordHash is not null);
}
