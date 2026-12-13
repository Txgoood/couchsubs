# Build 240 · Teknik değerlendirme

Windows 0.3.90 ve webOS 0.9.118 test adayıdır. Ana dal ve herkese açık dağıtım değişmedi. Başlangıç sürümüne dönmek için [geri dönüş kılavuzunu](ROLLBACK_TR.md) kullanın.

PC doğrudan dublajı Türkçe OCR paketi gerektirir. İsim yoksa varsayılan ses kullanılır. Türkçe duygu tahmini metin ipuçlarına dayanır. Gerçek oyun doğruluğu ve gecikmesi henüz ölçülmedi.

| Alan | Sonuç ve kalan doğrulama |
|---|---|
| Kararlılık | WAV, motor iptali, önbellek, oturum geçişi ve bozuk kayıtlar için [regresyon testleri](TEST_RESULTS.md) mevcut. Fiziksel bağlantı kopması ve uzun oyun ayrıca denenmeli. |
| Çeviri | Yerel model, oyun kütüphanesi ve kullanıcı düzeltmeleri doğrulandı. Kısa deyim listesi tüm oyun metinlerinin doğruluğunu garanti etmez. DeepL testleri taklit HTTP yanıtları kullandı. |
| Ses ve karakter | Oyun bazlı telaffuz ve ses kilidi eklendi. Yeni isimler ve üst üste konuşma için insan değerlendirmesi gerekiyor. Gerçek eşzamanlı konuşmacı ayrıştırması yok. |
| Duygu | Zamanında gelen güvenilir tek replik sonucu, uygun ses motorunda uygulanır. Kısa ya da belirsiz repliklerde metin ve mevcut ses ayarları korunur. Algılanan doğal ses kalitesi ölçülmedi. |
| Zamanlama | TV oynatma geri bildirimi ve kuyruk testleri mevcut. Gerçek TV ve PULSE 3D gecikme yüzdelikleri henüz ölçülmedi. |
| Oyun sesi | [RNNoise ölçümü](PERFORMANCE_REPORT.md) nedeniyle seçici bastırma canlı akışta açık değil. TV, HDMI diyalog kanalını doğrudan kontrol etmez. |
| Donanım | CPU ve DirectML için geri dönüş testleri mevcut. Bu sürümle RTX 5080, CUDA ve gerçek PS5 akışı ölçülmedi. |
| Kurulum | İmzalı yeni dağıtım kanalı etkin değil. Windows kurulum ve geri dönüş akışının fiziksel cihazda doğrulanması, Mac derlemesi ve model dağıtım koşullarının kontrolü açık. |

[PS5 kullanıcı testleri](PS5_USER_TESTS.md) • [Geliştirme planı](DEVELOPMENT_PLAN.md) • [Sürüm geçmişi](BUILD_HISTORY_TR.md)
