using System.Diagnostics;
using Avalonia.Threading;

namespace TrueFrame.App.Services;

/// <summary>
/// Calls <see cref="Tick"/> on the UI thread at a steady interval.
/// Dispatcher timers are only as precise as the system tick (15.6 ms), so an 11 ms timer around a 12 ms
/// frame fires every 31 ms, or every 47 ms when the frame runs a little late: scrolling visibly stutters.
/// This clock times each frame from the start of the previous one with a high-resolution stopwatch.
/// </summary>
internal sealed class FrameClock : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _tickDone = new(true);
    private readonly ManualResetEventSlim _running = new(false);
    private long _intervalTicks;
    private volatile bool _disposed;

    public FrameClock(TimeSpan interval)
    {
        Interval = interval;
        _thread = new Thread(Run) { IsBackground = true, Name = "Frame clock" };
        _thread.Start();
    }

    public event Action? Tick;

    public TimeSpan Interval
    {
        get => TimeSpan.FromSeconds((double)Interlocked.Read(ref _intervalTicks) / Stopwatch.Frequency);
        set => Interlocked.Exchange(ref _intervalTicks, (long)(value.TotalSeconds * Stopwatch.Frequency));
    }

    public void Start() => _running.Set();

    public void Stop() => _running.Reset();

    public void Dispose()
    {
        _disposed = true;
        _running.Set();
        _tickDone.Set();
    }

    private void Run()
    {
        var next = Stopwatch.GetTimestamp();
        while (!_disposed)
        {
            _running.Wait();

            // Sleep for most of the wait and yield through the last stretch; Sleep alone overshoots.
            long remaining;
            while ((remaining = next - Stopwatch.GetTimestamp()) > 0 && !_disposed)
            {
                if (remaining > Stopwatch.Frequency / 500)
                {
                    Thread.Sleep(1);
                }
                else
                {
                    Thread.Yield();
                }
            }

            if (_disposed)
            {
                return;
            }

            var started = Stopwatch.GetTimestamp();
            _tickDone.Reset();
            Dispatcher.UIThread.Post(
                () =>
                {
                    try
                    {
                        if (_running.IsSet && !_disposed)
                        {
                            Tick?.Invoke();
                        }
                    }
                    finally
                    {
                        _tickDone.Set();
                    }
                },
                DispatcherPriority.Normal);
            _tickDone.Wait();

            // A frame that overran its interval is followed after a short breather, so the UI thread
            // can still do its other work (thumbnails arriving, bindings).
            next = Math.Max(started + Interlocked.Read(ref _intervalTicks), Stopwatch.GetTimestamp() + Stopwatch.Frequency / 1000);
        }
    }
}
