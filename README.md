# >_ DesktopIsland (v1.0.0)

**DesktopIsland**, Windows 10/11 için .NET 8 (WPF) ile geliştirilmiş, **retro-modern TUI** estetiğine sahip, odak çalmayan (`WS_EX_NOACTIVATE`) ve düşük kaynak tüketimli masaüstü üst kenar adasıdır.

- **Odak Disiplini:** Medya, HUD, pano ve evcil hayvan kontrollerine tıklarken oyunlardan veya IDE'lerden odak çalmaz; yalnızca metin girişi (Notlar, Takvim hızlı ekleme, evcil hayvan adlandırma) sırasında geçici odak alır ve `Esc` / dış tıklama ile anında bırakır.
- **Tam Ekran Edge-Tuck:** Oyun veya tam ekran video algılandığında pencereyi gizlemek yerine üst kenara 5 px tıklama-geçirgen (`WS_EX_TRANSPARENT`) şerit olarak yaslar; imleci 350 ms üst kenarda bekleterek geçici önizleme yapılabilir.
- **Düşük Kaynak Bütçesi:** Boşta < %1 CPU ve < 80 MB RAM hedefler. Ada `Tucked` veya gizli durumdayken ya da ses sessiz/duraklatılmışken WASAPI Loopback yakalaması, 30 FPS görselleştirici ve evcil hayvan zamanlayıcıları otomatik duraklatılır.

---

## Modüller

