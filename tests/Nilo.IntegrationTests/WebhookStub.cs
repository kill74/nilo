using System.Collections.Concurrent;
using System.Net;

namespace Nilo.IntegrationTests;

/// <summary>Minimal HTTP listener recording webhook POST bodies.</summary>
public sealed class WebhookStub : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stopping = new();

    public WebhookStub(int port)
    {
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Start();
        _ = Task.Run(ServeAsync);
    }

    public ConcurrentQueue<string> Bodies { get; } = new();

    public int StatusToReturn { get; set; } = 200;

    public void Dispose()
    {
        _stopping.Cancel();
        _listener.Stop();
        _listener.Close();
        _stopping.Dispose();
    }

    private async Task ServeAsync()
    {
        while (!_stopping.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().WaitAsync(_stopping.Token);
            }
            catch (Exception ex) when (ex is HttpListenerException or OperationCanceledException or ObjectDisposedException)
            {
                return;
            }

            using StreamReader reader = new(context.Request.InputStream);
            string body = await reader.ReadToEndAsync(_stopping.Token);
            Bodies.Enqueue(body);
            context.Response.StatusCode = StatusToReturn;
            context.Response.Close();
        }
    }
}
