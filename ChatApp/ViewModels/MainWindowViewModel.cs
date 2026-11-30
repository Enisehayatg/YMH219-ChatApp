using System.Collections.ObjectModel;
using Avalonia.Threading;
using ChatApp.Models;
using ChatApp.Services;

namespace ChatApp.ViewModels;

/// <summary>
/// Ana pencere için Sunucu ve İstemci modlarını, canlı sohbet akışını ve durum çubuğunu yöneten ViewModel.
/// </summary>
public class MainWindowViewModel : ViewModelBase, IDisposable
{
    private readonly Action<Action> _dispatchToUi;
    private readonly HashSet<Guid> _seenMessageIds = new();

    private string _serverPortText = "5000";
    private bool _isServerRunning;

    private string _clientHost = "127.0.0.1";
    private string _clientPortText = "5000";
    private string _username = string.Empty;
    private bool _isClientConnected;
    private bool _isConnecting;
    private string _outgoingMessage = string.Empty;

    private string _statusMessage = "Hazır. Sunucu başlatabilir veya bir sunucuya bağlanabilirsiniz.";
    private bool _isErrorStatus;

    public ChatServerService ServerService { get; }

    public ChatClientService ClientService { get; }

    public ObservableCollection<ClientSession> ConnectedClients { get; } = new();

    public ObservableCollection<ChatMessage> Messages { get; } = new();

    public string WindowTitle => "YMH219 - İstemci/Sunucu Chat Uygulaması";

    public string ServerPortText
    {
        get => _serverPortText;
        set => SetProperty(ref _serverPortText, value);
    }

