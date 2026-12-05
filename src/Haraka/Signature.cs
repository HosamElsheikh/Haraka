using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Haraka;

/// <summary>
/// Authenticode: is an exe signed, is the signature intact, and by whom. Once the releases are code-signed (see the README),
/// the updater only installs a download signed with the same certificate as the running copy.
/// </summary>
public static class Signature
{
    /// <summary>The signing certificate's thumbprint if the file has a valid, intact signature; otherwise null.</summary>
    public static string? Thumbprint(string file)
    {
        if (!Verify(file)) return null;
        try
        {
#pragma warning disable SYSLIB0057   // reading the signer of a file we just verified, not loading a certificate to trust
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
            return cert.Thumbprint;
        }
        catch { return null; }
    }

    /// <summary>The update may replace the running exe: unsigned builds update as before; a signed one needs the same signer.</summary>
    public static bool SameSigner(string current, string download)
    {
        var mine = Thumbprint(current);
        if (mine is null) return true;
        return string.Equals(mine, Thumbprint(download), StringComparison.OrdinalIgnoreCase);
    }

    // ---- WinVerifyTrust ----

    static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileInfo
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData, pSIPClientData;
        public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData, pwszURLReference;
        public uint dwProvFlags, dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref TrustData data);

    /// <summary>True if the file carries an intact Authenticode signature that chains to a trusted root.</summary>
    public static bool Verify(string file)
    {
        var info = new FileInfo { cbStruct = (uint)Marshal.SizeOf<FileInfo>(), pcwszFilePath = file };
        IntPtr pInfo = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo>());
        try
        {
            Marshal.StructureToPtr(info, pInfo, false);
            var data = new TrustData
            {
                cbStruct = (uint)Marshal.SizeOf<TrustData>(),
                dwUIChoice = 2,            // WTD_UI_NONE
                fdwRevocationChecks = 0,   // WTD_REVOKE_NONE (offline-friendly)
                dwUnionChoice = 1,         // WTD_CHOICE_FILE
                pFile = pInfo,
                dwStateAction = 1,         // WTD_STATEACTION_VERIFY
            };
            int result = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data);
            data.dwStateAction = 2;        // WTD_STATEACTION_CLOSE
            WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data);
            return result == 0;
        }
        catch { return false; }
        finally
        {
            Marshal.DestroyStructure<FileInfo>(pInfo);
            Marshal.FreeHGlobal(pInfo);
        }
    }
}
