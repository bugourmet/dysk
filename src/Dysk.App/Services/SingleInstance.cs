using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace Dysk.App.Services;

/// <summary>Named mutex + pipe: a second launch asks the first to show its window, then exits.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipe;
    private readonly CancellationTokenSource _cts = new();

    /// <param name="dataDir">DYSK_DATA_DIR override; a separate data folder is a separate instance (dev/testing).</param>
    public SingleInstance(string? dataDir = null)
    {
        var scope = ScopeName(dataDir);
        _pipe = scope + ".Activate";
        _mutex = new Mutex(true, $@"Local\{scope}.SingleInstance", out var created);
        IsFirst = created;
    }

    public static string ScopeName(string? dataDir)
    {
        if (string.IsNullOrEmpty(dataDir)) return "Dysk";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(dataDir).ToUpperInvariant()));
        return "Dysk." + Convert.ToHexString(hash, 0, 8);
    }

    public bool IsFirst { get; }

    public event Action? ActivationRequested;

    public void Listen() => _ = Task.Run(async () =>
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(_pipe, PipeDirection.In, 1);
                await server.WaitForConnectionAsync(_cts.Token);
                ActivationRequested?.Invoke();
            }
            catch (OperationCanceledException) { return; }
            catch (IOException) { }
        }
    });

    public void SignalFirst()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipe, PipeDirection.Out);
            client.Connect(2000);
        }
        catch (Exception e) when (e is TimeoutException or IOException) { }
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (IsFirst) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
