using System.Security.Cryptography;
using GarminStage.Core;

namespace GarminGeorgian.Tests;

// Made by tools/export_letters.py: the real frame, invented pixels, and the Python tools' own Georgian version.
internal static class SyntheticFonts
{
    public const string Title = "006-D8945-50", Text = "006-D8945-13", Sender = "006-D8945-46";
    public static readonly string[] Parts = [Title,Text,Sender];
    public static readonly IReadOnlyList<StageTarget> Targets = Parts.Select(part => new StageTarget("006-B4587-00","16.12",part,
        Hash(Original(part)),Original(part).Length,Hash(Georgian(part)),Georgian(part).Length)).ToArray();

    public static StageTarget Target(string part) => Targets.Single(t => t.Part == part);
    public static byte[] Original(string part) => Read(part + ".original.dat");
    public static byte[] Georgian(string part) => Read(part + ".georgian.dat");
    public static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    private static byte[] Read(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Data",name));

    public static DirectoryInfo Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName,"GarminGeorgian.slnx"))) return dir;
        return new DirectoryInfo(Environment.GetEnvironmentVariable("GARMIN_REPO") ??
            throw new InvalidOperationException("Cannot locate solution"));
    }
}
