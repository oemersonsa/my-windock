using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Dock;

/// <summary>Interoperabilidade Win32 usada pelo dock.</summary>
public static class Native
{
    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;
    public const int GW_OWNER = 4;

    public const long WS_MAXIMIZE = 0x01000000L;
    public const long WS_CAPTION = 0x00C00000L;
    public const long WS_THICKFRAME = 0x00040000L;
    public const long WS_EX_TOOLWINDOW = 0x00000080L;
    public const long WS_EX_NOACTIVATE = 0x08000000L;

    public const int SW_HIDE = 0;
    public const int SW_SHOWNOACTIVATE = 4;
    public const int SW_SHOW = 5;
    public const int SW_MINIMIZE = 6;
    public const int SW_RESTORE = 9;

    public const int WM_GETICON = 0x007F;
    public const int WM_CLOSE = 0x0010;
    public const int ICON_BIG = 1;
    public const int GCLP_HICON = -14;

    public const uint SMTO_ABORTIFHUNG = 0x0002;
    public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    public const int DWMWA_CLOAKED = 14;
    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;

    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    public const uint MONITOR_DEFAULTTONEAREST = 2;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020;

    public const int VK_LWIN = 0x5B;
    public const int VK_A = 0x41;
    public const int VK_N = 0x4E;
    public const int VK_SPACE = 0x20;
    public const int VK_X = 0x58;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);

    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
    private static extern IntPtr GetClassLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetClassLongW")]
    private static extern int GetClassLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam,
        uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("kernel32.dll")]
    public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(IntPtr hProcess, ref uint applicationUserModelIdLength,
        [Out] StringBuilder? applicationUserModelId);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(ref SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("ole32.dll")]
    public static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    public static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    public static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr value) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, value) : new IntPtr(SetWindowLong32(hWnd, nIndex, value.ToInt32()));

    private static IntPtr GetClassLongPtr(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetClassLongPtr64(hWnd, nIndex) : new IntPtr(GetClassLong32(hWnd, nIndex));

    public static string GetClassName(IntPtr hWnd)
    {
        var sb = new StringBuilder(256);
        return GetClassName(hWnd, sb, sb.Capacity) > 0 ? sb.ToString() : string.Empty;
    }

    public static string GetWindowTitle(IntPtr hWnd)
    {
        int len = GetWindowTextLength(hWnd);
        if (len <= 0) return string.Empty;
        var sb = new StringBuilder(len + 1);
        GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static bool IsCloaked(IntPtr hWnd)
    {
        try
        {
            if (DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) != 0) return false;
            return cloaked != 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool HasOwner(IntPtr hWnd) => GetWindow(hWnd, GW_OWNER) != IntPtr.Zero;

    public static long GetExStyle(IntPtr hWnd) => GetWindowLongPtr(hWnd, GWL_EXSTYLE).ToInt64();

    public static long GetStyle(IntPtr hWnd) => GetWindowLongPtr(hWnd, GWL_STYLE).ToInt64();

    public static string? GetProcessPath(int pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    public static string? GetAumid(int pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            uint len = 512;
            var sb = new StringBuilder((int)len);
            if (GetApplicationUserModelId(h, ref len, sb) != 0) return null;
            var value = sb.ToString();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    public static IntPtr GetWindowIcon(IntPtr hWnd)
    {
        SendMessageTimeout(hWnd, WM_GETICON, new IntPtr(ICON_BIG), IntPtr.Zero, SMTO_ABORTIFHUNG, 120, out IntPtr result);
        if (result != IntPtr.Zero) return result;
        return GetClassLongPtr(hWnd, GCLP_HICON);
    }

    public static void MakeDockWindow(IntPtr hwnd)
    {
        long ex = GetExStyle(hwnd);
        ex |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public static void ActivateWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);

        IntPtr fg = GetForegroundWindow();
        uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out _);
        uint targetThread = GetWindowThreadProcessId(hwnd, out _);

        bool attached = false;
        try
        {
            if (fgThread != 0 && targetThread != 0 && fgThread != targetThread)
                attached = AttachThreadInput(fgThread, targetThread, true);

            BringWindowToTop(hwnd);
            if (!SetForegroundWindow(hwnd))
                SwitchToThisWindow(hwnd, true);
        }
        finally
        {
            if (attached) AttachThreadInput(fgThread, targetThread, false);
        }
    }

    public static void MinimizeWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SW_MINIMIZE);
    }

    public static void CloseWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero) PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    public static void SendWinKey(int? key = null)
    {
        keybd_event((byte)VK_LWIN, 0, 0, UIntPtr.Zero);
        if (key.HasValue)
        {
            keybd_event((byte)key.Value, 0, 0, UIntPtr.Zero);
            keybd_event((byte)key.Value, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
        keybd_event((byte)VK_LWIN, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    public static void OpenStartMenu() => SendWinKey();
    public static void OpenNotificationCenter() => SendWinKey(VK_N);
    public static void OpenQuickSettings() => SendWinKey(VK_A);
    public static void OpenPowerUserMenu() => SendWinKey(VK_X);

    // ---------------------------------------------------------------------
    // Barra de tarefas do Windows
    // ---------------------------------------------------------------------

    public static IntPtr FindTaskbar() => FindWindow("Shell_TrayWnd", null);

    public static bool IsTaskbarVisible()
    {
        IntPtr h = FindTaskbar();
        return h != IntPtr.Zero && IsWindowVisible(h);
    }

    public static void ShowTaskbar()
    {
        IntPtr h = FindTaskbar();
        if (h != IntPtr.Zero) ShowWindow(h, SW_SHOW);
    }

    public static void HideTaskbar()
    {
        IntPtr h = FindTaskbar();
        if (h != IntPtr.Zero) ShowWindow(h, SW_HIDE);
    }

    // ---------------------------------------------------------------------
    // Bateria
    // ---------------------------------------------------------------------

    public readonly record struct BatteryInfo(
        bool Available, int Percent, bool Charging, bool OnAc, bool Full, bool Unknown, bool IsSaver);

    // Overlay de energia "Better Battery" (ded574b5-…) aplicado ao esquema
    // ativo em corrente contínua (DC) quando a economia de energia está ligada.
    private const string BatterySaverOverlayScheme = "ded574b5-45a0-4f42-8737-46345c09c238";
    private static bool _saverCached;
    private static long _saverCheckedAt;

    /// <summary>Indica se a economia de energia está ativa (cache de 15s).</summary>
    private static bool IsBatterySaverActive()
    {
        long now = Environment.TickCount64;
        if (now - _saverCheckedAt < 15_000) return _saverCached;
        _saverCheckedAt = now;

        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes");
            string? overlay = key?.GetValue("ActiveOverlayDcPowerScheme") as string;
            _saverCached = string.Equals(overlay?.Trim('{', '}'), BatterySaverOverlayScheme,
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            _saverCached = false;
        }

        return _saverCached;
    }

    public static BatteryInfo GetBattery()
    {
        var status = new SYSTEM_POWER_STATUS();
        if (!GetSystemPowerStatus(ref status))
            return new BatteryInfo(false, 0, false, false, false, true, false);

        // BatteryFlag 128 = computador sem bateria; 255 = estado desconhecido.
        bool noBattery = status.BatteryFlag == 128;
        bool unknown = !noBattery &&
            (status.BatteryLifePercent == 255 || status.BatteryFlag == 255 || status.ACLineStatus == 255);
        bool available = !noBattery;
        bool charging = (status.BatteryFlag & 8) != 0;
        bool onAc = status.ACLineStatus == 1;
        int percent = status.BatteryLifePercent == 255 ? 0 : status.BatteryLifePercent;
        bool full = onAc && !charging && !unknown && percent >= 100;
        bool saver = available && !unknown && !onAc && IsBatterySaverActive();

        return new BatteryInfo(available, percent, charging, onAc, full, unknown, saver);
    }

    // ---------------------------------------------------------------------
    // Tela cheia / janela em primeiro plano
    // ---------------------------------------------------------------------

    public static bool IsForegroundFullscreen(IntPtr ignore, int ownPid)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == ignore) return false;

        string cls = GetClassName(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "Windows.UI.Core.CoreWindow" or "ApplicationManager_DesktopShellWindow"
            or "XamlExplorerHostIslandWindow" or "TopLevelWindowForOverflowXamlIsland")
            return false;

        GetWindowThreadProcessId(fg, out uint pid);
        if (pid == (uint)ownPid) return false;

        if (!GetWindowRect(fg, out RECT r)) return false;
        IntPtr monitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi)) return false;

        RECT m = mi.rcMonitor;
        bool coversMonitor = r.Left <= m.Left + 1 && r.Top <= m.Top + 1 &&
               r.Right >= m.Right - 1 && r.Bottom >= m.Bottom - 1;

        long style = GetStyle(fg);
        bool maximized = (style & WS_MAXIMIZE) != 0;
        bool framed = (style & (WS_CAPTION | WS_THICKFRAME)) != 0;

        // Maximizada com moldura é uso normal — apenas memoriza a janela
        // (hwnd+pid) para reconhecer a transição dela para tela cheia. O
        // retângulo dela é o da área de trabalho (não cobre o monitor
        // inteiro), então este rastreamento precisa vir antes do teste de
        // cobertura abaixo.
        long key = ((long)pid << 32) | (uint)fg.ToInt64();
        if (maximized && framed)
        {
            if (FramedMaximizedWindows.Count > 256) FramedMaximizedWindows.Clear();
            FramedMaximizedWindows.Add(key);
            return false;
        }

        if (!coversMonitor) return false;

        // Tela cheia nativa (jogo, player, apresentação): não maximizada e
        // cobrindo o monitor inteiro.
        if (!maximized) return true;

        // Maximizada sem moldura: o Chrome mantém WS_MAXIMIZE em F11/vídeo em
        // tela cheia, apenas retirando caption/thickframe e cobrindo o
        // monitor. Sem a transição observada (janela que já nasceu sem
        // moldura, como a principal do Chrome), não dá para distinguir de
        // navegação normal — nesse caso não escondemos o dock.
        return FramedMaximizedWindows.Contains(key) && ExtendedFrameCoversMonitor(fg, m);
    }

    // Janelas já observadas maximizadas COM moldura (hwnd+pid). Acessado
    // apenas pela thread da UI (timers do dock).
    private static readonly HashSet<long> FramedMaximizedWindows = new();

    private static bool ExtendedFrameCoversMonitor(IntPtr hwnd, RECT monitor)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT ext,
                Marshal.SizeOf<RECT>()) != 0)
            return false;

        return ext.Left <= monitor.Left + 1 && ext.Top <= monitor.Top + 1 &&
               ext.Right >= monitor.Right - 1 && ext.Bottom >= monitor.Bottom - 1;
    }

    /// <summary>
    /// Borda inferior (em pixels físicos) do monitor sob o ponto — usada para
    /// revelar o dock ao encostar o mouse na borda inferior em tela cheia.
    /// </summary>
    public static int GetMonitorBottomAtPoint(POINT pt)
    {
        IntPtr monitor = MonitorFromPoint(pt, MONITOR_DEFAULTTOPRIMARY);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfo(monitor, ref mi) ? mi.rcMonitor.Bottom : int.MaxValue;
    }

    public static void ApplyDarkTitleBar(IntPtr hwnd)
    {
        int on = 1;
        try
        {
            if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref on, sizeof(int));
        }
        catch
        {
            // best effort
        }
    }

    /// <summary>Posiciona o cursor (usado apenas em testes automatizados).</summary>
    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT pt);

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    public static extern void mouse_event(
        uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    public const uint MOUSEEVENTF_RIGHTUP = 0x0010;

    // ---------------------------------------------------------------------
    // Área de trabalho: janelas maximizadas param acima do dock
    // ---------------------------------------------------------------------

    private const uint SPI_GETWORKAREA = 0x0030;
    private const uint SPI_SETWORKAREA = 0x002F;
    private const uint MONITOR_DEFAULTTOPRIMARY = 1;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;

        public POINT(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref RECT pvParam, uint fWinIni);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    /// <summary>
    /// Base da área útil do monitor: acima da barra de tarefas, quando ela está
    /// visível, ou a borda inferior do monitor quando ela está oculta.
    /// </summary>
    private static int PrimaryBaseBottom(RECT monitor)
    {
        try
        {
            IntPtr tray = FindTaskbar();
            if (tray != IntPtr.Zero && IsWindowVisible(tray) && GetWindowRect(tray, out RECT r))
            {
                if (r.Top > monitor.Top + 40 &&
                    r.Top < monitor.Bottom - 40 &&
                    r.Bottom >= monitor.Bottom - 8)
                    return r.Top;
            }
        }
        catch
        {
            // melhor esforço
        }

        return monitor.Bottom;
    }

    /// <summary>Reserva uma faixa na parte inferior do monitor principal para o dock.</summary>
    public static void ReserveDockSpace(int bottomInset)
    {
        try
        {
            bottomInset = Math.Clamp(bottomInset, 0, 400);

            IntPtr monitor = MonitorFromPoint(new POINT(0, 0), MONITOR_DEFAULTTOPRIMARY);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(monitor, ref info)) return;

            RECT m = info.rcMonitor;
            var area = new RECT
            {
                Left = m.Left,
                Top = m.Top,
                Right = m.Right,
                Bottom = PrimaryBaseBottom(m) - bottomInset
            };

            if (area.Bottom <= area.Top + 120) return;

            var current = new RECT();
            if (SystemParametersInfo(SPI_GETWORKAREA, 0, ref current, 0) &&
                current.Left == area.Left && current.Top == area.Top &&
                current.Right == area.Right && current.Bottom == area.Bottom)
            {
                return;
            }

            // Sem SPIF_SENDCHANGE: o explorer reaplica a área da barra de tarefas
            // durante a notificação e anularia a reserva. As janelas maximizadas
            // novas já consultam a área atualizada.
            SystemParametersInfo(SPI_SETWORKAREA, 0, ref area, 0);
        }
        catch
        {
            // melhor esforço
        }
    }

    /// <summary>Devolve a área de trabalho completa (ou acima da barra de tarefas visível).</summary>
    public static void RestoreWorkArea()
    {
        try
        {
            IntPtr monitor = MonitorFromPoint(new POINT(0, 0), MONITOR_DEFAULTTOPRIMARY);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(monitor, ref info)) return;

            RECT m = info.rcMonitor;
            var area = new RECT
            {
                Left = m.Left,
                Top = m.Top,
                Right = m.Right,
                Bottom = PrimaryBaseBottom(m)
            };

            var current = new RECT();
            if (SystemParametersInfo(SPI_GETWORKAREA, 0, ref current, 0) &&
                current.Left == area.Left && current.Top == area.Top &&
                current.Right == area.Right && current.Bottom == area.Bottom)
            {
                return;
            }

            SystemParametersInfo(SPI_SETWORKAREA, 0, ref area, 0);
        }
        catch
        {
            // melhor esforço
        }
    }

    /// <summary>Restaura a área de trabalho inteira do monitor principal (usado pelo watchdog).</summary>
    public static void ResetPrimaryWorkArea() => RestoreWorkArea();

    // ---------------------------------------------------------------------
    // Teclado / idioma
    // ---------------------------------------------------------------------

    public const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;

    [DllImport("user32.dll")]
    public static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll")]
    private static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[]? lpList);

    /// <summary>Layout de teclado da janela em primeiro plano.</summary>
    public static IntPtr GetForegroundKeyboardLayout()
    {
        try
        {
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                uint thread = GetWindowThreadProcessId(fg, out _);
                IntPtr hkl = GetKeyboardLayout(thread);
                if (hkl != IntPtr.Zero) return hkl;
            }
        }
        catch
        {
            // melhor esforço
        }

        return GetKeyboardLayout(0);
    }

    public static List<IntPtr> GetKeyboardLayouts()
    {
        try
        {
            int count = GetKeyboardLayoutList(0, null);
            if (count <= 0) return new List<IntPtr>();

            var layouts = new IntPtr[count];
            int got = GetKeyboardLayoutList(count, layouts);
            return layouts.Take(Math.Max(0, got)).ToList();
        }
        catch
        {
            return new List<IntPtr>();
        }
    }

    public static void SwitchForegroundLayout(IntPtr hkl)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg != IntPtr.Zero)
            PostMessage(fg, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);
    }
}
