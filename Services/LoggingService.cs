using System.Collections.ObjectModel;
using System.Diagnostics;

namespace Vectr.Services;

/// <summary>
/// Centralized logging service for Vectr.
/// Maintains in-memory log buffer and notifies subscribers of new entries.
/// </summary>
public class LoggingService
{
    private const int MaxLogEntries = 300;
    private readonly object _lock = new();
    
    /// <summary>
    /// Observable collection of log entries for UI binding.
    /// </summary>
    public ObservableCollection<LogEntry> Entries { get; } = new();

    /// <summary>
    /// Event raised when a new log entry is added.
    /// </summary>
    public event EventHandler<LogEntry>? LogAdded;

    /// <summary>
    /// Log a connection event.
    /// </summary>
    public void LogConnection(string message)
    {
        AddEntry(LogLevel.Info, LogCategory.Connection, message);
    }

    /// <summary>
    /// Log a DNS query event.
    /// </summary>
    public void LogQuery(string domain, double latencyMs)
    {
        AddEntry(LogLevel.Debug, LogCategory.Query, $"{domain} ({latencyMs:F0}ms)");
    }

    /// <summary>
    /// Log an error.
    /// </summary>
    public void LogError(string message, Exception? ex = null)
    {
        var fullMessage = ex != null ? $"{message}: {ex.Message}" : message;
        AddEntry(LogLevel.Error, LogCategory.Error, fullMessage);
    }

    /// <summary>
    /// Log a warning.
    /// </summary>
    public void LogWarning(string message)
    {
        AddEntry(LogLevel.Warning, LogCategory.Warning, message);
    }

    /// <summary>
    /// Log general info.
    /// </summary>
    public void LogInfo(string message)
    {
        AddEntry(LogLevel.Info, LogCategory.Info, message);
    }

    /// <summary>
    /// Log debug information.
    /// </summary>
    public void LogDebug(string message)
    {
        AddEntry(LogLevel.Debug, LogCategory.Debug, message);
    }

    /// <summary>
    /// Log a blocked domain.
    /// </summary>
    public void LogBlocked(string domain)
    {
        AddEntry(LogLevel.Info, LogCategory.Blocked, $"Blocked: {domain} → 0.0.0.0");
    }

    private void AddEntry(LogLevel level, LogCategory category, string message)
    {
        var entry = new LogEntry(DateTime.Now, level, category, message);

        lock (_lock)
        {
            // Add to collection on UI thread if possible
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                Entries.Add(entry);
                
                // Trim old entries
                while (Entries.Count > MaxLogEntries)
                {
                    Entries.RemoveAt(0);
                }
            });
        }

        // Also write to debug output
        Debug.WriteLine($"[{entry.Timestamp:HH:mm:ss}] [{category}] {message}");

        // Raise event
        LogAdded?.Invoke(this, entry);
    }

    /// <summary>
    /// Clear all log entries.
    /// </summary>
    public void Clear()
    {
        lock (_lock)
        {
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                Entries.Clear();
            });
        }
    }
}

/// <summary>
/// A single log entry.
/// </summary>
public record LogEntry(
    DateTime Timestamp,
    LogLevel Level,
    LogCategory Category,
    string Message
);

/// <summary>
/// Log severity levels.
/// </summary>
public enum LogLevel
{
    Debug,
    Info,
    Warning,
    Error
}

/// <summary>
/// Log categories for filtering.
/// </summary>
public enum LogCategory
{
    Info,
    Debug,
    Warning,
    Error,
    Connection,
    Query,
    Blocked
}
