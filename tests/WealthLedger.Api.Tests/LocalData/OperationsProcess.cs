using System.Diagnostics;
using System.Reflection;

namespace WealthLedger.Api.Tests.LocalData;

/// <summary>
/// Runs one command of the real operations program over explicit synthetic
/// paths, the same way the Operations process tests start it.
/// </summary>
internal static class OperationsProcess
{
    private static readonly string AssemblyPath = Path.GetFullPath(
        typeof(OperationsProcess).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(metadata => metadata.Key == "OperationsAssembly")
            .Value!);

    /// <returns>The standard output of a command that succeeded.</returns>
    internal static async Task<string> RunAsync(
        string databasePath,
        string backupDirectory,
        string successMarker,
        params string[] command)
    {
        Assert.True(File.Exists(AssemblyPath), "The operations program was not built.");
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(databasePath)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in new[] { AssemblyPath }
                     .Concat(command)
                     .Concat(
                     [
                         $"--Storage:DatabasePath={databasePath}",
                         $"--Backup:Directory={backupDirectory}",
                         "--Backup:DestinationSeparationConfirmed=true",
                         "--Backup:DestinationEncryptionConfirmed=true",
                         "--Environment=Testing"
                     ]))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("The operations process did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The operations process did not exit in time.");
        }

        Assert.True(
            process.ExitCode == 0 && string.IsNullOrWhiteSpace(await error),
            $"Exit {process.ExitCode}. OUT: {await output} ERR: {await error}");
        Assert.Contains($"SUCCESS {successMarker}", await output, StringComparison.Ordinal);

        return await output;
    }

    /// <summary>Reads one <c>Label: value</c> line of a command's output.</summary>
    internal static string ReadValue(string output, string label)
        => output
            .Split('\n', StringSplitOptions.TrimEntries)
            .Single(line => line.StartsWith($"{label}: ", StringComparison.Ordinal))
            [(label.Length + 2)..];
}
