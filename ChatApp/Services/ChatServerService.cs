using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using ChatApp.Models;

namespace ChatApp.Services;

/// <summary>
/// System.Net.Sockets (TcpListener) kullanarak gelen istemci bağlantılarını yöneten sunucu servisi.
/// </summary>
public class ChatServerService : IDisposable
{
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoopTask;
    private readonly ConcurrentDictionary<Guid, ClientSession> _sessions = new();
    private bool _disposed;

    public bool IsRunning { get; private set; }

    public int Port { get; private set; }

    public IReadOnlyCollection<ClientSession> ActiveSessions =>
        _sessions.Values.ToArray();

    public event Action<ClientSession>? ClientConnected;
    public event Action<ClientSession>? ClientDisconnected;
    public event Action<ChatMessage>? MessageReceived;
    public event Action<string>? StatusChanged;
    public event Action<string>? ErrorOccurred;

    /// <summary>
    /// Belirtilen port üzerinde TCP sunucusunu başlatır.
    /// Port doluysa veya geçersizse uygulama çökmeden hata bildirir ve false döner.
    /// </summary>
    public Task<bool> StartAsync(int port, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (IsRunning)
        {
            OnStatusChanged($"Sunucu zaten {Port} portunda çalışıyor.");
            return Task.FromResult(true);
        }

        if (port is < 1 or > 65535)
        {
            OnErrorOccurred("Geçersiz port numarası. Port 1 ile 65535 arasında olmalıdır.");
            return Task.FromResult(false);
        }

        try
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _listener = new TcpListener(IPAddress.Any, port);
            _listener.Start();

            Port = port;
            IsRunning = true;
            OnStatusChanged($"Sunucu {port} portunda başlatıldı. İstemci bağlantıları bekleniyor...");

            _acceptLoopTask = Task.Run(() => AcceptClientsLoopAsync(_cts.Token));
            return Task.FromResult(true);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            CleanupListener();
            OnErrorOccurred($"Port {port} zaten kullanımda. Lütfen başka bir port seçin.");
            return Task.FromResult(false);
        }
        catch (SocketException ex)
        {
            CleanupListener();
            OnErrorOccurred($"Sunucu başlatılırken ağ hatası oluştu: {ex.Message}");
            return Task.FromResult(false);
        }
        catch (Exception ex)
        {
            CleanupListener();
            OnErrorOccurred($"Sunucu başlatılamadı: {ex.Message}");
            return Task.FromResult(false);
        }
    }

    /// <summary>
    /// Çalışan TCP sunucusunu ve tüm aktif istemci oturumlarını güvenli şekilde sonlandırır.
    /// </summary>
    public async Task StopAsync()
    {
        if (!IsRunning && _listener is null)
        {
            return;
        }

        IsRunning = false;

        try
        {
            _cts?.Cancel();
            _listener?.Stop();

            if (_acceptLoopTask is not null)
            {
                await _acceptLoopTask.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Beklenen iptal durumu.
        }
        catch (Exception ex)
        {
            OnErrorOccurred($"Sunucu durdurulurken hata oluştu: {ex.Message}");
        }
        finally
        {
            foreach (var session in _sessions.Values)
            {
                if (_sessions.TryRemove(session.SessionId, out var removed))
                {
                    removed.Dispose();
                    OnClientDisconnected(removed);
                }
            }

            CleanupListener();
            OnStatusChanged("Sunucu durduruldu.");
        }
    }

    /// <summary>
    /// Bağlı tüm istemcilere (isteğe bağlı olarak gönderen hariç) mesaj yayınlar.
    /// Gönderim hatası alınan kopmuş oturumları temizler.
    /// </summary>
    public async Task BroadcastMessageAsync(
        ChatMessage message,
        Guid? excludeSessionId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        foreach (var session in _sessions.Values)
        {
            if (excludeSessionId.HasValue && session.SessionId == excludeSessionId.Value)
            {
                continue;
            }

            try
            {
                if (session.IsConnected)
                {
                    await session.SendAsync(message, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception)
            {
                // İstemci bağlantısı bu sırada koptuysa oturum okuma döngüsü temizleyecektir.
            }
        }
    }

    private async Task AcceptClientsLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && IsRunning && _listener is not null)
        {
            try
            {
                TcpClient tcpClient = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                var session = new ClientSession(tcpClient);
                _ = Task.Run(() => HandleClientAsync(session, cancellationToken), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (!IsRunning || cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                OnErrorOccurred($"Yeni istemci kabul edilirken hata oluştu: {ex.Message}");
            }
        }
    }

    private async Task HandleClientAsync(ClientSession session, CancellationToken cancellationToken)
    {
        bool registered = false;

        try
        {
            while (!cancellationToken.IsCancellationRequested && session.IsConnected)
            {
                ChatMessage? incoming = await session.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                if (incoming is null)
                {
                    break; // İstemci bağlantıyı kapattı.
                }

                if (!registered)
                {
                    if (incoming.Type == MessageType.Join && !string.IsNullOrWhiteSpace(incoming.SenderName))
                    {
                        session.Username = incoming.SenderName.Trim();
                    }
                    else if (!string.IsNullOrWhiteSpace(incoming.SenderName))
                    {
                        session.Username = incoming.SenderName.Trim();
                    }

                    _sessions[session.SessionId] = session;
                    registered = true;
                    OnClientConnected(session);

                    var joinMessage = new ChatMessage(
                        "Sistem",
                        $"{session.Username} ({session.RemoteEndPoint}) sohbete katıldı.",
                        MessageType.Join);

                    OnMessageReceived(joinMessage);
                    await BroadcastMessageAsync(joinMessage, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);

                    if (incoming.Type == MessageType.Join)
                    {
                        continue;
                    }
                }

                if (incoming.Type == MessageType.Chat && !string.IsNullOrWhiteSpace(incoming.Content))
                {
                    var outbound = new ChatMessage(session.Username, incoming.Content.Trim(), MessageType.Chat);
                    OnMessageReceived(outbound);
                    await BroadcastMessageAsync(outbound, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Sunucu kapatılıyor.
        }
        catch (ObjectDisposedException)
        {
            // Oturum kapatıldı.
        }
        catch (IOException)
        {
            // İstemci bağlantısı aniden koptu.
        }
        catch (SocketException)
        {
            // İstemci ağ bağlantısı kesildi.
        }
        catch (Exception ex)
        {
            OnErrorOccurred($"'{session.Username}' oturumunda hata: {ex.Message}");
        }
        finally
        {
            if (registered && _sessions.TryRemove(session.SessionId, out _))
            {
                OnClientDisconnected(session);

                if (IsRunning && !cancellationToken.IsCancellationRequested)
                {
                    var leaveMessage = new ChatMessage(
                        "Sistem",
                        $"{session.Username} sohbetten ayrıldı.",
                        MessageType.Leave);

                    OnMessageReceived(leaveMessage);
                    await BroadcastMessageAsync(leaveMessage, cancellationToken: CancellationToken.None)
                        .ConfigureAwait(false);
                }
            }

            session.Dispose();
        }
    }

    private void CleanupListener()
    {
        try
        {
            _listener?.Stop();
        }
        catch
        {
            // Temizleme sırasında oluşabilecek soket hatalarını yoksay.
        }

        _listener = null;
        _cts?.Dispose();
        _cts = null;
        _acceptLoopTask = null;
    }

    protected virtual void OnClientConnected(ClientSession session) => ClientConnected?.Invoke(session);
    protected virtual void OnClientDisconnected(ClientSession session) => ClientDisconnected?.Invoke(session);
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
        IsRunning = false;
        _cts?.Cancel();
        CleanupListener();

        foreach (var session in _sessions.Values)
        {
            session.Dispose();
        }

        _sessions.Clear();
        GC.SuppressFinalize(this);
    }
}
