using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace Dock.Services;

/// <summary>Estado da conexão Wi-Fi (via WLAN API do Windows).</summary>
public sealed class WlanService : IDisposable
{
    private IntPtr _handle;
    private bool _unavailable;

    /// <summary>
    /// Estado da rede para a área de sistema. <c>IsEthernet</c> indica conexão
    /// cabeada ativa (quando o Wi-Fi está desconectado); <c>HasInternet</c> é o
    /// resultado em cache da sonda de conectividade (otimista até a primeira
    /// resposta).
    /// </summary>
    public readonly record struct WifiState(
        bool HasWifi, bool Connected, string Ssid, int SignalPercent,
        bool IsEthernet, bool HasInternet);

    private static readonly HttpClient InternetProbeClient = new()
    {
        Timeout = TimeSpan.FromSeconds(3)
    };

    private readonly object _probeGate = new();
    private Task? _internetProbe;
    private DateTime _internetProbeAt;
    private bool _internetOk = true;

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
                if (count <= 0) return EthernetOrDisconnected(hasWifi: false);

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
                        return new WifiState(true, true, ssid, signal, false, ProbeInternet());
                }

                if (connected)
                {
                    // Conexão ativa sem permissão de localização: mostra o ícone
                    // conectado, sem o nome da rede.
                    return new WifiState(hasWifi, true, "", -1, false, ProbeInternet());
                }

                return EthernetOrDisconnected(hasWifi);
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

    /// <summary>
    /// Sem Wi-Fi conectado: verifica Ethernet ativa (com gateway) e, na falta
    /// dela, devolve o Wi-Fi desconectado (HasWifi conforme as interfaces).
    /// </summary>
    private WifiState EthernetOrDisconnected(bool hasWifi)
    {
        bool wireless = hasWifi || HasWirelessInterface();

        if (HasEthernetConnection())
            return new WifiState(wireless, true, "", -1, true, ProbeInternet());

        return new WifiState(wireless, false, "", 0, false, true);
    }

    private static bool HasWirelessInterface() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Any(i => i.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);

    private static bool HasEthernetConnection() =>
        NetworkInterface.GetAllNetworkInterfaces().Any(i =>
            i.NetworkInterfaceType == NetworkInterfaceType.Ethernet &&
            i.OperationalStatus == OperationalStatus.Up &&
            i.GetIPProperties().GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork &&
                !g.Address.Equals(IPAddress.Loopback)));

    /// <summary>
    /// Resultado em cache da sonda de conectividade (mesma URL do NCSI do
    /// Windows), renovada no máximo a cada 30s em background. Até a primeira
    /// resposta, presume que há internet.
    /// </summary>
    private bool ProbeInternet()
    {
        lock (_probeGate)
        {
            if (_internetProbe == null ||
                DateTime.UtcNow - _internetProbeAt > TimeSpan.FromSeconds(30))
            {
                _internetProbeAt = DateTime.UtcNow;
                _internetProbe = Task.Run(ProbeInternetAsync);
            }

            return _internetOk;
        }
    }

    private async Task ProbeInternetAsync()
    {
        bool ok;
        try
        {
            string body = await InternetProbeClient.GetStringAsync(
                "http://www.msftconnecttest.com/connecttest.txt")
                .ConfigureAwait(false);
            ok = body.Contains("Microsoft Connect Test", StringComparison.Ordinal);
        }
        catch
        {
            ok = false;
        }

        lock (_probeGate)
        {
            _internetOk = ok;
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
