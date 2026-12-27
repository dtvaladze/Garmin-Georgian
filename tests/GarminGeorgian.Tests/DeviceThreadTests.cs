namespace GarminGeorgian.Tests;

public class DeviceThreadTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task OneBackgroundMtaForEveryRun()
    {
        using var device = new DeviceThread();
        var caller = Thread.CurrentThread;
        Thread? first = null;
        Assert.False(device.Busy);
        await device.Run(() =>
        {
            first = Thread.CurrentThread;
            Assert.NotSame(caller,first);
            Assert.True(first.IsBackground);
            Assert.Equal(ApartmentState.MTA,first.GetApartmentState());
            Assert.True(device.Busy);
        }).WaitAsync(Timeout);
        Assert.False(device.Busy);
        await device.Run(() => Assert.Same(first,Thread.CurrentThread)).WaitAsync(Timeout);
    }

    [Fact]
    public async Task ASecondRunIsRefusedAndContinuationsRunElsewhere()
    {
        using var device = new DeviceThread();
        using var finish = new ManualResetEventSlim();
        var started = new TaskCompletionSource<Thread>(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = device.Run(() =>
        {
            started.SetResult(Thread.CurrentThread);
            Assert.True(finish.Wait(Timeout));
        });
        var continuation = work.ContinueWith(_ => (Thread.CurrentThread,device.Busy),
            CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        try
        {
            await started.Task.WaitAsync(Timeout);
            Assert.True(device.Busy);
            Assert.False(work.IsCompleted);
            Assert.Throws<InvalidOperationException>(() => { _ = device.Run(() => { }); });
        }
        finally { finish.Set(); }
        await work.WaitAsync(Timeout);
        var (thread,busy) = await continuation.WaitAsync(Timeout);
        Assert.NotSame(await started.Task,thread);
        Assert.False(busy);
    }

    [Fact]
    public async Task AFailureReachesTheCallerAndLeavesTheThreadReady()
    {
        using var device = new DeviceThread();
        var error = new IOException();
        Thread? first = null;
        var task = device.Run(() =>
        {
            first = Thread.CurrentThread;
            throw error;
        });
        Assert.Same(error,await Assert.ThrowsAsync<IOException>(() => task.WaitAsync(Timeout)));
        Assert.False(device.Busy);
        await device.Run(() => Assert.Same(first,Thread.CurrentThread)).WaitAsync(Timeout);
    }

    [Fact]
    public async Task DisposeReturnsWhileWorkIsStillRunningAndLetsItFinish()
    {
        using var device = new DeviceThread();
        using var finish = new ManualResetEventSlim();
        var started = new TaskCompletionSource<Thread>(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = device.Run(() =>
        {
            started.SetResult(Thread.CurrentThread);
            Assert.True(finish.Wait(Timeout));
        });
        try
        {
            await started.Task.WaitAsync(Timeout);
            await Task.Run(device.Dispose).WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(device.Busy);
            Assert.False(work.IsCompleted);
        }
        finally { finish.Set(); }
        await work.WaitAsync(Timeout);
        Assert.False(device.Busy);
        Assert.True((await started.Task).Join(Timeout));
        Assert.Throws<ObjectDisposedException>(() => { _ = device.Run(() => { }); });
    }
}
