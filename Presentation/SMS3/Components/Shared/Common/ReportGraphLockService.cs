using SMS3.Hubs.Contracts;
using Radzen;

namespace SMS3.Components.Shared;

public interface IReportGraphLockService
{
    bool IsLocked(string? reportCode);

    bool TryGetOwnedOwnerToken(string? reportCode, out string? ownerToken);

    Task<bool> TryAcquireAsync(
        string? reportCode,
        string ownerToken,
        string? userCode,
        string sourceModule,
        string entityType,
        string action);

    Task ReleaseAsync(
        string? reportCode,
        string ownerToken,
        string? userCode,
        string sourceModule,
        string entityType,
        string action);

    Task ReleaseOwnedAsync(
        string? userCode,
        string sourceModule,
        string entityType,
        string action);

    void StopHeartbeat(string ownerToken);
}

public sealed class ReportGraphLockService : IReportGraphLockService
{
    private readonly IRecordLockLeaseCoordinator _leaseCoordinator;
    private readonly ILiveUpdatesPublisher _liveUpdatesPublisher;

    public ReportGraphLockService(
        IRecordLockLeaseCoordinator leaseCoordinator,
        ILiveUpdatesPublisher liveUpdatesPublisher)
    {
        _leaseCoordinator = leaseCoordinator;
        _liveUpdatesPublisher = liveUpdatesPublisher;
    }

    public bool IsLocked(string? reportCode)
    {
        return !string.IsNullOrWhiteSpace(reportCode)
            && RecordLockStateStore.IsLockKeyLocked(LiveUpdateRecordLock.BuildKey(reportCode));
    }

    public bool TryGetOwnedOwnerToken(string? reportCode, out string? ownerToken)
    {
        ownerToken = null;
        return !string.IsNullOrWhiteSpace(reportCode)
            && _leaseCoordinator.TryGetOwnerToken(LiveUpdateRecordLock.BuildKey(reportCode), out ownerToken);
    }

    public async Task<bool> TryAcquireAsync(
        string? reportCode,
        string ownerToken,
        string? userCode,
        string sourceModule,
        string entityType,
        string action)
    {
        if (string.IsNullOrWhiteSpace(reportCode))
        {
            return false;
        }

        var lockKey = LiveUpdateRecordLock.BuildKey(reportCode);
        if (RecordLockStateStore.IsLockKeyLocked(lockKey))
        {
            return false;
        }

        await _leaseCoordinator.OnLockAcquiredAsync(
            ownerToken,
            lockKey,
            userCode,
            (key, isLocked, lockAction) => PublishAsync(
                key,
                isLocked,
                lockAction,
                userCode,
                sourceModule,
                entityType),
            action);

        return true;
    }

    public async Task ReleaseAsync(
        string? reportCode,
        string ownerToken,
        string? userCode,
        string sourceModule,
        string entityType,
        string action)
    {
        if (string.IsNullOrWhiteSpace(reportCode))
        {
            return;
        }

        var lockKey = LiveUpdateRecordLock.BuildKey(reportCode);
        await _leaseCoordinator.OnLockReleasedAsync(
            ownerToken,
            lockKey,
            userCode,
            (key, isLocked, lockAction) => PublishAsync(
                key,
                isLocked,
                lockAction,
                userCode,
                sourceModule,
                entityType),
            action);
    }

    public async Task ReleaseOwnedAsync(
        string? userCode,
        string sourceModule,
        string entityType,
        string action)
    {
        await _leaseCoordinator.ReleaseOwnedLocksAsync(
            userCode,
            (key, isLocked, lockAction) => PublishAsync(
                key,
                isLocked,
                lockAction,
                userCode,
                sourceModule,
                entityType),
            action);
    }

    public void StopHeartbeat(string ownerToken)
    {
        _leaseCoordinator.StopHeartbeat(ownerToken);
    }

    private async Task PublishAsync(
        string lockKey,
        bool isLocked,
        string action,
        string? userCode,
        string sourceModule,
        string entityType)
    {
        await _liveUpdatesPublisher.PublishToApplicationUsersAsync(new LiveUpdateEnvelope
        {
            EventName = isLocked ? LiveUpdateEventNames.RecordEditLocked : LiveUpdateEventNames.RecordEditReleased,
            SourceModule = sourceModule,
            OccurredOn = DateTime.Now,
            ActorUserCode = userCode,
            Message = LiveUpdateRecordLockMessage.Build(lockKey, action, userCode),
            EntityType = entityType,
            EntityCode = lockKey
        });
    }
}
