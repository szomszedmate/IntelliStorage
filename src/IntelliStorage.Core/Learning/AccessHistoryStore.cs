using System.Text;
using IntelliStorage.Core.IO;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Learning;

// How a file's access time changed across scans.
public sealed record FileAccessHistory(
    int AccessEvents,
    DateTime FirstSeenUtc,
    DateTime LastAccessTimeUtc,
    DateTime? LastEventSeenUtc);

public sealed record RecordScanResult(int NewFiles, int AccessEvents, int Unchanged);

// Logs access-time changes between scans, since Windows keeps only the latest one.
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

    // Counts an access only when the access time moved forward.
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
