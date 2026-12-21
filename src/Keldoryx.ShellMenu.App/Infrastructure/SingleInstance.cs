using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Keldoryx.ShellMenu.App.Infrastructure;

/// <summary>Kullanıcı oturumu başına tek örnek: Mutex + yalnızca aynı kullanıcıya açık adlandırılmış kanal.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();

    public SingleInstance(string id)
    {
        string sid = WindowsIdentity.GetCurrent().User?.Value ?? "user";
        string session = System.Diagnostics.Process.GetCurrentProcess().SessionId.ToString();
        _pipeName = $"{id}.{sid}.{session}";
        _mutex = new Mutex(true, $@"Local\{id}.{sid}", out bool created);
        IsPrimary = created;
    }

    public bool IsPrimary { get; }

    public event Action<string[]>? ArgumentsReceived;

    public bool ForwardToPrimary(string[] args)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect(500);
                byte[] payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(args));
                client.Write(payload);
                client.Flush();
                return true;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                Thread.Sleep(150);
            }
        }
        return false;
    }

    public void StartListening() => _ = Task.Run(ListenLoop);

    private async Task ListenLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_cts.Token);
                using var ms = new MemoryStream();
                await server.CopyToAsync(ms, _cts.Token);
                string[]? args = JsonSerializer.Deserialize<string[]>(ms.ToArray());
                if (args is not null) ArgumentsReceived?.Invoke(args);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is IOException or JsonException) { await Task.Delay(100); }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (IsPrimary) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
