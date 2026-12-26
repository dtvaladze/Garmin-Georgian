using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GarminInspect.Core;

namespace GarminInspect.Tests;

public class InspectionTests
{
    const uint Garmin = 0x01000001, Ext = Garmin+1, Xml = Garmin+2;
    static readonly DateTimeOffset Now = new(2026,12,26,12,34,56,TimeSpan.FromHours(4));
    const string Manifest = """
        <Device xmlns="urn:test">
          <Model><Description>Test Model</Description><PartNumber>006-B1234-00</PartNumber><SoftwareVersion>1612</SoftwareVersion></Model>
          <Id>UNITSECRET</Id><FriendlyName>FRIENDSECRET</FriendlyName><SerialNumber>SERIALSECRET</SerialNumber>
          <MassStorageMode>
            <UpdateFile><Path>Garmin/ExtData</Path><PartNumber>006-D1234-01</PartNumber><FileName>D123401.TMP</FileName>
              <Version><Major>2</Major><Minor>5</Minor></Version></UpdateFile>
            <UpdateFile><Path>GARMIN/EXTDATA</Path><FileName>006-D1234-02.bin</FileName></UpdateFile>
            <UpdateFile><Path>Garmin/ExtData</Path><FileName>OTHERSECRET.txt</FileName></UpdateFile>
            <UpdateFile><Path>Garmin/ExtData/Sub</Path><FileName>D999999.bin</FileName></UpdateFile>
          </MassStorageMode>
        </Device>
        """;

    sealed class Fake : IReadOnlyMtpSource
    {
        public bool Supported = true;
        public uint? Deny;
        public bool DenyDeviceInfo;
        public uint? BrokenTransfer;
        public long? Free = 123456789;
        public Exception? FailFree;
        public uint? LostAtProtection;
        public int? ReadsBeforeFree;
        public long? FreeBytes(uint storage)
        {
            Assert.Equal(7u,storage);
            ReadsBeforeFree = Reads.Count(h => h != Xml);
            return FailFree == null ? Free : throw FailFree;
        }
        public Exception? FailRead;
        public List<uint> ProtectionCalls = [];
        public uint[] VendorExtras = [];
        public Dictionary<uint, MtpObject> Objects = [];
        public Dictionary<uint, byte[]> Data = [];
        public HashSet<uint> Hidden = [];
        public HashSet<uint> InvisibleToVendor = [];
        public uint? BusyAfterFirstByte;
        public uint? AnswersOnlyAfterListingExt;
        private bool extListed;
        public int ChunkSize = 65536;
        public List<uint> Reads = [], VendorCalls = [], Lookups = [];
        public Fake()
        {
            Add(Garmin,"GARMIN",0,folder:true);
            Add(Ext,"ExtData",Garmin,folder:true);
            Add(Xml,"GarminDevice.xml",Garmin,Encoding.UTF8.GetBytes(Manifest));
        }
        public void Add(uint handle, string name, uint parent = Ext, byte[]? data = null,
            bool folder = false, uint storage = 7, bool hidden = false, long? size = null)
        {
            Objects[handle] = new(handle,storage,parent,name,folder,size ?? data?.Length ?? 10);
            if (hidden) Hidden.Add(handle);
            if (data != null) Data[handle] = data;
        }
        public IReadOnlyList<uint> StorageIds() => [7];
        public void Dispose() { }
        public IReadOnlyList<uint> Children(uint storage, uint parent)
        {
            extListed |= parent == Ext;
            return Objects.Keys.Where(h => Objects[h].Parent == parent && !Hidden.Contains(h)).ToList();
        }
        public MtpObject? ObjectInfo(uint handle)
        {
            Lookups.Add(handle);
            if (handle == AnswersOnlyAfterListingExt && !extListed) return null;
            return Objects.GetValueOrDefault(handle);
        }
        public string? LookupNote(uint handle) => handle >= 900 && handle < 1000 ? "windows no name; watch 0x2009" : null;
        public bool? ReadOnly(uint handle)
        {
            ProtectionCalls.Add(handle);
            if (handle == LostAtProtection) throw new System.Runtime.InteropServices.COMException("SECRET",unchecked((int)0x8007048F));
            return Hidden.Contains(handle) ? true : null;
        }
        public void Read(MtpObject file, Stream destination, long cap)
        {
            ReadPolicy.RequireAllowed(this, file);
            uint handle = file.Handle;
            Reads.Add(handle);
            if (FailRead != null && handle != Xml) throw FailRead;
            if (!Data.TryGetValue(handle,out var bytes))
                throw new IOException(@"\\?\usb#SERIALSECRET FRIENDSECRET OTHERSECRET.fit");
            if (bytes.LongLength > cap) throw new InvalidDataException();
            if (handle == BusyAfterFirstByte)
            {
                destination.WriteByte(bytes[0]);
                throw new IOException("FRIENDSECRET",unchecked((int)0x80070020));
            }
            for (int i = 0; i < bytes.Length; i += ChunkSize)
                destination.Write(bytes,i,Math.Min(ChunkSize,bytes.Length - i));
        }
        public IReadOnlyList<ushort>? TryDeviceInfo() =>
            DenyDeviceInfo ? throw new UnauthorizedAccessException("SECRET") : Supported ? [0x9002] : [0x1001];
        public IReadOnlyList<uint>? TryGarminObjectIds(uint storage, uint parent)
        {
            Assert.True(Supported);
            VendorCalls.Add(parent);
            if (parent == BrokenTransfer) throw new DeviceDataException("Unfinished transfer.");
            if (parent == Deny) throw new UnauthorizedAccessException("SECRET");
            return Objects.Keys.Where(h => Objects[h].Parent == parent && !InvisibleToVendor.Contains(h))
                .Concat(parent == Ext ? VendorExtras : []).ToList();
        }
    }

