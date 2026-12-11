using System.IO;
using System.Text;
using System.Text.Json;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.Infrastructure;

/// <summary>
/// Writes structured JSON Lines diagnostic logs to %AppData%\SchoolPrinterAutoSwitch\logs\app-<yyyyMMdd>.log
/// and enforces bounded log retention (30 days / 50 MB cap) while strictly excluding the active open log file
/// and catching locked-file IOExceptions non-fatally (Section 14, NEW-L-02, AC-18).
/// When isDryRunInMemoryOnly is true (DEV02-F-01), operates strictly in memory without creating directories,
/// opening log files, or deleting historical files.
/// </summary>
public sealed class StructuredDiagnosticLogger : IDiagnosticLogger, IDisposable
{
    private static readonly JsonSerializerOptions JsonLineOptions = new()
    {
        WriteIndented = false
    };

    private readonly object _logLock = new();
    private readonly string _logDirectoryPath;
    private readonly LinkedList<DiagnosticLogEntry> _recentEntries = new();
    private readonly int _maxRecentEntries;
    private readonly bool _isDryRunInMemoryOnly;

    private FileStream? _activeFileStream;
    private StreamWriter? _activeWriter;
    private string _activeLogFilePath = string.Empty;
    private string _activeDateToken = string.Empty;
    private bool _isDisposed;

    public int MaxRetentionDays { get; set; } = 30;
    public long MaxTotalDirectoryBytes { get; set; } = 50L * 1024L * 1024L; // 50 MB
    public Func<DateTimeOffset> UtcNowProvider { get; set; } = () => DateTimeOffset.UtcNow;

    public bool IsDryRunInMemoryOnly => _isDryRunInMemoryOnly;
    public string LogDirectoryPath => _logDirectoryPath;

    public string ActiveLogFilePath
    {
        get
        {
            lock (_logLock)
            {
                if (_isDryRunInMemoryOnly)
                {
                    return string.Empty;
                }
                EnsureActiveLogFileOpenLocked();
                return _activeLogFilePath;
            }
        }
    }

    public StructuredDiagnosticLogger(
        string? customLogDirectoryPath = null,
        int maxRecentEntries = 200,
        bool isDryRunInMemoryOnly = false)
    {
        _isDryRunInMemoryOnly = isDryRunInMemoryOnly;
        _logDirectoryPath = string.IsNullOrWhiteSpace(customLogDirectoryPath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SchoolPrinterAutoSwitch",
                "logs")
            : customLogDirectoryPath;

        _maxRecentEntries = Math.Max(20, maxRecentEntries);

        if (!_isDryRunInMemoryOnly)
        {
            Directory.CreateDirectory(_logDirectoryPath);
            lock (_logLock)
            {
                EnsureActiveLogFileOpenLocked();
            }
        }
    }

    public void Log(DiagnosticLogEntry entry)
    {
        if (entry is null)
        {
            return;
        }

        lock (_logLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _recentEntries.AddLast(entry);
            while (_recentEntries.Count > _maxRecentEntries)
            {
                _recentEntries.RemoveFirst();
            }

            if (_isDryRunInMemoryOnly)
            {
                return;
            }

            try
            {
                bool rolledOver = EnsureActiveLogFileOpenLocked();
                string jsonLine = JsonSerializer.Serialize(entry, JsonLineOptions);
                _activeWriter?.WriteLine(jsonLine);
                _activeWriter?.Flush();

                if (rolledOver)
                {
                    RunRetentionCleanupLocked();
                }
            }
            catch
            {
                // Logger must never crash the application
            }
        }
    }

    public IReadOnlyList<DiagnosticLogEntry> GetRecentEntries(int maxCount = 100)
    {
        lock (_logLock)
        {
            return _recentEntries
                .Reverse()
                .Take(maxCount)
                .ToList();
        }
    }

    public void RunRetentionCleanup()
    {
        lock (_logLock)
        {
            if (_isDisposed || _isDryRunInMemoryOnly)
            {
                return;
            }

            EnsureActiveLogFileOpenLocked();
            RunRetentionCleanupLocked();
        }
    }

