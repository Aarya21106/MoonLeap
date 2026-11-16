using System.Runtime.InteropServices;

/// <summary>
/// The host is a Windows (GUI) program, so starting it from the Start menu or at sign-in opens no console window. Run from a
/// terminal, it attaches to that terminal's console so <c>--say</c>, <c>--list-running</c> and the other flags still print there.
/// </summary>
internal static class ParentConsole
{
    private const uint AttachParentProcess = 0xFFFFFFFF; // ATTACH_PARENT_PROCESS

    /// <summary>Call before anything writes to <see cref="Console"/>. Does nothing when there is no parent console.</summary>
    public static void Attach() => _ = AttachConsole(AttachParentProcess);

    [DllImport("kernel32.dll")]
    private static extern int AttachConsole(uint processId);
}
