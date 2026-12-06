# Smart Dubbing referans pilotu

**Day Release – Meet Mattia & Kat** için Windows'ta **Ayarlar → Dublaj → Smart Dubbing · Referans video** yolunu aç. Kullanım iznin olan yerel videoyu seç. Pilot kaydında sahne aralığı boş bırakılabilir. Analiz en fazla 60 saniyelik bir aralık kabul eder. Uzun bir videoda ilgili aralığı elle işaretle.

## Analiz araçlarını bir kez hazırla

Windows paketi arayüzü, analiz işçisini ve konuşmacı tanıma modelini içerir. Python çalışma ortamı ve ağır çıkarım modelleri isteğe bağlıdır. Python 3.12 x64 ile ayrı bir sanal ortam kullan. RTX için CUDA destekli PyTorch ve CTranslate2'nin gerektirdiği CUDA kitaplıkları gerekir. CPU ile de çalışır. [PyTorch kurulumu](https://pytorch.org/get-started/locally/) · [faster-whisper gereksinimleri](https://github.com/SYSTRAN/faster-whisper#requirements)

```powershell
py -3.12 -m venv .reference-venv
& .reference-venv/Scripts/python.exe -m pip install faster-whisper==1.2.1 sherpa-onnx scipy inworld-voice-isolation
& .reference-venv/Scripts/python.exe -c "from faster_whisper.utils import download_model; print(download_model('small'))"
& .reference-venv/Scripts/python.exe -c "from inworld import voice_isolation; voice_isolation.VoiceIsolator('inworld/voice-isolator', device='cpu', mode='streaming', lookahead_frames=2)"
```

Bu hazırlık yalnızca genel model ağırlıklarını indirir. Video seçildiğinde analiz çevrimdışı çalışır. **Pilot kayıtları** penceresinde Python çalıştırıcısını ve ilk komutun çıktı olarak verdiği çok dilli faster-whisper model klasörünü seç. İstersen bunları `COUCHSUBS_REFERENCE_PYTHON` ve `COUCHSUBS_REFERENCE_ASR_MODEL` ortam değişkenleriyle varsayılan yap. Küçük model hızlı bir başlangıç sağlar, oyun repliklerindeki doğruluk ayrıca kontrol edilmelidir. [Inworld Voice Isolator](https://huggingface.co/inworld/voice-isolator)

## Analizi çalıştır ve incele

1. **Pilot kayıtları → Pilot kaydı aç** ile kaydı seç. Kullanım iznini işaretle ve analizi başlat. RTX seçildiğinde her model aşaması gerçek kullanılan aygıtı ve süreyi raporlar. CUDA başlatılamazsa ilgili aşama CPU ile yeniden denenir.
2. **Replikler** sekmesinde Türkçe metni, video zamanına göre başlangıç ve bitişi, anonim konuşmacı grubunu ve olası ton/duygu ipucunu incele. Bir replik seçip katalogdan karakter atadığında eşleme aynı anonim gruptaki repliklere uygulanır. Anonim grubu olmayan replik tek başına eşlenir. **Belirsiz** eşlemeyi kaldırır.
3. **Sahne imzaları** sekmesinde yarım saniyede bir alınan görüntü imzaları ve olası geçişleri incele. İmzalar görsel karşılaştırma içindir. Ton ve duygu işaretleri akustik ölçüm ve noktalama ipuçlarıdır. Üst üste konuşmalar, kısa replikler, müzik ve efektler ayrı ayrı elle kontrol edilmelidir.

Öğrenilen kayıtlar `%LOCALAPPDATA%\CouchSubs\reference-analysis` altında saklanır. Video izleri içe aktarılırken kaynak dosyaya işaret eden bir manifest oluşturulur. İsteğe bağlı WAV seçeneği, izinli videodan ayrıştırılan konuşmayı, tonal müzik tahminini ve geriye kalan efekt tahminini aynı pilotun sonuç klasörüne yazar. Bu iki arka plan tahmini oyun motorunun özgün müzik ve efekt kanallarıyla birebir eşdeğer değildir. Kaynak dosya yerinde kalır. Canlı dublaj, mevcut 202 karakter kataloğu ve öğrenilmiş canlı ses profilleri ayrı çalışır.

## Pilot kabul testi

İzinli dosya geldiğinde sahne aralığını doğrula. Replik başlarını videoyla karşılaştır, özellikle kısa ve üst üste replikleri dinle. Mattia ve Kat için yanlış veya kararsız grupları işaretle. Aynı aralığı CPU ve RTX üzerinde ayrı pilot kayıtlarıyla ölç. Son olarak PS5 → PXPlay → PULSE 3D oturumunda canlı OCR, dublaj aç/kapa, bağlantı kurtarma ve hızlı replik kuyruğunu kullan.