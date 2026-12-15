using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace RoboGUI.Core.Robocopy;

public sealed record RobocopyRunResult(int ExitCode, bool Cancelled, string Summary)
{
    public bool Success => !Cancelled && ExitCodeInterpreter.IsSuccess(ExitCode);
}

/// <summary>启动 robocopy 进程、逐行回传输出，并轮询进程 I/O 写入字节数。取消时杀掉整个进程树。</summary>
public sealed class RobocopyRunner
{
    private static readonly Encoding ConsoleEncoding = CreateConsoleEncoding();

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessIoCounters(IntPtr processHandle, out IoCounters ioCounters);

    public async Task<RobocopyRunResult> RunAsync(
        RobocopyCommand command,
        Action<string>? onLine = null,
        Action<long>? onWriteBytes = null,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "robocopy.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = ConsoleEncoding,
            StandardErrorEncoding = ConsoleEncoding,
        };

        foreach (var argument in command.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                onLine?.Invoke(e.Data);
            }
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                onLine?.Invoke(e.Data);
            }
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var pollCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pollTask = onWriteBytes is null
            ? Task.CompletedTask
            : PollWriteBytesAsync(process, onWriteBytes, pollCts.Token);

        await using var registration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception)
            {
                // 进程可能已经自行退出
            }
        });

        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);

        // 等待异步输出回调全部排空
        process.WaitForExit();

        pollCts.Cancel();
        try
        {
            await pollTask.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 轮询失败不影响拷贝结果
        }

        var cancelled = cancellationToken.IsCancellationRequested;
        var exitCode = SafeExitCode(process);

        var summary = cancelled
            ? "已取消（可能有文件只写了一半，建议重新执行一次）"
            : $"退出码 {exitCode}：{ExitCodeInterpreter.Describe(exitCode)}";

        return new RobocopyRunResult(exitCode, cancelled, summary);
    }

    private static async Task PollWriteBytesAsync(Process process, Action<long> report, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (process.HasExited)
                {
                    break;
                }

                if (GetProcessIoCounters(process.Handle, out var counters))
                {
                    report((long)counters.WriteTransferCount);
                }
            }
            catch (Exception)
            {
                break;
            }

            try
            {
                await Task.Delay(200, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static int SafeExitCode(Process process)
    {
        try
        {
            return process.ExitCode;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    private static Encoding CreateConsoleEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch (Exception)
        {
            return Encoding.UTF8;
        }
    }
}
