using GarminInspect.Core;
using GarminStage.Core;

namespace GarminGeorgian.Core;

// Passes everything on, and notes when the watch answered and which error came from it. A disk error looks the same otherwise.
internal class WatchedSource(IReadOnlyMtpSource source, Action answered, Action<Exception> failed) : IReadOnlyMtpSource
{
    // The inspector reports a file it could not finish as unreadable, also when this PC was the cause.
    public Exception? DiskError { get; private set; }

    protected T Ask<T>(Func<T> question)
    {
        try
        {
            var answer = question();
            answered();
            return answer;
        }
        catch (Exception e)
        {
            failed(e);
            throw;
        }
    }

    public IReadOnlyList<uint> StorageIds() => Ask(source.StorageIds);
    public IReadOnlyList<uint> Children(uint storage, uint parent) => Ask(() => source.Children(storage,parent));
    public MtpObject? ObjectInfo(uint handle) => Ask(() => source.ObjectInfo(handle));
    public bool? ReadOnly(uint handle) => Ask(() => source.ReadOnly(handle));
    public IReadOnlyList<ushort>? TryDeviceInfo() => Ask(source.TryDeviceInfo);
    public IReadOnlyList<uint>? TryGarminObjectIds(uint storage, uint parent) => Ask(() => source.TryGarminObjectIds(storage,parent));
    public string? LookupNote(uint handle) => source.LookupNote(handle);
    public long? FreeBytes(uint storage) => Ask(() => source.FreeBytes(storage));
    public void Dispose() => source.Dispose();

    public void Read(MtpObject file, Stream destination, long cap)
    {
        var sink = new Sink(destination,answered);
        try { source.Read(file,sink,cap); }
        catch (Exception e)
        {
            // Garmin's own transfer wraps every error, so the sink's error counts, not the one that arrives here.
            if (sink.Error is not { } own) failed(e);
            else if (own is not DeviceDataException && AppPaths.IsFileError(own)) DiskError ??= own;
            throw;
        }
        answered();
    }

    private sealed class Sink(Stream inner, Action answered) : Stream
    {
        public Exception? Error { get; private set; }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset,count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            answered();
            try { inner.Write(buffer); }
            catch (Exception e)
            {
                Error = e;
                throw;
            }
        }
    }
}

internal sealed class WatchedStaging(IStagingWatch watch, Action answered, Action<Exception> failed)
    : WatchedSource(watch,answered,failed), IStagingWatch
{
    public uint Create(uint storage, uint parent, string name, ReadOnlyMemory<byte> data) => Ask(() => watch.Create(storage,parent,name,data));
    public void Delete(MtpObject file) => Ask(() => { watch.Delete(file); return true; });
    public MtpObject? AskWatch(uint handle) => Ask(() => watch.AskWatch(handle));
}
