using CommunityToolkit.Mvvm.ComponentModel;

namespace IntelliStorage.App.Services;

// Lets only one scan run at a time across both tabs.
public sealed class ScanCoordinator : ObservableObject
{
    private readonly object _lock = new();
    private bool _isScanning;

    // True while any tab is scanning. Observable, so both tabs' commands can grey out.
    public bool IsScanning
    {
        get
        {
            lock (_lock)
                return _isScanning;
        }
    }

    // Claims the right to scan; returns null if a scan is already running.
    public IDisposable? TryStart()
    {
        lock (_lock)
        {
            if (_isScanning)
                return null;

            _isScanning = true;
        }

        // Notify outside the lock, so listeners cannot call back in while it is held.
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
