using System.Security.Cryptography;
using System.Text;
using GarminInspect.Core;
using GarminStage.Core;

namespace GarminStage.Tests;

internal sealed class FakeWatch
{
    public const uint Storage = 7, Garmin = 1, Ext = 2, Xml = 3, Imported = 4, Waiting = 5;
    public const string Part = "006-D1234-01", Name = Part + ".tmp";
    public static readonly byte[] Original = "synthetic original"u8.ToArray();
    public static readonly byte[] Build = "synthetic build"u8.ToArray();
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static readonly StageTarget Target = new("006-B1234-00","16.12",Part,
        Hash(Original),Original.Length,Hash(Build),Build.Length);
    public const string SecondPart = "006-D1234-02";
    public static readonly byte[] SecondOriginal = "different original"u8.ToArray();
    public static readonly byte[] SecondBuild = "different build"u8.ToArray();
    public static readonly StageTarget SecondTarget = new(Target.ModelPart,Target.Software,SecondPart,
        Hash(SecondOriginal),SecondOriginal.Length,Hash(SecondBuild),SecondBuild.Length);
    public static readonly StageTarget[] Targets = [Target,SecondTarget];
    public static readonly Stager Tool = new(Target,Targets);

    public readonly Dictionary<uint,MtpObject> Objects = [];
    public readonly Dictionary<uint,byte[]> Data = [];
    public readonly HashSet<uint> Hidden = [], OrdinaryOnly = [], Writable = [];
    // What the watch itself says about an object, where that differs from what Windows says.
    public readonly Dictionary<uint,MtpObject> WatchSays = [];
    public Exception? AskFailure;
    public bool ProtectionUnknown;
    public Exception? ProtectionFailure;
    public readonly List<uint> Reads = [];
    public readonly List<string> Sessions = [];
    public int Creates, Deletes;
    public MtpObject? Deleted;
    public long? Free = 32 * 1024 * 1024;
    public Action? OpeningWrite, ClosingWrite, ClosingRead, OnCreate, OnDelete;
    public Func<uint,Exception?>? ReadFailure;
    public Func<uint,byte[],byte[]>? Transfer;
    public uint? Returned;
    public bool VendorSupported = true, VendorFails, ExtraHidden, ExtraVisible;
    public bool KeepDeleted;

    private readonly List<uint> imported = [];

    public FakeWatch() : this([(Target,Original),(SecondTarget,SecondOriginal)]) { }

    public FakeWatch(IReadOnlyList<(StageTarget Target,byte[] Imported)> fonts)
    {
        Objects[Garmin] = new(Garmin,Storage,0,"GARMIN",true,null);
        Objects[Ext] = new(Ext,Storage,Garmin,"ExtData",true,null);
        Hidden.Add(Ext);
        var model = fonts.Count == 0 ? Target : fonts[0].Target;
        Manifest(model.ModelPart,model.Software.Replace(".",""));
        for (int i = 0; i < fonts.Count; i++)
        {
            uint handle = i == 0 ? Imported : (uint)i + 7;
            imported.Add(handle);
            Put(handle,fonts[i].Target.Part + ".fnt",fonts[i].Imported,hidden:true);
        }
        // Keep handle 6 occupied for the reused-handle check.
        Put(6,"D999999.bin",[7],hidden:true);
        Put(7,"006-D4321-01.fnt",[9]);
    }

    public void Manifest(string model = "006-B1234-00", string software = "1612") =>
        Put(Xml,"GarminDevice.xml",Encoding.UTF8.GetBytes($"""
            <Device><Model><PartNumber>{model}</PartNumber><SoftwareVersion>{software}</SoftwareVersion>
            <Description>SECRET</Description></Model><Id>UNITSECRET</Id></Device>
            """),parent:Garmin);

    public void Put(uint handle, string name, byte[] bytes, bool hidden = false, uint parent = Ext)
    {
        Objects[handle] = new(handle,Storage,parent,name,false,bytes.Length);
        Data[handle] = bytes.ToArray();
        if (hidden) Hidden.Add(handle);
        else Hidden.Remove(handle);
    }

