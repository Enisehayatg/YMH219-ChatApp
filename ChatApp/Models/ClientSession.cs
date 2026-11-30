using System.Net.Sockets;
using ChatApp.Services;

namespace ChatApp.Models;

/// <summary>
/// Sunucuya bağlanan tek bir istemci oturumunu ve TCP bağlantı kaynaklarını temsil eder.
/// </summary>
public class ClientSession : IDisposable
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private bool _disposed;

    public Guid SessionId { get; } = Guid.NewGuid();

    public string Username { get; set; } = "Anonim";

    public TcpClient TcpClient { get; }

    public NetworkStream Stream { get; }

    public string RemoteEndPoint { get; }

    public DateTime ConnectedAt { get; } = DateTime.Now;

    public bool IsConnected => !_disposed && TcpClient.Connected;

    public string DisplayInfo => $"{Username} ({RemoteEndPoint})";

    public ClientSession(TcpClient tcpClient)
    {
        TcpClient = tcpClient ?? throw new ArgumentNullException(nameof(tcpClient));
        Stream = tcpClient.GetStream();
        RemoteEndPoint = tcpClient.Client.RemoteEndPoint?.ToString() ?? "Bilinmiyor";
    }

    /// <summary>
    /// Bu istemci oturumuna bir sohbet mesajını ağ akışı üzerinden güvenli şekilde gönderir.
    /// </summary>
    public async Task SendAsync(ChatMessage message, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(message);

        await MessageFraming.WriteMessageAsync(Stream, message, _sendLock, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Bu istemci oturumundan gelen bir sonraki mesajı okur. Bağlantı kapandıysa null döner.
    /// </summary>
    internal Task<ChatMessage?> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return MessageFraming.ReadMessageAsync(Stream, cancellationToken);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stream.Dispose();
        TcpClient.Dispose();
        _sendLock.Dispose();
        GC.SuppressFinalize(this);
    }
}
