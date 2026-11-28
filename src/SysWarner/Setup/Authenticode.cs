using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace SysWarner.Setup;

/// <summary>Checks an exe's digital signature before we run it with admin rights.</summary>
internal static class Authenticode
{
    /// <summary>Throws unless the file has a valid, trusted signature whose certificate has O=<paramref name="organization"/>.</summary>
    public static void EnsureSignedBy(string path, string organization)
    {
        string name = Path.GetFileName(path);

        int result = Verify(path);
        if (result != 0)
            throw new InvalidOperationException(
                $"{name} does not have a valid digital signature (WinVerifyTrust 0x{result:X8}). It will not be run.");

        string subject;
        try
        {
#pragma warning disable SYSLIB0057 // only used to read the signer's name after WinVerifyTrust validated it
            using var certificate = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            subject = certificate.Subject;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Could not read the signer of {name}: {ex.Message}", ex);
        }

        bool match = subject.Split(',').Select(p => p.Trim())
            .Any(p => p.Equals("O=" + organization, StringComparison.OrdinalIgnoreCase));
        if (!match)
            throw new InvalidOperationException(
                $"{name} is signed by \"{subject}\", not by {organization}. It will not be run.");
    }

    private static int Verify(string path)
    {
        var fileInfo = new WINTRUST_FILE_INFO
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = path,
        };
        IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        Marshal.StructureToPtr(fileInfo, pFile, false);
        try
        {
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = WTD_UI_NONE,
                fdwRevocationChecks = WTD_REVOKE_NONE,
                dwUnionChoice = WTD_CHOICE_FILE,
                pFile = pFile,
                dwStateAction = WTD_STATEACTION_IGNORE,
            };
            Guid action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
            return WinVerifyTrust(new IntPtr(-1), ref action, ref data);
        }
        finally
        {
            Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFile);
            Marshal.FreeHGlobal(pFile);
        }
    }

    private static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
    private const uint WTD_UI_NONE = 2;
    private const uint WTD_REVOKE_NONE = 0;
    private const uint WTD_CHOICE_FILE = 1;
    private const uint WTD_STATEACTION_IGNORE = 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);
}
