using RocoPilot.Core.Announcements;

namespace RocoPilot.Contracts.Services;

public interface IAnnouncementService
{
    event EventHandler? StateChanged;

    IReadOnlyList<AnnouncementEntry> ActiveAnnouncements { get; }

    IReadOnlyList<AnnouncementEntry> ArchivedAnnouncements { get; }

    bool HasUnreadActiveAnnouncements { get; }

    int UnreadActiveCount { get; }

    AnnouncementLevel HighestUnreadLevel { get; }

    bool IsRefreshing { get; }

    DateTimeOffset? LastSyncedAtUtc { get; }

    DateTimeOffset? SourceUpdatedAtUtc { get; }

    string? LastError { get; }

    IReadOnlyCollection<string> GetUnreadActiveAnnouncementIds();

    IReadOnlyList<AnnouncementEntry> GetPendingAutoPopupAnnouncements();

    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<bool> RefreshAsync(bool notifyIfNew = true, CancellationToken cancellationToken = default);

    Task MarkActiveAnnouncementsAsReadAsync(CancellationToken cancellationToken = default);

    Task MarkAnnouncementsAsReadAsync(IEnumerable<string> announcementIds, CancellationToken cancellationToken = default);

    Task MarkAutoPopupShownAsync(IEnumerable<string> announcementIds, CancellationToken cancellationToken = default);
}
