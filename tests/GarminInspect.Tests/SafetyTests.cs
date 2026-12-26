using GarminInspect.Core;
using System.Text;
using System.Text.RegularExpressions;

namespace GarminInspect.Tests;

public class SafetyTests
{
    public static DirectoryInfo Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "GarminGeorgian.slnx")))
                return dir;
        throw new InvalidOperationException("Cannot locate solution");
    }

    [Fact]
    public void OneReadOnlyOpenAndOneGuardedStreamSite()
    {
        string app = Path.Combine(Root().FullName,"src","GarminInspect");
        var source = string.Join("\n",Directory.GetFiles(app,"*.cs").Select(File.ReadAllText));
        Assert.Matches(@"GENERIC_READ\s*=\s*0x80000000",source);
        Assert.Matches(@"SetUnsignedIntegerValue\(WPD_CLIENT_DESIRED_ACCESS,\s*GENERIC_READ\)",source);
        Assert.Single(Regex.Matches(source,@"\bdevice\.Open\("));
        Assert.Single(Regex.Matches(source,@"\bresources\.GetStream\("));
        Assert.Matches(@"STGM_READ\s*=\s*0;",source);
        Assert.Matches(@"GetStream\([^\n]*WPD_RESOURCE_DEFAULT,\s*STGM_READ,",source);
        Assert.Contains("ReadPolicy.RequireAllowed(",source);
        Assert.Contains("Mtp.Validate(",source);
        // Every command is issued as a read-only IOCTL, from the one place that builds commands.
        Assert.Matches(@"FILE_READ_ACCESS\s*=\s*1;",source);
        Assert.Matches(@"SetUnsignedIntegerValue\(WPD_API_OPTION_IOCTL_ACCESS,\s*FILE_READ_ACCESS\)",source);
        Assert.Single(Regex.Matches(source,@"WPD_API_OPTION_IOCTL_ACCESS"));
        Assert.Single(Regex.Matches(source,@"WPD_PROPERTY_COMMON_COMMAND_ID"));
        Assert.Single(Regex.Matches(source,@"\bdevice\.SendCommand\("));
    }

    [Fact]
    public void NoWriteEntryPoints()
    {
        string[] forbidden = [
            "CreateObjectWithPropertiesAndData", "CreateObjectWithPropertiesOnly",
            "IPortableDeviceContent.Delete", "IPortableDeviceContent.Move", "IPortableDeviceContent.Copy",
            "IPortableDeviceProperties.SetValues", "IPortableDeviceProperties.Delete",
            "IPortableDeviceResources.Delete", "IPortableDeviceResources.CreateResource",
            "WPD_COMMAND_MTP_EXT_EXECUTE_COMMAND_WITH_DATA_TO_WRITE",
            "WPD_COMMAND_MTP_EXT_EXECUTE_COMMAND_WITHOUT_DATA_PHASE", "STGM_WRITE", "GENERIC_WRITE",
            "FILE_WRITE_ACCESS"
        ];
        var files = Directory.EnumerateFiles(Path.Combine(Root().FullName, "src"), "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs") || Path.GetFileName(f) == "NativeMethods.txt").ToArray();
        Assert.Contains(files, f => Path.GetFileName(f) == "NativeMethods.txt");
        foreach (var file in files)
        {
            var text = Regex.Replace(File.ReadAllText(file), @"\s+", "");
            foreach (var token in forbidden)
                Assert.DoesNotContain(token, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch(@"(?i)\b(?:_?(?:content|properties|resources))\.(?:Delete|Move|Copy|SetValues|CreateResource)\(", text);
        }
    }

    [Theory]
    [InlineData(0x100B)]
    [InlineData(0x100C)]
    [InlineData(0x100D)]
    [InlineData(0x1010)]
    [InlineData(0x1007)]
    [InlineData(0xFFFF)]
    public void RefuseEvenAdvertisedUnsafeCodes(ushort op) =>
        Assert.Throws<InvalidOperationException>(() => Mtp.Validate(op, [op]));

    [Fact]
    public void OnlyAdvertisedVendorOperationAllowed()
    {
        Mtp.Validate(0x1001, null);
        Mtp.Validate(0x1008, []);
        Assert.Throws<InvalidOperationException>(() => Mtp.Validate(0x9002, null));
        Assert.Throws<InvalidOperationException>(() => Mtp.Validate(0x9002, [0x1001]));
        Mtp.Validate(0x9002, [0x9002]);
        Assert.Throws<InvalidOperationException>(() => Mtp.Validate(0x1009, null));
        Assert.Throws<InvalidOperationException>(() => Mtp.Validate(0x1009, [0x1001]));
        Mtp.Validate(0x1009, [0x1009]);
    }

    [Fact]
    public void GetObjectIsSentFromOneGuardedPlace()
    {
        string app = Path.Combine(Root().FullName,"src","GarminInspect");
        var source = string.Join("\n",Directory.GetFiles(app,"*.cs").Select(File.ReadAllText));
        Assert.Single(Regex.Matches(source,@"Mtp\.GetObject\b"));
        Assert.DoesNotContain("0x1009",source);
        // Only a font file that the watch listed as hidden, right after the ancestry check.
        Assert.Matches(@"public unsafe void Read\([^)]*\)\s*\{\s*ReadPolicy\.RequireAllowed\(this,file\);\s*" +
            @"(?://[^\n]*\s*)*if \(lookupNotes\.ContainsKey\(file\.Handle\) && FontNames\.IsResource\(file\.Name\)\)\s*" +
            @"\{\s*Transfer\(Mtp\.GetObject,destination,cap,file\.Handle\);\s*return;",source);
    }

    [Fact]
    public void MtpReadsOnlyNeededFieldsAndRejectsTruncation()
    {
        using var data = new MemoryStream();
        using var w = new BinaryWriter(data);
        w.Write(new byte[8]);
        w.Write((byte)2);
        w.Write(Encoding.Unicode.GetBytes("x\0"));
        w.Write((ushort)0);
        w.Write(2);
        w.Write((ushort)0x1001);
        w.Write((ushort)0x9002);
        w.Write(new byte[16]);
        w.Write(new byte[3]);
        w.Write((byte)7);
        w.Write(Encoding.Unicode.GetBytes("secret\0"));
        var bytes = data.ToArray();
        Assert.Equal(new ushort[] {0x1001,0x9002}, Mtp.Operations(bytes));
        for (int i = 0; i < bytes.Length; i++)
            Assert.Throws<InvalidDataException>(() => Mtp.Operations(bytes.AsSpan(0, i)));
        Assert.Throws<InvalidDataException>(() => Mtp.Handles([255,255,255,255]));
        Assert.Equal(new uint[] {7,8}, Mtp.Handles([2,0,0,0,7,0,0,0,8,0,0,0]));
        byte[] obj = new byte[56];
        Assert.False(Mtp.Protection(obj));
        obj[6] = 1;
        Assert.True(Mtp.Protection(obj));
        Assert.Null(Mtp.Protection(obj.AsSpan(0, 55)));
    }

    [Theory]
    [InlineData(@"..\..\x.fnt")]
    [InlineData("CON.fnt")]
    [InlineData(@"C:\D903502.fnt")]
    [InlineData("/D903502.bin")]
    [InlineData("D903502.fnt\n")]
    [InlineData("D903502.fnt:stream")]
    [InlineData("D90350\u0661.tmp")]
    [InlineData("006-B9035-02.fnt")]
    [InlineData("Roboto-Light.ttf")]
    [InlineData("Oswald-BoldItalic.ttf")]
    [InlineData("Oswald-Regular.otf")]
    [InlineData("Roboto.ttf")]
    [InlineData("D123401.ttf")]
    [InlineData("Other-Regular.ttf")]
    [InlineData("Roboto-Regular.ttf\n")]
    [InlineData("Roboto-Regular.ttf:stream")]
    [InlineData(@"..\Oswald-Bold.ttf")]
    [InlineData("Oſwald-Bold.ttf")]
    public void RejectHostileNames(string name)
    {
        Assert.Null(FontNames.Part(name));
        Assert.Throws<ArgumentException>(() => FontNames.ExportPath("fonts", name));
    }

    [Fact]
    public void UsbAndHandleIdsAreStrict()
    {
        Assert.True(Mtp.IsGarmin(@"\\?\usb#ViD_091e&pid_4E77#SERIAL"));
        Assert.Equal("4E77", Mtp.ProductId(@"\\?\usb#vid_091e&pid_4e77#SERIAL"));
        Assert.Null(Mtp.ProductId("vid_091e&pid_4e771"));
        Assert.False(Mtp.IsGarmin("usb#vid_091e1&pid_1111"));
        Assert.False(Mtp.IsGarmin("usb#vid_0100&pid_091e"));
        Assert.False(Mtp.IsGarmin(@"\\?\usb#vid_045e&pid_0001#vid_091e#"));
        Assert.Null(Mtp.ProductId(@"\\?\usb#vid_091e#serial&pid_9999#"));
        Assert.Equal(0x1000009u, Mtp.Id("o1000009", 'o'));
        Assert.Equal(0x20001u, Mtp.Id("s20001", 's'));
        Assert.Null(Mtp.Id("o+1", 'o'));
        Assert.Null(Mtp.Id("s123456789", 's'));
        Assert.Null(Mtp.Id("o1\0", 'o'));
    }

    private static byte[] ObjectDataset(string name, ushort format, uint size, uint parent)
    {
        var bytes = new byte[53 + name.Length * 2];
        BitConverter.TryWriteBytes(bytes.AsSpan(0),0x20001u);
        BitConverter.TryWriteBytes(bytes.AsSpan(4),format);
        BitConverter.TryWriteBytes(bytes.AsSpan(8),size);
        BitConverter.TryWriteBytes(bytes.AsSpan(38),parent);
        bytes[52] = (byte)name.Length;
        System.Text.Encoding.Unicode.GetBytes(name,bytes.AsSpan(53));
        return bytes;
    }

    [Fact]
    public void ObjectDetailsFromTheWatchItself()
    {
        Assert.Equal(new MtpObject(9,0x20001,0x1000009,"006-D8168-21.fnt",false,10015193),
            Mtp.Object(9,ObjectDataset("006-D8168-21.fnt\0",0x3000,10015193,0x1000009)));
        Assert.Equal(new MtpObject(9,0x20001,0,"ExtData",true,null),
            Mtp.Object(9,ObjectDataset("ExtData\0",0x3001,0,0)));
        // 4 GiB or more has no exact size here.
        Assert.Null(Mtp.Object(9,ObjectDataset("a.fnt\0",0x3000,uint.MaxValue,1))!.Size);
        // Only the terminator goes. An embedded NUL must still fail the name allowlist.
        Assert.False(FontNames.IsResource(Mtp.Object(9,ObjectDataset("D123401.fnt\0\0",0x3000,1,1))!.Name));
        var full = ObjectDataset("D123401.fnt\0",0x3000,1,1);
        for (int n = 0; n < full.Length; n++) Assert.Null(Mtp.Object(9,full.AsSpan(0,n)));
    }

    [Theory]
    [InlineData(0x80070005u,4)]
    [InlineData(0x802A0001u,4)]
    [InlineData(0x80070020u,4)]
    [InlineData(0x8007048Fu,2)]
    [InlineData(0x802A0006u,2)]
    [InlineData(0x802A2003u,2)]
    [InlineData(0x802A2004u,2)]
    [InlineData(0x802A2007u,2)]
    [InlineData(0x800705B4u,2)]
    [InlineData(0x80070079u,2)]
    [InlineData(0x80004005u,5)]
    public void ScrubDeviceErrors(uint hr, int code)
    {
        var error = Cli.Error(new IOException("SECRET", unchecked((int)hr)));
        Assert.Equal(code, error.Code);
        Assert.DoesNotContain("SECRET", error.Message);
        if (code == 4)
        {
            Assert.Contains("Garmin Express", error.Message);
            Assert.Contains("Explorer", error.Message);
        }
    }

    [Fact]
    public void DataErrorsSayWhichCheckFailed()
    {
        var error = Cli.Error(new DeviceDataException("Multiple ExtData folders."));
        Assert.Equal(5,error.Code);
        Assert.Contains("Multiple ExtData folders.",error.Message);
    }

    [Fact]
    public void DeviceDataErrorsUseOneFixedStringLiteral()
    {
        int calls = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root().FullName,"src"),"*.cs",SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
        {
            string source = File.ReadAllText(file);
            foreach (Match call in Regex.Matches(source,@"\bnew\s+(?:[\w.:]+\.)?DeviceDataException\s*\("))
            {
                calls++;
                Assert.Matches(@"\A\s*""(?:[^""\\\r\n]|\\.)*""\s*\)",source[(call.Index + call.Length)..]);
            }
        }
        Assert.True(calls > 0);
    }
}
