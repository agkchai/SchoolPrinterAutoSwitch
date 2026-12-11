using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.Infrastructure;

/// <summary>
/// Enforces per-user single-instance protection using named kernel synchronization objects:
/// - Local\SchoolPrinterAutoSwitch_SingleInstance_Mutex (with AbandonedMutexException recovery)
/// - Local\SchoolPrinterAutoSwitch_InstanceReady_Event (ManualResetEvent ready-handshake)
/// - Local\SchoolPrinterAutoSwitch_ActivateWindow_Event (AutoResetEvent activation IPC)
/// (Section 16.1, L-02, NEW-M-05, AC-12).
/// </summary>
public sealed class SingleInstanceManager : IDisposable
{
    private readonly string _mutexName;
    private readonly string _readyEventName;
    private readonly string _activateEventName;
    private readonly IDiagnosticLogger? _logger;

    private Mutex? _mutex;
    private EventWaitHandle? _readyEvent;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _listenerCts;
    private Task? _listenerTask;
    private bool _ownsMutex;
    private bool _isDisposed;

    public bool IsPrimaryInstance => _ownsMutex;
    public bool WasAbandonedMutexRecovered { get; private set; }

    public event EventHandler? SecondInstanceActivationRequested;

    public SingleInstanceManager(IDiagnosticLogger? logger = null, string kernelNamePrefix = @"Local\SchoolPrinterAutoSwitch")
    {
        _logger = logger;
        _mutexName = $"{kernelNamePrefix}_SingleInstance_Mutex";
        _readyEventName = $"{kernelNamePrefix}_InstanceReady_Event";
        _activateEventName = $"{kernelNamePrefix}_ActivateWindow_Event";
    }

    /// <summary>
    /// Attempts to acquire primary-instance ownership.
    /// If acquired, starts the ActivateWindow_Event listener thread immediately.
    /// Call SignalPrimaryInstanceReady() once the main window / tray listener is ready.
    /// </summary>
    public bool TryAcquirePrimaryInstance()
    {
        _mutex = new Mutex(initiallyOwned: false, name: _mutexName);

        try
        {
            _ownsMutex = _mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            // Previous instance crashed without releasing the mutex; we now own it!
            _ownsMutex = true;
            WasAbandonedMutexRecovered = true;

            _logger?.Log(new DiagnosticLogEntry
            {
                EventType = "ABANDONED_MUTEX_RECOVERED",
                DiagnosticCode = "ABANDONED_MUTEX_RECOVERED",
                Message = $"Recovered abandoned single-instance mutex '{_mutexName}' after previous abnormal termination."
            });
        }

        if (!_ownsMutex)
        {
            return false;
        }

        _readyEvent = new EventWaitHandle(initialState: false, mode: EventResetMode.ManualReset, name: _readyEventName);
        _activateEvent = new EventWaitHandle(initialState: false, mode: EventResetMode.AutoReset, name: _activateEventName);

        _listenerCts = new CancellationTokenSource();
        var token = _listenerCts.Token;

        // Start listening for ActivateWindow_Event BEFORE signaling InstanceReady_Event
        _listenerTask = Task.Run(() => ListenForActivationLoop(token), token);
        return true;
    }

    /// <summary>
    /// Signals InstanceReady_Event so any second instance waiting in WaitForPrimaryAndSignalActivation
    /// knows the primary instance's activation listener and UI are ready.
    /// </summary>
    public void SignalPrimaryInstanceReady()
    {
        if (!_ownsMutex || _readyEvent is null)
        {
            return;
        }

        _readyEvent.Set();
    }

    /// <summary>
    /// Called by a second instance when TryAcquirePrimaryInstance() returns false.
    /// Waits up to timeoutMs (default 3,000 ms) for InstanceReady_Event before setting ActivateWindow_Event.
    /// </summary>
    public bool WaitForPrimaryAndSignalActivation(int timeoutMs = 3000)
    {
        var deadline = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs);

        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                using var readyEvt = new EventWaitHandle(false, EventResetMode.ManualReset, _readyEventName);
                int remainingMs = Math.Max(1, (int)(deadline - DateTimeOffset.UtcNow).TotalMilliseconds);
                if (!readyEvt.WaitOne(remainingMs))
                {
                    return false;
                }

                using var activateEvt = new EventWaitHandle(false, EventResetMode.AutoReset, _activateEventName);
                activateEvt.Set();
                return true;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(25);
            }
        }

        return false;
    }

    private void ListenForActivationLoop(CancellationToken token)
    {
        if (_activateEvent is null)
        {
            return;
        }

        WaitHandle[] handles = new[] { _activateEvent, token.WaitHandle };
        while (!token.IsCancellationRequested)
        {
            try
            {
                int index = WaitHandle.WaitAny(handles);
                if (index == 0 && !token.IsCancellationRequested)
                {
                    SecondInstanceActivationRequested?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    break;
                }
            }
            catch (ObjectDisposedException)
            {
                break;
            }
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }
        _isDisposed = true;

        try
        {
            _listenerCts?.Cancel();
            _listenerTask?.Wait(TimeSpan.FromMilliseconds(250));
        }
        catch
        {
        }

        _listenerCts?.Dispose();
        _readyEvent?.Dispose();
        _activateEvent?.Dispose();

        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch
                {
                }
            }
            _mutex.Dispose();
        }
    }
}

