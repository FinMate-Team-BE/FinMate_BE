namespace FinMate.Application.Admin.Commands;

public interface ICreateAdminUserCommandHandler
{
    Task<CreateAdminUserResult> HandleAsync(CreateAdminUserCommand command, CancellationToken ct = default);
}
