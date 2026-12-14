using System.Runtime.InteropServices;

namespace Dock.Services;

/// <summary>
/// Lê a linha de comando de outro processo pela API nativa
/// (NtQueryInformationProcess/ProcessCommandLineInformation). Funciona entre
/// processos de 32 e 64 bits e não depende de WMI.
/// </summary>
public static class ProcessCommandLine
{
    private const int ProcessCommandLineInformation = 60;
    private const uint ProcessQueryLimitedInformation = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle, int informationClass, IntPtr information, int informationLength, out int returnLength);

    public static string? TryGet(int processId)
    {
        if (processId <= 0) return null;

        IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero) return null;

        try
        {
            int capacity = 4096;
            IntPtr buffer = Marshal.AllocHGlobal(capacity);

            try
            {
                int status = NtQueryInformationProcess(
                    process, ProcessCommandLineInformation, buffer, capacity, out int needed);

                if (status != 0)
                {
                    // STATUS_INFO_LENGTH_MISMATCH: tenta novamente com o tamanho pedido.
                    if (needed <= capacity || needed > 1024 * 1024) return null;

                    Marshal.FreeHGlobal(buffer);
                    capacity = needed;
                    buffer = Marshal.AllocHGlobal(capacity);

                    status = NtQueryInformationProcess(
                        process, ProcessCommandLineInformation, buffer, capacity, out _);
                    if (status != 0) return null;
                }

                var text = Marshal.PtrToStructure<UnicodeString>(buffer);
                if (text.Length == 0 || text.Buffer == IntPtr.Zero) return null;
                if (text.Length > capacity) return null;

                return Marshal.PtrToStringUni(text.Buffer, text.Length / 2);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(process);
        }
    }
}
