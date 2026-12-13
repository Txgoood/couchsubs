# Windows ve TV test sürümünden geri dönüş

Geliştirme kanalında otomatik güncelleme kapalıdır. Kurulum kimliği CouchSubsTxgoood olsa da ayarlar ve ses profilleri aynı kullanıcı dizinindedir. İki kopyayı aynı anda çalıştırmayın.

1. Uygulamayı tamamen kapatın. Yeni sürümü ilk kez açmadan önce `%LOCALAPPDATA%\CouchSubs` klasörünün tamamını kişisel, güvenli bir konuma kopyalayın. Bu klasörde hesap ve eşleştirme bilgileri olabilir. Paylaşmayın. Şifreli veriler aynı Windows kullanıcısına bağlıdır.
2. [Build 217](https://github.com/Txgoood/couchsubs/actions/runs/49032743020) için [taşınabilir Windows](https://github.com/Txgoood/couchsubs/actions/runs/49032743020/artifacts/16642391084), [kurulum](https://github.com/Txgoood/couchsubs/actions/runs/49032743020/artifacts/16642027146) ve [webOS](https://github.com/Txgoood/couchsubs/actions/runs/49032743020/artifacts/16641848143) paketleri mevcut. GitHub oturumu gerekebilir. Bu paketlerin planlanan saklama sonu 12 Mart 2027. [Kaynak kod](https://github.com/Txgoood/couchsubs/commit/043523582e29bac4b498b88909622b0cb54b5e74) ayrıca korunur.
3. Geri dönmek için yeni uygulamayı kapatın. Güncel veri klasörünü silmeden farklı bir adla saklayın. Yedek klasörünü eski konumuna kopyalayın. #217 taşınabilir arşivini boş bir klasöre açıp oradan çalıştırın. Eski sürümün güncelleme bağlantısı eski depoya yönelir. Güncelleme teklifini kabul etmeyin.
4. TV uygulamasını eşleşen sürümle kurun. TV daha eski sürümü reddederse yeni uygulamayı kaldırmadan önce cihaz eşleştirme ve ayar bilgilerinizi kaydedin. Eski IPK dosyasını webOS geliştirici araçlarıyla yükleyin.

## Bütünlük

235 ve sonrasında GitHub Actions içindeki `couchsubs-checksums` paketinde dosya bazlı SHA-256 listesi bulunur. Aynı çalışmadaki kurulum dosyası için PowerShell ile `Get-FileHash .\CouchSubs-windows-Setup.exe -Algorithm SHA256` çıktısını listedeki `installer/CouchSubs-windows-Setup.exe` ile karşılaştırın. Uyuşmazsa çalıştırmayın. Özet dosyası yayıncı imzası sağlamaz. Test paketleri için Authenticode imzası doğrulanmadı.
