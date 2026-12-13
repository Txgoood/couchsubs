<p align="center"><img src="design/logo-1024.png" width="120" alt="CouchSubs"></p>

# CouchSubs

**Türkçe dil desteği olmayan PS5 oyunlarını Türkçe altyazıyla oynayın.**

CouchSubs, oyundaki İngilizce altyazıyı anlık okur, Türkçeye çevirir ve TV'de oyun görüntüsünün üstünde
gösterir. Oyunu her zamanki gibi TV'de, kendi kolunuzla oynarsınız. Yazı tanıma ve çeviri bilgisayarınızda
yapılır. Çevrimiçi DeepL çevirisini açarsanız altyazı metni DeepL'e gönderilir. Ücretsiz ve açık kaynaklıdır.

*English below.*

## Oyunda nasıl görünüyor

Mafia: The Old Country, PS5'te İngilizce oynanıyor; Türkçe altyazı TV'de oyunun üstünde, CouchSubs bilgisayarda çalışıyor.

https://github.com/user-attachments/assets/bb8569d8-115d-49c7-a772-da2d9e171c17

## Geliştirme paketleri

[GitHub Actions](https://github.com/Txgoood/couchsubs/actions/workflows/windows.yml) sayfasında geliştirme dalının başarılı derlemesini açın. Windows kurulum, taşınabilir uygulama ve TV dosyalarını ilgili çalışmanın paketlerinden indirebilirsiniz. GitHub oturumu gerekebilir. Geliştirme paketleri otomatik güncellenmez. Önceki sürümün veri klasörünü yedekleyin.

> **Beta.** Uygulama deneme aşamasındadır ve denemeniz bize çok yardımcı olur. Sorunları ve önerileri
> [Issues](https://github.com/Txgoood/couchsubs/issues) sayfasından bildirebilirsiniz.

## Hangi TV'lerde çalışır

| TV | Durum |
|---|---|
| **LG** (webOS 4 ve üstü) | Gerçek TV'de denendi. Uygulamayı CouchSubs kendisi kurar |
| **Samsung** (Tizen, 2019 ve sonrası) | Gerçek TV'de denendi (75" Neo QLED). Uygulamayı CouchSubs kendisi kurar; bir kez Samsung hesabıyla giriş istenir |
| **Android TV / Google TV** (Vestel, Arçelik, Beko, Grundig, Philips ve diğerleri) | Gerçek TV'de denendi. Uygulamayı CouchSubs ağ üzerinden kendisi kurar |
| Vestel, Arçelik, Beko, Grundig'in Linux modelleri, Philips Saphi ve Titan OS | Desteklenmiyor: uygulama kurmanın bir yolunu bulamadık |

Bilgisayar tarafında Mac ve Windows gerçek cihazla denendi. Geri bildiriminiz çok değerli.

TV'de yapmanız gereken tek şey geliştirici modunu açmak. Adımları bilgisayar uygulaması ekranda gösterir ve TV'yi
kendisi bekler. Resimli rehber isterseniz: [docs/tv-kurulum.md](docs/tv-kurulum.md)

## Nasıl çalışır

```
PS5 ──HDMI──▶ TV (CouchSubs TV uygulaması: HDMI görüntüsü + altyazı katmanı)
 │                          ▲
 └─ Remote Play ──▶ CouchSubs (Mac / Windows) ── ev ağı
    (ikinci PSN hesabı)    okur → çevirir → TV'ye gönderir
```

Bilgisayar, PS5'e ikinci bir PlayStation Network hesabıyla Remote Play üzerinden bağlanır ve görüntüyü
yalnız altyazıyı okumak için kullanır. Siz oyunu HDMI'dan, gecikmesiz oynamaya devam edersiniz.

## Gerekenler

- **PS5** ve yukarıdaki listeden bir **TV**, bilgisayarla aynı ev ağında
- Ücretsiz **ikinci bir PlayStation Network hesabı** (kendi hesabınızla Remote Play kolunuzu
  kapatırdı; ikinci hesapla oyununuz kesilmez)
- Bilgisayar, şunlardan biri:
  - **Mac:** Apple Silicon (M1 ve sonrası), macOS 26 veya üstü
  - **Windows:** Windows 10 (2004) veya 11, 64 bit; ilk açılışta çeviri modeli için yaklaşık 530 MB indirme

## Kurulum

1. Yukarıdan bilgisayarınıza uygun dosyayı indirin.
   - **Mac:** DMG'yi açın, CouchSubs'ı **Uygulamalar** klasörüne sürükleyip açın. Uygulama Apple onaylıdır.
   - **Windows:** `CouchSubs-windows-Setup.exe`'yi açın; yönetici izni istemeden kurulur, Başlat menüsüne ve masaüstüne
     kısayol koyar. "Windows bilgisayarınızı korudu" uyarısı çıkarsa **Ek bilgi › Yine de çalıştır**'a basın. Güvenlik
     duvarı sorarsa **Özel ağlar**'a izin verin.
2. Kurulum sihirbazını izleyin: ikinci PSN hesabıyla giriş, PS5 eşleme, TV seçimi.
3. TV adımında uygulama, TV'nizin markasına göre geliştirici modunu nasıl açacağınızı gösterir. Açtığınızda TV
   uygulamasını kendisi kurar:
   - **LG:** TV ekranındaki 6 karakterli parolayı bir kez yazarsınız.
   - **Samsung:** tarayıcıda bir kez Samsung hesabınızla giriş yaparsınız (Samsung uygulamayı TV'nize özel imzalatır).
   - **Android TV:** TV'de "hata ayıklamaya izin verilsin mi?" sorusuna **İzin ver** dersiniz.

**Bilmeniz gerekenler**

- LG'de geliştirici modu en çok 1000 saat açık kalır. CouchSubs her kullanışınızda süreyi kendisi baştan başlatır;
  uygulamayı uzun süre kullanmazsanız TV'deki Developer Mode uygulamasından **EXTEND** ile uzatın.
- Altyazı, oyunda altyazı açıksa okunabilir. Bölgeyi **Ayarlar › Altyazı alanı**'ndan oyuna göre ayarlayabilirsiniz.
- Çeviri makine çevirisidir; bazı cümleler kusurlu olabilir.

## Gizlilik

CouchSubs hesap şifrenizi görmez (giriş doğrudan Sony'nin sayfasında yapılır), altyazıları ve oyun
görüntüsünü hiçbir sunucuya göndermez. Ayrıntılar: [PRIVACY.md](PRIVACY.md).

## Derleme

**Mac**

```bash
brew install cmake ninja pkg-config protobuf openssl@3 json-c libevent miniupnpc xcodegen
git submodule update --init third-party/chiaki-ng
./scripts/build-chiaki-macos.sh     # libchiaki → third-party/build/CChiaki.xcframework
./scripts/package-mac.sh            # → dist/CouchSubs-<sürüm>-macos.zip
```

Testler: `core/` ve `remoteplay/` içinde `swift test`; `mac/` içinde `xcodegen generate` sonrası
`xcodebuild test -project mac/CouchSubs.xcodeproj -scheme CouchSubs -destination 'platform=macOS'`.

**Windows**

Yerel kütüphane (libchiaki + FFmpeg) MSYS2 ile derlenir; adımlar `.github/workflows/windows.yml` içinde.
.NET 10 ile `dotnet test windows/CouchSubs.Windows.slnx` (uygulamanın kendisi yalnız Windows'ta çalışır).

**TV**

```bash
npm install -g @webos-tools/cli
./scripts/package-tv.sh             # LG → dist/tv-app/com.couchsubs.tv_<sürüm>_all.ipk
./scripts/package-tizen.sh          # Samsung → dist/tv-tizen/app (TIZEN_PROFILE ile imzalı .wgt)
(cd tv-android && gradle assembleRelease)   # Android TV (Gradle 8.11, JDK 17)
```

Mac ve Windows paketleri bu dosyayı içerir, bu yüzden Mac paketinden önce de bu araç kurulu olmalıdır.

Sürümler `v*` etiketiyle `.github/workflows/release.yml` tarafından derlenip yayınlanır.

## Klasörler

- `mac/` – macOS uygulaması (SwiftUI, Vision, Translation)
- `windows/` – Windows uygulaması (WPF, Windows OCR, OPUS-MT çeviri modeli) ve yerel Remote Play kütüphanesi
- `core/` – platformdan bağımsız mantık (altyazı dengeleyici, yerel altyazı sunucusu, LG TV eşleme)
- `remoteplay/` – chiaki-ng'nin `libchiaki`'si üstünde Remote Play bağlantısı
- `tv-webos/` – LG webOS TV uygulaması ve TV arayüzünün ortak kodu
- `tv-tizen/` – Samsung TV uygulaması
- `tv-android/` – Android TV uygulaması
- `design/`, `docs/TASARIM.md` – logo ve ortak tasarım kuralları
- `prototip/` – ilk prototip (başvuru için saklanıyor)

## Lisans

[GNU AGPL-3.0](LICENSE). Kullanılan açık kaynak bileşenler ve lisansları:
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Remote Play bağlantısı
[chiaki-ng](https://github.com/chiaki-ng/chiaki-ng) sayesinde mümkün; geliştiricilerine teşekkürler.

Yayıncı: Enmera.

CouchSubs, Sony Interactive Entertainment ile bağlantılı değildir ve onun tarafından onaylanmamıştır.
"PlayStation" ve "PS5", Sony Interactive Entertainment Inc.'in ticari markalarıdır.

---

## English

CouchSubs reads the English subtitles of PS5 games in real time, translates them and shows the translation
on your TV on top of the game picture. You keep playing on the TV with your own controller; text recognition
and translation run locally by default. Optional online translation sends subtitle text to DeepL.

**You need:** a PS5 and a supported TV on the same network as your computer, a free second
PlayStation Network account, and either a Mac with Apple Silicon on macOS 26+ or a 64-bit Windows 10 (2004)
or 11 PC.

**TVs:** LG, Samsung (2019 and later) and Android TV / Google TV such as Vestel, Arçelik, Beko, Grundig and Philips,
all tested on real TVs. CouchSubs installs the TV app on all of them. Mac and Windows are tested on real hardware.

[Development builds](https://github.com/Txgoood/couchsubs/actions/workflows/windows.yml) require manual updates.

**Setup:** open the app and follow the setup assistant. On the TV step it shows how to turn on developer mode for your
TV brand and then installs the TV app by itself (LG: type the on-screen passphrase once; Samsung: sign in with a
Samsung account once; Android TV: allow debugging on the TV). Guide: [docs/tv-setup.md](docs/tv-setup.md).
On Windows, if SmartScreen appears, choose **More info › Run anyway**.

Licensed under the [GNU AGPL-3.0](LICENSE); third-party components are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). CouchSubs is not affiliated with or endorsed by Sony
Interactive Entertainment. "PlayStation" and "PS5" are trademarks of Sony Interactive Entertainment Inc.
