using AIUpdater.Models.Discovery;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace AIUpdater.Services.Discovery;

internal interface IWinGetProcess
{
    string Run(IReadOnlyList<string> arguments, CancellationToken token);
}

internal sealed class WinGetProcess : IWinGetProcess
{
    public string Run(IReadOnlyList<string> arguments, CancellationToken token)
    {
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe");
        var info = new ProcessStartInfo(alias)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in arguments) info.ArgumentList.Add(arg);
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(info) ?? throw new IOException("WinGet не запустился.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var registration = token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }
        });
        process.WaitForExit();
        Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0) throw new Win32Exception(process.ExitCode, "WinGet не завершил команду.");
        return stdout.Result;
    }
}

internal sealed class WinGetClient(IWinGetProcess process)
{
    internal WinGetCatalog Read(CancellationToken token) => Locked(() => ReadCore(token), token);

    private WinGetCatalog ReadCore(CancellationToken token)
    {
        string ReadList() => process.Run(["list", "--source", "winget", "--disable-interactivity"], token);
        try { return WinGetCatalog.Parse(ReadList()); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == -1978335231)
        {
            token.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(500));
            token.ThrowIfCancellationRequested();
            return WinGetCatalog.Parse(ReadList());
        }
    }

    internal void Change(WinGetTarget target, bool remove, Func<CancellationToken, DiscoveryMachine> readMachine,
        CancellationToken token)
    {
        Locked(() =>
        {
            var catalog = ReadCore(token);
            var machine = readMachine(token);
            var fresh = DesktopSource.Read(machine, catalog, token).Where(item => item.Target == target).ToArray();
            if (machine.RegistryIncomplete || fresh.Length != 1 || (!remove && fresh[0].Comparison != VersionComparison.Update))
                throw new InvalidOperationException("Состав или версии установок изменились. Повторите поиск.");

            token.ThrowIfCancellationRequested();
            return process.Run([remove ? "uninstall" : "upgrade", "--id", target.Id, "--exact", "--source", "winget",
                "--scope", target.Scope, "--version", remove ? target.Installed : target.Available,
                "--disable-interactivity"], CancellationToken.None);
        }, token);
    }

    private static T Locked<T>(Func<T> action, CancellationToken token)
    {
        using var mutex = new Mutex(false, @"Local\AIUpdater.Winget");
        int result;
        try { result = WaitHandle.WaitAny([token.WaitHandle, mutex], TimeSpan.FromMinutes(2)); }
        catch (AbandonedMutexException) { result = 1; }
        if (result == WaitHandle.WaitTimeout) throw new TimeoutException("WinGet занят другой проверкой.");
        if (result == 0) throw new OperationCanceledException(token);
        try
        {
            token.ThrowIfCancellationRequested();
            return action();
        }
        finally { mutex.ReleaseMutex(); }
    }
}
