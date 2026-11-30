using Avalonia;

namespace ChatApp;

/// <summary>
/// Uygulamanın giriş noktası. Avalonia UI yaşam döngüsünü başlatır.
/// </summary>
internal sealed class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
