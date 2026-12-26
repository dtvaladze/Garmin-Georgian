namespace GarminInspect.Core;

public record ExtDataInfo(string FoundBy, string VendorListing, int Probed, int LastAnswered, bool CapHit, int UnrecognizedFiles,
    int VendorFiles, int WithoutDetails, int InOtherFolders, int Folders,
    IReadOnlyDictionary<string,int> LookupNotes);
internal record FoundFont(MtpObject File, bool Hidden);
internal record Layout(MtpObject? Manifest, ExtDataInfo Info, IEnumerable<FoundFont> Fonts);

// Based on georgian-for-garmin (MIT), extdata.rs and ops.rs::scan_hidden.
// Vendor queries are optional. All routes use the same containment checks.
internal sealed class Discovery(IReadOnlyMtpSource source, int limit)
{
    private string vendor = "unsupported";
    private bool enabled;
    private const int Gap = 1024;
    private int probed, lastAnswered;
    private bool capHit;
    private readonly Dictionary<uint,MtpObject> fonts = [];
    // Probes can see files before their parent. Retain only handles for unrecognized files.
    private readonly Dictionary<uint,uint> unrecognizedParents = [];
    private readonly HashSet<uint> listed = [];
    private MtpObject? ext;
    private string foundBy = "not_found";

    private IEnumerable<MtpObject> Objects(IEnumerable<uint> ids)
    {
        foreach (uint handle in ids.Distinct())
            if (handle != 0 && source.ObjectInfo(handle) is { } item && item.Handle == handle)
                yield return item;
    }

    private IEnumerable<MtpObject> Children(uint storage, uint parent) =>
        Objects(source.Children(storage,parent)).Where(o => o.Storage == storage && o.Parent == parent);

    private void FindExt(MtpObject item, MtpObject garmin, string method)
    {
        if (!ReadPolicy.IsExtData(item,garmin)) return;
        if (ext != null && ext.Handle != item.Handle)
            throw new DeviceDataException("Multiple ExtData folders.");
        if (ext == null) (ext,foundBy) = (item,method);
    }

    private void Keep(MtpObject item)
    {
        if (item.IsFolder) return;
        if (FontNames.IsResource(item.Name)) fonts[item.Handle] = item;
        else unrecognizedParents[item.Handle] = item.Parent;
    }

    private IReadOnlyList<T>? Optional<T>(Func<IReadOnlyList<T>?> query)
    {
        try
        {
            var data = query();
            if (data != null) return data;
            vendor = "failed";
        }
        // An unfinished transfer (DeviceDataException) must end the session, not start a fallback.
        catch (Exception ex) when (ex is not DeviceDataException &&
            Mtp.Classify(ex) is not (Failure.Busy or Failure.Disconnected))
        {
            vendor = Mtp.Classify(ex) == Failure.Denied ? "denied_with_read_only_handle" : "failed";
        }
        enabled = false;
        return null;
    }

    private void Probe(MtpObject garmin, int maxMissing)
    {
        int offset = 0, missing = 0;
        uint prefix = garmin.Handle & 0xFF000000;
        while (offset < limit && missing < maxMissing && offset < uint.MaxValue - prefix)
        {
            uint handle = prefix + (uint)++offset;
            probed++;
            var item = source.ObjectInfo(handle);
            if (item == null || item.Handle != handle)
            {
                missing++;
                continue;
            }
            missing = 0;
            lastAnswered = Math.Max(lastAnswered,offset);
            if (item.Storage != garmin.Storage) continue;
            FindExt(item,garmin,"probe");
            // A file handle may precede its directory. Filter by parent after the scan.
            if (ext == null || item.Parent == ext.Handle) Keep(item);
        }
        // Objects may lie beyond the limit only if the last answer came close to it.
        capHit = offset == limit && limit - lastAnswered < Gap;
    }

