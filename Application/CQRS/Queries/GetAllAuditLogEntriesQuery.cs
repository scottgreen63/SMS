using SMS_Domain.Entities;

namespace SMS_Application.Queries;

public sealed class GetAllAuditLogEntriesQuery : BaseQueryBundle, IRequest<Result<List<AuditLogEntry>>>, IReadQuery
{
    public string AccessedBy { get; private set; } = string.Empty;
    public DateTime? AccessedDate { get; private set; }

    public void SetAccessedBy(string userId, DateTime timestamp)
    {
        AccessedBy = userId;
        AccessedDate = timestamp;
    }

    public string GetResourceIdentifier() => "AuditLog:All";

    public string GetAccessType() => "GetAll";
}