    static InspectionReport Inspect(Fake source, int maxProbe = 8192, bool hash = true) =>
        Inspector.Inspect(source,Now,new InspectOptions(MaxProbe:maxProbe,Hash:hash));

    [Fact]
    public void KeepDeclaredPartButMatchResourcesByName()
    {
        var f = new Fake();
        f.Data[Xml] = Encoding.UTF8.GetBytes(Manifest.Replace("006-D1234-01","006-D9999-01"));
        f.Add(10,"006-D1234-01.fnt",data:FontTests.Bitmap());
        var report = Inspect(f);
        Assert.Equal("006-D9999-01",report.Model!.UpdateFiles[0].PartNumber);
        Assert.Equal("D123401.TMP",report.Fonts[0].DeclaredFileName);
        Assert.Equal("006-D1234-01",report.Fonts[0].PartNumber);
        Assert.Equal("read",report.Fonts[0].Status);
        Assert.Equal(2,report.Fonts.Count);
    }

    [Fact]
    public void ManifestFieldsCannotSmuggleNestedIdentifiersOrUnrelatedNames()
    {
        var xml = Manifest.Replace("Test Model","<Id>SECRET</Id>")
            .Replace("006-D1234-01","SECRET.fit").Replace("006-B1234-00","OTHERSECRET");
        var model = DeviceXml.Parse(Encoding.UTF8.GetBytes(xml));
        Assert.Null(model.Description);
        Assert.Null(model.PartNumber);
        Assert.Equal("006-D1234-01",model.UpdateFiles[0].PartNumber);
        Assert.DoesNotContain("SECRET",JsonSerializer.Serialize(model));
    }

    [Fact]
    public void ModelDescriptionPolicyIsAppliedToBothReports()
    {
        var f = new Fake();
        f.Data[Xml] = Encoding.UTF8.GetBytes(Manifest.Replace("Test Model","Instinct 3 7AB012345"));
        var report = Inspect(f);
        Assert.DoesNotContain("7AB012345",report.Json());
        Assert.DoesNotContain("7AB012345",report.Markdown());
    }

    [Theory]
    [InlineData("Instinct 3 - 50mm, AMOLED")]
    [InlineData("fēnix 8")]
    [InlineData("vívoactive 4")]
    [InlineData("Edge 1050")]
    [InlineData("Forerunner® 2.0 (A/B)™ + 1'2\"")]
    public void KeepModelDescription(string description)
    {
        var model = DeviceXml.Parse(Encoding.UTF8.GetBytes(Manifest.Replace("Test Model",description)));
        Assert.Equal(description,model.Description);
    }

    [Theory]
    [InlineData("Instinct 3 1234567890")]
    [InlineData("Instinct 3 7AB012345")]
    [InlineData("Edge 12345 Plus")]
    [InlineData("Edge 1234\u0665")]
    [InlineData("Edge ?")]
    [InlineData("Edge_2")]
    [InlineData("Edge [1]")]
    [InlineData("Edge\t2")]
    [InlineData("\nEdge 2")]
    public void OmitUnsafeModelDescription(string description)
    {
        var model = DeviceXml.Parse(Encoding.UTF8.GetBytes(Manifest.Replace("Test Model",description)));
        Assert.Null(model.Description);
    }

    [Fact]
    public void XmlProjection()
    {
        var model = DeviceXml.Parse(Encoding.UTF8.GetBytes(Manifest));
        Assert.Equal("16.12",model.SoftwareVersion);
        Assert.Equal("Test Model",model.Description);
        Assert.Equal("006-B1234-00", model.PartNumber);
        Assert.Equal(2,model.UpdateFiles.Count);
        Assert.Equal(new UpdateFile("006-D1234-01","D123401.TMP","2.05"),model.UpdateFiles[0]);
        Assert.DoesNotContain("SECRET",JsonSerializer.Serialize(model));
    }

    [Theory]
    [InlineData("<!DOCTYPE Device [<!ENTITY x SYSTEM 'file:///SECRET'>]><Device><Model/></Device>")]
    [InlineData("<!DOCTYPE Device><Device><Model/></Device>")]
    [InlineData("<Device><SECRET>")]
    [InlineData("<Device/>")]
    public void RejectMalformedXml(string text)
    {
        var error = Assert.Throws<DeviceDataException>(() => DeviceXml.Parse(Encoding.UTF8.GetBytes(text)));
        Assert.DoesNotContain("SECRET",error.ToString());
    }

    [Fact]
    public void XmlCap() => Assert.Throws<DeviceDataException>(() =>
        DeviceXml.Parse(Encoding.UTF8.GetBytes(Manifest + new string(' ',4194304))));

