namespace CyberManager.Shared.Dtos;

/// <summary>
/// Estado de la última versión publicada en GitHub comparada con la versión instalada.
/// </summary>
public sealed record UpdateInfoDto(
    string CurrentVersion,
    string? LatestVersion,
    bool IsNewer,
    bool ReminderEnabled,
    int DelayHours,
    DateTime? PublishedUtc,
    DateTime? ReminderAtUtc,
    bool IsReminderDue,
    bool IsDismissed,
    string? ReleaseUrl,
    string? ReleaseName,
    string? ReleaseNotes,
    DateTime CheckedUtc,
    bool CheckFailed,
    string? Error,
    string? PackageName = null,
    long? PackageSize = null,
    bool CanAutoUpdate = false);

/// <summary>Oculta el recordatorio de una versión concreta hasta que se publique otra.</summary>
public sealed record DismissUpdateRequest(string Version);

/// <summary>Pide al servidor que descargue e instale una versión concreta desde GitHub.</summary>
public sealed record StartServerUpdateRequest(string Version);

/// <summary>
/// Avance de la actualización del servidor. Los estados son <c>idle</c>,
/// <c>downloading</c>, <c>verifying</c>, <c>extracting</c>, <c>restarting</c>,
/// <c>completed</c> y <c>failed</c>.
/// </summary>
public sealed record ServerUpdateStatusDto(
    string State,
    int Progress,
    string Message,
    string? Version,
    string? Error,
    DateTime UpdatedUtc,
    string? LogFile = null);
