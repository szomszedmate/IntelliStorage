using System.Text;
using IntelliStorage.Core.IO;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Learning;

/// <param name="AccessEvents">How many scans saw the access time move forward. A lower bound of the real number of
/// opens: several opens between two scans count once, and other programs (antivirus, indexer, backup) can also move it.</param>
/// <param name="FirstSeenUtc">The scan in which the file first appeared.</param>
/// <param name="LastAccessTimeUtc">The access time seen in the most recent change.</param>
/// <param name="LastEventSeenUtc">The scan that last saw the access time move forward, or null if it never did.</param>
public sealed record FileAccessHistory(
    int AccessEvents,
    DateTime FirstSeenUtc,
    DateTime LastAccessTimeUtc,
    DateTime? LastEventSeenUtc);

public sealed record RecordScanResult(int NewFiles, int AccessEvents, int Unchanged);

/// <summary>
/// Remembers how files' last-access times change from scan to scan, because Windows keeps only the most
/// recent one and no count. History cannot be rebuilt afterwards, so it is worth recording from the start.
///
/// One line per observation: <c>scanTicks TAB accessTimeTicks TAB path</c>. A line is only written when a file is
/// new or its access time differs from the last recorded one, so the log grows with changes, not with scans.
/// The scanner reads files with <see cref="AccessTimeSafeReader"/>, so the app does not cause the changes it records.
/// </summary>
public sealed class AccessHistoryStore
{
    private readonly object _lock = new();

    public AccessHistoryStore(string directory)
    {
        Directory.CreateDirectory(directory);
        FilePath = Path.Combine(directory, "access-history.tsv");
    }

    public string FilePath { get; }

    public RecordScanResult RecordScan(IEnumerable<FileEntry> entries, DateTime scanTimeUtc)
    {
        lock (_lock)
        {
            var state = Replay();
            var lines = new StringBuilder();
            var scanTicks = scanTimeUtc.Ticks;
            int newFiles = 0, accessEvents = 0, unchanged = 0;

            foreach (var entry in entries)
            {
                var accessTicks = entry.LastAccessTimeUtc.Ticks;

                if (!state.TryGetValue(entry.FullPath, out var known))
                {
                    state[entry.FullPath] = new State(accessTicks, 0, scanTicks, null);
                    newFiles++;
                }
                else if (accessTicks == known.LastAccessTicks)
                {
                    unchanged++;
                    continue;
                }
                else
                {
                    var next = Observe(known, accessTicks, scanTicks);
                    if (next.Events > known.Events)
                        accessEvents++;

                    state[entry.FullPath] = next;
                }

                lines.Append(scanTicks).Append('\t').Append(accessTicks).Append('\t').Append(entry.FullPath).Append('\n');
            }

            if (lines.Length > 0)
                AppendOnlyText.Append(FilePath, lines.ToString());

            return new RecordScanResult(newFiles, accessEvents, unchanged);
        }
    }

    public IReadOnlyDictionary<string, FileAccessHistory> Load()
    {
        lock (_lock)
        {
            return Replay().ToDictionary(
                pair => pair.Key,
                pair => new FileAccessHistory(
                    pair.Value.Events,
                    new DateTime(pair.Value.FirstSeenTicks, DateTimeKind.Utc),
                    new DateTime(pair.Value.LastAccessTicks, DateTimeKind.Utc),
                    pair.Value.LastEventTicks is { } ticks ? new DateTime(ticks, DateTimeKind.Utc) : null),
                StringComparer.OrdinalIgnoreCase);
        }
    }

    private sealed record State(long LastAccessTicks, int Events, long FirstSeenTicks, long? LastEventTicks);

    private Dictionary<string, State> Replay()
    {
        var state = new Dictionary<string, State>(StringComparer.OrdinalIgnoreCase);

        if (!File.Exists(FilePath))
            return state;

        foreach (var line in File.ReadLines(FilePath, Encoding.UTF8))
        {
            var parts = line.Split('\t', 3);
            if (parts.Length != 3 ||
                !long.TryParse(parts[0], out var scanTicks) ||
                !long.TryParse(parts[1], out var accessTicks) ||
                parts[2].Length == 0)
            {
                continue; // a truncated or damaged line must not hide the rest of the history
            }

            var path = parts[2];
            if (!state.TryGetValue(path, out var known))
            {
                state[path] = new State(accessTicks, 0, scanTicks, null);
                continue;
            }

            state[path] = Observe(known, accessTicks, scanTicks);
        }

        return state;
    }

    /// <summary>
    /// The one rule for what counts as an access: the access time moved forward.
    /// A time that moved backwards (a restored backup, a tool resetting dates) is followed, but is not an access.
    /// </summary>
    private static State Observe(State known, long accessTicks, long scanTicks)
    {
        var advanced = accessTicks > known.LastAccessTicks;

        return known with
        {
            LastAccessTicks = accessTicks,
            Events = known.Events + (advanced ? 1 : 0),
            LastEventTicks = advanced ? scanTicks : known.LastEventTicks,
        };
    }
}
