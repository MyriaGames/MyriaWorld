namespace Myria.Mono.Actions;

/// <summary>
/// Runs <see cref="IGameActions"/> calls and delivers each result on the game thread. A task
/// that's already complete (always, for <see cref="LocalGameActions"/>) is handled immediately,
/// in the same frame, so offline play behaves exactly as when the logic was inline. A pending
/// one (online) is queued and handled by <see cref="Pump"/> from Update; continuations never run
/// on thread-pool threads, where touching game state would race the frame loop.
/// </summary>
public sealed class ActionRunner
{
    private readonly List<Action> _pending = new();

    /// <summary>True while any action is still waiting for its result (online only).
    /// UIs can use it to block repeated clicks.</summary>
    public bool IsBusy => _pending.Count > 0;

    public void Run<T>(Task<T> task, Action<T> onResult)
    {
        if (task.IsCompleted)
        {
            // GetResult rethrows a faulted task's original exception here, on the game thread,
            // so a bug surfaces through Game1's crash handling just like the old inline code.
            onResult(task.GetAwaiter().GetResult());
            return;
        }

        Action? poll = null;
        poll = () =>
        {
            if (!task.IsCompleted) return;
            _pending.Remove(poll!);
            onResult(task.GetAwaiter().GetResult());
        };
        _pending.Add(poll);
    }

    /// <summary>Call once per frame from Update.</summary>
    public void Pump()
    {
        if (_pending.Count == 0) return;
        foreach (var poll in _pending.ToArray()) poll();
    }
}
