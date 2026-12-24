using FinMate.Application.Legal;
using FinMate.Domain.Entities;
using FluentAssertions;

namespace FinMate.Tests.Unit.Domain;

public class UserConsentTests
{
    private const int CurrentTerms = 4;
    private readonly User _user = new() { Id = Guid.NewGuid(), Email = "a@finmate.local", DisplayName = "A" };

    [Fact]
    public void NewUser_HasAgreedToNothing()
    {
        _user.HasAcceptedTerms(CurrentTerms).Should().BeFalse();
        _user.AiConsentGranted.Should().BeFalse();
        _user.TrainingConsentGranted.Should().BeFalse();
    }

    [Fact]
    public void ConsentGivenToAnOlderVersion_NoLongerCounts()
    {
        _user.AiConsentVersion = ConsentVersions.Ai - 1;
        _user.TermsVersion = CurrentTerms - 1;
        _user.TrainingConsentVersion = ConsentVersions.Training - 1;

        _user.AiConsentGranted.Should().BeFalse();
        _user.HasAcceptedTerms(CurrentTerms).Should().BeFalse();
        _user.TrainingConsentGranted.Should().BeFalse();
    }
}
