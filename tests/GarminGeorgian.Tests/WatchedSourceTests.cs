using GarminGeorgian.Core;
using GarminInspect.Core;
using GarminStage.Tests;

namespace GarminGeorgian.Tests;

public class WatchedSourceTests
{
    private sealed class Full(Exception error) : MemoryStream
    {
        public override void Write(ReadOnlySpan<byte> buffer) => throw error;
        public override void Write(byte[] buffer, int offset, int count) => throw error;
    }

    // Hidden fonts come through Garmin's own command. Its code reports any trouble as an unfinished transfer.
    private sealed class Wrapping(IReadOnlyMtpSource inner) : IReadOnlyMtpSource
    {
        public IReadOnlyList<uint> StorageIds() => inner.StorageIds();
        public IReadOnlyList<uint> Children(uint storage, uint parent) => inner.Children(storage,parent);
        public MtpObject? ObjectInfo(uint handle) => inner.ObjectInfo(handle);
        public bool? ReadOnly(uint handle) => inner.ReadOnly(handle);
        public IReadOnlyList<ushort>? TryDeviceInfo() => inner.TryDeviceInfo();
        public IReadOnlyList<uint>? TryGarminObjectIds(uint storage, uint parent) => inner.TryGarminObjectIds(storage,parent);
        public string? LookupNote(uint handle) => inner.LookupNote(handle);
        public long? FreeBytes(uint storage) => inner.FreeBytes(storage);
        public void Dispose() => inner.Dispose();
        public void Read(MtpObject file, Stream destination, long cap)
        {
            try { inner.Read(file,destination,cap); }
            catch (Exception) { throw new DeviceDataException("Unfinished transfer.") { WindowsError = 5 }; }
        }
    }

    [Fact]
    public void ADiskErrorIsRecognisedInsideATransferError()
    {
        var error = new IOException("SECRET",unchecked((int)0x80070070));
        var fake = new FakeWatch();
        Exception? fromWatch = null;
        using var source = new WatchedSource(new Wrapping(fake.OpenRead()),() => { },e => fromWatch = e);
        Assert.Throws<DeviceDataException>(() => source.Read(fake.Objects[FakeWatch.Imported],new Full(error),1000));
        Assert.Same(error,source.DiskError);
        Assert.Null(fromWatch);
    }

    // The inspector turns any failed read into "unreadable font". The backup asks here whether this PC was the cause.
    [Theory]
    [InlineData("disk",true)]
    [InlineData("denied",true)]
    [InlineData("too large",false)]
    [InlineData("watch",false)]
    public void OnlyAnErrorOfThisPcIsADiskError(string kind, bool disk)
    {
        Exception error = kind switch
        {
            "disk" or "watch" => new IOException("SECRET",unchecked((int)0x80070070)), "denied" => new UnauthorizedAccessException(), _ => new DeviceDataException("Too large.")
        };
        var fake = new FakeWatch { ReadFailure = _ => kind == "watch" ? error : null };
        Exception? fromWatch = null;
        using var source = new WatchedSource(fake.OpenRead(),() => { },e => fromWatch = e);
        Assert.Same(error,Record.Exception(() => source.Read(fake.Objects[FakeWatch.Imported],kind == "watch" ? new MemoryStream() : new Full(error),1000)));
        Assert.Equal(disk ? error : null,source.DiskError);
        Assert.Equal(kind == "watch" ? error : null,fromWatch);
    }
}
