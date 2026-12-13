# CouchSubs geliştirme ve kabul planı

Başlangıç [Build 217](https://github.com/Txgoood/couchsubs/commit/043523582e29bac4b498b88909622b0cb54b5e74). Sıra numaraları planlanan teslimleri gösterir. Sürüm numarası yalnız gerçek kod değişikliğiyle ilerler. CI ve cihaz sonuçları ayrı tutulur. Kişisel ayarlar, oyun verileri ve çalışan çıkışlar korunur. Deneysel yollar kapatılabilir olmalı.

| Hedef | İş ve kabul koşulu |
|---|---|
| 218 | WAV biçimi, örnekler, hız, kısa veri ve motor hazır olma kontrolü. İptal ve yeniden başlatma testleri. |
| 219 | Marian ve DeepL konuşmacı önbelleği, düzeltme önceliği, dosya doğrulama, yedekleme ve kurtarma. 10.000 satırdan sonra sesler korunmalı. |
| 220 | PS5 ve PXPlay oturum geçişleri, algılayıcıların açma kapama döngüsü, PULSE 3D ve cihaz hataları. Eski oturumdan iş kalmamalı. |
| 221 | Replik kimliği, zaman bütçesi, kısa çeviri ve hız ayarı. Menü, kesinti, hızlı sıra, ara sahne ve tekrar senaryoları. |
| 222 | TV başlangıç, bitiş, engelleme ve hata dönüşü, ön yükleme, kopma ve eski webOS uyumu. Samsung ve Android ortak kodu. |
| 223 | RNNoise, Inworld ve ONNX için süre, stereo, kalite, donanım ve lisans karşılaştırması. |
| 224 | Güvenli karelerde seçici konuşma azaltma. Türkçe hazır değilken veya 90 ms aşılınca orijinal sesi koru. Çift yazmayı önle. |
| 225 | Oyun başına karakter kimliği, takma ad, isim düzeltme, kalıcı profil, yanlış öğrenmeyi geri alma ve yedekleme. |
| 226 | Üç ve üzeri konuşmacı, kesişme ve hızlı değişim. Belirsiz ses ve elle seçimin önceliği. |
| 227 | Oyunlardan bağımsız duygu analizi, PS5 ve harici kaynak, kısa replik, ses ve metin uyumu, güvenli geri dönüş. |
| 228 | Türkçe telaffuz, vurgu, duraklama, duygu ve ses seviyesi. Lisanslı ses motorları için karşılaştırma. |
| 229 | Diyalog bağlamı, isim, deyim, hitap, olumsuzluk ve sayı koruma. Çevrimdışı öncelik ve isteğe bağlı DeepL. |
| 230 | Oyun bazlı içe ve dışa aktarım, arama, menü ve harita OCR, elle düzenleme ve veri kurtarma. |
| 231 | DirectML ve uygun CUDA seçeneklerinin CPU ile karşılaştırılması, ısınma, bellek ve geri dönüş. RTX 5080 sonucunu ölçümle kaydet. |
| 232 | OCR ve ses işlerinin paralelliği, tamponlar, gecikmeye duyarlı yük kontrolü. |
| 233 | Gerçek süreler, karakter, güven, model, donanım, atlama nedenleri ve dışa aktarılabilir tanılama. |
| 234 | Basit ve gelişmiş kurulum, cihazlar, ses ve karakter profilleri, kısayollar, Türkçe hatalar ve ayar kurtarma. |
| 235 | Bağımsız güncelleme kanalı ve paket kimliği, imza, eski verilerin taşınması, geri dönüş, gizlilik, lisanslar ve yerelleştirme. |
| 236 | Tam regresyon, gerçek modeller, bozuk giriş, ağ, 100 açma kapama ve en az iki saat dayanıklılık. |
| 237 | Kod bakımı, yaşam döngüsü, kaynak kullanımı, derleyici, CI ve paket doğrulama. |
| 238 | Test adayı, kurulum ve taşınabilir paketler, IPK, geri dönüş paketi, cihaz kontrol listesi ve sonuç raporu. |

[Hatalar](BUG_TRACKER.md) · [Testler](TEST_RESULTS.md) · [Geçmiş](BUILD_HISTORY_TR.md) · [Performans](PERFORMANCE_REPORT.md) · [PS5](PS5_USER_TESTS.md) · [Değerlendirme](FINAL_EVALUATION.md)

## #239 ve #240

#239 üzerinden PC doğrudan Türkçe OCR, ses ve profil geçişleri incelendi. #240 kapsamındaki düzeltmeler ve testler [geçmişte](BUILD_HISTORY_TR.md) ve [test kaydında](TEST_RESULTS.md) yer alıyor. Sıradaki kabul adımı [PC ve PS5 oyun testi](PS5_USER_TESTS.md). Gerçek oyun görüntülerinde yanlış okuma, ses seçimi ve uçtan uca gecikme ölçülmeli.
