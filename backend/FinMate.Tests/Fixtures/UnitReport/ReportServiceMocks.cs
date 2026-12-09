using System.Reflection;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit;

namespace FinMate.Tests.Fixtures.UnitReport;

internal sealed class ReportServiceMocks
{
    private readonly Dictionary<Type, Mock> _mocks = [];
    public static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid OtherId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid EntityId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    public static readonly DateTimeOffset Now = new(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);
    public SystemConfigDocument Document { get; set; } = new();

    public ReportServiceMocks()
    {
        M<ISystemConfigProvider>().Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new SystemConfigSnapshot(1, Document, null));
        M<IConcurrencyRetry>().Setup(x => x.ExecuteAsync<It.IsAnyType>(
                It.IsAny<Func<CancellationToken, Task<It.IsAnyType>>>(), It.IsAny<CancellationToken>()))
            .Returns(new InvocationFunc(i => ((Delegate)i.Arguments[0]!).DynamicInvoke(i.Arguments[1])!));
        M<IGroupRepository>().Setup(x => x.RunWithGroupLockedAsync<It.IsAnyType>(It.IsAny<Guid>(),
                It.IsAny<Func<Task<It.IsAnyType>>>(), It.IsAny<CancellationToken>()))
            .Returns(new InvocationFunc(i => ((Delegate)i.Arguments[1]!).DynamicInvoke()!));
    }

    public Mock<T> M<T>() where T : class
    {
        if (!_mocks.TryGetValue(typeof(T), out var mock)) _mocks[typeof(T)] = mock = new Mock<T>();
        return (Mock<T>)mock;
    }

    public T Create<T>() where T : class => (T)Resolve(typeof(T));

    private object MockObject<T>() where T : class => M<T>().Object;

    private object Resolve(Type type)
    {
        if (type == typeof(TimeProvider)) return new ReportClock();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IValidator<>))
        {
            var validator = typeof(SystemConfigDocument).Assembly.GetTypes().Single(t => !t.IsAbstract && type.IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null);
            return Activator.CreateInstance(validator)!;
        }
        if (type.IsInterface || type.IsAbstract)
            return GetType().GetMethod(nameof(MockObject), BindingFlags.Instance | BindingFlags.NonPublic)!.MakeGenericMethod(type).Invoke(this, null)!;
        var ctor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        return ctor.Invoke(ctor.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : Resolve(p.ParameterType)).ToArray());
    }

    public static async Task AssertErrorAsync(Func<Task> action, UnitReportCaseData data)
    {
        var error = await Record.ExceptionAsync(action);
        error.Should().NotBeNull();
        error!.GetType().Name.Should().Be(data.ExpectedString("outcome"));
        if (data.Expected.TryGetProperty("errorCode", out var code))
            error.GetType().GetProperty("ErrorCode")!.GetValue(error).Should().Be(code.GetString());
    }

    private sealed class ReportClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
