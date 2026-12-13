# Build 238 için PS5 kullanıcı testi

Windows 0.3.88 ve webOS 0.9.116 aynı derlemeye aittir. [Geri dönüş](ROLLBACK_TR.md) için önce uygulamayı kapatıp kullanıcı verilerini yedekleyin. İlk denemede taşınabilir Windows klasörünü ayrı bir konuma açın. Belgelerdeki testler gerçek donanımda henüz çalıştırılmadı.

## Kısa tur

| Deneme | Geçme ölçütü |
|---|---|
| PS5 bağlantısı, İngilizce altyazı ve konuşmacı isimleri açık | Türkçe altyazı doğru konumda. Menü, harita ve görev göstergesi karakter repliği gibi okunmuyor. |
| Aynı sahnede dublajı kapatıp tekrar açma | Oyun sesi sürüyor. Eski replikler geri gelmiyor. |
| Oyuna özel telaffuzda bir isim kaydetme | Yazılı çeviri değişmeden seçilen isim yeni okunuşuyla duyuluyor. Başka oyunun profili değişmiyor. |
| İki ve üç karakterli hızlı sahne, ardından ara sahne atlama | Etiketli karakterlerin sesleri tutarlı. Atlanan sahnenin konuşması geri gelmiyor. Belirsiz isme yanlış ses atanmıyor. |
| TV çıkışı ve TV uygulamasını yeniden açma | Cümle sonu kesilmiyor. Kopmadan önceki replikler üst üste binmiyor. |
| PULSE 3D adaptörü bilgisayardayken kulaklık çıkışı | Oyun ve dublaj aynı çıkışta. Yankı, çift oyun sesi ve patlama yok. Türkçe ses sıfırken oyun sesi kısılmıyor. |
| Uzun oyun ve yeniden bağlantı | Gecikme giderek artmıyor. Yeniden bağlanınca ses ve görüntü normale dönüyor. |

TV uygulaması HDMI oyun sesindeki konuşma kanalını kontrol edemez. Oyunda ayrı diyalog ayarı varsa müzik ve efektleri koruyarak diyalog seviyesini azaltabilirsiniz. PULSE 3D yolunda da otomatik konuşma ayrıştırma doğrulanmadığı için etkin değildir.

Bir sorun olursa oyun, sahne, çıkış, yaklaşık saat, beklenen ve duyulan sonucu yazın. Dublaj altında **Gelişmiş ses ayarları ve tanılama → Tanılama özetini kaydet** ile yerel özet alabilirsiniz. Hesap dosyalarını ve kişisel yedeklerinizi paylaşmayın.

## #240 · PC ve PS5 arasında geçiş

1. Türkçe yamalı PC oyununda altyazı alanını seçin. Türkçe OCR paketini kurun ve dublajı açın. **PC dublaj kaynağı** altında **Türkçe altyazıyı doğrudan seslendir** seçeneğini kullanın.
2. İsimli, isimsiz, iki satıra taşmış ve hızlı değişen replikleri dinleyin. Kayıtlı karakter sesi, isimsiz replikte varsayılan ses ve tek okuma beklenir. İkinci bir altyazı görünmemeli.
3. Harita, görev ve ayar ekranlarını açın. Kısayolları deneyin. Çeviri, menü seslendirmesi ve eski repliğin tekrarı olmamalı.
4. Replik sürerken başka profile geçin. Ardından **Çevir ve seslendir** seçin. Eski ses durmalı, önceki kaynak dil ve ekran çevirisi tercihleri geri gelmeli.
5. PS5 oturumunu açın. Normal çeviri, karakter takibi ve önceden seçili ses çıkışını kontrol edin. Hata olursa oyun, çıkış, sahne zamanı, ekrandaki yazı ve duyulan sesi kaydedin.
