namespace GarminGeorgian;

internal sealed class SingleInstance : IDisposable
{
    private readonly Thread listener;
    private readonly ManualResetEvent stop;
    private int disposed;

    private SingleInstance(ManualResetEvent stop) => (listener,this.stop) = (Thread.CurrentThread,stop);

    public static SingleInstance? Claim(string name, Action activated)
    {
        var ready = new TaskCompletionSource<SingleInstance?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Mutex ownership belongs to a thread. Two claims on the UI thread would both succeed.
        var thread = new Thread(() =>
        {
            try { Listen(@"Local\" + name,activated,ready); }
            catch (Exception e) when (!ready.Task.IsCompleted) { ready.SetException(e); }
        }) { IsBackground = true };
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    }

    private static void Listen(string name, Action activated, TaskCompletionSource<SingleInstance?> ready)
    {
        // Even a launch between taking the mutex and starting the wait must reach us.
        using var signal = new EventWaitHandle(false,EventResetMode.AutoReset,name + ".activate");
        using var mutex = new Mutex(false,name);
        bool first;
        try { first = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { first = true; }
        if (!first)
        {
            signal.Set();
            ready.SetResult(null);
            return;
        }

        try
        {
            using var stop = new ManualResetEvent(false);
            var instance = new SingleInstance(stop);
            WaitHandle[] handles = [stop,signal];
            ready.SetResult(instance);
            // An activation may itself dispose the instance.
            while (WaitHandle.WaitAny(handles) == 1)
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    if (Volatile.Read(ref instance.disposed) == 0) activated();
                });
        }
        finally { mutex.ReleaseMutex(); }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed,1) == 0) stop.Set();
        listener.Join();
    }
}
