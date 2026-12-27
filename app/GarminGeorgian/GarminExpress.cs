using System.ComponentModel;
using System.Diagnostics;

namespace GarminGeorgian;

internal static class GarminExpress
{
    public static bool IsRunning()
    {
        try { return Running("express") || Running("expresstray"); }
        // Keep confirmation disabled if Windows cannot list processes.
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return true; }
    }

    private static bool Running(string name)
    {
        var matches = Process.GetProcessesByName(name);
        foreach (var process in matches) process.Dispose();
        return matches.Length > 0;
    }
}
