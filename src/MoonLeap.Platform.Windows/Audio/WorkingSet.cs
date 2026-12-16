using System.Runtime.InteropServices;

namespace MoonLeap.Platform.Windows.Audio;

/// <summary>
/// Hands this process's memory pages back to Windows. They stay cached while RAM is free (touching them again costs a few
/// tens of milliseconds for the whole speech model) and move to the page file on disk when another app needs the RAM.
/// Used between commands so the loaded speech model does not sit in physical memory while nobody is talking.
/// </summary>
public static partial class WorkingSet
{
    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessWorkingSetSize(nint process, nint minimum, nint maximum);

    /// <summary>Returns false if Windows refused; nothing is lost either way.</summary>
    public static bool Trim() => SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
}
