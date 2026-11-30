using System.Text.Json.Serialization;

namespace ChatApp.Models;

/// <summary>
/// Sohbet sisteminde iletilen mesajın türünü belirtir.
/// </summary>
public enum MessageType
{
    Chat,
    System,
    Join,
    Leave
}

/// <summary>
/// İstemci ve sunucu arasında taşınan sohbet mesajını temsil eden model sınıfı.
/// </summary>
public class ChatMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string SenderName { get; set; } = string.Empty;

    public string Content { get; set; } = string.Empty;

    public DateTime Timestamp { get; set; } = DateTime.Now;

    public MessageType Type { get; set; } = MessageType.Chat;

    [JsonIgnore]
    public string FormattedTimestamp => $"[{Timestamp:HH:mm:ss}]";

    [JsonIgnore]
    public string FormattedTimeOnly => Timestamp.ToString("HH:mm:ss");

    [JsonIgnore]
    public bool IsSystemMessage => Type != MessageType.Chat;

    [JsonIgnore]
    public bool IsOwnMessage { get; set; }

    [JsonIgnore]
    public bool IsOtherMessage => Type == MessageType.Chat && !IsOwnMessage;

    [JsonIgnore]
    public string DisplayText => $"{FormattedTimestamp} {SenderName}: {Content}";

    public ChatMessage()
    {
    }

    public ChatMessage(string senderName, string content, MessageType type = MessageType.Chat)
    {
        SenderName = senderName;
        Content = content;
        Type = type;
        Timestamp = DateTime.Now;
    }

    public override string ToString() => DisplayText;
}