    public void Restart()
    {
        foreach (var file in Objects.Values.Where(o => !o.IsFolder && o.Parent == Ext &&
            o.Name.EndsWith(".tmp",StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            string name = (FontNames.Part(file.Name) ?? file.Name[..^4]) + ".fnt";
            var current = Objects.Values.SingleOrDefault(o => o.Parent == Ext && o.Name == name);
            var bytes = Data[file.Handle];
            Objects.Remove(file.Handle);
            Data.Remove(file.Handle);
            Hidden.Remove(file.Handle);
            uint handle = current?.Handle ?? file.Handle;
            Put(handle,name,bytes,hidden:true);
            if (!imported.Contains(handle)) imported.Add(handle);
        }
    }

    public byte[][] ImportedContents() => imported.Where(Objects.ContainsKey).Select(h => Data[h]).ToArray();

    public IReadOnlyMtpSource OpenRead()
    {
        Sessions.Add("read");
        return new Reader(this,false);
    }

    public IStagingWatch OpenWrite()
    {
        Sessions.Add("write");
        OpeningWrite?.Invoke();
        return new Writer(this);
    }

    public StageResult Run(StageStep step = StageStep.Install, byte[]? file = null, bool allowUnexpected = false)
    {
        int before = Creates;
        var result = Tool.Run(step,OpenRead,OpenWrite,file ?? step switch
        {
            StageStep.Install => Build, StageStep.Restore => Original, _ => []
        },allowUnexpected);
        Assert.InRange(Creates - before,0,1);
        Assert.DoesNotContain("SECRET",result.Message);
        Assert.All(Reads,h => Assert.Contains(h,new uint[] { Xml, Imported, Waiting, 8 }));
        return result;
    }

    // As on Windows: a reading session cannot ask the watch itself, only the writing one can.
    private class Reader(FakeWatch watch, bool writable) : IReadOnlyMtpSource
    {
        protected FakeWatch Fake => watch;

        public IReadOnlyList<uint> StorageIds() => [Storage];
        public IReadOnlyList<uint> Children(uint storage, uint parent) =>
            [.. watch.Objects.Values.Where(o => o.Storage == storage && o.Parent == parent &&
                !watch.Hidden.Contains(o.Handle)).Select(o => o.Handle),
                .. watch.ExtraVisible && parent == Ext ? new uint[] { 99 } : []];
        public IReadOnlyList<ushort>? TryDeviceInfo() =>
            watch.VendorSupported ? [Mtp.GarminObjectIds,Mtp.GetObject] : [];
        public IReadOnlyList<uint>? TryGarminObjectIds(uint storage, uint parent)
        {
            if (!watch.VendorSupported) throw new InvalidOperationException();
            if (watch.VendorFails && parent == Ext) return null;
            return [.. watch.Objects.Values.Where(o => o.Storage == storage && o.Parent == parent &&
                !watch.OrdinaryOnly.Contains(o.Handle)).Select(o => o.Handle),
                .. watch.ExtraHidden && parent == Ext ? new uint[] { 99 } : []];
        }
        public MtpObject? ObjectInfo(uint handle) => watch.Objects.GetValueOrDefault(handle);
        public bool? ReadOnly(uint handle) => watch.ProtectionFailure != null ? throw watch.ProtectionFailure : watch.ProtectionUnknown ? null : watch.Hidden.Contains(handle) && !watch.Writable.Contains(handle);
        public long? FreeBytes(uint storage) => storage == Storage ? watch.Free : null;

        public void Read(MtpObject file, Stream destination, long cap)
        {
            ReadPolicy.RequireAllowed(this,file);
            watch.Reads.Add(file.Handle);
            if (watch.ReadFailure?.Invoke(file.Handle) is { } error) throw error;
            byte[] bytes = watch.Data[file.Handle];
            bytes = watch.Transfer?.Invoke(file.Handle,bytes) ?? bytes;
            if (bytes.Length > cap) throw new InvalidDataException("SECRET");
            for (int i = 0; i < bytes.Length; i += 5)
                destination.Write(bytes,i,Math.Min(5,bytes.Length - i));
        }

        public void Dispose()
        {
            watch.Sessions.Add(writable ? "close write" : "close read");
            (writable ? watch.ClosingWrite : watch.ClosingRead)?.Invoke();
        }
    }

    private sealed class Writer(FakeWatch watch) : Reader(watch,true), IStagingWatch
    {
        public MtpObject? AskWatch(uint handle) => Fake.AskFailure != null ? throw Fake.AskFailure :
            Fake.WatchSays.GetValueOrDefault(handle) ?? Fake.Objects.GetValueOrDefault(handle);

        public uint Create(uint storage, uint parent, string name, ReadOnlyMemory<byte> data)
        {
            Fake.Creates++;
            if (Fake.Objects.Values.Any(o => o.Parent == parent &&
                o.Name.Equals(name,StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException();
            uint handle = Waiting;
            while (Fake.Objects.ContainsKey(handle)) handle++;
            Fake.Put(handle,name,data.ToArray(),parent:parent);
            Fake.Objects[handle] = Fake.Objects[handle] with { Storage = storage };
            Fake.OnCreate?.Invoke();
            return Fake.Returned ?? handle;
        }

        public void Delete(MtpObject file)
        {
            Fake.Deletes++;
            Fake.Deleted = file;
            if (Fake.Objects[file.Handle] != file) throw new InvalidOperationException();
            if (!Fake.KeepDeleted)
            {
                Fake.Objects.Remove(file.Handle);
                Fake.Data.Remove(file.Handle);
            }
            Fake.OnDelete?.Invoke();
        }
    }
}
