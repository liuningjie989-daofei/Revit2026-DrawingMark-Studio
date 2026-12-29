using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DrawingMarkStudio.Services;

/// <summary>
/// 使用 Windows 原生 DPAPI (CurrentUser) 在本机加密存储 API 密钥，不落明文。
/// </summary>
internal static class SecretStore
{
    private static readonly string KeyPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DeliverBIM.Team",
        "ai_key.dpapi");

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DeliverBIM.Team.V5.DPAPI.v1");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    internal static byte[] ProtectBytes(byte[] plain)
    {
        if (plain.Length == 0) return Array.Empty<byte>();
        var inBlob = AllocBlob(plain);
        var entBlob = AllocBlob(Entropy);
        var outBlob = new DATA_BLOB();
        try
        {
            if (!CryptProtectData(ref inBlob, "DeliverBIM API Key", ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
                throw new InvalidOperationException($"DPAPI encrypt failed (Win32={Marshal.GetLastWin32Error()})");
            var encrypted = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, encrypted, 0, outBlob.cbData);
            return encrypted;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (entBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(entBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    internal static byte[] UnprotectBytes(byte[] cipher)
    {
        if (cipher.Length == 0) return Array.Empty<byte>();
        var inBlob = AllocBlob(cipher);
        var entBlob = AllocBlob(Entropy);
        var outBlob = new DATA_BLOB();
        try
        {
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
                throw new InvalidOperationException($"DPAPI decrypt failed (Win32={Marshal.GetLastWin32Error()})");
            var plain = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, plain, 0, outBlob.cbData);
            return plain;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (entBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(entBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    private static DATA_BLOB AllocBlob(byte[] bytes)
    {
        var ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return new DATA_BLOB { cbData = bytes.Length, pbData = ptr };
    }

    public static bool HasSavedKey(string? customPath = null)
    {
        var path = customPath ?? KeyPath;
        try { return File.Exists(path) && new FileInfo(path).Length > 0; }
        catch { return false; }
    }

    public static bool SaveApiKey(string apiKey, string? customPath = null)
    {
        var path = customPath ?? KeyPath;
        try
        {
            var trimmed = (apiKey ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                ClearApiKey(path);
                return true;
            }
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(path, ProtectBytes(Encoding.UTF8.GetBytes(trimmed)));
            return true;
        }
        catch { return false; }
    }

    public static string LoadApiKey(string? customPath = null)
    {
        var path = customPath ?? KeyPath;
        try
        {
            if (!File.Exists(path)) return string.Empty;
            var cipher = File.ReadAllBytes(path);
            if (cipher.Length == 0) return string.Empty;
            return Encoding.UTF8.GetString(UnprotectBytes(cipher));
        }
        catch { return string.Empty; }
    }

    public static void ClearApiKey(string? customPath = null)
    {
        var path = customPath ?? KeyPath;
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }
}
