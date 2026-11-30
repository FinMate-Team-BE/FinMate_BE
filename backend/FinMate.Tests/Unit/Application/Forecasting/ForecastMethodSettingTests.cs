using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Forecasting;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.Forecasting;

/// <summary>
/// Phương pháp dự báo số dư chọn qua cấu hình <c>forecast.method</c>. Mặc định v3 (đã backtest, Phase 97); v6 (ước tính từ khảo sát + nhận lần trả
/// theo liên kết, BR-SAFE-26) bật được nhưng chưa backtest. Tự ghi giao dịch nằm sau <c>features.notificationAutoCommit</c>, mặc định tắt.
/// </summary>
public class ForecastMethodSettingTests
{
    private readonly SystemConfigDocumentValidator _validator = new();

    private static SystemConfigDocument WithMethod(string method)
    {
        var doc = new SystemConfigDocument();
        return doc with { Forecast = doc.Forecast with { Method = method } };
    }

    [Fact]
    public void Defaults_ForecastIsV3_AndAutoCommitIsOff()
    {
        var doc = new SystemConfigDocument();

        doc.Forecast.Method.Should().Be(ForecastMethods.MeanDowIncomeSumBand).And.Be("mean_dow_income_sumband_v3");
        ForecastMethods.Default.Should().Be(ForecastMethods.MeanDowIncomeSumBand);
        doc.Features.NotificationAutoCommit.Should().BeFalse("tự ghi giao dịch còn chờ quyết định sản phẩm");
    }

    [Theory]
    [InlineData("mean_dow_income_sumband_v3", true)]
    [InlineData("mean_dow_income_sumband_survey_v6", true)]
    [InlineData("median_p25p75", false)]
    [InlineData("mean_dow_income_sumband_survey_v5", false)]
    [InlineData("", false)]
    [InlineData("v6", false)]
    public void OnlyTheTwoSelectableMethodsAreAccepted(string method, bool valid)
    {
        _validator.Validate(WithMethod(method)).IsValid.Should().Be(valid);
    }

    [Fact]
    public void OnlyV6UsesTheSurveyAndPaymentLinks()
    {
        ForecastMethods.UsesSurveyAndPaymentLinks(ForecastMethods.MeanDowIncomeSumBandSurveyLinked).Should().BeTrue();
        ForecastMethods.UsesSurveyAndPaymentLinks(ForecastMethods.MeanDowIncomeSumBand).Should().BeFalse();
    }
}
