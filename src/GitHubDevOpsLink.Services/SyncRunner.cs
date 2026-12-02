using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Services;

// Runs one background sync at a time and tells subscribed pages when to rebuild. Callers that start a sync while one is
// running share it.
public sealed class SyncRunner
{
    private readonly object _gate = new();
    private readonly List<Func<bool>> _subscribers = [];
    private Task<int>? _running;
    private string _progress = string.Empty;

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _running is not null;
            }
        }
    }

    // Describes the current step; empty when nothing is running
    public string Progress
    {
        get
        {
            lock (_gate)
            {
                return _progress;
            }
        }
    }

    // Whether a sync has finished in this session, so an empty result doesn't start another one every time a page is built
    public bool HasCompleted { get; private set; }

    // Lets the next page that finds an empty cache load it again, for example after the configuration changed
    public void ResetCompleted() => HasCompleted = false;

    public void SetProgress(string progress)
    {
        lock (_gate)
        {
            _progress = progress;
        }
    }

    // The handler runs whenever the sync reports new data and when a sync starts or ends. The owner is held weakly, so pages
    // that were closed don't have to unsubscribe. The handler must not capture the owner.
    public void Subscribe<T>(T owner, Action<T> handler) where T : class
    {
        var weakOwner = new WeakReference<T>(owner);
        lock (_subscribers)
        {
            _subscribers.Add(() =>
            {
                if (!weakOwner.TryGetTarget(out var target))
                {
                    return false;
                }

                handler(target);
                return true;
            });
        }
    }

    public void Notify()
    {
        Func<bool>[] subscribers;
        lock (_subscribers)
        {
            subscribers = _subscribers.ToArray();
        }

        foreach (var subscriber in subscribers)
        {
            bool alive;
            try
            {
                alive = subscriber();
            }
            catch
            {
                alive = true;
            }

            if (!alive)
            {
                lock (_subscribers)
                {
                    _subscribers.Remove(subscriber);
                }
            }
        }
    }

    // The work returns the number of items it fetched
    public Task<int> Start(string initialProgress, Func<Task<int>> work, ILogger logger)
    {
        lock (_gate)
        {
            if (_running is not null)
            {
                return _running;
            }

            _progress = initialProgress;
            return _running = RunAsync(work, logger);
        }
    }

    private async Task<int> RunAsync(Func<Task<int>> work, ILogger logger)
    {
        // Let Start publish the task before anything here can complete synchronously
        await Task.Yield();
        Notify();

        int fetched = 0;
        try
        {
            fetched = await work();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Background sync failed");
        }
        finally
        {
            lock (_gate)
            {
                _running = null;
                _progress = string.Empty;
                HasCompleted = true;
            }

            Notify();
        }

        return fetched;
    }
}