    [Fact]
    public void ListedAndHiddenFontsMatchDeclarationsAndRedact()
    {
        var f = new Fake();
        f.Add(10,"006-D1234-01.fnt",data:FontTests.Bitmap(),hidden:true);
        f.Add(11,"D123403.tmp",data:[]);
        f.Add(12,"D123404.fnt");
        f.Add(13,"D123405.bin",data:FontTests.Binary(),size:77);
        f.Add(14,"OTHERSECRET.fit");
        f.Add(15,"GarminDevice.xml");
        f.Add(16,"D777777.fnt",Garmin);
        f.Add(17,"D777778.tmp",folder:true);
        f.Add(18,"D777779.tmp",storage:8);
        f.Add(19,@"..\..\x.fnt");
        f.Add(20,"D777770.tmp",17);
        f.Add(21,@"C:\D777771.bin");
        f.Add(22,"CON.fnt");
        f.Add(23,"D777772.fnt\n");
        var report = Inspect(f);
        Assert.Equal("listed",report.ExtData.FoundBy);
        Assert.Equal(0,report.ExtData.Probed);
        Assert.Equal(5,report.Fonts.Count);
        var read = report.Fonts[0];
        Assert.Equal("read",read.Status);
        Assert.Equal("D123401.TMP",read.DeclaredFileName);
        Assert.Equal("2.05",read.DeclaredVersion);
        Assert.Equal("006-D1234-01.fnt",read.FoundFileName);
        Assert.True(read.Hidden);
        Assert.True(read.ReadOnly);
        Assert.False(read.Waiting);
        Assert.Equal("mono1",read.Metadata?.PixelFormat);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(f.Data[10])),read.Sha256);
        Assert.Equal("declared_not_visible",report.Fonts[1].Status);
        Assert.Null(report.Fonts[1].ReportedBytes);
        Assert.Equal("empty",report.Fonts[2].Status);
        Assert.True(report.Fonts[2].Waiting);
        Assert.False(report.Fonts[2].Hidden);
        Assert.Null(report.Fonts[2].DeclaredFileName);
        Assert.Equal("visible_unreadable",report.Fonts[3].Status);
        Assert.NotNull(report.Fonts[3].Reason);
        Assert.Equal("size_mismatch",report.Fonts[4].Status);
        Assert.Equal(77,report.Fonts[4].ReportedBytes);
        Assert.Equal(6,report.ExitCode);
        Assert.Equal(1,report.Totals["visible_unreadable"]);
        Assert.Equal(0,report.Totals["not_hashed"]);
        Assert.All(f.Reads, h => Assert.Contains(h, new uint[] {Xml,10,11,12,13}));
        Assert.Equal(1,f.Reads.Count(h => h == 10));
        var json = report.Json();
        Assert.Equal(json,Inspect(f).Json());
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(1,doc.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("GENERIC_READ", doc.RootElement.GetProperty("accessMode").GetString());
        foreach (var text in new[] {json,report.Markdown(),report.Summary()})
            foreach (var token in new[] {"SECRET","usb#","<Device","D77777","D999999","CON.fnt","x.fnt"})
                Assert.DoesNotContain(token,text);
    }

    [Fact]
    public void HiddenTrueTypeResourcesAreAllowedWithoutPartNumbers()
    {
        var f = new Fake();
        uint handle = 10;
        foreach (string family in new[] { "Oswald","Roboto" })
        foreach (string weight in new[] { "Regular","Medium","SemiBold","Bold" })
        {
            string name = $"{family}-{weight}.ttf";
            if (handle == 10) name = name.ToUpperInvariant();
            f.Add(handle++,name,data:FontTests.Binary(trailer:false),hidden:true);
        }
        var report = Inspect(f);
        var found = report.Fonts.Where(x => x.FoundFileName != null).ToArray();
        Assert.Equal(8,found.Length);
        Assert.All(found,font =>
        {
            string name = font.FoundFileName!;
            Assert.Equal("read",font.Status);
            Assert.True(font.Hidden);
            Assert.Null(font.PartNumber);
            Assert.Null(font.DeclaredFileName);
            Assert.Null(FontNames.Part(name));
            Assert.Equal(name,Path.GetFileName(FontNames.ExportPath("fonts",name)));
            Assert.Contains(name,report.Markdown());
            Assert.Contains(name,report.Json());
        });
        Assert.Equal(9,f.Reads.Count);
    }

    [Fact]
    public void TrueTypeExportPreservesOriginalBytesAndHash()
    {
        var f = new Fake();
        const string name = "rObOtO-MeDiUm.TtF";
        f.Add(12,name,data:FontTests.Binary(trailer:false,xor:false),hidden:true);
        f.Add(13,"SECRET.ttf",data:[1,2,3]);
        var dir = Directory.CreateDirectory(Path.Combine(SafetyTests.Root().FullName,"tests","inspection-"+Guid.NewGuid().ToString("N")));
        try
        {
            var report = Inspector.Run(f,Now,new InspectOptions(ExportFonts:true),dir.FullName);
            string folder = Path.Combine(dir.FullName,"fonts");
            Assert.Equal(f.Data[12],File.ReadAllBytes(Path.Combine(folder,name)));
            Assert.Equal($"{Convert.ToHexStringLower(SHA256.HashData(f.Data[12]))}  {name}",
                Assert.Single(File.ReadAllLines(Path.Combine(folder,"SHA256SUMS"))));
            Assert.False(File.Exists(Path.Combine(folder,"SECRET.ttf")));
            Assert.Contains("trailer absent",report.Markdown());
            Assert.DoesNotContain("Malformed font",report.Markdown());
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData(false,false,1)]
    [InlineData(true,false,3)]
    [InlineData(true,true,5)]
    public void TrueTypeSignatureSelectsCmapMask(bool xor, bool trailer, int chunk)
    {
        var f = new Fake { ChunkSize = chunk };
        f.Add(10,"Oswald-Regular.ttf",data:FontTests.Binary(trailer:trailer,padding:19,xor:xor),hidden:true);
        var report = Inspect(f);
        var file = report.Fonts.Single(x => x.FoundFileName != null);
        Assert.Null(file.PartNumber);
        var m = Assert.IsType<FontMetadata>(file.Metadata);
        Assert.Null(m.Malformed);
        Assert.Equal(xor,m.Xor76);
        Assert.Equal(trailer ? "present" : "absent",m.Trailer);
        Assert.Equal(new Coverage(3,33,3,3,3,0),m.Coverage);
        Assert.Equal("validated",m.CoverageBasis);
        using var doc = JsonDocument.Parse(report.Json());
        var metadata = doc.RootElement.GetProperty("fonts").EnumerateArray()
            .Single(font => font.GetProperty("foundFileName").ValueKind == JsonValueKind.String)
            .GetProperty("metadata");
        Assert.Equal(xor,metadata.GetProperty("xor76").GetBoolean());
    }

    [Fact]
    public void TrueTypeRejectsInvalidSignatureAndTruncatedCmap()
    {
        var f = new Fake();
        f.Add(10,"Oswald-Bold.ttf",data:FontTests.Binary("junk",trailer:false,xor:false));
        f.Add(11,"Roboto-Regular.ttf",data:FontTests.Binary(trailer:false,xor:false)[..^1]);
        var report = Inspect(f);
        Assert.All(report.Fonts.Where(x => x.FoundFileName != null),file =>
        {
            var m = Assert.IsType<FontMetadata>(file.Metadata);
            Assert.False(m.Xor76);
            Assert.NotNull(m.Malformed);
            Assert.Null(m.CoverageBasis);
            Assert.Null(m.Coverage);
        });
    }

    [Fact]
    public void TrueTypeDeclarationsMatchOnlyTheSameName()
    {
        var f = new Fake();
        f.Data[Xml] = Encoding.UTF8.GetBytes(Manifest.Replace("D123401.TMP","Roboto-Regular.ttf"));
        f.Add(10,"ROBOTO-REGULAR.TTF",data:FontTests.Binary(trailer:false));
        f.Add(11,"Oswald-Bold.ttf",data:FontTests.Binary(trailer:false));
        var report = Inspect(f);
        Assert.Null(report.Model!.UpdateFiles[0].PartNumber);
        Assert.Equal("Roboto-Regular.ttf",report.Fonts.Single(x => x.FoundFileName == "ROBOTO-REGULAR.TTF").DeclaredFileName);
        Assert.Null(report.Fonts.Single(x => x.FoundFileName == "Oswald-Bold.ttf").DeclaredFileName);
    }

    [Fact]
    public void TrueTypeReadPolicyChecksCurrentNameAndAncestry()
    {
        var f = new Fake();
        f.Add(10,"Roboto-SemiBold.ttf");
        var expected = f.Objects[10];
        ReadPolicy.RequireAllowed(f,expected);
        f.Add(10,"Roboto-Light.ttf");
        Assert.Throws<DeviceDataException>(() => ReadPolicy.RequireAllowed(f,expected));
        Assert.Throws<DeviceDataException>(() => ReadPolicy.RequireAllowed(f,f.Objects[10]));
        f.Add(10,"Roboto-SemiBold.ttf",Garmin);
        Assert.Throws<DeviceDataException>(() => ReadPolicy.RequireAllowed(f,f.Objects[10]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyCountUnrecognizedDirectFilesOnce(bool vendor)
    {
        var f = new Fake { Supported = vendor };
        f.Objects.Remove(Ext);
        uint parent = Garmin + 7;
        f.Add(parent,"ExtData",Garmin,folder:true,hidden:true);
        f.Add(Ext,"SECRET1.ttf",parent,hidden:true);
        f.Add(Garmin+3,"SECRET2.fit",parent);
        f.Add(Garmin+4,"SECRET3",parent,folder:true);
        f.Add(Garmin+5,"SECRET4.ttf",Garmin+4,hidden:true);
        f.Add(Garmin+6,"SECRET5.txt",parent,storage:8);
        f.Add(Garmin+8,"Oswald-Bold.ttf",parent,FontTests.Binary(trailer:false),hidden:true);
        f.Add(Garmin+9,"SECRET6.ttf",parent,hidden:true);
        f.Add(Garmin+10,"Roboto-Light.ttf",parent);
        var report = Inspect(f);
        using var doc = JsonDocument.Parse(report.Json());
        Assert.Equal(4,doc.RootElement.GetProperty("extData").GetProperty("unrecognizedFiles").GetInt32());
        Assert.Contains("4 unrecognized files in ExtData",report.Markdown());
        foreach (var text in new[] {report.Json(),report.Markdown(),report.Summary()})
        {
            Assert.DoesNotContain("SECRET",text);
            Assert.DoesNotContain("Roboto-Light",text);
        }
        Assert.Equal(new[] { Xml,Garmin+8 },f.Reads);
    }

    [Fact]
    public void ReportsLabelCoverageNextToCounts()
    {
        var f = new Fake();
        f.Add(10,"D123401.fnt",data:FontTests.Bitmap()[..124]);
        f.Add(11,"D123402.bin",data:FontTests.Binary());
        var report = Inspect(f);
        var lines = report.Markdown().Split('\n').Where(line => line.Contains("Mkhedruli")).ToArray();
        Assert.Collection(lines,
            line => Assert.Contains("declared_ranges_only",line),
            line => Assert.Contains("validated",line));
        using var doc = JsonDocument.Parse(report.Json());
        var fonts = doc.RootElement.GetProperty("fonts");
        Assert.Equal("declared_ranges_only",fonts[0].GetProperty("metadata").GetProperty("coverageBasis").GetString());
        Assert.Equal("validated",fonts[1].GetProperty("metadata").GetProperty("coverageBasis").GetString());
    }

    [Fact]
    public void VendorFindsHiddenDirectory()
    {
        var f = new Fake();
        f.Hidden.Add(Ext);
        f.Add(9,"D123401.fnt",data:FontTests.Bitmap(),hidden:true);
        var report = Inspect(f);
        Assert.Equal("vendor",report.ExtData.FoundBy);
        Assert.Equal(new[] {Garmin,Ext},f.VendorCalls);
        Assert.Equal(0,report.ExtData.Probed);
        Assert.Equal("read",report.Fonts[0].Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ProbeOnceOnDenial(int where)
    {
        var f = new Fake { DenyDeviceInfo = where == 0, Deny = where == 1 ? Garmin : Ext };
        f.Hidden.Add(Ext);
        f.Add(Garmin+8,"D123401.fnt",data:FontTests.Bitmap(),hidden:true);
        var report = Inspect(f);
        Assert.Equal(where == 2 ? "vendor" : "probe",report.ExtData.FoundBy);
        Assert.Equal("denied_with_read_only_handle",report.ExtData.VendorListing);
        Assert.Equal(1024+9,report.ExtData.Probed);
        Assert.False(report.ExtData.CapHit);
        Assert.True(report.Fonts[0].Hidden);
        Assert.Equal("read",report.Fonts[0].Status);
    }

    [Theory]
    [InlineData(8,true)]     // numbered only once the folder is listed
    [InlineData(3000,false)] // beyond the first run of unused handles
    [InlineData(8191,false)] // the last handle within the limit
    public void SecondProbeFindsFontsTheFirstMissed(int offset, bool lazy)
    {
        var f = new Fake { DenyDeviceInfo = true };
        f.Hidden.Add(Ext);
        uint handle = Garmin + (uint)offset;
        f.Add(handle,"D123401.fnt",data:FontTests.Bitmap(),hidden:true);
        if (lazy) f.AnswersOnlyAfterListingExt = handle;
        var report = Inspect(f);
        Assert.Equal("read",report.Fonts[0].Status);
        Assert.True(report.Fonts[0].Hidden);
        Assert.Equal(offset + 1,report.ExtData.LastAnswered);
        Assert.Equal(offset == 8191,report.ExtData.CapHit);
        Assert.DoesNotContain(f.Lookups,h => h > (Garmin & 0xFF000000) + 8192);
    }

    [Theory]
    [InlineData(Garmin)]
    [InlineData(Ext)]
    public void BrokenTransferStopsInsteadOfFallingBack(uint parent)
    {
        var f = new Fake { BrokenTransfer = parent };
        f.Add(9,"D123401.fnt",data:FontTests.Bitmap());
        Assert.Throws<DeviceDataException>(() => Inspect(f));
        Assert.Equal(parent,f.VendorCalls[^1]);
        Assert.Empty(f.Reads);
    }

    public static TheoryData<Exception> LostConnections => new()
    {
        new DeviceDataException("Unfinished transfer.") { WindowsError = unchecked((int)0x8007001F) },
        new IOException("SECRET",unchecked((int)0x802A0006)),
        new IOException("SECRET",unchecked((int)0x8007048F))
    };

    [Theory]
    [MemberData(nameof(LostConnections))]
    public void LostConnectionStopsReadingButKeepsTheReport(Exception failure)
    {
        var f = new Fake { FailRead = failure };
        f.Add(10,"D123401.fnt",data:FontTests.Bitmap(),hidden:true);
        f.Add(11,"D123402.bin",data:FontTests.Binary(),hidden:true);
        var report = Inspect(f);
        Assert.Equal(new uint[] {Xml,10},f.Reads);
        Assert.Equal(new uint[] {10},f.ProtectionCalls);
        Assert.Equal(2,report.Totals["visible_unreadable"]);
        Assert.Equal("Not read. The connection failed earlier.",report.Fonts[1].Reason);
        Assert.Equal(6,report.ExitCode);
        Assert.DoesNotContain("SECRET",report.Json());
    }

    [Fact]
    public void OrdinaryReadFailureContinuesAndShowsItsCode()
    {
        var f = new Fake { FailRead = new IOException("SECRET",unchecked((int)0x80004005)) };
        f.Add(10,"D123401.fnt",data:FontTests.Bitmap());
        f.Add(11,"D123402.bin",data:FontTests.Binary());
        var report = Inspect(f);
        Assert.Equal(new uint[] {Xml,10,11},f.Reads);
        Assert.All(report.Fonts,font => Assert.Equal("Resource read failed (0x80004005).",font.Reason));
    }

    [Fact]
    public void ReportsFreeSpaceOfTheGarminStorage()
    {
        var f = new Fake();
        f.Add(10,"D123401.fnt",data:FontTests.Bitmap());
        var report = Inspect(f);
        Assert.Equal(123456789,report.FreeBytes);
        Assert.Contains("Free space 123456789 bytes",report.Markdown());
        Assert.Contains("\"freeBytes\": 123456789",report.Json());
        f.Free = null;
        Assert.Contains("Free space unknown",Inspect(f).Markdown());
    }

    [Fact]
    public void DeniedFreeSpaceDoesNotStopTheExport()
    {
        var f = new Fake { FailFree = new UnauthorizedAccessException("SECRET") };
        f.Add(10,"D123401.fnt",data:FontTests.Bitmap());
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var report = Inspector.Run(f,Now,new InspectOptions(ExportFonts:true),dir.FullName);
            Assert.Null(report.FreeBytes);
            Assert.DoesNotContain("SECRET",report.Json() + report.Markdown());
            Assert.Contains("D123401.fnt",File.ReadAllText(Path.Combine(dir.FullName,"fonts","SHA256SUMS")));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void LostConnectionBetweenFontsKeepsTheFinishedExport()
    {
        var f = new Fake { LostAtProtection = 11 };
        f.Add(10,"D123401.fnt",data:FontTests.Bitmap());
        f.Add(11,"D123402.fnt",data:FontTests.Bitmap());
        f.Add(12,"D123403.fnt",data:FontTests.Bitmap());
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var report = Inspector.Run(f,Now,new InspectOptions(ExportFonts:true),dir.FullName);
            string sums = File.ReadAllText(Path.Combine(dir.FullName,"fonts","SHA256SUMS"));
            Assert.Contains("D123401.fnt",sums);
            Assert.DoesNotContain("D123402.fnt",sums);
            Assert.True(File.Exists(Path.Combine(dir.FullName,"report.json")));
            Assert.Equal(6,report.ExitCode);
            Assert.Equal([Xml,10u],f.Reads);
            Assert.Equal([10u,11u],f.ProtectionCalls);
        }
        finally { dir.Delete(true); }
    }

    // A break here must not cost a finished export, so the question comes before the first font.
    [Theory]
    [InlineData(0x8007048F)]
    [InlineData(0x80010007)]
    [InlineData(0x80010108)]
    [InlineData(0x800706BA)]
    public void LostConnectionAtFreeSpaceStopsBeforeAnyFontIsRead(uint code)
    {
        var f = new Fake { FailFree = new System.Runtime.InteropServices.COMException("SECRET",unchecked((int)code)) };
        f.Add(10,"D123401.fnt",data:FontTests.Bitmap());
        var error = Assert.ThrowsAny<Exception>(() => Inspect(f));
        Assert.Equal(Failure.Disconnected,Mtp.Classify(error));
        Assert.Equal(0,f.ReadsBeforeFree);
        Assert.DoesNotContain(10u,f.Reads);
    }

    [Fact]
    public void VendorListingCountsEverythingItDrops()
    {
        var f = new Fake { VendorExtras = [900,901,20] };
        f.Add(10,"D123401.fnt",data:FontTests.Bitmap(),hidden:true);
        f.Add(11,"FRIENDSECRET.dat",hidden:true);
        f.Add(12,"FRIENDSECRET",folder:true,hidden:true);
        f.Add(20,"D123402.bin",Garmin,data:FontTests.Binary());
        var report = Inspect(f);
        Assert.Equal(6,report.ExtData.VendorFiles);
        Assert.Equal(1,report.ExtData.Folders);
        Assert.Equal(2,report.ExtData.WithoutDetails);
        Assert.Equal(1,report.ExtData.InOtherFolders);
        Assert.Equal(new Dictionary<string,int> { ["windows no name; watch 0x2009"] = 2 },report.ExtData.LookupNotes);
        Assert.Contains("2 × windows no name; watch 0x2009",report.Markdown());
        Assert.Equal(1,report.ExtData.UnrecognizedFiles);
        Assert.Equal(1,report.Totals["read"]);
        Assert.Equal(0,report.ExtData.Probed);
        Assert.Contains("6 listed by the watch, 2 without details, 1 in other folders, 1 folders, 1 unrecognized",report.Markdown());
        Assert.DoesNotContain("SECRET",report.Markdown() + report.Json());
    }

    [Fact]
    public void ProbesWhenTheVendorListingHasNoFonts()
    {
        var f = new Fake();
        f.Add(Garmin+8,"D123401.fnt",data:FontTests.Bitmap(),hidden:true);
        f.InvisibleToVendor.Add(Garmin+8);
        var report = Inspect(f);
        Assert.Equal("used",report.ExtData.VendorListing);
        Assert.Equal(0,report.ExtData.VendorFiles);
        Assert.Equal(8192,report.ExtData.Probed);
        Assert.Equal("read",report.Fonts[0].Status);
    }

    [Fact]
    public void FullProbeWithoutFontsIsReportedHonestly()
    {
        var f = new Fake { DenyDeviceInfo = true };
        f.Hidden.Add(Ext);
        var report = Inspect(f);
        Assert.Equal(6,report.ExitCode);
        Assert.False(report.ExtData.CapHit);
        Assert.Equal(3 + 1024 + 8192,report.ExtData.Probed);
        Assert.Contains("last answer at 3",report.Summary());
        Assert.Equal(new uint[] {Xml},f.Reads);
    }

    [Fact]
    public void ProbeCapAndValidation()
    {
        var f = new Fake { Supported = false };
        f.Hidden.Add(Ext);
        f.Add(Garmin+3,"ExtData",Garmin,storage:8,folder:true);
        f.Add(Garmin+4,"ExtData",Garmin);
        f.Add(Garmin+5,"ExtData",123,folder:true);
        f.Add(Garmin+6,"D123401.fnt",data:FontTests.Bitmap(),hidden:true);
        f.Add(Garmin+7,"D123402.bin",hidden:true);
        var report = Inspect(f,7);
        Assert.Empty(f.VendorCalls);
        Assert.Equal("probe",report.ExtData.FoundBy);
        Assert.Equal(7,report.ExtData.Probed);
        Assert.True(report.ExtData.CapHit);
        Assert.DoesNotContain(Garmin+7, f.Lookups);
        Assert.Equal("read",report.Fonts[0].Status);
        Assert.Equal("declared_not_visible",report.Fonts[1].Status);
    }

    [Theory]
    [InlineData(false,true)]
    [InlineData(true,true)]
    [InlineData(true,false)]
    public void AmbiguousFoldersFailBeforeReading(bool hidden,bool supported)
    {
        var f = new Fake { Supported = supported };
        if (hidden) f.Hidden.Add(Ext);
        f.Add(Garmin+10,"ExtData",Garmin,folder:true,hidden:hidden);
        Assert.Throws<DeviceDataException>(() => Inspect(f));
        Assert.Empty(f.Reads);
    }

    [Fact]
    public void RevalidateAncestryAndIdentityAtStreamOpen()
    {
        var f = new Fake();
        f.Add(10,"D123401.fnt");
        var expected = f.Objects[10];
        ReadPolicy.RequireAllowed(f,expected);
        f.Add(10,"GarminDevice.xml",Garmin);
        Assert.Throws<DeviceDataException>(() => ReadPolicy.RequireAllowed(f,expected));
        f.Objects[10] = expected;
        f.Add(Ext,"ExtData",Garmin,storage:8,folder:true);
        Assert.Throws<DeviceDataException>(() => ReadPolicy.RequireAllowed(f,expected));
        f.Add(Ext,"ExtData",Garmin,folder:true);
        f.Add(Garmin,"OTHERSECRET",0,folder:true);
        Assert.Throws<DeviceDataException>(() => ReadPolicy.RequireAllowed(f,expected));
        Assert.Throws<DeviceDataException>(() => ReadPolicy.RequireAllowed(f,f.Objects[Xml]));
    }

    [Fact]
    public void ListedAndVendorOnlyConflict()
    {
        var f = new Fake();
        f.Add(42,"ExtData",Garmin,folder:true,hidden:true);
        Assert.Throws<DeviceDataException>(() => Inspect(f));
        Assert.Empty(f.Reads);
    }

    [Fact]
    public void HiddenChildrenMayPrecedeTheFolder()
    {
        var f = new Fake { Supported = false };
        f.Objects.Remove(Ext);
        f.Add(Garmin+6,"ExtData",Garmin,folder:true,hidden:true);
        f.Add(Ext,"D123401.fnt",Garmin+6,FontTests.Bitmap(),hidden:true);
        f.Add(Garmin+3,"D123402.bin",Garmin+5,hidden:true);
        var report = Inspect(f);
        Assert.Equal("read",report.Fonts[0].Status);
        Assert.True(report.Fonts[0].Hidden);
        Assert.Equal("declared_not_visible",report.Fonts[1].Status);
        Assert.Equal(new uint[] {Xml,Ext},f.Reads);
    }

    [Fact]
    public void NoExtDataStillReportsDeclarationsAndCap()
    {
        var f = new Fake { Supported = false };
        f.Objects.Remove(Ext);
        var report = Inspect(f,6);
        Assert.Equal("not_found",report.ExtData.FoundBy);
        Assert.True(report.ExtData.CapHit);
        Assert.Equal(2,report.Totals["declared_not_visible"]);
        Assert.Equal(new uint[] {Xml},f.Reads);
    }

    [Fact]
    public void MissingManifestIsPartialEvenWhenEveryFoundFontIsRead()
    {
        var f = new Fake();
        f.Objects.Remove(Xml);
        f.Add(0x01000100,"006-D1234-01.fnt",data:FontTests.Bitmap());
        var report = Inspect(f);
        Assert.Null(report.Model);
        Assert.Equal(1,report.Totals["read"]);
        Assert.Equal(6,report.ExitCode);
    }

    [Fact]
    public void MissingDeclaredFontAloneIsPartial()
    {
        var f = new Fake();
        f.Add(10,"D123401.fnt",data:FontTests.Bitmap());
        var report = Inspect(f);
        Assert.Equal(6,report.ExitCode);
        Assert.Equal(1,report.Totals["declared_not_visible"]);
        Assert.Contains("Read 1 of 2 declared fonts",report.Summary());
    }

    [Fact]
    public void MissingExtDataIsPartialEvenWithoutDeclarations()
    {
        var f = new Fake();
        f.Objects.Remove(Ext);
        f.Data[Xml] = "<Device><Model/></Device>"u8.ToArray();
        var report = Inspect(f,maxProbe:0);
        Assert.Empty(report.Fonts);
        Assert.Equal(6,report.ExitCode);
        Assert.Contains("Read 0 of 0 declared fonts",report.Summary());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EmptyFontAloneIsPartial(bool declared)
    {
        var f = new Fake();
        f.Add(10,"D123401.fnt",data:FontTests.Bitmap());
        f.Add(11,"D123402.bin",data:declared ? [] : FontTests.Binary());
        if (!declared) f.Add(12,"Oswald-Regular.ttf",data:[]);
        var report = Inspect(f);
        Assert.Equal(1,report.Totals["empty"]);
        Assert.Equal(6,report.ExitCode);
        Assert.Contains(declared ? "Read 1 of 2 declared fonts" : "Read 2 of 2 declared fonts",report.Summary());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeclaredReadCountExcludesOtherFilesAndDuplicateMatches(bool hash)
    {
        var f = new Fake();
        f.Add(10,"D123401.tmp",data:FontTests.Bitmap());
        f.Add(11,"006-D1234-01.fnt",data:FontTests.Bitmap());
        f.Add(12,"Roboto-Medium.ttf",data:FontTests.Binary(trailer:false,xor:false));
        f.Add(13,"D123402.bin",data:FontTests.Binary(),size:77);
        var report = Inspect(f,hash:hash);
        Assert.Contains("Read 1 of 2 declared fonts",report.Summary());
        Assert.Equal(6,report.ExitCode);

        f.Add(13,"D123402.bin",data:FontTests.Binary());
        report = Inspect(f,hash:hash);
        Assert.Contains("Read 2 of 2 declared fonts",report.Summary());
        Assert.Contains("Read 2 of 2 declared fonts",report.Markdown());
        Assert.Equal(0,report.ExitCode);
    }

    [Fact]
    public void InterruptedReadsNeverBecomeBackups()
    {
        var f = new Fake { BusyAfterFirstByte = 13 };
        f.Add(12,"D123401.fnt",data:FontTests.Bitmap());
        f.Add(13,"D123402.bin",data:FontTests.Binary());
        f.Add(14,"D123403.tmp",data:[1],size:77);
        var dir = Directory.CreateDirectory(Path.Combine(SafetyTests.Root().FullName,"tests","inspection-"+Guid.NewGuid().ToString("N")));
        try
        {
            var report = Inspector.Run(f,Now,new InspectOptions(ExportFonts:true,Hash:false),dir.FullName);
            Assert.Equal(6,report.ExitCode);
            Assert.Null(report.Fonts[0].Sha256);
            Assert.Equal(1,report.Fonts[1].BytesRead);
            Assert.Equal("visible_unreadable",report.Fonts[1].Status);
            Assert.Equal("size_mismatch",report.Fonts[2].Status);
            Assert.DoesNotContain("SECRET",report.Json());
            Assert.Contains("Garmin Express",report.Summary());
            var fonts = Path.Combine(dir.FullName,"fonts");
            Assert.False(File.Exists(Path.Combine(fonts,"D123402.bin")));
            Assert.False(File.Exists(Path.Combine(fonts,"D123403.tmp")));
            Assert.Equal($"{Convert.ToHexStringLower(SHA256.HashData(f.Data[12]))}  D123401.fnt",
                Assert.Single(File.ReadAllLines(Path.Combine(fonts,"SHA256SUMS"))));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void NoHash()
    {
        var f = new Fake();
        f.Add(12,"D123401.tmp",data:FontTests.Bitmap());
        var report = Inspect(f,hash:false);
        Assert.Equal("not_hashed",report.Fonts[0].Status);
        Assert.True(report.Fonts[0].Waiting);
        Assert.Null(report.Fonts[0].Sha256);
    }

    [Fact]
    public void ExportHashesOriginalBytesAndRefusesNonemptyDirectory()
    {
        var f = new Fake();
        f.Add(12,"D123401.fnt",data:FontTests.Bitmap());
        f.Add(13,"D123402.bin",data:FontTests.Binary());
        var dir = Directory.CreateDirectory(Path.Combine(SafetyTests.Root().FullName,"tests","inspection-"+Guid.NewGuid().ToString("N")));
        try
        {
            var opts = new InspectOptions(ExportFonts:true);
            var report = Inspector.Run(f,Now,opts,dir.FullName);
            Assert.Equal(0, report.ExitCode);
            Assert.Equal(Encoding.UTF8.GetBytes(report.Json()), File.ReadAllBytes(Path.Combine(dir.FullName,"report.json")));
            Assert.Equal(report.Markdown(),File.ReadAllText(Path.Combine(dir.FullName,"report.md")));
            var fonts = Path.Combine(dir.FullName,"fonts");
            Assert.Equal(f.Data[13], File.ReadAllBytes(Path.Combine(fonts,"D123402.bin")));
            Assert.Contains($"{Convert.ToHexStringLower(SHA256.HashData(f.Data[13]))}  D123402.bin",
                File.ReadAllLines(Path.Combine(fonts,"SHA256SUMS")));
            Assert.Throws<IOException>(() => Inspector.Run(f,Now,opts,dir.FullName));
        }
        finally { dir.Delete(true); }
    }
}
