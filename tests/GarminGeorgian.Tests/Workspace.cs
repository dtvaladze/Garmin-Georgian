using System.Globalization;
using GarminGeorgian.Core;

namespace GarminGeorgian.Tests;

// A profile folder with a Georgian name and a space, and Georgian regional settings, for every test that uses files.
public abstract class Workspace : IDisposable
{
    private readonly CultureInfo before = CultureInfo.CurrentCulture;
    internal readonly AppPaths Paths = new(Path.Combine(Path.GetTempPath(),"გიორგი test " + Guid.NewGuid().ToString("N"),"GarminGeorgian"));

    protected Workspace() => CultureInfo.CurrentCulture = new CultureInfo("ka-GE");

    public void Dispose()
    {
        CultureInfo.CurrentCulture = before;
        string root = Path.GetDirectoryName(Paths.Root)!;
        if (Directory.Exists(root)) Directory.Delete(root,true);
        GC.SuppressFinalize(this);
    }

    internal string[] Everything() => Directory.Exists(Paths.Root)
        ? Directory.GetFileSystemEntries(Paths.Root,"*",SearchOption.AllDirectories).Select(p => Path.GetRelativePath(Paths.Root,p)).Order(StringComparer.Ordinal).ToArray()
        : [];
}
