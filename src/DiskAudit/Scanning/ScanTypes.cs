using DiskAudit.Models;

namespace DiskAudit.Scanning;

/// <summary>Счётчики прогресса. Пишет поток сканирования, читает таймер интерфейса.</summary>
public sealed class ScanCounters
{
    public long Items;
    public long Errors;
    public volatile string Phase = "Подготовка";
    public volatile string? Note;

    public void Reset()
    {
        Interlocked.Exchange(ref Items, 0);
        Interlocked.Exchange(ref Errors, 0);
    }
}

public sealed class ScanResult
{
    public required FsNode Root { get; init; }
    public required string Method { get; init; }
    public TimeSpan Elapsed { get; set; }
    public long Files { get; set; }
    public long Dirs { get; set; }
    public long Errors { get; set; }
    public string? Note { get; set; }
    public bool IsDriveRoot { get; init; }
}
