# YMH219 - İstemci-Sunucu Chat Uygulaması

C# ve **.NET 8** kullanılarak **Avalonia UI** ile geliştirilmiş, **macOS** ve **Windows** üzerinde çalışan çapraz platform TCP/IP tabanlı **İstemci-Sunucu Sohbet Uygulaması**.

## Öğrenci Bilgileri

- **Ad Soyad:** Enise Hayat Göğebakan
- **Öğrenci No:** 220541065
- **Ders:** YMH219 - Nesne Tabanlı Programlama

---

## Özellikler

- **Çift Modlu Tek Uygulama:** Aynı pencereden veya birden fazla pencere açarak hem **Sunucu (Server)** başlatılabilir hem de **İstemci (Client)** olarak bağlanılabilir.
- **TCP/IP Sunucu Yönetimi (`TcpListener`):**
  - Port numarası (varsayılan `5000`) üzerinden asenkron (`async/await`) bağlantı kabulü.
  - Bağlı istemcilerin kullanıcı adı ve IP/Port bilgilerini canlı **Bağlı İstemciler** listesinde görüntüleme.
  - Gelen mesajları tüm bağlı istemcilere eşzamanlı yayınlama (**broadcast**).
- **TCP/IP İstemci Yönetimi (`TcpClient`):**
  - Sunucu IP (`127.0.0.1`), Port (`5000`) ve Kullanıcı Adı ile bağlanma, bağlantıyı kesme ve mesaj gönderme (Enter tuşu desteğiyle).
  - 4-byte uzunluk ön-ekli UTF-8 JSON çerçeveleme (`MessageFraming`) ile parçalanma olmadan güvenli mesaj aktarımı.
- **Modern Arayüz ve Sohbet Balonları:**
  - Derin lacivert/antrasit (`#0F172A` / `#1E293B`) kart tasarımı ve canlı durum hap rozetleri (Kapalı: kırmızı `#EF4444`, Aktif/Bağlı: yeşil `#10B981`).
  - Kendi mesajları sağa yaslı mavi balonda, diğer kullanıcı mesajları sola yaslı koyu antrasit balonda, sistem bildirimleri (katıldı/ayrıldı) ortada rozet olarak `[HH:mm:ss]` zaman damgasıyla gösterilir.
- **Kapsamlı Hata Yönetimi (`try-catch`):**
  - Sunucu kapalıyken bağlanma, portun zaten kullanımda olması (`AddressAlreadyInUse`), geçersiz port/IP girişi veya bağlantının aniden kopması gibi durumlarda uygulama çökmeden alt **Durum Çubuğu** üzerinden kullanıcıya anlaşılır hata mesajı gösterir.

---

## OOP Mimarisi ve Klasör Yapısı

```text
YMH219-ChatApp/
├── YMH219-ChatApp.sln
├── .gitignore
├── screenshots/
│   ├── ss1.png
│   └── ss2.png
└── ChatApp/
    ├── ChatApp.csproj
    ├── Program.cs
    ├── App.axaml / App.axaml.cs
    ├── Models/
    │   ├── ChatMessage.cs          # Mesaj modeli, MessageType enum ve balon/saat yardımcıları
    │   └── ClientSession.cs        # Sunucu tarafı istemci oturumu (TcpClient, NetworkStream, IDisposable)
    ├── Services/
    │   ├── MessageFraming.cs       # Uzunluk ön-ekli UTF-8 JSON ağ çerçeveleme yardımcısı
    │   ├── ChatServerService.cs    # TcpListener tabanlı asenkron sunucu ve broadcast servisi
    │   └── ChatClientService.cs    # TcpClient tabanlı asenkron istemci ve dinleme servisi
    ├── ViewModels/
    │   ├── ViewModelBase.cs        # INotifyPropertyChanged taban sınıfı
    │   ├── RelayCommand.cs         # AsyncRelayCommand (ICommand) implementasyonu
    │   └── MainWindowViewModel.cs  # Sunucu, istemci, sohbet akışı ve durum yönetimi
    └── Views/
        ├── MainWindow.axaml        # Modern koyu temalı Avalonia UI arayüzü
        └── MainWindow.axaml.cs     # Enter ile gönderim ve otomatik kaydırma yardımcıları
```

---

## Ekran Görüntüleri

### 1. Aktif Sunucu, Bağlı İstemci ve Sohbet Balonu Görünümü
![Aktif Sunucu ve İstemci Görünümü](screenshots/ss1.png)

### 2. Ayrılma Bildirimi ve Sunucu Durdurulmuş Durum Görünümü
![Ayrılma ve Kapalı Durum Görünümü](screenshots/ss2.png)

---

## Kurulum ve Çalıştırma

### Gereksinimler
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (veya uyumlu .NET SDK; `RollForward=Major` yapılandırması mevcuttur)

### Derleme ve Başlatma

```bash
# Bağımlılıkları geri yükle ve çözümü derle
dotnet restore YMH219-ChatApp.sln
dotnet build YMH219-ChatApp.sln

# Uygulamayı çalıştır
dotnet run --project ChatApp
```

### İki Pencere ile Lokal Test
1. İki ayrı terminal penceresinden `dotnet run --project ChatApp` komutunu çalıştırın.
2. **1. Pencerede** port numarasını girip (örn. `5000` veya `6000`) **Sunucuyu Başlat** butonuna tıklayın.
3. **1. ve/veya 2. Pencerede** Sunucu IP (`127.0.0.1`), aynı Port ve farklı Kullanıcı Adları girerek **Bağlan** butonuna tıklayın.
4. Mesaj kutusundan mesaj göndererek canlı sohbet balonlarını ve bağlı istemciler listesini gözlemleyin.
