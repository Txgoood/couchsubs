# Doğrulama

## Build 218

Linux üzerinde .NET 10 Release derlemesi 0 hata, 0 uyarı. Yeni SpeechRecoveryTests grubunda eski kodda 8 hata görüldü. Düzeltme sonrası 10/10 başarılı. Toplam 961 .NET testi başarılı, yerel Windows DLL gerektiren 4 Remote Play testi atlandı. OPUS, Silero ve Sherpa dosyaları kullanıldı. 12 Python testi ve webOS JS sözdizimi kontrolü geçti. Swift testleri eklendi, Mac ve fiziksel cihaz sonuçları bekliyor. TTS açılış testi gerçek motor yerine hazır olmayan yerel bir süreç kullanıyor.

## Build 219

Önceki sürümde dört yeni senaryo başarısız oldu. Düzeltme sonrası Release derlemesinde 0 uyarı ve 0 hata. 966 .NET testi başarılı, 4 yerel Windows testi atlandı. İki çevirici için 10.000 sentetik metin, manuel düzeltme ve silme, geçersiz kayıt ve yedekten kurtarma denendi. DeepL deneyi yerel sahte yanıt kullanır.

## Build 220

Release derlemesinde 0 uyarı, 0 hata. 250 Shell testi geçti. Sahte PS5 oturumunda TV ve kulaklık için ayrı ayrı 100 açma kapama döngüsü, metin modu, yeniden başlatma ve eski oturumdan gelen PCM test edildi. Fiziksel cihaz testi bekliyor.

## Build 221

546 Core ve 251 Shell testi geçti. Yeni zamanlama testinde ilk çeviri taklidi kaynak metne çok benzediği için gerçek uygulamanın benzerlik filtresine takıldı. İki ayrı Türkçe replikle yeniden çalıştırıldı. Derleme 0 uyarı ve 0 hata.

## Build 222

972 .NET testi geçti, 4 Windows yerel testi atlandı. Release derlemesi temiz. `node tools/tv/speech.test.mjs` ile ön yükleme, oynatma, engelleme, ses hatası, eski sürüm ve oturum dışı olaylar doğrulandı. Yerel HTTP testinde geç ve yanlış sıralı bildirimler reddedildi. TV cihazında ağ ve oynatma süreleri henüz ölçülmedi.

## 223 · Çevrimdışı ölçüm

5 akış ve 10 referans testi geçti. RNNoise gerçek alt süreci sentetik ses ile çalıştırıldı. Oyun sesi kullanılmadı. Bu araç değişikliği masaüstü ve TV uygulamalarının numarasını değiştirmez.

## 224

975 .NET testi geçti, 4 Windows testi atlandı. İlk koşuda hızlı sıra testi zaman aşımına uğradı. İlk repliğin süresi korundu, diğer test replikleri kısaltıldı ve Shell paketinin 251 testi geçti. PCM16 için 1.000 rastgele yazma ve okuma karşılaştırması yapıldı. Donanım denenmedi.

## 225

258 Shell testi geçti. Altı bozuk yedek ve bir yeniden adlandırma, silme, elle geri ekleme, ses kilidi ve iki oyun arasında geçiş senaryosu eklendi.

## 226

260 Shell testi geçti. Aynı gözlemin yeniden okunması, imkânsız güven değerleri ve karışık konuşmacı blokları sınandı. Gerçek üst üste konuşma ayrıştırması yapılmadı.

## GitHub kabul kaydı

