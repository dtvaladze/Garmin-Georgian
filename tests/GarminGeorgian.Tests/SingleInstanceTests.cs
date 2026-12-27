namespace GarminGeorgian.Tests;

public class SingleInstanceTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static string Name() => "GarminGeorgian.Tests." + Guid.NewGuid().ToString("N");

    [Fact]
    public void ASecondClaimOnTheSameThreadActivatesOnlyTheFirst()
    {
        string name = Name();
        int calls = 0;
        Thread? callback = null;
        using var activated = new ManualResetEventSlim();
        using var first = SingleInstance.Claim(name,() =>
        {
            callback = Thread.CurrentThread;
            Interlocked.Increment(ref calls);
            activated.Set();
        });
        Assert.NotNull(first);
        using var second = SingleInstance.Claim(name,() => Interlocked.Increment(ref calls));
        Assert.Null(second);
        Assert.True(activated.Wait(Timeout));
        Assert.NotNull(callback);
        Assert.NotSame(Thread.CurrentThread,callback);
        Assert.True(callback.IsBackground);
        first.Dispose();
        Assert.Equal(1,calls);
    }

    [Fact]
    public async Task TheNamedEventCanReleaseTheInstanceFromItsCallback()
    {
        string name = Name();
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SingleInstance? instance = null;
        using var first = instance = SingleInstance.Claim(name,() =>
        {
            instance!.Dispose();
            released.TrySetResult();
        });
        Assert.NotNull(first);
        using var signal = EventWaitHandle.OpenExisting(@"Local\" + name + ".activate");
        signal.Set();
        await released.Task.WaitAsync(Timeout);
        using var next = SingleInstance.Claim(name,() => { });
        Assert.NotNull(next);
    }

    [Fact]
    public async Task DisposingOnAnotherThreadReleasesTheNameAndStopsListening()
    {
        string name = Name();
        int oldCalls = 0;
        using var first = SingleInstance.Claim(name,() => Interlocked.Increment(ref oldCalls));
        Assert.NotNull(first);
        var other = new Thread(first.Dispose) { IsBackground = true };
        other.Start();
        Assert.True(other.Join(Timeout));
        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var next = SingleInstance.Claim(name,() => activated.TrySetResult());
        Assert.NotNull(next);
        first.Dispose();
        using var last = SingleInstance.Claim(name,() => { });
        Assert.Null(last);
        await activated.Task.WaitAsync(Timeout);
        Assert.Equal(0,oldCalls);
    }

    [Fact]
    public void AnAbandonedLocalMutexCanBeClaimedAndReleased()
    {
        string name = Name();
        using var mutex = new Mutex(false,@"Local\" + name);
        var owner = new Thread(() => mutex.WaitOne()) { IsBackground = true };
        owner.Start();
        Assert.True(owner.Join(Timeout));
        using var first = SingleInstance.Claim(name,() => { });
        Assert.NotNull(first);
        using var second = SingleInstance.Claim(name,() => { });
        Assert.Null(second);
        first.Dispose();
        Assert.True(mutex.WaitOne(0));
        mutex.ReleaseMutex();
    }
}
