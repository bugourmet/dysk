using System.IO.Pipes;

namespace Dysk.App.Services;

/// <summary>
/// One Dysk per machine: a Global\ mutex covers every user session and both elevated and non-elevated launches.
/// A second launch asks the first to show its window, then exits. Never scoped by data folder.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    public const string DefaultName = "Dysk";
    public static readonly string DefaultMutexName = $@"Global\{DefaultName}.SingleInstance";

    private readonly Mutex? _mutex;
    private readonly string _pipe;
    private readonly CancellationTokenSource _cts = new();

    /// <param name="name">Lock name; tests pass their own so they don't collide with a running Dysk.</param>
    public SingleInstance(string name = DefaultName)
    {
        _pipe = name + ".Activate";
        try
        {
            _mutex = new Mutex(true, $@"Global\{name}.SingleInstance", out var created);
            IsFirst = created;
        }
        catch (UnauthorizedAccessException)
        {
            IsFirst = false; // exists, owned by an elevated instance we can't open
        }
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
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (IsFirst) _mutex!.ReleaseMutex();
        _mutex?.Dispose();
    }
}
