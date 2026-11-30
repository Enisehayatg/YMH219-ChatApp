using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ChatApp.Models;

namespace ChatApp.Services;

/// <summary>
/// NetworkStream üzerinden uzunluk ön-ekli (4-byte big-endian) UTF-8 JSON mesaj çerçeveleme yardımcısı.
/// </summary>
internal static class MessageFraming
{
    private const int MaxFrameSizeBytes = 1024 * 1024; // 1 MB güvenlik sınırı

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Bir ChatMessage nesnesini uzunluk ön-ekli JSON çerçevesi olarak ağ akışına yazar.
    /// </summary>
    public static async Task WriteMessageAsync(
        NetworkStream stream,
        ChatMessage message,
        SemaphoreSlim sendLock,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(sendLock);

        byte[] payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message, JsonOptions));
        if (payload.Length > MaxFrameSizeBytes)
        {
            throw new InvalidOperationException("Mesaj boyutu izin verilen sınırı aşıyor.");
        }

        byte[] packet = new byte[4 + payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(0, 4), payload.Length);
        payload.CopyTo(packet.AsSpan(4));

        await sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(packet, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            sendLock.Release();
        }
    }

    /// <summary>
    /// Ağ akışından tek bir ChatMessage çerçevesi okur. Karşı taraf bağlantıyı temizce kapattıysa null döner.
    /// </summary>
    public static async Task<ChatMessage?> ReadMessageAsync(
        NetworkStream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] lengthBuffer = new byte[4];
        int totalRead = 0;

        while (totalRead < 4)
        {
            int bytesRead = await stream.ReadAsync(
                lengthBuffer.AsMemory(totalRead, 4 - totalRead),
                cancellationToken).ConfigureAwait(false);

            if (bytesRead == 0)
            {
                if (totalRead == 0)
                {
                    return null; // Karşı taraf bağlantıyı temiz bir şekilde kapattı.
                }

                throw new EndOfStreamException("Bağlantı mesaj başlığı okunurken kesildi.");
            }

            totalRead += bytesRead;
        }

        int payloadLength = BinaryPrimitives.ReadInt32BigEndian(lengthBuffer);
        if (payloadLength <= 0 || payloadLength > MaxFrameSizeBytes)
        {
            throw new InvalidDataException($"Geçersiz mesaj çerçeve boyutu: {payloadLength}");
        }

        byte[] payloadBuffer = new byte[payloadLength];
        await stream.ReadExactlyAsync(payloadBuffer, cancellationToken).ConfigureAwait(false);

        string json = Encoding.UTF8.GetString(payloadBuffer);
        return JsonSerializer.Deserialize<ChatMessage>(json, JsonOptions);
    }
}
