using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace MoonLeap.Platform.Windows.Security;

/// <summary>
/// Two checks before MoonLeap trusts something local: who owns a loopback TCP port (so a key is only sent to our own child server), and
/// whether an executable carries a valid Authenticode signature from an expected publisher (so only a genuine install is started).
/// </summary>
public static unsafe class NativeTrust
{
    // ---- TCP port owner (GetExtendedTcpTable, TCP_TABLE_OWNER_PID_LISTENER) ----

    private const int AfInet = 2;
    private const int TcpTableOwnerPidListener = 3;

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetExtendedTcpTable(void* table, uint* size, int order, int family, int tableClass, uint reserved);

    /// <summary>The process id listening on 127.0.0.1 (or 0.0.0.0) at <paramref name="port"/>; null when nobody listens there yet.</summary>
    public static int? ListeningOwner(int port)
    {
        uint size = 0;
        GetExtendedTcpTable(null, &size, 0, AfInet, TcpTableOwnerPidListener, 0);
        for (int attempt = 0; attempt < 3 && size > 0; attempt++)
        {
            var buffer = new byte[size];
            fixed (byte* b = buffer)
            {
                uint got = size;
                uint rc = GetExtendedTcpTable(b, &got, 0, AfInet, TcpTableOwnerPidListener, 0);
                if (rc == 122) { size = got; continue; } // ERROR_INSUFFICIENT_BUFFER: the table grew
                if (rc != 0) return null;
                uint count = *(uint*)b;
                // MIB_TCPROW_OWNER_PID: state, localAddr, localPort, remoteAddr, remotePort, owningPid (6 DWORDs)
                for (uint i = 0; i < count; i++)
                {
                    var row = (uint*)(b + 4 + i * 24);
                    uint addr = row[1];
                    int rowPort = BinaryPrimitives.ReverseEndianness((ushort)row[2]);
                    if (rowPort == port && (addr == 0x0100007F || addr == 0)) return (int)row[5];
                }
                return null;
            }
        }
        return null;
    }

    // ---- Authenticode (WinVerifyTrust) ----

    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustFileInfo
    {
        public uint cbStruct;
        public char* pcwszFilePath;
        public nint hFile;
        public Guid* pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustData
    {
        public uint cbStruct;
        public nint pPolicyCallbackData;
        public nint pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public WintrustFileInfo* pFile;
        public uint dwStateAction;
        public nint hWVTStateData;
        public char* pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public nint pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(nint hwnd, Guid* action, WintrustData* data);

    /// <summary>True when the file's Authenticode signature is valid (chain trusted, not tampered) and, if given, the signer's subject contains <paramref name="publisher"/>.</summary>
    public static bool IsValidlySigned(string path, string? publisher = null)
    {
        if (!File.Exists(path)) return false;
        var action = GenericVerifyV2;
        int result;
        fixed (char* p = path)
        {
            var file = new WintrustFileInfo { cbStruct = (uint)sizeof(WintrustFileInfo), pcwszFilePath = p };
            var data = new WintrustData
            {
                cbStruct = (uint)sizeof(WintrustData),
                dwUIChoice = 2,          // WTD_UI_NONE
                fdwRevocationChecks = 0, // WTD_REVOKE_NONE (offline-friendly; the chain itself is still checked)
                dwUnionChoice = 1,       // WTD_CHOICE_FILE
                pFile = &file,
                dwStateAction = 1,       // WTD_STATEACTION_VERIFY
                dwProvFlags = 0x80,      // WTD_CACHE_ONLY_URL_RETRIEVAL: no network fetches
            };
            result = WinVerifyTrust(-1, &action, &data); // INVALID_HANDLE_VALUE: no UI
            data.dwStateAction = 2;                      // WTD_STATEACTION_CLOSE
            WinVerifyTrust(-1, &action, &data);
        }
        if (result != 0) return false;
        if (publisher is null) return true;
        try
        {
#pragma warning disable SYSLIB0057 // reading the signer of a signed file, not loading a certificate from it
            using var cert = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return cert.Subject.Contains(publisher, StringComparison.OrdinalIgnoreCase);
        }
        catch (System.Security.Cryptography.CryptographicException) { return false; }
    }
}
