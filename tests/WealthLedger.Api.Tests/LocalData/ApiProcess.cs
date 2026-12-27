using System.Diagnostics;
using System.Text;

namespace WealthLedger.Api.Tests.LocalData;

/// <summary>
/// One real API host over explicit synthetic paths, with its captured output.
/// </summary>
internal sealed class ApiProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _standardOutput = new();
    private readonly StringBuilder _standardError = new();
    private readonly object _outputLock = new();
    private readonly TaskCompletionSource<string> _listeningUrl =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private ApiProcess(Process process)
    {
        _process = process;
    }

    internal string CombinedOutput
    {
        get
        {
            lock (_outputLock)
            {
                return _standardOutput + Environment.NewLine
                    + _standardError;
            }
        }
    }

    internal static ApiProcess Start(
        string databasePath,
        string backupDirectory,
        params string[] additionalArguments)
    {
        var apiAssemblyPath = typeof(Program).Assembly.Location;
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(apiAssemblyPath)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(apiAssemblyPath);
        startInfo.ArgumentList.Add(
            $"--Storage:DatabasePath={Path.GetFullPath(databasePath)}");
        startInfo.ArgumentList.Add(
            $"--Backup:Directory={Path.GetFullPath(backupDirectory)}");

        foreach (var argument in additionalArguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Testing";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };
        var result = new ApiProcess(process);
        process.OutputDataReceived += result.OnOutput;
        process.ErrorDataReceived += result.OnError;

        if (!process.Start())
        {
            throw new InvalidOperationException("The API process did not start.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return result;
    }

    internal async Task<string> WaitForListeningUrlAsync()
    {
        /*
         * The former 20-second limit expired intermittently when the
         * full solution ran under heavy file load, where measured starts
         * reached 14 seconds. This bounds the wait only: a host that
         * never listens still fails the test.
         */
        using var timeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(60));
        var exitTask = _process.WaitForExitAsync(timeout.Token);
        var completed = await Task.WhenAny(_listeningUrl.Task, exitTask);

        if (completed == _listeningUrl.Task)
        {
            return await _listeningUrl.Task;
        }

        if (exitTask.IsCanceled)
        {
            throw new TimeoutException(
                $"The API did not listen in time. Output: {CombinedOutput}");
        }

        await exitTask;
        throw new InvalidOperationException(
            $"The API exited before listening. Output: {CombinedOutput}");
    }

    internal async Task<int> WaitForExitAsync()
    {
        using var timeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(20));
        await _process.WaitForExitAsync(timeout.Token);
        _process.WaitForExit();
        return _process.ExitCode;
    }

    internal async Task StopAsync()
    {
        if (_process.HasExited)
        {
            return;
        }

        _process.Kill(entireProcessTree: true);
        await _process.WaitForExitAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _process.Dispose();
    }

    private void OnOutput(object sender, DataReceivedEventArgs eventArgs)
    {
        if (eventArgs.Data is null)
        {
            return;
        }

        lock (_outputLock)
        {
            _standardOutput.AppendLine(eventArgs.Data);
        }

        const string marker = "Now listening on: ";
        var markerIndex = eventArgs.Data.IndexOf(
            marker,
            StringComparison.Ordinal);

        if (markerIndex >= 0)
        {
            _listeningUrl.TrySetResult(
                eventArgs.Data[(markerIndex + marker.Length)..].Trim());
        }
    }

    private void OnError(object sender, DataReceivedEventArgs eventArgs)
    {
        if (eventArgs.Data is null)
        {
            return;
        }

        lock (_outputLock)
        {
            _standardError.AppendLine(eventArgs.Data);
        }
    }
}
