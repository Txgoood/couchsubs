# Performans hedefleri

OCR 100 ms, kayıtlı çeviri 10 ms, yerel çeviri 250 ms, ses ayrıştırma 90 ms, sentez başlangıcı 700 ms, toplam p95 1.200 ms üst sınırları hedeflenir. Her ölçümde cihaz, model, örnek sayısı, soğuk ve sıcak başlangıç, düşen replik sayısı, p50 ve p95 belirtilmeli. Henüz yeni donanım ölçümü yok.

## 223 · Linux CPU üzerinde RNNoise 0.4.6

FFmpeg flite/slt ile üretilen 297.360 örneklik tek kanallı konuşmaya 330 Hz ton eklendi, iki kanala kopyalandı. `tools/priority1/stem_quality.py` gerçek alt sürecin çıkışını kaynak konuşma ve arka planla en küçük kareler yöntemiyle karşılaştırdı. Konuşma katsayısı 0,9622 ve arka plan katsayısı 0,7513 çıktı. Bu değerler doğruluk yüzdeleri değildir. İki kanala aynı sinyal verildiğinden sıfır yan kanal hatası gerçek stereo korumasını kanıtlamaz. Ayrı birim testinde farklı sol ve sağ kanallar kullanıldı.

Mevcut rnnoise_model_probe.py ile 1.499 gecikme örneğinin p95 değeri 21,263 ms, en yüksek değer 25,412 ms. 90 ms sınırını aşan örnek yok. 960 örnek gecikme varsayımı kullanıldı. Müzik ve efekt simülasyonunda ayrılan sesteki arka plan katsayısı 0,3487. Yalnız arka plan senaryosunda çıkış/giriş RMS oranı 0,0524. Bunlar cihazdan kulaklığa toplam süre değildir.

**Karar** — Doğrulanmış konuşma güveni eksik ve arka plan sızıntısı yüksek. Bu modeli otomatik canlı bastırma için kullanma. Inworld CPU/CUDA ve harici ONNX ses sonuçları aynı araçla karşılaştırılabilir. Şu aşamada bunlar için yeni çalıştırma sonucu yok. Yeni model veya ağırlık dağıtılmadı.

Aynı çalışma için 48 kHz PCM16 temiz konuşma, eşzamanlı stereo karışım ve tek kanallı tahmin gerekir.

```sh
python tools/priority1/stem_quality.py clean.wav stereo.wav --rnnoise
python tools/priority1/stem_quality.py clean.wav stereo.wav --inworld cpu
python tools/priority1/stem_quality.py clean.wav stereo.wav --stem isolated.wav
```

## 231 · Donanım ve gecikme

Önceki [RTX 5080 Laptop ölçümünde](PRIORITY1_MSI_BENCHMARK_20261122.md) Inworld için 20 ms karelerde CPU p95 77,13 ms, CUDA p95 44,50 ms, ilk CUDA çağrısı 8.463,74 ms. Modelin 63 ms gecikmesiyle CUDA için yaklaşık toplam 107,50 ms. Bu değer 90 ms hedefine uymuyor. Bu ölçüm başka bir sürüme ait. Yeni fiziksel GPU ölçümü yok.

Duygu çıkarımı farklı bir görevdir. ONNX işçisi CPU ve varsa DirectML ısınmasını ayrı kaydeder. İşçi başlangıcındaki bellek ölçümü tüm sürecin yerleşik belleğidir. GPU belleği olarak yorumlanmamalı. İlk karşılaştırma sonrası 450 ms üstünü veya CPU'ya göre %10 kazanç sağlamayan GPU'yu reddeder. Sonraki iki ardışık yavaş çıkarımda CPU'ya döner. CUDA hızlarını DirectML duygu modeline genellemeyin.

## İki saatlik tampon testi ve çevrimdışı stereo karşılaştırması

#227 ile 48 kHz sentetik akış 7.200 saniye çalıştı. 720.000 blokta 2 yavaş işlem, 0 kayıp ve 0 eksik örnek ölçüldü. Tepe doluluk 960 örnek, son RSS 13.012.992 bayt. Bu deney yalnız ses tamponunu kapsar.

#238 incelemesinde 297.360 örneklik sentetik konuşma, akorlar, yan tonlar ve kısa darbelerle CPU üzerinde denendi. İlk iki sütun doğrusal kazançtır. Konuşmada 1'e, arka plan sızıntısında 0'a yakın sonuç tercih edilir.

| Yöntem | Konuşma | Sızıntı | Çıkarım p95 |
|---|---:|---:|---|
| RNNoise | 0,9443 | 0,5174 | Ölçülmedi |
| DTLN | 0,9521 | 0,2379 | 8 ms blok başına 0,1245 ms |
| Inworld, iki blok ileri bakış | 0,9883 | 0,0514 | 20 ms blok başına 268,94 ms |
| Inworld, ileri bakış kapalı | 0,9885 | 0,0621 | 20 ms blok başına 267,03 ms |

Blok süreleri farklıdır. Yeniden örnekleme, modelin ileri bakışı, gerçek oyun, GPU, ağ ve cihaz çıkışı bu p95 değerlerine dahil değildir. Inworld bu CPU'da gerçek zaman bütçesini aşar. Diğer iki yöntemde arka plan da belirgin ölçüde ayrılan sese karışır. Müzik ve efekt kaybı riskinden dolayı canlı seçici bastırma kapalı kaldı.