    public Layout Locate()
    {
        var roots = source.StorageIds().Distinct().SelectMany(s => Children(s,0))
            .Where(ReadPolicy.IsGarmin).Take(2).ToList();
        if (roots.Count != 1) throw new DeviceDataException("Expected one GARMIN folder.");
        var garmin = roots[0];
        MtpObject? xml = null;
        foreach (var child in Children(garmin.Storage,garmin.Handle))
        {
            FindExt(child,garmin,"listed");
            if (!ReadPolicy.IsManifest(child,garmin)) continue;
            if (xml != null) throw new DeviceDataException("Multiple manifests.");
            xml = child;
        }

        var operations = Optional(source.TryDeviceInfo);
        enabled = operations?.Contains(Mtp.GarminObjectIds) == true;
        if (enabled)
        {
            Mtp.Validate(Mtp.GarminObjectIds,operations);
            vendor = "used";
            // Check for ambiguity even if the ordinary listing contained a match.
            var ids = Optional(() => source.TryGarminObjectIds(garmin.Storage,garmin.Handle));
            foreach (var item in Objects(ids ?? [])) FindExt(item,garmin,"vendor");
        }
        Dictionary<string,int> notes = [];
        int vendorFiles = 0, withoutDetails = 0, inOtherFolders = 0, folders = 0;
        bool scanned = ext == null;
        if (scanned) Probe(garmin,Gap);
        if (ext != null)
        {
            foreach (var item in Children(ext.Storage,ext.Handle))
            {
                listed.Add(item.Handle);
                Keep(item);
            }
            if (enabled)
            {
                var ids = Optional(() => source.TryGarminObjectIds(ext.Storage,ext.Handle));
                var hidden = (ids ?? []).Except(listed).Where(h => h != 0).ToArray();
                var items = Objects(hidden).ToArray();
                // Count what is left out, so that a report without fonts explains itself.
                (vendorFiles,withoutDetails) = (hidden.Length,hidden.Length - items.Length);
                foreach (var note in hidden.Select(source.LookupNote).OfType<string>())
                    notes[note] = notes.GetValueOrDefault(note) + 1;
                foreach (var item in items)
                    if (item.Parent != ext.Handle || item.Storage != ext.Storage) inOtherFolders++;
                    else if (item.IsFolder) folders++;
                    else Keep(item);
            }
            if (!enabled && !scanned) Probe(garmin,Gap);
            // Hidden files may get a handle only once their folder is listed, or lie beyond a long gap.
            if (!fonts.Values.Any(o => o.Parent == ext.Handle && o.Storage == ext.Storage))
                Probe(garmin,int.MaxValue);
        }

        int unrecognized = unrecognizedParents.Values.Count(parent => parent == ext?.Handle);
        var info = new ExtDataInfo(foundBy,vendor,probed,lastAnswered,capHit,unrecognized,
            vendorFiles,withoutDetails,inOtherFolders,folders,notes);
        var found = fonts.Values.Where(o => o.Parent == ext?.Handle && o.Storage == ext.Storage)
            .Select(o => new FoundFont(o,!listed.Contains(o.Handle)));
        return new Layout(xml,info,found);
    }
}

public static class ReadPolicy
{
    internal static bool IsGarmin(MtpObject folder) => folder.Parent == 0 && folder.IsFolder &&
        folder.Name.Equals("GARMIN",StringComparison.OrdinalIgnoreCase);

    internal static bool IsExtData(MtpObject item, MtpObject garmin) =>
        item.Storage == garmin.Storage && item.Parent == garmin.Handle && item.IsFolder &&
        item.Name.Equals("ExtData",StringComparison.OrdinalIgnoreCase);

    internal static bool IsManifest(MtpObject item, MtpObject garmin) =>
        item.Storage == garmin.Storage && item.Parent == garmin.Handle && !item.IsFolder &&
        item.Name.Equals("GarminDevice.xml",StringComparison.OrdinalIgnoreCase);

    // Recheck the current ancestry immediately before the COM backend opens a stream.
    public static void RequireAllowed(IReadOnlyMtpSource source, MtpObject expected)
    {
        if (source.ObjectInfo(expected.Handle) is { IsFolder: false, Parent: not 0 } file && file == expected &&
            source.ObjectInfo(file.Parent) is { } parent && parent.Handle == file.Parent && parent.Storage == file.Storage)
        {
            if (IsGarmin(parent) && IsManifest(file,parent)) return;
            if (FontNames.IsResource(file.Name) && parent.Parent != 0 &&
                source.ObjectInfo(parent.Parent) is { } root && IsGarmin(root) && IsExtData(parent,root)) return;
        }
        throw new DeviceDataException("Resource outside allowed locations.");
    }
}
