namespace FinMate.Application.Auth.Commands;

public interface IDeleteAccountCommandHandler
{
    Task<DeleteAccountResult> HandleAsync(DeleteAccountCommand command, CancellationToken ct = default);
}
