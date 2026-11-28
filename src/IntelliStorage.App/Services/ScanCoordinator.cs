using CommunityToolkit.Mvvm.ComponentModel;

namespace IntelliStorage.App.Services;

/// <summary>
/// Lets one scan run at a time, across both tabs.
///
/// The analysis tab and the training tab each walk the file system and each write to the same scan
/// snapshot and access-history logs. Two at once means two progress counters fighting over one status
/// line, twice the disk traffic, and interleaved writes to those logs — so the second one is refused
/// rather than queued, because a user who pressed the wrong button wants to hear about it now.
/// </summary>
public sealed class ScanCoordinator : ObservableObject
{
    private readonly object _lock = new();
    private bool _isScanning;

    /// <summary>True while any tab is scanning. Observable, so both tabs' commands can grey out.</summary>
    public bool IsScanning
    {
        get
        {
            lock (_lock)
                return _isScanning;
        }
    }

    /// <summary>
    /// Claims the right to scan, or returns null when a scan is already running. Dispose to release it —
    /// a <c>using</c> in the scanning method, so an exception cannot leave the gate shut.
    /// </summary>
    public IDisposable? TryStart()
    {
        lock (_lock)
        {
            if (_isScanning)
                return null;

            _isScanning = true;
        }

        // Outside the lock: the listeners are command-state updates, and none of them should be able to
        // reach back in here while it is held.
        OnPropertyChanged(nameof(IsScanning));
        return new Lease(this);
    }

    private void Release()
    {
        lock (_lock)
            _isScanning = false;

        OnPropertyChanged(nameof(IsScanning));
    }

    private sealed class Lease(ScanCoordinator owner) : IDisposable
    {
        private ScanCoordinator? _owner = owner;

        public void Dispose()
        {
            // Idempotent: disposing twice must not release someone else's later scan.
            var owner = _owner;
            _owner = null;
            owner?.Release();
        }
    }
}
