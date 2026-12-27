namespace GarminGeorgian;

internal sealed class DeviceThread : IDisposable
{
    private sealed record Job(Action Work, TaskCompletionSource Done);
    private readonly object gate = new();
    private Job? job;
    private bool disposed;

    public DeviceThread()
    {
        var thread = new Thread(Loop) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    public bool Busy
    {
        get { lock (gate) return job != null; }
    }

    public Task Run(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            if (job != null) throw new InvalidOperationException();
            job = new(work,new(TaskCreationOptions.RunContinuationsAsynchronously));
            Monitor.Pulse(gate);
            return job.Done.Task;
        }
    }

    private void Loop()
    {
        while (true)
        {
            Job current;
            lock (gate)
            {
                while (job == null && !disposed) Monitor.Wait(gate);
                if (job == null) return;
                current = job;
            }

            Exception? error = null;
            try { current.Work(); }
            catch (Exception e) { error = e; }

            lock (gate)
            {
                job = null;
                if (error == null) current.Done.SetResult();
                else current.Done.SetException(error);
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Monitor.Pulse(gate);
        }
    }
}