| Modül | Açıklama |
|---|---|
| **Medya ve FFT Visualizer** | Windows SMTC üzerinden çalan parçayı, albüm kapağını ve kayan başlığı (`MarqueeTextBlock`) gösterir. NAudio WASAPI Loopback ile 12 bantlı, otomatik kazanç kontrollü (AGC) ve 30 FPS sınırlı canlı ses görselleştiricisi sunar; parça değişimlerinde tam ekranda 2.5 sn pasif önizleme yapar. |
| **Donanım HUD** | Sistem ana ses düzeyi, ses kapatma ve mikrofon susturma kontrolü (NAudio CoreAudio). Klavye/donanım tuşlarıyla yapılan harici değişikliklerde ada 1.8 sn boyunca TUI blok çubuğu HUD'una dönüşür. |
| **Pano (Clipboard)** | Win32 `AddClipboardFormatListener` ile son 20 metin ve görsel kopyasını bellekte tutar (sabitleme, tek tıkla kopyalama, silme, sabitlenmeyenleri temizleme). Görseller dondurulmuş 96 px küçük resim olarak saklanır ve toplam bellek bütçesi (12 MB) ile sınırlandırılır. **Raf** görünümü, adaya sürüklenen dosya ve klasörlerin yolunu (en fazla 50) `%AppData%\DesktopIsland\shelf.json` içinde tutar; dosya sürüklenince ada kompakt moddayken de otomatik açılır, öğeler başka uygulamalara geri sürüklenebilir. |
| **Notlar** | `%AppData%\DesktopIsland\Notes\` klasöründe düz `.md` / `.txt` dosyaları olarak saklanan hızlı notlar. 500 ms gecikmeli otomatik kayıt, yeniden adlandırma ve yol güvenliği koruması içerir. |
| **Pomodoro** | Çalışma, kısa mola ve uzun mola döngülü kaymasız (drift-free) zamanlayıcı. Kompakt adada tek başına veya çalan medya ile yan yana sayaç rozeti olarak görünür; tamamlandığında görsel nabız ve isteğe bağlı sesli uyarı verir. |
| **Google Takvim** | Aylık takvim ızgarası, gün bazlı ajanda ve hızlı etkinlik ekleme. PKCE + `http://127.0.0.1` loopback OAuth 2.0 akışı kullanır; erişim/yenileme belirteçleri Windows DPAPI (`ProtectedData`) ile yerel olarak şifrelenir. |
| **Bildirimler** | Windows bildirim merkezini adaya taşır (varsayılan kapalı, Ayarlar'dan açılır): bildirim gelince ada genişleyip uygulamayı ve içeriği gösterir, Windows bildirim sesini çalar; tıklama uygulamayı açar, sekmede geçmiş listelenir. Etkinken Windows balonları "Rahatsız Etmeyin" ile susturulur ve kapanışta eski ayar geri yüklenir. Tam ekran oyunlarda yalnızca uygulama adı kısa süre ve tıklama-geçirgen görünür. İçerikler diske yazılmaz. |
| **Tamagotchi Evcil Hayvan** | 6 tür (**Kedi, Köpek, Dino, Hayalet, Tilki, Kurbağa**), 24×24 piksellik klasik tek renk LCD çizimleri, 9 animasyon (sevilme dahil), parçacık efektleri, seviye/XP sistemi, Sol/Sağ mini oyunu, müzikle dans ve klasik yeşil LCD / tema uyumlu LCD modu. Çevrimdışı süre azalımı ve `%AppData%\DesktopIsland\pet_state.json` kalıcılığı destekler. Özel PNG/GIF sprite'lar `%AppData%\DesktopIsland\Sprites\` klasörüne bırakılarak kullanılabilir. |

---

## 13 Yerleşik + Özel TUI Tema ve Canlı Saydamlık

Ayarlar penceresinden (`Sistem Tepsisi → Ayarlar`) tüm arayüzü anlık güncelleyen 13 yerleşik terminal paleti veya **Özel (Custom)** renk düzenleyici seçilebilir:

- **Yerleşik Paletler:** Terminal Green, Amber CRT, Cyber Cyan, Dracula, Catppuccin Mocha *(varsayılan)*, Monokai, Tokyo Night, Gruvbox Dark, Nord, One Dark, Solarized Dark, Rosé Pine, Kanagawa Wave.
- **Özel Palet (`#RRGGBB`):** Arka Plan, Yüzey, Çerçeve, Ana Vurgu, İkincil Vurgu ve Metin renkleri doğrudan hex koduyla veya renk seçiciyle özelleştirilebilir.
- **Canlı Saydamlık (%20 – %100):** Opaklık yalnızca arka plan/yüzey alfa kanalına uygulanır; metin, kenarlık ve vurgular her zaman %100 net kalır.

---

## Windows ile Başlatma ve Hata Günlüğü

- **Windows ile Başlat:** Ayarlar penceresindeki **Windows ile başlat** seçeneği yönetici izni gerektirmeden `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`DesktopIsland`) anahtarını günceller.
- **Çökme Günlüğü:** Beklenmeyen UI (`Dispatcher`), `AppDomain` ve `TaskScheduler` hataları zaman damgalı olarak `%AppData%\DesktopIsland\logs\crash.log` dosyasına yazılır (maksimum 512 KB boyut sınırı ile).
- **Veri Konumları:**
  - Ayarlar ve şifreli Takvim belirteçleri: `%LocalAppData%\DesktopIsland\`
  - Notlar, Evcil Hayvan durumu, özel sprite'lar ve hata günlüğü: `%AppData%\DesktopIsland\`

---

## Google Takvim OAuth Kurulumu

Google Takvim modülü varsayılan olarak gizli anahtar olmadan gelir; etkinleştirmek için kendi Google Cloud Masaüstü OAuth istemcinizi eklemeniz gerekir:

1. [Google Cloud Console](https://console.cloud.google.com/) üzerinde bir proje oluşturun ve **Google Calendar API**'yi etkinleştirin.
2. **APIs & Services → Credentials → Create Credentials → OAuth client ID** adımlarından **Desktop app** türünde istemci oluşturun.
3. `src/DesktopIsland/oauth.config.example.json` dosyasını `oauth.config.json` adıyla kopyalayın:
   - Geliştirme ortamında: `src/DesktopIsland/oauth.config.json`
   - Tek dosya yayınında: `DesktopIsland.exe` ile aynı klasöre (`dist/DesktopIsland-v1.0.0/oauth.config.json`)
4. Dosyaya kendi bilgilerinizi girin:

```json
{
  "GoogleOAuth": {
    "ClientId": "YOUR_GOOGLE_DESKTOP_CLIENT_ID.apps.googleusercontent.com",
    "ClientSecret": "YOUR_GOOGLE_DESKTOP_CLIENT_SECRET"
  }
}
```

> **Güvenlik:** `oauth.config.json` dosyası `.gitignore` içinde yer alır ve repoya dahil edilmez. Oturum açıldıktan sonra kullanıcı belirteçleri Windows DPAPI ile şifrelenerek saklanır.

---

## Gereksinimler

- Windows 10 (19041+) veya Windows 11 (64-bit / `win-x64`)
- [.NET 8 Windows Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0) *(Self-Contained paket kullanılırsa harici runtime gerekmez)*
- Geliştirme için .NET 8 SDK (veya uyumlu .NET SDK)

---

## Geliştirme ve Tek Dosya Derleme (`scripts/publish.ps1`)

### Geliştirme ve Testler

```powershell
# Release derleme
dotnet build -c Release

# Birim testleri
dotnet run --project tests/DesktopIsland.Tests

# Uygulamayı çalıştırma
dotnet run --project src/DesktopIsland
```

### Tek Dosya (`win-x64`) Paketleme

`scripts/publish.ps1` betiği `WinX64SingleFile.pubxml` profilini kullanarak temiz bir `dist/DesktopIsland-v1.0.0/` klasörü oluşturur (yerel `src/DesktopIsland/oauth.config.json` varsa otomatik olarak yanına kopyalar):

```powershell
# Varsayılan: Framework-Dependent (.NET 8 Desktop Runtime gerektirir, küçük boyut)
.\scripts\publish.ps1

# İsteğe bağlı: Self-Contained (.NET çalışma zamanı tek .exe içine gömülü)
.\scripts\publish.ps1 -SelfContained
```

Çıktı klasörü:

```text
dist/DesktopIsland-v1.0.0/
├── DesktopIsland.exe
└── oauth.config.json          # (Yerel dosya mevcutsa otomatik kopyalanır)
```
