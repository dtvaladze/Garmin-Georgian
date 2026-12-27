using System.Security.Cryptography;
using GarminStage.Core;

namespace GarminGeorgian.Core;

// Known file in, known file out. A result nobody has tested on a watch never leaves this class.
public static class FontBuilder
{
    public static byte[] Build(StageTarget target, byte[] original)
    {
        Require(original,target.OriginalSha256,target.OriginalBytes,"Not the original font.");
        byte[] result = BitmapFont.Parse(original).With(GeorgianLetters.For(target.Part)).Serialize();
        Require(result,target.BuildSha256,target.BuildBytes,"The Georgian font differs from the tested one.");
        return result;
    }

    public static byte[] Recover(StageTarget target, byte[] georgian)
    {
        Require(georgian,target.BuildSha256,target.BuildBytes,"Not the tested Georgian font.");
        byte[] result = BitmapFont.Parse(georgian).Without(GeorgianLetters.CodePoints).Serialize();
        Require(result,target.OriginalSha256,target.OriginalBytes,"The recovered font differs from the original.");
        return result;
    }

    private static void Require(byte[] data, string sha256, long size, string message)
    {
        if (data.Length != size || Convert.ToHexStringLower(SHA256.HashData(data)) != sha256) throw new BitmapFontException(message);
    }
}
