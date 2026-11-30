namespace FinMate.Application.NetWorth.Queries;

public interface IGetNetWorthQueryHandler
{
    Task<NetWorthDto> HandleAsync(GetNetWorthQuery query, CancellationToken ct = default);
}