Windows ve Android TV için 218, 219, 220, 221, 222, 224, 225 ve 226 başarılı. 223 yalnız ölçüm aracı. [226 Windows ve TV](https://github.com/Txgoood/couchsubs/actions/runs/49037914254) · [226 Android TV](https://github.com/Txgoood/couchsubs/actions/runs/49037914274).

## 227

TV oynatma protokolü ve 194 Mac yerelleştirme anahtarı kontrol edildi. Mac derlemesi çalıştırılmadı. Ses testi için `dotnet run -c Release --project tools/AudioSoak -- 7200` gerçek zamanlı, sentetik, 48 kHz stereo akışı kullanır. Fiziksel aygıt, ağ veya tam oyun oturumu içermez.

Release derlemesi temiz. 988 .NET testi geçti, Windows gerektiren 4 test atlandı.

## 228

563 çekirdek testi geçti. Sekiz yeni örnek sayı, saat ve ölçü birimlerini kapsıyor. Sentez motorunun ses kalitesi için dinleme ölçümü yapılmadı.

## 229

İlk koşuda 2D menü etiketi ile yeni bir isim testi başarısız oldu. Sayı kontrolü bağımsız sayılara daraltıldı ve özel isim öneki korundu. Son koşuda 268 Shell testi geçti.

## 230

1.005 .NET testi geçti, 4 yerel Windows testi atlandı. İki oyun, dil uyuşmazlığı, 303.201 satır, yeniden başlatma, dosya bozulması ve yedekten yükleme test edildi. WPF derlendi, etkileşimli masaüstü testi yapılmadı.

## 231

565 çekirdek testi geçti. CPU geri dönüşü sentetik zamanlama ve karşılaştırma verileriyle doğrulandı. Bu ortam fiziksel DirectML veya CUDA aygıtı sağlamıyor.

## 232

567 çekirdek testi geçti. Gecikme simülasyonunda ek tarama atlama, toparlanma, oturum sıfırlama ve zorunlu tarama sınandı.

## 233

569 çekirdek testi geçti. Rapor yüzdelikleri, bozuk ve eksik satırlar, bilinmeyen alanların ve kişi adlarının dışarı aktarılmaması doğrulandı.

## 234

1.017 .NET testi geçti, 4 yerel Windows testi atlandı. Beş geçerli JSON ama bozuk ayar örneği ve cihaz seçimi ile karakterleri koruyan dengeli ön ayar sınandı.

## 235

İki paket testi, TV protokol testi, 194 yerelleştirme anahtarı, Zsh sözdizimi ve iş akışı YAML kontrolü başarılı. Paket üretimi GitHub Windows işinde doğrulanacak.

## 236

İlk koşuda TV kurulum testindeki 200 ms sanal bekleme sınırı aşıldı. Testte zamanlayıcı beklemesi kaldırıldı ve üç sürüm sorgusu doğrulandı. Üretim süresi aynı. Tekrar koşulan 571 çekirdek testi ve kalan paketlerle toplam 1.020 .NET testi geçti, 4 Windows testi atlandı. 17 Python testi ve TV protokol testi geçti. İki saatlik testin sonucu ayrı kaydedilecek.

## 237

Tam çözüm temiz derlendi, tek koşuda 1.020 .NET testi geçti ve 4 Windows testi atlandı. Gradle komutuna taklit yanıtlarla başarı, geçici 429, kalıcı 429 ve derleyici hatası verildi. Sırasıyla 1, 2, 3 ve 1 çağrı gözlendi.

## 238 · Test adayı

Windows çözümü .NET 10.0.405 ile Linux üzerinde Release olarak uyarısız derlendi. Çekirdek 571, Remote Play 31, Shell 283, çeviri 115 ve TV kurulum 27 olmak üzere toplam 1.027 test geçti. Windows yerel DLL gerektiren 4 Remote Play testi Linux'ta atlandı. Gerçek OPUS-MT, Silero ve Sherpa modelleri kullanıldı. Son replik özetinin eklenmesi ardından 283 Shell testi tekrar geçti. PS5 ve TV donanımı kapsam dışı.

## Build 239 → 240

#239 yerel başlangıç ölçümünde 1.034 .NET testi geçti. #240 son Release çalışmasında 0 uyarı, 0 hata ve 1.057 başarılı test var. Core 598, Remote Play 31, Shell 286, Translation 115, TV kurulum 27. Yerel Windows DLL kullanan 4 test Linux'ta atlandı. Python 17/17, TV ses ve olay testleri, JS sözdizimi ve 194 Türkçe metin kontrolü geçti.

Bir ara çalışmada sahte DeepL isteğinin iptal süresi ile zaman aşımı yarışı yakalandı. İlk HTTP gönderiminde doğrudan iptal edilen test 5 kez art arda ve son tam grupta geçti. Çevrimiçi işlem bitmişse veya süresi dolmuşsa gereksiz paralel yerel iş başlatılmıyor. Gerçek DeepL hizmetine istek yapılmadı.

Türkçe senaryolarında OCR çıktıları taklit edildi. Eksik dil paketi, çalışan PC oturumunda profil ve dil geçişi, ekran çevirisi engeli, etiketin alt satıra taşması, aynı repliği söyleyen farklı kişiler, varsayılan ses, arayüz ve duygu ipuçları sınandı. Gerçek Windows OCR, PC oyunu ve PS5 için [cihaz listesi](PS5_USER_TESTS.md) geçerlidir.

## Build 241 · Windows

[Motorun akış başlığı](https://github.com/kyutai-labs/pocket-tts/blob/v4.0.1/rust/src/audio.rs) baştan uzunluğu bilinmeyen ses için bir milyar PCM16 örneği bildiriyor. #240 Windows okuyucusunda bunu temsil eden test InvalidDataException ile başarısız oldu. #241 tam başlık eşleşmesini kabul ediyor. Boş, yarım ve tutarsız kayıtlar reddedildi. Yerel Release derlemesinde 0 hata ve 0 uyarı, 1.058 başarılı test, 4 yerel DLL ve 1 Windows motor testi atlandı. Windows iş akışı paketlenen motoru ve SHA-256 doğrulamalı modeli hazırladıktan sonra altı ses için ayrı uçtan uca test çalıştırır. Bu test sesin anlam ve doğallığını puanlamaz.
