using RocoPilot.Core.RedeemCodes;

namespace RocoPilot.Contracts.Services;

public interface IRedeemCodeService
{
    event EventHandler? StateChanged;

    IReadOnlyList<RedeemCodeEntry> ActiveCodes { get; }

    IReadOnlyList<RedeemCodeEntry> ExpiredCodes { get; }

    bool HasUnreadActiveCodes { get; }

    int UnreadActiveCount { get; }

    bool IsRefreshing { get; }

    DateTimeOffset? LastSyncedAtUtc { get; }

    DateTimeOffset? SourceUpdatedAtUtc { get; }

    string? LastError { get; }

    bool IsRedeemed(string codeId);

    IReadOnlyCollection<string> GetUnreadActiveCodeIds();

    IReadOnlyList<RedeemCodeEntry> GetPendingRedeemCodes();

    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<bool> RefreshAsync(bool notifyIfNew = true, CancellationToken cancellationToken = default);

    Task MarkActiveCodesAsReadAsync(CancellationToken cancellationToken = default);

    Task MarkCodesRedeemedAsync(IEnumerable<string> codeIds, CancellationToken cancellationToken = default);

    Task ToggleCodeRedeemedAsync(string codeId, CancellationToken cancellationToken = default);
}
