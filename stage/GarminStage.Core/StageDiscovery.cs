using GarminInspect.Core;

namespace GarminStage.Core;

internal record StageLayout(MtpObject Manifest, MtpObject Ext, ILookup<string?,MtpObject> Imports,
    FoundFont[] Waiting, FoundFont[] AllWaiting, IReadOnlyCollection<uint> Handles);

// Discovery tolerates incomplete listings for inspection. Here every listed handle must
// resolve, and a probe cannot substitute for a failed listing. Keep the directory itself
// even when a recovery restore finds no fonts at all.
internal sealed class StageDiscovery(IReadOnlyMtpSource source, string part, IReadOnlyList<StageTarget> targets)
    : IReadOnlyMtpSource
{
    private readonly Dictionary<uint,(uint Storage,uint Parent)> listed = [];
    private readonly Dictionary<uint,MtpObject> waiting = [];
    private readonly HashSet<uint> visible = [];
    private MtpObject? root, ext;

    public StageLayout Locate()
    {
        var layout = new Discovery(this,new InspectOptions().MaxProbe).Locate();
        if (layout.Manifest == null || root == null || !ReadPolicy.IsManifest(layout.Manifest,root))
            throw new DeviceDataException("Missing device manifest.");
        if (ext == null || layout.Info.FoundBy == "not_found" || layout.Info.VendorListing != "used")
            throw new DeviceDataException("Incomplete ExtData listings.");

        var imports = layout.Fonts.Select(f => f.File).Where(f => f.Name.EndsWith(".fnt",StringComparison.OrdinalIgnoreCase))
            .ToLookup(f => FontNames.Part(f.Name));
        var all = waiting.Values.Where(f => f.Parent == ext.Handle && f.Storage == ext.Storage)
            .Select(f => new FoundFont(f,!visible.Contains(f.Handle))).ToArray();
        return new(layout.Manifest,ext,imports,all.Where(f => FontNames.Part(f.File.Name) == part).ToArray(),all,listed.Keys);
    }

    private IReadOnlyList<uint> Track(uint storage, uint parent, IReadOnlyList<uint> handles)
    {
        foreach (uint h in handles)
        {
            if (h == 0 || listed.TryGetValue(h,out var previous) && previous != (storage,parent))
                throw new DeviceDataException("Inconsistent object listing.");
            listed[h] = (storage,parent);
        }
        return handles;
    }

    public IReadOnlyList<uint> StorageIds() => source.StorageIds();
    public IReadOnlyList<uint> Children(uint storage, uint parent)
    {
        var handles = Track(storage,parent,source.Children(storage,parent));
        if (parent == ext?.Handle) visible.UnionWith(handles);
        return handles;
    }
    public IReadOnlyList<ushort>? TryDeviceInfo() => source.TryDeviceInfo();
    public IReadOnlyList<uint>? TryGarminObjectIds(uint storage, uint parent) =>
        source.TryGarminObjectIds(storage,parent) is { } ids ? Track(storage,parent,ids) : null;

    public MtpObject? ObjectInfo(uint handle)
    {
        var item = source.ObjectInfo(handle);
        if (listed.TryGetValue(handle,out var location) &&
            (item == null || item.Handle != handle || (item.Storage,item.Parent) != location ||
                string.IsNullOrWhiteSpace(item.Name) || item.Name.Contains('\0')))
            throw new DeviceDataException("Incomplete object details.");
        if (item == null || item.Handle != handle) return null;
        if (ReadPolicy.IsGarmin(item)) root = item;
        if (root != null && ReadPolicy.IsExtData(item,root)) ext = item;
        if (item.IsFolder && item.Parent == ext?.Handle && FontNames.Part(item.Name) is string folderPart &&
            (folderPart == part || targets.Any(t => t.Part == folderPart)))
            throw new DeviceDataException("Resource name used by a folder.");
        // Discovery drops names outside the font allowlist. They can still block a write.
        if (!item.IsFolder && item.Name.EndsWith(".tmp",StringComparison.OrdinalIgnoreCase))
            waiting[handle] = item;
        return item;
    }

    public bool? ReadOnly(uint handle) => source.ReadOnly(handle);
    public void Read(MtpObject file, Stream destination, long cap) => source.Read(file,destination,cap);
    public void Dispose() { } // The caller owns the session.
}
