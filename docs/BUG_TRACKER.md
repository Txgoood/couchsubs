# Build 217 bulguları

| Bulgu | Durum |
|---|---|
| Bozuk WAV ve sonsuz döngü | 218 için düzeltildi. Mac çalıştırması bekliyor. |
| İptal sonrasında hazır sanılan TTS | 218 için ortak açılış görevi ve zaman sınırı eklendi. |
| Uzun oturumda konuşmacı kaybı | 219 yerel regresyon testleri geçti |
| Manuel düzeltmelerin çakışması | 219 yerel regresyon testleri geçti |
| Bozuk kütüphane açılışı | 219 yerel regresyon testleri geçti |
| Sonradan açılan PS5 analiz akışı | 220 simülasyon testleri geçti |
| TV repliklerinin erken kesilmesi | 222 protokol ve simülasyon testleri geçti, TV ölçümü bekliyor |
| Başka depoya yönlenen güncellemeler | 227 ile eski depo bağlantıları kaldırıldı. Yeni paket doğrulaması ve imza ayrı izleniyor. |

## #240

- Türkçe görev ve menü etiketlerinde büyük harf, noktalama, OCR boşlukları ve tuş komutları için filtre genişletildi. Serbest metinli tüm oyun arayüzlerini tanıma garantisi yok.
- İsimden sonra boşluk kaybı, alt satırda karakterin kaybolması ve aynı sözleri söyleyen farklı karakterlerin tek sayılması için test eklendi.
- Türkçe metinde İngilizce duygu arama, profil değişiminde duygu taşıma ve silinen profile ait modun geri gelmesi düzeltildi.
- #238 macOS testinde eksik dist/tv-app için paketleme adımı eklendi. Sonuç GitHub Actions üzerinden doğrulanır.