    public bool IsServerRunning
    {
        get => _isServerRunning;
        private set
        {
            if (SetProperty(ref _isServerRunning, value))
            {
                OnPropertyChanged(nameof(ServerStatusText));
                StartServerCommand.RaiseCanExecuteChanged();
                StopServerCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ServerStatusText =>
        IsServerRunning ? $"Çalışıyor (Port {ServerService.Port})" : "Kapalı";

    public string ClientHost
    {
        get => _clientHost;
        set => SetProperty(ref _clientHost, value);
    }

    public string ClientPortText
    {
        get => _clientPortText;
        set => SetProperty(ref _clientPortText, value);
    }

    public string Username
    {
        get => _username;
        set => SetProperty(ref _username, value);
    }

    public bool IsClientConnected
    {
        get => _isClientConnected;
        private set
        {
            if (SetProperty(ref _isClientConnected, value))
            {
                OnPropertyChanged(nameof(ClientStatusText));
                ConnectCommand.RaiseCanExecuteChanged();
                DisconnectCommand.RaiseCanExecuteChanged();
                SendMessageCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsConnecting
    {
        get => _isConnecting;
        private set
        {
            if (SetProperty(ref _isConnecting, value))
            {
                OnPropertyChanged(nameof(ClientStatusText));
                ConnectCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ClientStatusText => IsClientConnected
        ? $"Bağlı ({ClientService.Username} @ {ClientService.ServerHost}:{ClientService.ServerPort})"
        : (IsConnecting ? "Bağlanıyor..." : "Bağlı Değil");

    public string OutgoingMessage
    {
        get => _outgoingMessage;
        set => SetProperty(ref _outgoingMessage, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsErrorStatus
    {
        get => _isErrorStatus;
        private set => SetProperty(ref _isErrorStatus, value);
    }

    public AsyncRelayCommand StartServerCommand { get; }
    public AsyncRelayCommand StopServerCommand { get; }
    public AsyncRelayCommand ConnectCommand { get; }
    public AsyncRelayCommand DisconnectCommand { get; }
    public AsyncRelayCommand SendMessageCommand { get; }

    public MainWindowViewModel()
        : this(new ChatServerService(), new ChatClientService(), action => Dispatcher.UIThread.Post(action))
    {
    }

    public MainWindowViewModel(
        ChatServerService serverService,
        ChatClientService clientService,
        Action<Action>? dispatchToUi = null)
    {
        ServerService = serverService ?? throw new ArgumentNullException(nameof(serverService));
        ClientService = clientService ?? throw new ArgumentNullException(nameof(clientService));
        _dispatchToUi = dispatchToUi ?? (action => action());

        StartServerCommand = new AsyncRelayCommand(StartServerAsync, () => !IsServerRunning);
        StopServerCommand = new AsyncRelayCommand(StopServerAsync, () => IsServerRunning);
        ConnectCommand = new AsyncRelayCommand(ConnectAsync, () => !IsClientConnected && !IsConnecting);
        DisconnectCommand = new AsyncRelayCommand(DisconnectAsync, () => IsClientConnected);
        SendMessageCommand = new AsyncRelayCommand(SendMessageAsync, () => IsClientConnected);

        SubscribeToEvents();
    }

    private void SubscribeToEvents()
    {
        ServerService.ClientConnected += session => _dispatchToUi(() =>
        {
            if (!ConnectedClients.Contains(session))
            {
                ConnectedClients.Add(session);
            }
        });

        ServerService.ClientDisconnected += session => _dispatchToUi(() =>
        {
            ConnectedClients.Remove(session);
        });

        ServerService.MessageReceived += message => _dispatchToUi(() => AddMessageIfNew(message));
        ServerService.StatusChanged += status => _dispatchToUi(() => SetStatus(status, isError: false));
        ServerService.ErrorOccurred += error => _dispatchToUi(() => SetStatus(error, isError: true));

        ClientService.Connected += () => _dispatchToUi(() =>
        {
            IsClientConnected = true;
            IsConnecting = false;
        });

        ClientService.Disconnected += () => _dispatchToUi(() =>
        {
            IsClientConnected = false;
            IsConnecting = false;
        });

        ClientService.MessageReceived += message => _dispatchToUi(() => AddMessageIfNew(message));
        ClientService.StatusChanged += status => _dispatchToUi(() => SetStatus(status, isError: false));
        ClientService.ErrorOccurred += error => _dispatchToUi(() =>
        {
            IsConnecting = false;
            SetStatus(error, isError: true);
        });
    }

    private async Task StartServerAsync()
    {
        if (!TryParsePort(ServerPortText, out int port))
        {
            SetStatus("Geçersiz sunucu portu. Lütfen 1 ile 65535 arasında bir sayı girin.", isError: true);
            return;
        }

        bool started = await ServerService.StartAsync(port);
        IsServerRunning = started;
    }

    private async Task StopServerAsync()
    {
        await ServerService.StopAsync();
        ConnectedClients.Clear();
        IsServerRunning = false;
    }

    private async Task ConnectAsync()
    {
        if (!TryParsePort(ClientPortText, out int port))
        {
            SetStatus("Geçersiz istemci portu. Lütfen 1 ile 65535 arasında bir sayı girin.", isError: true);
            return;
        }

        if (string.IsNullOrWhiteSpace(ClientHost))
        {
            SetStatus("Sunucu IP adresi boş olamaz.", isError: true);
            return;
        }

        if (string.IsNullOrWhiteSpace(Username))
        {
            SetStatus("Lütfen bağlanmadan önce bir kullanıcı adı girin.", isError: true);
            return;
        }

        IsConnecting = true;
        SetStatus($"{ClientHost.Trim()}:{port} sunucusuna bağlanılıyor...", isError: false);

        bool connected = await ClientService.ConnectAsync(ClientHost, port, Username);
        IsClientConnected = connected;
        IsConnecting = false;
    }

    private async Task DisconnectAsync()
    {
        await ClientService.DisconnectAsync();
        IsClientConnected = false;
    }

    private async Task SendMessageAsync()
    {
        if (string.IsNullOrWhiteSpace(OutgoingMessage))
        {
            SetStatus("Göndermek için bir mesaj yazın.", isError: true);
            return;
        }

        string textToSend = OutgoingMessage;
        bool sent = await ClientService.SendMessageAsync(textToSend);
        if (sent)
        {
            OutgoingMessage = string.Empty;
        }
    }

    private void AddMessageIfNew(ChatMessage message)
    {
        if (_seenMessageIds.Add(message.Id))
        {
            if (message.Type == MessageType.Chat &&
                ClientService.IsConnected &&
                string.Equals(message.SenderName, ClientService.Username, StringComparison.OrdinalIgnoreCase))
            {
                message.IsOwnMessage = true;
            }

            Messages.Add(message);
        }
    }

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        IsErrorStatus = isError;
    }

    private static bool TryParsePort(string? portText, out int port)
    {
        return int.TryParse(portText?.Trim(), out port) && port is >= 1 and <= 65535;
    }

    public void Dispose()
    {
        ClientService.Dispose();
        ServerService.Dispose();
        GC.SuppressFinalize(this);
    }
}
