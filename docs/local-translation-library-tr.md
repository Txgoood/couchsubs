# CouchSubs #212: Yerel çeviri kütüphanesi

```mermaid
flowchart LR
  A["İngilizce JSON<br/>hash + kaynak metin"] --> C["İçe aktarırken hash ile eşleştir"]
  B["Türkçe TSV<br/>hash + çeviri"] --> C
  C --> D["Belirsiz eşleşmeleri çıkar"]
  D --> E["Yerel kütüphane<br/>normalize İngilizce → Türkçe"]
  F["Oyundaki İngilizce altyazı"] --> G{"Elle düzeltilmiş mi?"}
  G -->|Evet| K["Türkçe altyazı / dublaj"]
  G -->|Hayır| I{"Metin yerel kütüphanede mi?"}
  E -.-> I
  I -->|Evet| K
  I -->|Hayır| J["Mevcut hafıza / çeviri motoru"]
  J --> K
```

Hash yalnızca içe aktarma sırasında kullanılır. Oyun sırasında arama metinle
yapılır; kapsam oyun ve dil çiftine göre ayrılır. Kullanıcının otomatik
çeviriyi hariç tuttuğu satırlarda bu seçim korunur.

#212'de Çeviri Hafızası → **Kütüphane aktar** ile kaynak dosyalar seçilir.
Sonuçta sayılar gösterilir; bütün kütüphane henüz ayrı bir listede görünmez.
Mevcut kütüphane dosyası orijinal İngilizce yazımı, kaynak tabloyu ve
kategoriyi saklamaz. Bunlar eski kayıtlardan yeniden oluşturulamaz.
Masaüstündeki kaynak ZIP, içe aktarımdan sonra oluşan kütüphane dosyası değildir.
