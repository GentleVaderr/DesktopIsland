<div align="center">

# >_ DesktopIsland

**Ekranınızın üst kenarında yaşayan, retro-modern bir masaüstü adası.**<br>
Medya, bildirimler, pano, notlar, takvim, pomodoro ve küçük bir Tamagotchi, hepsi tek bir yerde.

[![Sürüm](https://img.shields.io/github/v/release/GentleVaderr/DesktopIsland?style=flat-square&label=s%C3%BCr%C3%BCm&color=cba6f7&labelColor=181825)](https://github.com/GentleVaderr/DesktopIsland/releases/latest)
![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-89b4fa?style=flat-square&labelColor=181825)
![.NET 8](https://img.shields.io/badge/.NET-8-a6e3a1?style=flat-square&labelColor=181825)

### [⬇ DesktopIsland.exe indir](https://github.com/GentleVaderr/DesktopIsland/releases/latest/download/DesktopIsland.exe)

<img src="docs/images/demo.gif" width="640" alt="Ada kompaktken gezinen kedi, gelen bir bildirimle genişleyen ada ve açılan evcil hayvan paneli">

</div>

## Neden DesktopIsland?

- **Odağınızı çalmaz.** Adaya tıklarken oyununuz veya IDE'niz odakta kalır. Yalnızca yazı yazarken geçici odak alır, `Esc` ile hemen bırakır.
- **Tam ekranda kenara çekilir.** Oyun, video veya büyütülmüş bir pencere açıkken üst kenarda 5 piksellik, tıklamayı geçiren ince bir şeride dönüşür. İmleci üst kenarda 350 ms bekletince geri gelir.
- **Arka planda sakin kalır.** Ada gizliyken veya kenara çekilmişken ses analizi ve animasyonlar durur, gereksiz işlemci harcamaz.
- **Verileriniz sizde kalır.** Bildirim içerikleri ve pano geçmişi yalnızca bellekte tutulur, takvim belirteçleri Windows DPAPI ile şifrelenir.

## Özellikler

<table>
<tr>
<td width="50%" valign="top">
<img src="docs/images/notifications.png" alt="Bildirimler sekmesi">

**Bildirimler**<br>
Windows bildirimleri adada görünür: uygulama, başlık ve metin. Tıklayınca uygulama açılır, geçmiş sekmede kalır. Tam ekran oyunlarda yalnızca uygulama adı görünür.
</td>
<td width="50%" valign="top">
<img src="docs/images/media.png" alt="Medya sekmesi">

**Medya ve ses**<br>
Çalan parça, albüm kapağı ve 12 bantlı canlı ses görselleştirici. Ses düzeyi ve mikrofon kontrolü de burada.
</td>
</tr>
<tr>
<td valign="top">
<img src="docs/images/shelf.png" alt="Dosya rafı">

**Pano ve dosya rafı**<br>
Son 20 metin ve görsel kopyanız elinizin altında. Dosyaları adaya bırakın, sonra istediğiniz uygulamaya geri sürükleyin.
</td>
<td valign="top">
<img src="docs/images/pet.png" alt="Evcil hayvan sekmesi">

**Tamagotchi evcil hayvan**<br>
Besleyin, yıkayın, oynayın, uyutun. Siz çalışırken kompakt adada gezinir, müzik çalınca dans eder.
</td>
</tr>
<tr>
<td valign="top">
<img src="docs/images/pomodoro.png" alt="Pomodoro sekmesi">

**Pomodoro**<br>
Çalışma ve mola döngüsü. Geri sayım kompakt adada, müzik çalarken bile görünür.
</td>
<td valign="top">
<img src="docs/images/notes.png" alt="Notlar sekmesi">

**Notlar**<br>
Kendiliğinden kaydedilen, düz `.md` ve `.txt` dosyaları olarak saklanan hızlı notlar.
</td>
</tr>
</table>

**Ayrıca takvim:** aylık görünüm, günlük ajanda ve hızlı etkinlik ekleme. Hesap gerektirmez; isteyen [Google Takvim'i bağlayabilir.](#google-takvim-oauth-kurulumu)

### Altı evcil hayvan

<div align="center"><img src="docs/images/pets.png" width="760" alt="Kedi, köpek, dino, hayalet, tilki ve kurbağa"></div>

### 13 tema ve kendi paletiniz

<div align="center"><img src="docs/images/themes.png" width="760" alt="Sekiz farklı temada aynı bildirim"></div>

Terminal Green, Amber CRT, Cyber Cyan, Dracula, Catppuccin Mocha *(varsayılan)*, Monokai, Tokyo Night, Gruvbox Dark, Nord, One Dark, Solarized Dark, Rosé Pine ve Kanagawa Wave. İsterseniz altı rengi kendiniz seçin; arka plan saydamlığı %20 ile %100 arasında anında değişir, yazılar hep net kalır.

## Kurulum

1. [.NET 8 Windows Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0) kurulu değilse kurun.
2. [`DesktopIsland.exe`](https://github.com/GentleVaderr/DesktopIsland/releases/latest/download/DesktopIsland.exe) dosyasını indirip istediğiniz klasöre koyun.
3. Çalıştırın. Ayarlar için sistem tepsisindeki simgeye sağ tıklayın.

Windows 10 (19041 ve üzeri) veya Windows 11, 64 bit gerekir. Yönetici izni gerekmez.

> [!TIP]
> Bildirimler kapalı gelir. **Ayarlar → Bildirimler** bölümünden açtığınızda Windows'un kendi balonları "Rahatsız Etmeyin" ile susturulur, uygulamayı tepsiden kapatınca eski ayarınız geri yüklenir.

## Ayrıntılar

<details>
<summary><b>Modüllerin teknik ayrıntıları</b></summary>

| Modül | Açıklama |
|---|---|
| **Medya ve FFT Visualizer** | Windows SMTC üzerinden çalan parçayı, albüm kapağını ve kayan başlığı (`MarqueeTextBlock`) gösterir. NAudio WASAPI Loopback ile 12 bantlı, otomatik kazanç kontrollü (AGC) ve 30 FPS sınırlı canlı ses görselleştiricisi sunar; parça değişimlerinde tam ekranda 2.5 sn pasif önizleme yapar. |
| **Donanım HUD** | Sistem ana ses düzeyi, ses kapatma ve mikrofon susturma kontrolü (NAudio CoreAudio). Klavye/donanım tuşlarıyla yapılan harici değişikliklerde ada 1.8 sn boyunca TUI blok çubuğu HUD'una dönüşür. |
| **Pano (Clipboard)** | Win32 `AddClipboardFormatListener` ile son 20 metin ve görsel kopyasını bellekte tutar (sabitleme, tek tıkla kopyalama, silme, sabitlenmeyenleri temizleme). Görseller dondurulmuş 96 px küçük resim olarak saklanır ve toplam bellek bütçesi (12 MB) ile sınırlandırılır. **Raf** görünümü, adaya sürüklenen dosya ve klasörlerin yolunu (en fazla 50) `%AppData%\DesktopIsland\shelf.json` içinde tutar; dosya sürüklenince ada kompakt moddayken de otomatik açılır, öğeler başka uygulamalara geri sürüklenebilir. |
| **Notlar** | `%AppData%\DesktopIsland\Notes\` klasöründe düz `.md` / `.txt` dosyaları olarak saklanan hızlı notlar. 500 ms gecikmeli otomatik kayıt, yeniden adlandırma ve yol güvenliği koruması içerir. |
| **Pomodoro** | Çalışma, kısa mola ve uzun mola döngülü kaymasız (drift-free) zamanlayıcı. Kompakt adada tek başına veya çalan medya ile yan yana sayaç rozeti olarak görünür; tamamlandığında görsel nabız ve isteğe bağlı sesli uyarı verir. |
| **Takvim** | Aylık takvim ızgarası, gün bazlı ajanda ve hızlı etkinlik ekleme. Varsayılan olarak yereldir, giriş istemez (`%AppData%\DesktopIsland\calendar.json`). Ayarlar'dan Google Takvim açılırsa PKCE + `http://127.0.0.1` loopback OAuth 2.0 akışı kullanır; erişim/yenileme belirteçleri Windows DPAPI (`ProtectedData`) ile yerel olarak şifrelenir. |
| **Bildirimler** | Windows bildirim merkezini adaya taşır (varsayılan kapalı, Ayarlar'dan açılır): bildirim gelince ada genişleyip uygulamayı ve içeriği gösterir, Windows bildirim sesini çalar; tıklama uygulamayı açar, sekmede geçmiş listelenir. Etkinken Windows balonları "Rahatsız Etmeyin" ile susturulur ve kapanışta eski ayar geri yüklenir. Tam ekran oyunlarda yalnızca uygulama adı kısa süre ve tıklama-geçirgen görünür. İçerikler diske yazılmaz. |
| **Tamagotchi Evcil Hayvan** | 6 tür (**Kedi, Köpek, Dino, Hayalet, Tilki, Kurbağa**), 24×24 piksellik klasik tek renk LCD çizimleri, 9 animasyon (sevilme dahil), parçacık efektleri, seviye/XP sistemi, Sol/Sağ mini oyunu, müzikle dans ve klasik yeşil LCD / tema uyumlu LCD modu. Çevrimdışı süre azalımı ve `%AppData%\DesktopIsland\pet_state.json` kalıcılığı destekler. Özel PNG/GIF sprite'lar `%AppData%\DesktopIsland\Sprites\` klasörüne bırakılarak kullanılabilir. |

</details>

<details>
<summary><b>Windows ile başlatma, hata günlüğü ve veri konumları</b></summary>

- **Windows ile Başlat:** Ayarlar penceresindeki **Windows ile başlat** seçeneği yönetici izni gerektirmeden `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`DesktopIsland`) anahtarını günceller.
- **Çökme Günlüğü:** Beklenmeyen UI (`Dispatcher`), `AppDomain` ve `TaskScheduler` hataları zaman damgalı olarak `%AppData%\DesktopIsland\logs\crash.log` dosyasına yazılır (maksimum 512 KB boyut sınırı ile).
- **Veri Konumları:**
  - Ayarlar ve şifreli Takvim belirteçleri: `%LocalAppData%\DesktopIsland\`
  - Notlar, Evcil Hayvan durumu, özel sprite'lar ve hata günlüğü: `%AppData%\DesktopIsland\`

</details>

## Google Takvim OAuth Kurulumu

Bu adım isteğe bağlıdır; takvim kurulum yapmadan yerel olarak çalışır. Ayarlar'daki **Google Takvim kullan** seçeneği için kendi Google Cloud Masaüstü OAuth istemcinizi eklemeniz gerekir:

1. [Google Cloud Console](https://console.cloud.google.com/) üzerinde bir proje oluşturun ve **Google Calendar API**'yi etkinleştirin.
2. **APIs & Services → Credentials → Create Credentials → OAuth client ID** adımlarından **Desktop app** türünde istemci oluşturun.
3. `src/DesktopIsland/oauth.config.example.json` dosyasını `oauth.config.json` adıyla kopyalayın:
   - Geliştirme ortamında: `src/DesktopIsland/oauth.config.json`
   - Tek dosya yayınında: `DesktopIsland.exe` ile aynı klasöre (`dist/DesktopIsland-v1.1.0/oauth.config.json`)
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

## Geliştirme

### Derleme ve testler

.NET 10 SDK gerekir (sürüm `global.json` dosyasında sabitlenmiştir).

```powershell
# Release derleme
dotnet build -c Release

# Birim testleri
dotnet run --project tests/DesktopIsland.Tests

# Uygulamayı çalıştırma
dotnet run --project src/DesktopIsland
```

### Tek Dosya (`win-x64`) Paketleme

`scripts/publish.ps1` betiği `WinX64SingleFile.pubxml` profilini kullanarak temiz bir `dist/DesktopIsland-v1.1.0/` klasörü oluşturur (yerel `src/DesktopIsland/oauth.config.json` varsa otomatik olarak yanına kopyalar):

```powershell
# Varsayılan: Framework-Dependent (.NET 8 Desktop Runtime gerektirir, küçük boyut)
.\scripts\publish.ps1

# İsteğe bağlı: Self-Contained (.NET çalışma zamanı tek .exe içine gömülü)
.\scripts\publish.ps1 -SelfContained
```

Çıktı klasörü:

```text
dist/DesktopIsland-v1.1.0/
├── DesktopIsland.exe
└── oauth.config.json          # (Yerel dosya mevcutsa otomatik kopyalanır)
```
