using System.Security.Cryptography;
using System.Text;

namespace GarminInspect.Core;

public sealed record Coverage(int Mkhedruli, int Mtavruli, int GeorgianAll, int Armenian, int BasicLatin, int Cyrillic);

internal sealed class CoverageMap
{
    private readonly bool[] mapped = new bool[0x1CB1];

    public void Add(int start, int end)
    {
        if (start <= end && start < mapped.Length)
            mapped.AsSpan(start, Math.Min(end, mapped.Length - 1) - start + 1).Fill(true);
    }

    private int Count(int first, int last) => mapped.AsSpan(first, last - first + 1).Count(true);
    public Coverage Counts() => new(Count(0x10D0,0x10F0), Count(0x1C90,0x1CB0), Count(0x10A0,0x10FF),
        Count(0x531,0x58F), Count(0x20,0x7E), Count(0x400,0x4FF));
}

public sealed record FontMetadata
{
    public string? Flags { get; internal set; }
    public string? PixelFormat { get; internal set; }
    public int? Height { get; internal set; }
    public int? Baseline { get; internal set; }
    public int? GlyphCount { get; internal set; }
    public int? RangeCount { get; internal set; }
    public bool? Xor76 { get; internal set; }
    public string? Trailer { get; internal set; }
    public string? Version { get; internal set; }
    public string? PartNumber { get; internal set; }
    public Coverage? Coverage { get; internal set; }
    public string? CoverageBasis => Coverage == null ? null :
        Malformed == null ? "validated" : "declared_ranges_only";
    public string? Malformed { get; internal set; }
}

// A forward-only window. Each parser requests only the next table or record it needs.
// An invalid header disables interpretation but never interrupts hashing or backup.
internal abstract class MetadataReader(int firstSize)
{
    private long offset;
    private byte[] block = new byte[firstSize];
    protected readonly FontMetadata Result = new();
    protected readonly CoverageMap Map = new();

    protected void Next(long start, int size)
    {
        offset = start;
        if (block.Length != size) block = new byte[size];
    }

    protected abstract void Process(ReadOnlySpan<byte> bytes);
    protected virtual void CheckLength(long length) { }

    public virtual void Feed(long position, ReadOnlySpan<byte> bytes)
    {
        if (Result.Malformed != null) return;
        try
        {
            long end = position + bytes.Length;
            while (block.Length != 0 && end > offset)
            {
                long from = Math.Max(position, offset);
                long to = Math.Min(end, offset + block.Length);
                bytes.Slice((int)(from - position), (int)(to - from)).CopyTo(block.AsSpan((int)(from - offset)));
                if (to != offset + block.Length) break;
                Process(block);
            }
        }
        catch (DeviceDataException e) { Result.Malformed = e.Message; }
    }

    protected static string? Part(ReadOnlySpan<byte> bytes)
    {
        var part = Encoding.ASCII.GetString(bytes);
        return FontNames.Part(part + ".fnt");
    }

    public FontMetadata Finish(long length)
    {
        if (block.Length != 0) Result.Malformed ??= "Truncated header or table.";
        CheckLength(length);
        if (Result.Malformed == null) Result.Coverage ??= Map.Counts();
        return Result;
    }
}

public enum FontContainer { Bitmap, GarminBinary, TrueType }

public sealed class FontStream : Stream
{
    public const int Limit = 128 * 1024 * 1024;
    private readonly IncrementalHash? hash;
    private readonly Stream? backup;
    private readonly MetadataReader reader;
    private long length;

    public FontStream(bool binary, bool hash, Stream? backup = null)
        : this(binary ? FontContainer.GarminBinary : FontContainer.Bitmap,hash,backup) { }

    public FontStream(FontContainer container, bool hash, Stream? backup = null)
    {
        reader = container switch
        {
            FontContainer.Bitmap => new BitmapReader(),
            FontContainer.GarminBinary => new SfntReader(requireGarmin:true),
            FontContainer.TrueType => new SfntReader(requireGarmin:false),
            _ => throw new ArgumentOutOfRangeException(nameof(container))
        };
        this.hash = hash ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        this.backup = backup;
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length > Limit - length) throw new DeviceDataException("Font exceeds size cap.");
        backup?.Write(buffer);
        hash?.AppendData(buffer);
        reader.Feed(length,buffer);
        length += buffer.Length;
    }

    public (FontMetadata Metadata, string? Sha256) Finish() =>
        (reader.Finish(length), hash == null ? null : Convert.ToHexStringLower(hash.GetHashAndReset()));

    protected override void Dispose(bool disposing)
    {
        if (disposing) hash?.Dispose();
        base.Dispose(disposing);
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset,count));
    public override void Flush() => backup?.Flush();
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => length;
    public override long Position { get => length; set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
