using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Dock.Services;

/// <summary>Estado da conexão Wi-Fi (via WLAN API do Windows).</summary>
public sealed class WlanService : IDisposable
{
    private IntPtr _handle;
    private bool _unavailable;

    public readonly record struct WifiState(bool HasWifi, bool Connected, string Ssid, int SignalPercent);

    public WifiState GetState()
    {
        if (_unavailable) return default;

        try
        {
            if (_handle == IntPtr.Zero)
            {
                if (WlanOpenHandle(2, IntPtr.Zero, out _, out _handle) != 0)
                {
                    _unavailable = true;
                    return default;
                }
            }

            if (WlanEnumInterfaces(_handle, IntPtr.Zero, out IntPtr listPtr) != 0)
                return default;

            try
            {
                int count = Marshal.ReadInt32(listPtr);
                if (count <= 0) return default;

                bool hasWifi = true;
                bool connected = false;

                for (int i = 0; i < count; i++)
                {
                    IntPtr item = listPtr + 8 + i * InterfaceInfoSize;
                    int state = Marshal.ReadInt32(item + InterfaceStateOffset);

                    if (state is not (1 or 2)) continue; // conectado / rede ad-hoc
                    connected = true;

                    var guid = Marshal.PtrToStructure<Guid>(item);
                    if (TryQueryConnection(guid, out string ssid, out int signal))
                        return new WifiState(true, true, ssid, signal);
                }

                // Conexão ativa sem permissão de localização: mostra o ícone
                // conectado, sem o nome da rede.
                return new WifiState(hasWifi, connected, "", connected ? -1 : 0);
            }
            finally
            {
                WlanFreeMemory(listPtr);
            }
        }
        catch
        {
            _unavailable = true;
            return default;
        }
    }

    private bool TryQueryConnection(Guid interfaceGuid, out string ssid, out int signal)
    {
        ssid = "";
        signal = 0;

        if (WlanQueryInterface(_handle, ref interfaceGuid, 7 /* current_connection */, IntPtr.Zero,
                out _, out IntPtr data, out _) != 0 || data == IntPtr.Zero)
            return false;

        try
        {
            int state = Marshal.ReadInt32(data);
            if (state != 1 && state != 2) return false;

            // WLAN_CONNECTION_ATTRIBUTES:
            // 0  isState (4)
            // 4  wlanConnectionMode (4)
            // 8  strProfileName (256 wchar = 512)
            // 520 dot11Ssid.uSSIDLength (4), ucSSID[32]
            // ...
            int ssidLength = Marshal.ReadInt32(data + 520);
            if (ssidLength is > 0 and <= 32)
            {
                var bytes = new byte[ssidLength];
                Marshal.Copy(data + 524, bytes, 0, ssidLength);
                ssid = Encoding.UTF8.GetString(bytes);
            }

            // Depois de ucSSID: bssType(4) + bssid(6) + padding(2) + phyType(4)
            // + phyIndex(4) => signalQuality em 520 + 4 + 32 + 4 + 6 + 2 + 4 + 4 = 576.
            signal = Marshal.ReadInt32(data + 576);
            if (signal is < 0 or > 100) signal = 0;

            return !string.IsNullOrWhiteSpace(ssid);
        }
        catch
        {
            return false;
        }
        finally
        {
            WlanFreeMemory(data);
        }
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            WlanCloseHandle(_handle, IntPtr.Zero);
            _handle = IntPtr.Zero;
        }
    }

    // WLAN_INTERFACE_INFO: GUID (16) + WCHAR[256] (512) + estado (4) = 532 bytes.
    private const int InterfaceInfoSize = 532;
    private const int InterfaceStateOffset = 528;

    [DllImport("wlanapi.dll")]
    private static extern int WlanOpenHandle(uint clientVersion, IntPtr reserved,
        out uint negotiatedVersion, out IntPtr clientHandle);

    [DllImport("wlanapi.dll")]
    private static extern int WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    private static extern int WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);

    [DllImport("wlanapi.dll")]
    private static extern int WlanQueryInterface(IntPtr clientHandle, ref Guid interfaceGuid, int opcode,
        IntPtr reserved, out int dataSize, out IntPtr data, out int opcodeValueType);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);
}
