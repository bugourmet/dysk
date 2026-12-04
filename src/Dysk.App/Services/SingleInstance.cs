using System.IO.Pipes;

namespace Dysk.App.Services;

/// <summary>Named mutex + pipe: a second launch asks the first to show its window, then exits.</summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\Dysk.SingleInstance";
    private const string PipeName = "Dysk.Activate";
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cts = new();

    public SingleInstance()
    {
        _mutex = new Mutex(true, MutexName, out var created);
        IsFirst = created;
    }

    public bool IsFirst { get; }

    public event Action? ActivationRequested;

    public void Listen() => _ = Task.Run(async () =>
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1);
                await server.WaitForConnectionAsync(_cts.Token);
                ActivationRequested?.Invoke();
            }
            catch (OperationCanceledException) { return; }
            catch (IOException) { }
        }
    });

    public static void SignalFirst()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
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
