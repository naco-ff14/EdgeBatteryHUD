namespace EdgeBatteryHUD;

internal sealed class BatteryMonitor : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly Task worker;
    private BatteryView current = new(ReadingState.Idle);
    private volatile bool active;
    private bool disposed;

    internal BatteryMonitor() => worker = Task.Run(() => RunAsync(stop.Token));
    internal BatteryView Current => Volatile.Read(ref current);
    internal void SetActive(bool value) => active = value;
    private void Publish(BatteryView value)
    {
        if (value != Current) Volatile.Write(ref current, value);
    }

    private async Task RunAsync(CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                if (!active) await Task.Delay(250, cancel).ConfigureAwait(false);
                else
                {
                    var edges = WinHid.FindEdges();
                    if (edges.Count == 0) Publish(new(ReadingState.NotFound));
                    foreach (var edge in edges.OrderBy(e => e.Link == LinkKind.Bluetooth ? 0 : 1))
                    {
                        if (!active || cancel.IsCancellationRequested) break;
                        await ReadAsync(edge, cancel).ConfigureAwait(false);
                        if (Current.State == ReadingState.Known) break;
                    }
                    await Task.Delay(1500, cancel).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { break; }
            catch (Exception)
            {
                Publish(new(ReadingState.Unavailable));
                try { await Task.Delay(2500, cancel).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task ReadAsync(WinHid.Edge e, CancellationToken outer)
    {
        using var device = WinHid.OpenRead(e);
        if (device.IsInvalid) { Publish(new(ReadingState.Unavailable, e.Link)); return; }
        using var stream = new FileStream(device, FileAccess.Read, 1, isAsync: true);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(outer);
        var bytes = new byte[e.InputSize];
        long sessionStarted = Environment.TickCount64, lastKnown = 0, checkProperty = sessionStarted;
        Publish(new(ReadingState.Waiting, e.Link));
        try
        {
            while (active && !outer.IsCancellationRequested)
            {
                deadline.CancelAfter(3200);
                var count = await stream.ReadAsync(bytes.AsMemory(), deadline.Token).ConfigureAwait(false);
                deadline.CancelAfter(Timeout.Infinite);
                if (count == 0) { Publish(new(ReadingState.NotFound)); return; }

                var now = Environment.TickCount64;
                if (BatteryPacket.TryRead(bytes.AsSpan(0, count), e.Link, out var percent, out var power))
                {
                    lastKnown = now;
                    Publish(new(ReadingState.Known, bytes[0] == 0x31 ? LinkKind.Bluetooth : LinkKind.Usb, percent, power));
                }
                else if ((lastKnown == 0 || now - lastKnown > 3500) && now >= checkProperty)
                {
                    checkProperty = now + 2500;
                    if (WinHid.WindowsBattery(e) is { } fromWindows)
                        Publish(new(ReadingState.Known, e.Link, fromWindows, Windows: true));
                    else
                        Publish(new(ReadingState.Waiting, e.Link));
                }
                // Avoid holding a non-reporting device forever if more than one Edge is connected.
                if (Current.State != ReadingState.Known && now - sessionStarted > 4500) return;
                await Task.Delay(160, outer).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!outer.IsCancellationRequested)
        {
            Publish(new(ReadingState.Waiting, e.Link));
        }
        catch (IOException)
        {
            Publish(new(ReadingState.NotFound));
        }
        finally
        {
            if (!active) Publish(new(ReadingState.Idle));
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        active = false;
        stop.Cancel();
        _ = worker.ContinueWith(_ => stop.Dispose(), TaskScheduler.Default);
    }
}