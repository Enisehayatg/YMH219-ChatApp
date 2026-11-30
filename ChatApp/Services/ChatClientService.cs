using System.Net.Sockets;
using ChatApp.Models;

namespace ChatApp.Services;

/// <summary>
/// System.Net.Sockets (TcpClient) kullanarak bir sohbet sunucusuna bağlanan istemci servisi.
/// </summary>
public class ChatClientService : IDisposable
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private TcpClient? _tcpClient;
    private NetworkStream? _stream;
    private CancellationTokenSource? _cts;
    private Task? _receiveLoopTask;
    private bool _disposed;

    public bool IsConnected => !_disposed && (_tcpClient?.Connected ?? false);

    public string Username { get; private set; } = string.Empty;

    public string ServerHost { get; private set; } = string.Empty;

    public int ServerPort { get; private set; }

    public event Action? Connected;
    public event Action? Disconnected;
    public event Action<ChatMessage>? MessageReceived;
    public event Action<string>? StatusChanged;
    public event Action<string>? ErrorOccurred;

    /// <summary>
    /// Belirtilen sunucu adresi ve portuna TCP bağlantısı kurar ve kullanıcı adını bildirir.
    /// Sunucu kapalıysa veya bağlantı başarısız olursa çökmeden hata mesajı üretir ve false döner.
    /// </summary>
    public async Task<bool> ConnectAsync(
        string host,
        int port,
        string username,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (IsConnected)
        {
            OnStatusChanged($"Zaten {ServerHost}:{ServerPort} sunucusuna bağlısınız.");
            return true;
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            OnErrorOccurred("Sunucu IP adresi boş olamaz.");
            return false;
        }

        if (port is < 1 or > 65535)
        {
            OnErrorOccurred("Geçersiz port numarası. Port 1 ile 65535 arasında olmalıdır.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(username))
        {
            OnErrorOccurred("Lütfen bağlanmadan önce bir kullanıcı adı girin.");
            return false;
        }

        string trimmedHost = host.Trim();
        string trimmedUser = username.Trim();

        TcpClient? client = null;
        try
        {
            client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

            await client.ConnectAsync(trimmedHost, port, timeoutCts.Token).ConfigureAwait(false);

            _tcpClient = client;
            _stream = client.GetStream();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            ServerHost = trimmedHost;
            ServerPort = port;
            Username = trimmedUser;

            var joinMessage = new ChatMessage(trimmedUser, $"{trimmedUser} bağlandı.", MessageType.Join);
            await MessageFraming.WriteMessageAsync(_stream, joinMessage, _sendLock, _cts.Token)
                .ConfigureAwait(false);

            OnStatusChanged($"{trimmedHost}:{port} sunucusuna '{trimmedUser}' olarak bağlanıldı.");
            OnConnected();

            _receiveLoopTask = Task.Run(() => ReceiveMessagesLoopAsync(_cts.Token));
            return true;
        }
        catch (OperationCanceledException)
        {
            client?.Dispose();
            CleanupConnection();
            OnErrorOccurred($"Sunucuya bağlanma zaman aşımına uğradı ({trimmedHost}:{port}).");
            return false;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            client?.Dispose();
            CleanupConnection();
            OnErrorOccurred($"Sunucuya bağlanılamadı ({trimmedHost}:{port}). Sunucu kapalı veya port hatalı olabilir.");
            return false;
        }
        catch (SocketException ex)
        {
            client?.Dispose();
            CleanupConnection();
            OnErrorOccurred($"Bağlantı hatası ({trimmedHost}:{port}): {ex.Message}");
            return false;
        }
        catch (Exception ex)
        {
            client?.Dispose();
            CleanupConnection();
            OnErrorOccurred($"Bağlanırken beklenmeyen hata: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Aktif sunucu bağlantısını güvenli şekilde kapatır.
    /// </summary>
    public async Task DisconnectAsync()
    {
        if (_tcpClient is null && _stream is null)
        {
            return;
        }

        try
        {
            _cts?.Cancel();
            _stream?.Close();
            _tcpClient?.Close();

            if (_receiveLoopTask is not null)
            {
                await _receiveLoopTask.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Beklenen iptal durumu.
        }
        catch (Exception ex)
        {
            OnErrorOccurred($"Bağlantı kapatılırken hata oluştu: {ex.Message}");
        }
        finally
        {
            CleanupConnection();
            OnStatusChanged("Sunucu bağlantısı kesildi.");
            OnDisconnected();
        }
    }

    /// <summary>
    /// Sunucuya yeni bir sohbet mesajı gönderir.
    /// </summary>
    public async Task<bool> SendMessageAsync(string content, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!IsConnected || _stream is null)
        {
            OnErrorOccurred("Mesaj göndermek için önce sunucuya bağlanmalısınız.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            OnErrorOccurred("Boş mesaj gönderilemez.");
            return false;
        }

        try
        {
            var message = new ChatMessage(Username, content.Trim(), MessageType.Chat);
            await MessageFraming.WriteMessageAsync(_stream, message, _sendLock, cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            OnErrorOccurred("Mesaj gönderilemedi: Sunucu bağlantısı koptu.");
            await HandleUnexpectedDisconnectAsync().ConfigureAwait(false);
            return false;
        }
        catch (Exception ex)
        {
            OnErrorOccurred($"Mesaj gönderme hatası: {ex.Message}");
            return false;
        }
    }

    private async Task ReceiveMessagesLoopAsync(CancellationToken cancellationToken)
    {
        bool unexpectedDisconnect = false;

        try
        {
            while (!cancellationToken.IsCancellationRequested && _stream is not null)
            {
                ChatMessage? message = await MessageFraming.ReadMessageAsync(_stream, cancellationToken)
                    .ConfigureAwait(false);

                if (message is null)
                {
                    unexpectedDisconnect = true;
                    break;
                }

                OnMessageReceived(message);
            }
        }
        catch (OperationCanceledException)
        {
            // Kullanıcı tarafından DisconnectAsync ile iptal edildi.
        }
        catch (ObjectDisposedException)
        {
            // Akış kapatıldı.
        }
        catch (Exception ex) when (ex is IOException or SocketException or EndOfStreamException)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                unexpectedDisconnect = true;
                OnErrorOccurred("Sunucu ile bağlantı aniden koptu.");
            }
        }
        catch (Exception ex)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                unexpectedDisconnect = true;
                OnErrorOccurred($"Veri alımı sırasında hata oluştu: {ex.Message}");
            }
        }
        finally
        {
            if (unexpectedDisconnect && !cancellationToken.IsCancellationRequested)
            {
                await HandleUnexpectedDisconnectAsync().ConfigureAwait(false);
            }
        }
    }

    private Task HandleUnexpectedDisconnectAsync()
    {
        CleanupConnection();
        OnStatusChanged("Sunucu bağlantısı kesildi.");
        OnDisconnected();
        return Task.CompletedTask;
    }

    private void CleanupConnection()
    {
        _cts?.Dispose();
        _cts = null;

        try
        {
            _stream?.Dispose();
        }
        catch
        {
            // Temizleme hatasını yoksay.
        }

        try
        {
            _tcpClient?.Dispose();
        }
        catch
        {
            // Temizleme hatasını yoksay.
        }

        _stream = null;
        _tcpClient = null;
        _receiveLoopTask = null;
    }

    protected virtual void OnConnected() => Connected?.Invoke();
    protected virtual void OnDisconnected() => Disconnected?.Invoke();
    protected virtual void OnMessageReceived(ChatMessage message) => MessageReceived?.Invoke(message);
    protected virtual void OnStatusChanged(string status) => StatusChanged?.Invoke(status);
    protected virtual void OnErrorOccurred(string error) => ErrorOccurred?.Invoke(error);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts?.Cancel();
        CleanupConnection();
        _sendLock.Dispose();
        GC.SuppressFinalize(this);
    }
}
