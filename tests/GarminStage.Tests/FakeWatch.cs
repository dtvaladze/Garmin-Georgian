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
    public uint Returned = Waiting;
    public bool VendorSupported = true, VendorFails, ExtraHidden, ExtraVisible;
    public bool KeepDeleted;

    public FakeWatch()
    {
        Objects[Garmin] = new(Garmin,Storage,0,"GARMIN",true,null);
        Objects[Ext] = new(Ext,Storage,Garmin,"ExtData",true,null);
        Hidden.Add(Ext);
        Manifest();
        Put(Imported,Part + ".fnt",Original,hidden:true);
        Put(6,"D999999.tmp",[7],hidden:true);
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
        Assert.Equal(Name,Objects[Waiting].Name);
        Put(Imported,Part + ".fnt",Data[Waiting],hidden:true);
        Objects.Remove(Waiting);
        Data.Remove(Waiting);
    }

    public IReadOnlyMtpSource OpenRead()
    {
        Sessions.Add("read");
        return new Session(this,false);
    }

    public IStagingWatch OpenWrite()
    {
        Sessions.Add("write");
        OpeningWrite?.Invoke();
        return new Session(this,true);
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

    private sealed class Session(FakeWatch watch, bool writable) : IStagingWatch
    {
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
        public MtpObject? AskWatch(uint handle) => watch.AskFailure != null ? throw watch.AskFailure :
            watch.WatchSays.GetValueOrDefault(handle) ?? watch.Objects.GetValueOrDefault(handle);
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

        public uint Create(uint storage, uint parent, string name, ReadOnlyMemory<byte> data)
        {
            watch.Creates++;
            if (!writable || watch.Objects.ContainsKey(Waiting)) throw new InvalidOperationException();
            watch.Put(Waiting,name,data.ToArray(),parent:parent);
            watch.Objects[Waiting] = watch.Objects[Waiting] with { Storage = storage };
            watch.OnCreate?.Invoke();
            return watch.Returned;
        }

        public void Delete(MtpObject file)
        {
            watch.Deletes++;
            watch.Deleted = file;
            if (!writable || watch.Objects[file.Handle] != file) throw new InvalidOperationException();
            if (!watch.KeepDeleted)
            {
                watch.Objects.Remove(file.Handle);
                watch.Data.Remove(file.Handle);
            }
            watch.OnDelete?.Invoke();
        }

        public void Dispose()
        {
            watch.Sessions.Add(writable ? "close write" : "close read");
            (writable ? watch.ClosingWrite : watch.ClosingRead)?.Invoke();
        }
    }
}
