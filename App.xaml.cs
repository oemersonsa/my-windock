using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Dock.Services;

namespace Dock;

public partial class App : Application
{
    private Mutex? _mutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => a.Equals("--watchdog", StringComparison.OrdinalIgnoreCase)))
        {
            RunWatchdog(e.Args);
            Shutdown(0);
            return;
        }

        bool safeMode = e.Args.Any(a =>
            a.Equals("--sem-ocultar", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--no-hide", StringComparison.OrdinalIgnoreCase));

        _mutex = new Mutex(true, @"Local\DockForWindows.App", out bool isNewInstance);
        if (!isNewInstance)
        {
            Shutdown(0);
            return;
        }

        Native.CoInitializeEx(IntPtr.Zero, 0x2); // COINIT_APARTMENTTHREADED

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

        AppConfig config = AppConfig.Load();
        if (safeMode) config.HideWindowsTaskbar = false;

        var window = new MainWindow(config);
        MainWindow = window;
        window.Show();

        if (e.Args.Any(a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase)))
            window.Dispatcher.BeginInvoke(window.ShowSettings);
    }

    /// <summary>
    /// Espera o processo principal terminar e devolve a barra de tarefas.
    /// É a rede de segurança para o caso de o dock ser encerrado de forma abrupta.
    /// </summary>
    private static void RunWatchdog(string[] args)
    {
        int index = Array.FindIndex(args, a => a.Equals("--watchdog", StringComparison.OrdinalIgnoreCase));

        if (index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out int pid))
        {
            try
            {
                using Process process = Process.GetProcessById(pid);
                process.WaitForExit();
            }
            catch
            {
                // processo já encerrado
            }
        }

        try
        {
            Native.ShowTaskbar();
            Native.ResetPrimaryWorkArea();
        }
        catch
        {
            // melhor esforço
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppConfig.Log("Exceção não tratada: " + e.Exception);

        try
        {
            Native.ShowTaskbar();
        }
        catch
        {
            // melhor esforço
        }

        try
        {
            Native.ResetPrimaryWorkArea();
        }
        catch
        {
            // melhor esforço
        }

        MessageBox.Show(
            "O Dock encontrou um erro inesperado e será encerrado.\n" +
            "A barra de tarefas do Windows foi restaurada.\n\n" +
            "Detalhes foram gravados em:\n" + AppConfig.LogPath,
            "Dock", MessageBoxButton.OK, MessageBoxImage.Error);

        e.Handled = true;
        Shutdown(1);
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        AppConfig.Log("Exceção fatal: " + e.ExceptionObject);

        try
        {
            Native.ShowTaskbar();
        }
        catch
        {
            // melhor esforço
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            Native.ShowTaskbar();
            Native.ResetPrimaryWorkArea();
        }
        catch
        {
            // melhor esforço
        }

        try
        {
            _mutex?.ReleaseMutex();
        }
        catch
        {
            // o mutex pode não pertencer a este processo
        }

        _mutex?.Dispose();
        base.OnExit(e);
    }
}
