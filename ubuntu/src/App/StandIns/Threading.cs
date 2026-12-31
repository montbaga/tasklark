// The shared parts of the app are written for the message loop of Windows. This is one of the same shape: one thread
// does one thing after the other, and whatever is awaited there goes on there.
namespace System.Windows.Threading
{
    public enum DispatcherPriority { Background = 4, Normal = 9 }

    public sealed class Dispatcher
    {
        [ThreadStatic] private static Dispatcher? _current;
        public static Dispatcher CurrentDispatcher => _current ??= new();

        private readonly Thread _thread = Thread.CurrentThread;
        private readonly PriorityQueue<Action, (int, long)> _waiting = new();
        private readonly object _gate = new();
        private long _count;
        private bool _ended;

        /// <summary>Something went wrong in what it did. It goes on with the next.</summary>
        public event Action<Exception>? Failed;

        private Dispatcher() => SynchronizationContext.SetSynchronizationContext(new Context(this));

        public bool CheckAccess() => Thread.CurrentThread == _thread;

        private void Add(Action act, DispatcherPriority priority)
        {
            lock (_gate)
            {
                if (_ended) return;
                _waiting.Enqueue(act, (-(int)priority, _count++));
                Monitor.Pulse(_gate);
            }
        }

        public static void Run() => CurrentDispatcher.Loop();

        private void Loop()
        {
            while (true)
            {
                Action act;
                lock (_gate)
                {
                    while (_waiting.Count == 0) { if (_ended) return; Monitor.Wait(_gate); }
                    act = _waiting.Dequeue();
                }
                try { act(); }
                catch (Exception e) { Failed?.Invoke(e); }
            }
        }

        public void InvokeShutdown()
        {
            lock (_gate) { _ended = true; _waiting.Clear(); Monitor.Pulse(_gate); }
        }

        public DispatcherOperation BeginInvoke(Action act, DispatcherPriority priority = DispatcherPriority.Normal) => InvokeAsync(act, priority);

        public DispatcherOperation InvokeAsync(Action act, DispatcherPriority priority = DispatcherPriority.Normal) => new(InvokeAsync(() => { act(); return true; }, priority).Task);

        public DispatcherOperation<T> InvokeAsync<T>(Func<T> act, DispatcherPriority priority = DispatcherPriority.Normal)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Add(() =>
            {
                try { done.SetResult(act()); }
                catch (Exception e) { done.SetException(e); Failed?.Invoke(e); }
            }, priority);
            lock (_gate) if (_ended) done.TrySetCanceled();
            return new(done.Task);
        }

        public void Invoke(Action act) => Invoke(() => { act(); return true; });

        public T Invoke<T>(Func<T> act) => CheckAccess() ? act() : InvokeAsync(act).Task.GetAwaiter().GetResult();

        private sealed class Context(Dispatcher on) : SynchronizationContext
        {
            public override void Post(SendOrPostCallback act, object? state) => on.Add(() => act(state), DispatcherPriority.Normal);
            public override void Send(SendOrPostCallback act, object? state) => on.Invoke(() => act(state));
            public override SynchronizationContext CreateCopy() => this;
        }
    }

    public readonly struct DispatcherOperation(Task task)
    {
        public Task Task => task;
        public Runtime.CompilerServices.TaskAwaiter GetAwaiter() => task.GetAwaiter();
    }

    public readonly struct DispatcherOperation<T>(Task<T> task)
    {
        public Task<T> Task => task;
        public Runtime.CompilerServices.TaskAwaiter<T> GetAwaiter() => task.GetAwaiter();
    }

    public sealed class DispatcherTimer
    {
        private readonly Dispatcher _on;
        private global::System.Threading.Timer? _timer;
        private int _turn;

        public DispatcherTimer() => _on = Dispatcher.CurrentDispatcher;

        public DispatcherTimer(TimeSpan interval, DispatcherPriority priority, EventHandler tick, Dispatcher on)
        {
            (_on, Interval) = (on, interval);
            Tick += tick;
            Start();
        }

        public TimeSpan Interval { get; set; }
        public bool IsEnabled => _timer is not null;
        public event EventHandler? Tick;

        public void Start()
        {
            Stop();
            var turn = _turn;
            var every = Interval < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : Interval;
            _timer = new global::System.Threading.Timer(_ => _on.BeginInvoke(() => { if (turn == _turn) Tick?.Invoke(this, EventArgs.Empty); }, DispatcherPriority.Background), null, every, every);
        }

        public void Stop()
        {
            _turn++;
            _timer?.Dispose();
            _timer = null;
        }
    }
}

namespace System.Windows
{
    /// <summary>The app as a whole: it runs until somebody ends it.</summary>
    public sealed class Application
    {
        public Threading.Dispatcher Dispatcher { get; } = Threading.Dispatcher.CurrentDispatcher;
        public void Run() => Threading.Dispatcher.Run();
        public void Shutdown() => Dispatcher.BeginInvoke(Dispatcher.InvokeShutdown);
    }
}
