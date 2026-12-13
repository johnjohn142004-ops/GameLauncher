using System.Diagnostics;

namespace GameLauncher;

internal sealed class GameExitMonitor
{
    private CancellationTokenSource? _currentWatch;

    internal async Task WatchAsync(Process? process, Action gameExited)
    {
        Cancel();
        if (process is null)
        {
            return;
        }

        using var game = process;
        using var watch = new CancellationTokenSource();
        _currentWatch = watch;
        try
        {
            await game.WaitForExitAsync(watch.Token);
            if (ReferenceEquals(_currentWatch, watch) && !watch.IsCancellationRequested)
            {
                gameExited();
            }
        }
        catch (OperationCanceledException) when (watch.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_currentWatch, watch))
            {
                _currentWatch = null;
            }
        }
    }

    internal void Cancel()
    {
        var watch = _currentWatch;
        _currentWatch = null;
        watch?.Cancel();
    }
}
