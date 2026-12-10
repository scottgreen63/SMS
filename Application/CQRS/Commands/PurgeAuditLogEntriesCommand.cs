namespace SMS_Application.Commands;

public sealed class PurgeAuditLogEntriesCommand : BaseCommandBundle, IRequest<Result<bool>>, IDeleteCommand
{
    public string DeletedBy { get; private set; }

    public PurgeAuditLogEntriesCommand(string deletedBy)
    {
        DeletedBy = deletedBy ?? throw new ArgumentNullException(nameof(deletedBy));
    }

    public void SetDeletedBy(string userId, DateTime timestamp)
    {
        DeletedBy = userId;
    }
}