    private bool EnsureActiveLogFileOpenLocked()
    {
        if (_isDryRunInMemoryOnly)
        {
            return false;
        }

        var now = UtcNowProvider();
        string dateToken = now.ToString("yyyyMMdd");

        if (_activeWriter is not null &&
            _activeFileStream is not null &&
            string.Equals(_activeDateToken, dateToken, StringComparison.Ordinal))
        {
            return false;
        }

        bool isRollover = _activeWriter is not null;
        CloseActiveStreamLocked();

        Directory.CreateDirectory(_logDirectoryPath);
        _activeDateToken = dateToken;
        _activeLogFilePath = Path.GetFullPath(Path.Combine(_logDirectoryPath, $"app-{dateToken}.log"));

        _activeFileStream = new FileStream(
            _activeLogFilePath,
            FileMode.Append,
            FileAccess.Write,
            FileShare.Read);

        _activeWriter = new StreamWriter(_activeFileStream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true
        };

        return isRollover;
    }

    private void RunRetentionCleanupLocked()
    {
        if (_isDryRunInMemoryOnly)
        {
            return;
        }

        string activeFullPath = Path.GetFullPath(_activeLogFilePath);
        var nowUtc = UtcNowProvider();
        var cutoffUtc = nowUtc.AddDays(-MaxRetentionDays);

        var dirInfo = new DirectoryInfo(_logDirectoryPath);
        if (!dirInfo.Exists)
        {
            return;
        }

        // Exclude the currently open active log file by exact full path so it is NEVER deleted or truncated
        var closedLogFiles = dirInfo
            .GetFiles("app-*.log", SearchOption.TopDirectoryOnly)
            .Where(f => !string.Equals(Path.GetFullPath(f.FullName), activeFullPath, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.LastWriteTimeUtc)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var remainingClosedFiles = new List<FileInfo>(closedLogFiles.Count);

        // 1. Delete closed log files older than MaxRetentionDays (30 days)
        foreach (var file in closedLogFiles)
        {
            if (file.LastWriteTimeUtc < cutoffUtc)
            {
                TryDeleteClosedLogFileLocked(file, "AGE_EXCEEDED_30_DAYS");
            }
            else
            {
                remainingClosedFiles.Add(file);
            }
        }

        // 2. Enforce total directory cap (50 MB) across remaining closed files + active file size
        long activeFileBytes = _activeFileStream?.Length ?? 0;
        long totalBytes = activeFileBytes + remainingClosedFiles.Sum(f => f.Length);

        foreach (var oldestClosed in remainingClosedFiles)
        {
            if (totalBytes <= MaxTotalDirectoryBytes)
            {
                break;
            }

            long fileSize = oldestClosed.Length;
            if (TryDeleteClosedLogFileLocked(oldestClosed, "DIRECTORY_SIZE_CAP_50MB"))
            {
                totalBytes -= fileSize;
            }
        }
    }

    private bool TryDeleteClosedLogFileLocked(FileInfo file, string reason)
    {
        try
        {
            file.Delete();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Non-fatal: another viewer or process has the old log file open
            var warningEntry = new DiagnosticLogEntry
            {
                TimestampUtc = UtcNowProvider(),
                EventType = "LOG_RETENTION_CLEANUP_WARNING",
                DiagnosticCode = "LOCKED_HISTORICAL_LOG_SKIPPED",
                Message = $"Skipped deleting locked historical log file '{file.Name}' ({reason}): {ex.Message}"
            };

            _recentEntries.AddLast(warningEntry);
            while (_recentEntries.Count > _maxRecentEntries)
            {
                _recentEntries.RemoveFirst();
            }

            try
            {
                string jsonLine = JsonSerializer.Serialize(warningEntry, JsonLineOptions);
                _activeWriter?.WriteLine(jsonLine);
                _activeWriter?.Flush();
            }
            catch
            {
                // Ignore secondary logging error
            }

            return false;
        }
    }

    private void CloseActiveStreamLocked()
    {
        try
        {
            _activeWriter?.Flush();
            _activeWriter?.Dispose();
        }
        catch
        {
        }
        finally
        {
            _activeWriter = null;
        }

        try
        {
            _activeFileStream?.Dispose();
        }
        catch
        {
        }
        finally
        {
            _activeFileStream = null;
        }
    }

    public void Dispose()
    {
        lock (_logLock)
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            CloseActiveStreamLocked();
        }
    }
}
