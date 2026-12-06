using System;
using System.Threading;

namespace Wallback.App;

/// <summary>
/// One Wallback per desktop. A second launch nudges the first one awake instead
/// of hanging a second reel over the same wallpaper.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\WallbackEngine.SingleInstance";
    private const string EventName = @"Local\WallbackEngine.Activate";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activate;
    private readonly Thread? _listener;
    private volatile bool _disposed;

    public SingleInstance()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        IsFirstInstance = createdNew;
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);

        if (!createdNew)
        {
            return;
        }

        _listener = new Thread(Listen)
        {
            IsBackground = true,
            Name = "Wallback activation listener"
        };
        _listener.Start();
    }

    public bool IsFirstInstance { get; }

    /// <summary>Raised on a background thread when another launch asks to be shown.</summary>
    public event Action? ActivationRequested;

    /// <summary>Wakes the already-running instance.</summary>
    public void SignalExisting() => _activate.Set();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            if (IsFirstInstance)
            {
                _activate.Set();
                _listener?.Join(500);
            }
        }
        catch
        {
            // Shutting down; nothing here is worth reporting.
        }

        _activate.Dispose();
        _mutex.Dispose();
    }

    private void Listen()
    {
        while (!_disposed)
        {
            if (!_activate.WaitOne(500))
            {
                continue;
            }

            if (_disposed)
            {
                return;
            }

            try
            {
                ActivationRequested?.Invoke();
            }
            catch
            {
                // A failed activation must not kill the listener.
            }
        }
    }
}
