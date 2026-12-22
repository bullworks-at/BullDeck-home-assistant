using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace HomeAssistantControl;

/// <summary>
/// Adresse und Zugriffstoken von Home Assistant. Liegen nur auf diesem PC in
/// %LOCALAPPDATA%\bullworks-at\HomeAssistantControl\connection.json; das Token ist mit Windows (DPAPI, nur dieser
/// Benutzer) verschlüsselt. Es landet weder in der config.json von BullDeck noch im Repository.
/// </summary>
public static class Connection
{
    public static string File(string dataDir) => Path.Combine(dataDir, "connection.json");

    public static (string Url, string Token)? Load(string dataDir)
    {
        try
        {
            if (!System.IO.File.Exists(File(dataDir))) return null;
            var j = JsonNode.Parse(System.IO.File.ReadAllText(File(dataDir)));
            var url = (string?)j?["url"] ?? "";
            var enc = (string?)j?["token"] ?? "";
            if (url.Length == 0 || enc.Length == 0) return null;
            return (url, Encoding.UTF8.GetString(Unprotect(Convert.FromBase64String(enc))));
        }
        catch (Exception e) { Log.Error("Verbindungsdaten nicht lesbar: " + e.Message); return null; }
    }

    public static void Save(string dataDir, string url, string token)
    {
        Directory.CreateDirectory(dataDir);
        var j = new JsonObject { ["url"] = url, ["token"] = Convert.ToBase64String(Protect(Encoding.UTF8.GetBytes(token))) };
        System.IO.File.WriteAllText(File(dataDir), j.ToJsonString());
    }

    // ---------------------------------------------------------------- DPAPI (CryptProtectData, aktueller Benutzer)

    [StructLayout(LayoutKind.Sequential)]
    struct Blob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(ref Blob input, string? desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptUnprotectData(ref Blob input, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

    static byte[] Protect(byte[] data) => Crypt(data, true);
    static byte[] Unprotect(byte[] data) => Crypt(data, false);

    static byte[] Crypt(byte[] data, bool protect)
    {
        var h = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var input = new Blob { Size = data.Length, Data = h.AddrOfPinnedObject() };
            const int UiForbidden = 1;
            bool ok = protect ? CryptProtectData(ref input, "BullDeck Home Assistant", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var o)
                              : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out o);
            if (!ok) throw new InvalidOperationException("DPAPI-Fehler " + Marshal.GetLastWin32Error());
            var r = new byte[o.Size];
            Marshal.Copy(o.Data, r, 0, o.Size);
            LocalFree(o.Data);
            return r;
        }
        finally { h.Free(); }
    }
}
