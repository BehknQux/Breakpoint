# Breakpoint — Oyun Tasarım Belgesi (GDD)

> Yaşayan belge: Kararlar konuştukça buraya işlenir. Durumlar:
> - **Karar:** Kesinleşti
> - **Denenecek:** Yön belli, simülasyonda denenip sonra karara bağlanacak
> - **Öneri:** Henüz onaylanmadı
>
> İsimlendirme kuralı: Kod, dosya, klasör, olay, topic, tablo ve sütun adları **her zaman İngilizce**. Açıklama metni Türkçe olabilir.

---

## 1. Vizyon

Breakpoint, **botların oynadığı, yukarıdan bakışlı, 4 takımlı bir yıkım arenası**. Asıl amacı iyi bir oyun olmak değil. Gerçek zamanlı büyük veri analitiği için **anlamlı, çeşitli ve doğruluğu bilinen veri üretmek**.

| Konu | Karar |
|---|---|
| Proje | "Çok Oyunculu Bir Oyunda Gerçek Zamanlı Büyük Veri Analitiği" (Tasarım + Bitirme). Danışman: Nur Banu Oğur |
| Tür | Takım tabanlı arena, blok blok yıkılabilen harita |
| Oyuncular | **Sadece botlar.** İnsan girdisi yok (oynanabilir mod en sona, Bölüm 12) |
| Kamera | Yukarıdan bakış. Sadece izlemek ve hata ayıklamak için |
| Motor | Unity 6 (6000.6.5f1), URP |
| Çalışma modları | Grafikli izleme modu + grafiksiz (headless) veri üretim modu. Aynı derleme |
| Vitrin | **Canlı hile tespiti.** Hocanın en beğendiği kısım, demo bunun etrafında kurulur |

### Projenin ana iddiası

Botları biz yazdığımız için **kimin hileci olduğunu, kimin oyunu bırakacağını kesin biliyoruz** (cevap anahtarı, Bölüm 9). Gerçek oyun şirketlerinde bu bilgi yok. Böylece tespit yöntemlerinin ne kadar doğru çalıştığı kesin olarak ölçülebiliyor.

---

## 2. Tasarım direkleri

| Direk | Anlamı |
|---|---|
| ⭐ **Veri önce gelir** (altın kural) | Her mekanik, ürettiği veriyle değerlendirilir. Analizde işe yaramayan süs eklenmez. Çatışmada veri kazanır |
| **Ayırt edilebilir davranış** | Profiller, beceri seviyeleri ve hileler veride gözle görülür farklar bırakmalı. Yoksa analiz anlamsız |
| **Gerçekçi gürültü** | Hiçbir bot kusursuz ya da tamamen öngörülebilir değil. Model basit bir kuralı ezberleyemesin |
| **Ham olay, yorum yok** | Oyun sadece olan şeyi kaydeder ("ateş etti", "gördü"). "Şüpheli" gibi yorumları oyun değil, veri hattı üretir |
| **Ayar değerleri dışarıda** | Silah hasarı, hız, harita boyutu gibi değerler kodda sabit değil, ayar dosyalarında. Veriye bakarak ayarlanır |

---

## 3. Kapsam ve takvim — **Karar**

| Dönem | İçerik |
|---|---|
| **11 Aralık demosu** | Arena, botlar, 1 nişan hilecisi, Kafka'ya olay akışı, Spark'ta kural tabanlı hile skoru, hilecinin maçtan atılması |
| **Tasarım dönemi sonu** (~Ocak ortası) | Tam kurallı oyun (yıkım, çekirdek, kule), 4 profil, tüm hileler, motivasyon ve oturum sistemi, bronz/gümüş katmanlar, ClickHouse + Grafana |
| **Bitirme (seneye)** | ML modelleri (hile + churn), ölçek testleri (10/50/100 maç), ek analizler |
| **Zaman kalırsa** | Canlı kazanma olasılığı, eşleştirme puanı, segmentasyon, A/B testi, oynanabilir mod |

### 11 Aralık demosunda olmayacaklar
Yıkım, çekirdek ve kule, churn, ClickHouse, Grafana. Demoda Kafka arayüzü ve terminal çıktısı yeterli.

### Demo senaryosu
1. **Grafikli bir maç:** botlar dövüşüyor, hileci bot birkaç saniyede tespit edilip maçtan atılıyor.
2. **Grafiksiz 10–20 maç birden:** Kafka arayüzünde saniyede binlerce olay akıyor, Spark hepsini aynı anda işliyor.

---

## 4. Temel döngü

```mermaid
flowchart LR
    A[Maç başlar] --> B[Botlar savaşır<br/>çekirdek toplar]
    B --> C[Olaylar Kafka'ya akar]
    C --> D[Spark canlı işler]
    D -->|hile uyarısı| E[Hileci atılır]
    E --> B
    B --> F[Maç biter]
    F --> G[Motivasyon güncellenir]
    G -->|devam| A
    G -->|bırakır| H[Churn: yerine yeni bot]
```

---

## 5. Arena

### 5.1 Harita — **Karar**
- **Tek katlı, ızgara tabanlı.** Her hücre ya boş ya da bir blok.
- Yükseklik yok. Botların yolu 2D ızgarada hesaplanır.
- 4 takımın üssü haritanın dört köşesinde, simetrik.
- Harita boyutu, blok yoğunluğu ve düzeni ayar değeri. Başlangıç: **48×48 hücre**. 32×32 hileciyi kalabalıkta saklar, 64×64 ise 12 bot için çok boş kalır ve tespiti yavaşlatır.
- Ölçü: **1 hücre = 1×1 m** (1 Unity birimi). Bot ~0,7 m genişlikte (tek hücrelik koridordan tek bot geçer), duvar 1–1,5 m yüksek.
- Harita `Assets/Scenes/Arena.unity` sahnesinde elle düzenlenir: `Wall` (yıkılmaz), `Block` (yıkılır), `SpawnTeam1–4`, `Tower` prefabları. Bloklar 1 m ızgaraya oturtulur.
- **Tema önemsiz** (veriye etkisi yok). Demoda bloklar düz kutu, tema sadece renk ve ışıkla verilir. Görsel tarz bize ait olacak, başka bir oyundan kopya olmayacak.

### 5.2 Yıkım — **Karar** (demodan sonra)
- Bloklar **blok blok** yıkılır: her bloğun canı var, hasar alınca düşer, sıfırlanınca hücre boşalır.
- Hücre boşalınca yol bulma sadece o hücreyi günceller. Serbest fizik yıkımı yok.
- Blok türleri: **Öneri:** normal (yıkılır), sağlam (yıkılmaz, haritanın iskeleti).
- Her yıkım bir `block_destroyed` olayı üretir.

### 5.3 Çekirdek ve kule — **Karar** (demodan sonra)
- Önemli olan mekanik: "bir şeyi al, bir yere koy, süre dolana kadar koru". Nesnenin adı ve görünüşü önemsiz (hocaya para kutusu + ATM olarak anlatıldı, aynı şey).
- **Kuleler** (`Tower`) kimseye ait başlamaz, haritada rastgele yerlerde açılır. Şu anki haritada aynı anda **4 kule**.
- **Çekirdekler** (`Core`) haritada rastgele yürünebilir noktalara düşer. Şu anki haritada aynı anda **2 çekirdek**.
- Bir bot aynı anda tek çekirdek taşır. Taşıyan ölürse çekirdek olduğu yere düşer, herkes alabilir.
- **Yatırma:** çekirdek boş bir kuleye yatırılır. Yatırma birkaç saniye sürer, bot vurulursa kesilir. Bitince kule o takımın olur ve geri sayım başlar.
- **Çalma:** rakip takım kulenin başında birkaç saniye durarak kuleyi çalar (vurulursa kesilir). Kule çalanın olur, geri sayım kaldığı yerden devam eder. Kulenin canı yok, kule yıkılmaz.
- **Puan:** her çekirdeğin bir değeri var.
  - Geri sayım boyunca değerin **%35'i** saniye saniye, o an kuleyi elinde tutan takıma yazılır.
  - Süre dolunca değerin **%65'i** o an kuleyi elinde tutan takıma gider. Son saniyede çalmak büyük ödül getirir.
- Süre dolunca kule kapanır, rastgele başka bir yerde yeni kule açılır, yeni bir çekirdek düşer. Haritadaki kule ve çekirdek sayısı hep aynı kalır.
- Maçı en çok puanı toplayan takım kazanır. Öldürmeler puan vermez.
- Çekirdek değeri, yatırma, çalma ve geri sayım süreleri ve kule/çekirdek sayıları ayar değeridir.

---

## 6. Maç yapısı

| Konu | Değer | Durum |
|---|---|---|
| Takım sayısı | 4 | Karar |
| Takım başına bot | 3 (maçta 12 bot) | Karar |
| Maç süresi | 10 dakika (simülasyon zamanı) | Denenecek |
| Yeniden doğma | Ölen bot kendi üssünde birkaç saniye sonra doğar | Karar |
| Kazanma | Maç sonunda en yüksek puan | Karar |
| Hileci atılırsa | Yerine o maç boyunca kimse gelmez, takım 2 kişi kalır | Öneri |

### 6.1 Ekipman — **Karar**
- **2–3 silah**, **1–2 yetenek**. Eşya sistemi yok.
- Demo için tek silah yeterli (ör. `Rifle`).
- **Öneri:** `Rifle` (orta menzil), `Shotgun` (yakın, yüksek hasar), `Smg` (hızlı atış). Yetenek: `Dash` (kısa atılma).

---

## 7. Zaman ve çalışma modları — **Karar**

| Mod | Ne | Ne için |
|---|---|---|
| **Watch** (grafikli) | Serbest kameralı, tek maç | Demo, botları gözle kontrol etmek |
| **Headless** (grafiksiz) | `-batchmode -nographics`. Her şey aynen çalışır, sadece ekrana çizilmez | Büyük veri üretimi, aynı anda çok maç |

- **Hızlandırılmış simülasyon:** grafiksiz modda zaman çarpanı (ör. 5x, 10x). Olaylardaki zaman damgası gerçek saat değil, **simülasyon saati** (`sim_time`).
- Bir süreç birden fazla maç çalıştırabilir. Ölçek testinde birden çok süreç açılır.
- **Öneri:** İleride Linux sunucu derlemesi Docker konteynerine konur, `docker compose up --scale sim=10` ile çoğaltılır.
- **Denenecek:** Hızlandırılmış zamanda fizik ve nişan davranışı bozulmuyor mu? Sabit adımlı (fixed step) simülasyon tercih edilir.

---

## 8. Botlar

### 8.1 Kontrolcü arayüzü — **Karar**
Her karakter komutlarını tek bir arayüzden alır: hareket et, dön, ateş et, yetenek kullan, çekirdek al/bırak. Şu an arkasında bot zekası var. İleride oynanabilir mod istenirse arkasına klavye ve fare takılır, oyun yeniden yazılmaz.

```
ICharacterController
  ├── BotController      (şimdi)
  └── PlayerController   (en son, isteğe bağlı)
```

### 8.2 Üç ayrı eksen — **Karar**
Bir botun özellikleri birbirinden bağımsız üç eksende belirlenir. Örneğin saldırgan bir bot iyi ya da kötü olabilir, hileci olabilir ya da olmayabilir.

| Eksen | Ne belirler | Model görür mü? |
|---|---|---|
| **Oyun tarzı** (`Goal` + `Method`, bkz. 8.3.10) | Neye oynadığı ve nasıl oynadığı | Hayır |
| **Beceri** (`Skill`, 0–1; seviye `SkillTier`) | Ne kadar iyi yaptığı | Hayır |
| **Hile** (`Cheat`) | Kuralları çiğneyip çiğnemediği | Hayır |

Model bunların hiçbirini doğrudan görmez, sadece davranışın izlerini görür.

### 8.3 Bot beyni — **Karar** (2026-12-07, kodlanacak)

Eski düz yapının (tek listede `Attack`, `Chase`, `Flee`, `DoObjective`, saniyede 4 karar, sadece en yakın görülen düşman) yerini alır. Yapı yine fayda tabanlı (utility AI), iki katlı seçim yapar. Kod: `Assets/Scripts/Game/AI`, veri: `Assets/Data/AI`. Bütün sayılar başlangıç değeridir. Ayar dosyalarında durur, oyunda bot başı yazısına bakılarak ayarlanır (8.3.12).

```mermaid
flowchart TD
    S[1. Duyular: görme, işitme, vurulma, takım] --> F[2. Dikkat süzgeci]
    F --> M[3. Hafıza kartları + takım ortak bilgisi]
    M --> Z[4. Özetler]
    Z --> B[5. Zil: büyük olay mı?]
    B -->|evet, tepki süresinden sonra| P[6. Öncelik: hayatta kal / savaş / görev]
    P --> K[7. Paket: hareket + yol tarzı + ateş kuralı]
    K --> L[8a. Bacaklar: yer seçici + mover]
    K --> H[8b. Eller: ateş kuralı + nişan]
    C[Kişilik: beceri, amaç, yöntem] -.-> S & B & P & K & L & H
```

#### 8.3.1 Duyular

| Duyu | Ne üretir | Başlangıç eminliği | Kurallar |
|---|---|---|---|
| **Görme** (`Sight`) | Tam yer + bakış yönü | %100 | Bot kamerasının gördüğü kadar (yatay ~80°, ense yok). Göz-göz ışını, 0.1 sn'de bir. Önce **fark etme çubuğu** dolmalı |
| **İşitme** (`Hearing`) | Kaba alan (uzaklaştıkça genişler) | Yakın %60, uzak %40 | Sadece 3 ses: ateş (uzaktan), adım (yakından), kanal (yatırma/çalma, kule çevresinden). Olay anında yayılır. Sessiz yürüme yok |
| **Vurulma** (`Hit`) | Ateş edenin yönü | %60 | Süzgeçten hep geçer |
| **Yakından geçen mermi** (`NearMiss`) | Atış hattı boyunca uzanan alan (yön bilinir, uzaklık bilinmez) | %50 | Silah sesi duyulmasa da fark edilir, zil çalar |
| **Takım** (`Team`) | Arkadaşın fark ettiği her düşmanın yeri | %80 | 0.5–1 sn gecikmeyle bütün takımın hafızasına yazılır. Mesaj tipi, bölge adı yok |

**Fark etme çubuğu** (`NoticeMeter`): düşman görüş alanındayken dolar, 1'e ulaşınca "fark edildi" (kart %100).

```
dolum hızı = taban × açı(orta 1 … kenar 0.3) × mesafe(5 m 1 … 40 m 0.4)
           × hareket(koşuyor 1.5, duruyor 0.7) × görünürlük(tam 1, yarım 0.6)
           × dikkat(odaklı değil 1, odaklı 0.7) × beceri eğrisi
```
Görüşten çıkınca yavaşça boşalır. Örnek: ortada, 10 m, koşan → ~0.15 sn; kenarda, 30 m, duran → >1 sn.

#### 8.3.2 Dikkat süzgeci
Her sesin bota ulaşan bir şiddeti var. Her önceliğin bir **duyma eşiği** var (`HearingThreshold`): hayatta kal düşük, görev orta, savaş yüksek. Eşiğin altı duyulmaz. Vurulma ve yakından geçen mermi eşikten bağımsızdır. Takım bilgisi ilk sürümde sadece gecikir (kaçırma sonra).

#### 8.3.3 Hafıza
- **Kart** (`EnemyCard`), her bilinen düşman için: yer, bakış yönü (biliniyorsa), eminlik, olası alan yarıçapı, son güncelleme, kaynak.
- Zamanla solar: `eminlik = başlangıç × e^(−t/5 sn)`, `yarıçap = başlangıç + 2.5 m/sn × t`. Eminlik %15'in altına düşünce kart silinir (zil çalar).
- Aynı düşman iki kez sayılmaz: görmede kimlik bilinir, diğer kaynaklarda yer ve zaman tutuyorsa aynı kişi sayılır.
- **Takım ortak bilgisi:** arama haritası (her hücrenin en son ne zaman görüldüğü) ve ortak pano (8.3.11).

#### 8.3.4 Özetler
Kartlar her düşünmede ağırlıklı değerlere iner. Bunlar kişi sayısı değildir.

| Özet | İçerik |
|---|---|
| Düşman miktarı | Kartların eminlikle ağırlıklı toplamı |
| Beni görenler | Sadece botun kendi gördüğü ve yüzü ona dönük düşmanlar + vuruluyor mu (hile yok) |
| En yakın tehdit | En yakın kartın mesafesi |
| Toplam tehlike | Σ eminlik × yakınlık × (bana bakıyor 1.5 / bilinmiyor 1 / bakmıyor 0.7). Panik eğrisini besler |
| Sayı dengesi | Yakındaki dost / yakındaki düşman |
| Kuşatılma | Düşmanlar tek yönden mi, farklı yönlerden mi |

Sonra: "düşmanlar birbiriyle meşgul mü" (4 takımda üçüncü taraf fırsatı).

#### 8.3.5 Zil ve yeniden düşünme
Olay durumu değiştirmez, **sadece yeniden düşündürür.** Değişip değişmeyeceğine puanlar ve kalma direnci karar verir. Zil listesi her bot için aynıdır, kişiliğe göre değişmez.

| Kat | Karar | Ne zaman yenilenir |
|---|---|---|
| Öncelik | Hayatta kal / savaş / görev | Büyük olayda, ayrıca 1 sn'de bir |
| Paket | Hangi paket | Orta olayda, ayrıca 0.5 sn'de bir |
| Hedef | Tam nereye, kime | Her duyu güncellemesinde |

| Olay | Kat | Tepki süresi |
|---|---|---|
| Yeni düşman fark edildi | Öncelik | Var |
| Vuruldum / yakından mermi geçti | Öncelik | Var (en kısa) |
| Kulemize düşman girdi | Öncelik | Var |
| Can eşiği geçti (%50, %25) | Öncelik | Yok |
| Çekirdek alındı / düşürüldü | Öncelik | Yok (kendi hareketi) |
| Takım haberi | Öncelik | Telsiz gecikmesi yeterli |
| Kart unutuldu / düşman öldü | Öncelik | Kısa |
| Düşman gözden kayboldu (kesin → tahmin) | Paket | Kısa |
| Süzgeçten geçen ses | Paket | Var |
| Hedefe varıldı / kanal bitti ya da bozuldu | Paket | Yok |
| Düşman kaydı, eminlik biraz düştü | Hedef | Yok |

- Tepki süresi sadece dışarıdan gelen sürprizler için. Süre boyunca bot eski paketine devam eder. Süre içinde gelen olaylar tek bir düşünmede birleşir.
- Yavaş değişenler (can dolması, zaman, solma) eşik geçince olay sayılır, yedek saat de yakalar.
- Bir önceliğe geçen bot en az ~1 sn kalır (vurulma bozar).

#### 8.3.6 Öncelik seçimi
| Öncelik | Anlamı | Sorular |
|---|---|---|
| `Survive` | Önce ben | Can az mı? Toplam tehlike? Beni görenler? Siper yakın mı? Yalnız mıyım? Kuşatıldım mı? |
| `Fight` | Önce düşman (görev ikinci plan) | Düşmanı ne kadar eminim? Vurabilir miyim (mesafe)? Sayı dengesi? Canım yeterli mi? |
| `Objective` | Önce hedef | Çekirdek elimde mi? Hedef ne kadar yakın? Kanal ne kadar doldu? Puan ve süre? Etraf sakin mi? |

- **Kesin kurallar:** bilinen düşman yoksa `Fight` seçilemez. `Objective` her zaman seçilebilir (hiçbir şey bilinmiyorsa `Search` çalışır). Zorla kuralı yok, kanal doluluğu puanla korur.
- Puan: soruların çarpımı × amaç ağırlığı + kalma direnci + gürültü. Öncelik kalma direnci, paketinkinden büyüktür.
- Öncelik bir kafes değil, yönelimdir: görevdeki ya da kaçan bot da ateş edebilir. Bunu paketin ateş kuralı belirler.

#### 8.3.7 Paketler (ilk sürüm 15)
Her paket = hareket + yol tarzı + ateş kuralı. Yöntem (8.3.10) paket eklemez, paketin nasıl yapıldığını değiştirir.

| Öncelik | Paket | Hareket | Yol tarzı | Ateş kuralı |
|---|---|---|---|---|
| Survive | `Flee` | En yakın gizli yere | Kapalı | Yok |
| | `RetreatFighting` | Bakarak geri | Bakarak geri | Serbest, isabetsiz |
| | `FallBackToAllies` | En yakın dosta | Kapalı | Sadece tehdit |
| | `HideAndHeal` | Siperde bekle, kafa çıkarma | Yerinde | Sadece tehdit |
| Fight | `Attack` | Dur ya da yana adım | En kısa | Serbest |
| | `GoToEnemy` | Görüyorsa menzile, görmüyorsa son bilinen yere (peşindekine bağlı kalır; her ses ya da haberde hedef değiştirmez) | En kısa | Görünce serbest |
| | `HoldCorner` | Gizli, düşmanın geleceği yolu gören yer | Kapalı | Köşeden çıkana |
| | `HelpAlly` | Vurulan dosta | En kısa | Serbest |
| Objective | `Search` | Arama haritasında en eski ve olası yer | En kısa | Sadece tehdit |
| | `PickCore` | Çekirdeğe | En kısa | Sadece tehdit |
| | `Carry` | Boş kuleye, durmadan | Kapalı | Yolu keseni |
| | `Deposit` | Kulede kanal | Yerinde | Yok |
| | `Steal` | Rakip kulede kanal | Yerinde | Yok |
| | `DefendTower` | Kulenin içinde | Yerinde | Serbest |
| | `GuardFromAfar` | Kuleyi 8–15 m'den gören gizli yer | Kapalı | Kuleye girene |

Sonra: `Escort` (taşıyıcıya eşlik), `HuntCarrier` (düşman taşıyıcıyı avla).

**Ateş kuralları** (`FireRule`): `Free` (gördüğü her düşman), `ThreatOnly` (ona bakan ya da ateş eden), `PathBlocker` (önüne çıkan, durmadan), `ExpectedSpot` (sadece beklediği yerde beliren: kule ya da köşe), `None`.

#### 8.3.8 Nişan ve ateş
- **Ortak bakış sırası:** Tepki süresi dolunca son 2 sn içindeki saldırganın hafızadaki yeri; ardından gözden yeni kaybolan düşmanın köşesi (beceriye göre 2–2,4 sn, geri yürürken de); paketin önü 2,5 m açık önerisi; en güçlü düşman kartının görünen yeri ya da ızgara yolundaki son görünen noktası; rotanın ilerisi veya adım yönü.
- Yürürken öneri ve kart en fazla 90° yana alınır. Öneri, kart ve rota bakışı yumuşatılır. Boşta 2 sn geçince seyrek yan bakış devreye girer, aksi halde öne en yakın açık yöne bakılır.
- **Ateş istisnası:** Can yarının altındaysa, hedef 15 m'den uzaktaysa ve tepki süresi dolmuş yakın tarihli saldırı başka bir görünmeyen düşmandan geldiyse, bot o kare ateş etmeyip saldırganın hafızadaki yerine döner.
- **Ateşe değer mi?** `vurma şansı = beceri × mesafe × görünen kısım × kendi hareketi × düşmanın hareketi`. Bedel: ateş sesi yeri ele verir, pusuyu bozar. Şans düşük ve bedel yüksekse bot bekler, yaklaşır ya da anı kollar. Mesafeye göre hasar düşüşü sonra.
- **Yarım görünen düşman:** birkaç noktaya bakılarak görünen kısım ölçülür. Fark etme yavaşlar, sapma artar.
- **Hareket ederken isabet:** durunca tam, yürürken ya da yana adımda düşük, geri giderken daha düşük.
- **Geri gitme yavaş** (gövde kuralı, ileride insan oyuncuya da uygulanır): bakışa göre ileri %100, yan %85, geri %70.
- **Hedef seçimi:** tehlike + vurma şansı + dönme payı + yaralı mı (vurduysa bilir). Hedef değiştirmenin bedeli var.
- 8.4'teki `ReactionTime`, fark etme çubuğu ve zil tepki süresiyle birleştirilir, iki kez beklenmez. Hile çarpanları (8.5) aynen uygulanır. Görüşten ateşe kadar geçen süre telemetride ölçülebilir kalır.

#### 8.3.9 Yer seçici ve mover
- Paket "nereye?" diye **ortak yer seçiciye** sorar. Aday noktalar dört soruyla tartılır: gizli mi (bütün kartlara göre, eminlikle), hedefi görüyor mu, uzak mı, yol tehlikeli mi. Her paket kendi ağırlığını verir.
- **Harita bilgisi** beceriye bağlıdır: acemi sadece şu an gördüğü yakın yerleri aday sayar, pro bütün haritayı bilir.
- Paket mover'a **nereye + yol tarzı** verir. Mover rotayı kendisi çıkarır. Yol tarzları: `Shortest`, `Covered` (kartların gördüğü hücreler pahalı). Sonra: `Shadow`, `WithTeam`. `Covered` tarzı zil çaldığında rotasını yeniden çizer.
- Bakış yönü mover'ın değil, nişanın işidir.
- Bugünkü `ArenaGrid` (yürünebilirlik ızgarası, A*, saklanma araması, görüş hattı) bunun temelidir.

#### 8.3.10 Kişilik
**Beceri:** tek sayı. Önce seviye (acemi %30, orta %50, pro %20), sonra aralıkta rastgele değer: acemi 0–0.3, orta 0.3–0.7, pro 0.7–1. Her ayar bu sayıdan kendi eğrisiyle türer, üstüne ±%10 kişisel sapma eklenir. Ayarlar:

| Ayar | Acemi | Pro |
|---|---|---|
| Fark etme hızı | Yavaş | Hızlı |
| Tepki süresi | Uzun | Kısa |
| Dönüş hızı, nişan sapması | Yavaş, çok sapar | Hızlı, az sapar |
| Panik eğrisi (toplam tehlike → hayatta kal) | Dik | Yumuşak |
| Ürkme (ani tehditte ~1 sn hayatta kal bonusu) | Var | Yok |
| Harita bilgisi | Sadece gördüğü | Bütün harita |

**Amaç** (`Goal`), öncelik ağırlıklarını belirler:

| Amaç | Eğilim | Kalma direnci |
|---|---|---|
| `Aggressive` | Savaş öne çıkar | Düşük |
| `Cautious` | Hayatta kal öne çıkar | Yüksek |
| `Collector` | Görev öne çıkar | Görevde yüksek |

Sonra: `Support` (yardım, eşlik).

**Yöntem** (`Method`), paketlerin nasıl yapıldığını belirler:

| Yöntem | Örnek: `Attack` | Tercih ettiği paketler |
|---|---|---|
| `Straight` | Durur ya da yana adım, sıkar | — |
| `Ambusher` | Düşman yaklaşana kadar bekler, ilk ateşi açar | `HoldCorner`, `GuardFromAfar` |
| `Shadow` | Sıkar, görünmeyen yeni yere geçer, aynı yerden iki kez ateş etmez | Kapalı yollar |
| `HitAndRun` | Kısa sıkar, sipere girer, başka açıdan çıkar | `RetreatFighting` |

Sonra: **donanım** (silah ve yetenekler, ör. yakın dövüş, roket, görünmezlik) üçüncü katman olarak eklenir. Eski `Novice` profili artık bir beceri seviyesidir. `Defensive` profili `Cautious` amacı oldu.

#### 8.3.11 Ortak pano (takım kararı)
Her bot ne yaptığını panoya yazar (telsiz gecikmesiyle).
- **Sahiplenme:** bir çekirdeğe giden onu sahiplenir. Diğerleri aynı çekirdeğe giderse puan kaybeder. Çok daha yakın biri varsa sahiplik ona geçer, sık el değiştirmez.
- **Kalabalık cezası:** aynı iş aynı yerde ikinci kez yapılırsa puan düşer. Savaşta yardım ise ödüllendirilir.
- **Boşluk ödülü:** kulemizi koruyan yoksa koruma paketleri yükselir.
- Sonra: takım hedefi ("şu kuleyi alıyoruz").

#### 8.3.12 Ayar ve hata ayıklama
Her botun başında öncelik, paket ve puanları gösteren bir yazı olur (sadece grafikli modda). "Bu bot niye böyle yaptı?" sorusu buna bakılarak cevaplanır ve formül düzeltilir.

### 8.4 Nişan modeli — **Karar**
Bot hedefe anında kilitlenmez. Nişan, insan sınırları içinde simüle edilir. Hile tespitinin anlamlı olması buna bağlı.

| Parametre | Anlamı | Becerinin etkisi |
|---|---|---|
| `ReactionTime` | Hedefi görünce ateşe kadar geçen süre | İyi bot ~150–250 ms, acemi ~400+ ms |
| `TurnSpeed` | Hedefe dönme hızı (derece/sn) | İyi bot hızlı, ama sınırlı |
| `AimError` | Atıştaki sapma | İyi botta az, acemide çok |

- **Beceri 1 bile insan sınırında kalır.** En iyi dürüst bot da ~150 ms tepki süresine sahip, dönüşü sınırlı, biraz da sapma yapıyor.
- Her değere bot bazında ve atış bazında gürültü eklenir.
- Nişan verisi FPS mantığıyla tutulur: bakış açısı (`yaw`) ve atıştan önceki dönüş (`turn_angle_200ms`). Hile literatürü (VACnet, BotScreen) bu tür veriye dayanıyor.

### 8.5 Hileler — **Karar**

| Hile | Bariz | Hafif | Aralıklı |
|---|---|---|---|
| **Nişan hilesi** (`Aimbot`) | Anında dönüş, ~20 ms tepki, sıfır sapma | Sapma ve tepki normalin yaklaşık yarısı | Sadece belirli anlarda açık (kaybederken, maç sonunda) |
| **Hız hilesi** (`SpeedHack`) | Hız 1,5–2 kat | Hız %10–15 fazla | Ara ara açılıp kapanıyor |

- Botların yaklaşık **%5'i hileci**, çoğu hafif ya da aralıklı.
- Duvar arkasını görme hilesi **kapsam dışı**.
- **Hile ≠ becerinin 1 olması.** Hileci insan sınırlarını aşar ya da tutarsızdır: nişanı mükemmel ama konum alma ve kararları vasat. Gerçek iyi oyuncu her konuda iyidir.
- Gerçek hayattaki en zor sorun **çok iyi dürüst oyuncuyu hileci sanmamak.** Beceri dağılımının tepesinde dürüst botlar bulunur, yanlış alarmlar bu grupta ayrıca ölçülür.
- Bariz hileyi basit kural da yakalar. ML'in katkısı hafif ve aralıklı hilede gösterilir (Bitirme).
- Demo için: 1 nişan hilecisi (bariz).

### 8.6 Motivasyon ve churn — **Karar** (demodan sonra)
Her botun gizli bir **motivasyon** değeri var (0–1). Formülü biz belirliyoruz, model hiç görmüyor. Başlangıçta rastgele (ör. 0,6–0,9). Her maçtan sonra:

```
motivation += win_bonus
            - loss_penalty * patience_factor
            - tower_lost_penalty
            - stomp_penalty            (çok dengesiz maçta kaybetmek)
            + performance_bonus        (K/D)
            + noise
```

- **Sabır** (`Patience`) gizli bir özellik: sabırsız botlarda cezalar büyük.
- **Bırakma olasılığa bağlı**, kesin eşik yok: motivasyon düştükçe bırakma ihtimali artar.
- **Motivasyon bırakmadan önce davranışı da etkiler:** düştükçe bot daha seyrek oturum açar, oturumları kısalır, daha pasif oynar. Model churn'ü bu izlerden tahmin eder.
- Bırakan botun yerine yeni bot gelir, nüfus sabit kalır.
- Hile yüzünden atılan botlar churn sayılmaz, ayrı etiketlenir.

### 8.7 Oturumlar — **Karar** (demodan sonra)
- Her botun bir **oturum** (`Session`) düzeni var: oturum başında birkaç maç oynar, sonra "çıkar".
- Oturumlar arası boşluk ve oturum uzunluğu motivasyona bağlı.
- Simülasyon saati içinde günler geçer, böylece churn için uzun dönemli veri birikir.

---

## 9. Cevap anahtarı (ground truth) — **Karar**

Her bot için gerçek değerleri tutan, sınavdaki cevap anahtarı gibi bir tablo:

| `bot_id` | `goal` | `method` | `skill_tier` | `skill` | `patience` | `is_cheater` | `cheat_type` | `cheat_severity` | `quit_at` |
|---|---|---|---|---|---|---|---|---|---|

- Bot oluşturulurken **Kafka'ya değil ayrı bir dosyaya** yazılır.
- Veri hattına ve modellere **hiç girmez.** Sadece sonuçları kontrol etmek için kullanılır ("Model 50 hileciden 43'ünü buldu").
- Motivasyon değerinin zaman içindeki seyri de buraya kaydedilir.

---

## 10. Telemetri (olaylar)

### 10.1 İlkeler — **Karar**
- Oyun sadece **ham olay** üretir. Tepki süresi, hız, hile skoru gibi türetilmiş değerleri Spark hesaplar.
- Oyun döngüsü Kafka'yı **asla beklemez.** Olay bir kuyruğa atılır, arka plan gönderir.
- Olaylar ~100 ms'de bir paket halinde, sıkıştırılarak gönderilir.
- Format: başlangıçta JSON. Gerekirse Protobuf/Avro.
- Cevap anahtarı alanları (`skill`, `is_cheater` vb.) **hiçbir olayda bulunmaz.**

### 10.2 Ortak zarf

| Alan | Açıklama |
|---|---|
| `event_id` | Benzersiz kimlik (tekrar gelenleri ayıklamak için) |
| `event_type` | Olayın türü |
| `schema_version` | Şema sürümü (yeni alanlar eklenebilsin diye) |
| `match_id`, `player_id`, `team_id` | Kim, hangi maçta |
| `session_id` | Botun hangi oturumu |
| `sim_time` | Simülasyon saati (saniye) |

### 10.3 Olay tipleri

**Maç içi**

| # | `event_type` | Ek alanlar | Sıklık | Demo |
|---|---|---|---|---|
| E1 | `position` | `x`, `y`, `yaw`, `speed`, `health` | Bot başına saniyede 5 (ayarlanabilir) | ✅ |
| E2 | `target_spotted` | `target_id`, `distance` | Rakip görüş alanına girince | ✅ |
| E3 | `shot` | `weapon`, `yaw`, `turn_angle_200ms`, `target_id`, `distance`, `hit` | Her atış | ✅ |
| E4 | `damage` | `attacker_id`, `target_id`, `amount`, `weapon` | Her isabet | ✅ |
| E5 | `death` | `killer_id`, `victim_id`, `weapon`, `x`, `y` | Her ölüm | ✅ |
| E6 | `respawn` | `x`, `y` | Yeniden doğuş | ✅ |
| E7 | `block_destroyed` | `cell_x`, `cell_y`, `destroyer_id` | Blok yıkılınca | |
| E8 | `build` | `cell_x`, `cell_y` | Blok koyulunca (Öneri) | |
| E9 | `core_event` | `action` (picked/dropped/deposited), `core_id` | Çekirdek olayları | |
| E10 | `tower_event` | `action` (stolen/cashed_out), `tower_id`, `points` | Kule olayları | |
| E11 | `ability_used` | `ability` | Yetenek kullanımı | |

**Maç ve oturum**

| # | `event_type` | Ek alanlar | Demo |
|---|---|---|---|
| E12 | `match_start` | `map`, `teams`, `players`, `loadouts`, `ab_group` | ✅ |
| E13 | `match_end` | `winner_team`, `scores`, `duration` | ✅ |
| E14 | `session_start` | `gap_since_last_session_h` | |
| E15 | `session_end` | `session_duration`, `matches_played` | |
| E16 | `player_quit` | (sadece bırakınca) **Etiket, modele özellik olarak verilmez** | |
| E17 | `player_kicked` | `reason` | ✅ |

### 10.4 Hacim
12 bot × saniyede 5 konum = 60, atış ve hasar ~50, diğerleri 30–40. **Maç başına saniyede ~150 olay.** 50 maçta günde ~650 milyon olay. Hacmin ~%40'ı konum olayı, bu yüzden konum sıklığı ayarlanabilir.

### 10.5 Örnek mesaj (`shot`)
Kafka anahtarı: `match_id`

```json
{
  "event_id": "e8f2a1c4-7b3d-4e2a-9f1c-2d5e8a7b3c1f",
  "event_type": "shot",
  "schema_version": 1,
  "match_id": "m_20261205_0042",
  "session_id": "s_bot0137_0009",
  "player_id": "bot_0137",
  "team_id": 2,
  "sim_time": 184.62,
  "weapon": "rifle",
  "x": 42.5, "y": 17.25,
  "yaw": 271.4,
  "turn_angle_200ms": 38.7,
  "target_id": "bot_0412",
  "distance": 18.3,
  "hit": true
}
```

---

## 11. Veri hattı ile bağlantı

Oyunun veri hattından bilmesi gereken tek şey Kafka. Spark'tan haberi yok.

```mermaid
flowchart LR
    U[Unity<br/>Breakpoint] -->|game-events| K[Kafka]
    K --> S[Spark Streaming]
    S -->|alerts| K
    K -->|alerts| U
    S --> D[(Delta Lake<br/>bronze / silver / gold)]
    D --> B[Spark Batch]
    S --> C[(ClickHouse)]
    B --> C
    C --> G[Grafana]
```

| Topic | Yazan | Okuyan | İçerik |
|---|---|---|---|
| `game-events` | Unity | Spark | 17 olay tipinin hepsi, anahtar `match_id` |
| `alerts` | Spark | Unity | "Şu oyuncuyu at" kararları |

- **Unity yazar** (producer): `game-events`. Yükün neredeyse tamamı.
- **Unity okur** (consumer): sadece `alerts`. Arka plan iş parçacığında dinlenir, gelen uyarı ana döngüde işlenir.
- Bağlantı adresi: `localhost:9092`. Altyapı `C:\dev\GameAnalytics\docker-compose.yml` içinde.
- Kütüphane: `Confluent.Kafka`. **Yedek plan:** Unity'de sorun çıkarsa olaylar küçük bir yerel köprü servise gönderilir, o Kafka'ya yazar.

### 11.1 Demo için hile kuralı — **Karar**
Spark, oyuncu başına son 30 saniyeyi (5 saniyede bir kayarak) özetler:

| Özellik | Kaynak |
|---|---|
| `hit_rate` | `shot.hit` ortalaması |
| `avg_reaction_ms` | `shot` ile aynı hedefe ait son `target_spotted` arasındaki süre |
| `avg_turn_angle` | `shot.turn_angle_200ms` ortalaması |
| `max_speed` | Ardışık `position` olaylarından |

Kural (başlangıç): `hit_rate > 0.9` **ve** `avg_reaction_ms < 80` **ve** en az 10 atış → `alerts`'e uyarı → Unity botu atar, `player_kicked` olayı üretir.

Ölçülecek: **hile başladıktan kaç saniye sonra atıldı** (tespit gecikmesi).

---

## 12. Oynanabilir mod — **Karar**
Önce veri üreten simülasyon. İnsan oyuncu en son işlerden biri, vakit kalırsa. Önce tek bilgisayarda 1 insan + botlar, ağ üzerinden çok oyunculu en son. Kontrolcü arayüzü (8.1) bunu ucuz tutar.

---

## 13. İzleme modu arayüzü

| Öğe | Durum |
|---|---|
| Serbest kamera (yukarıdan, yakınlaştırma, kaydırma) | Karar |
| Bot isimleri ve takım renkleri | Karar |
| Botun üstünde canlı hile skoru (veri hattından gelen) | Öneri |
| Atılan botun ekranda işaretlenmesi | Karar (demo için önemli) |
| Maç skoru ve kalan süre | Karar |

Dashboard Unity içinde değil, ayrı (Grafana).

---

## 14. Ayar değerleri (yolda belirlenecek)

Aşağıdakiler kodda sabit değil, ayar dosyalarında (ScriptableObject) durur. Simülasyonu çalıştırıp veriye bakarak ayarlanır.

| Grup | Değerler |
|---|---|
| Harita | Boyut, blok yoğunluğu, blok canı |
| Silahlar | Hasar, menzil, atış hızı, saçılma |
| Hareket | Bot hızı, dönüş hızı sınırı |
| Çekirdek/kule | Kule ve çekirdek sayısı, çekirdek değeri, yatırma/çalma/geri sayım süreleri, %65/%35 paylaşımı |
| Maç | Süre, yeniden doğma süresi |
| Botlar | Profil ağırlıkları, beceri dağılımı, nişan parametreleri |
| Hileler | Hileci oranı, şiddet değerleri, aralıklı hilenin açık kalma süresi |
| Motivasyon | Bonus ve ceza katsayıları, bırakma olasılık eğrisi |
| Telemetri | Konum gönderme sıklığı, paket süresi |

---

## 15. Riskler

| Risk | Yedek plan |
|---|---|
| `Confluent.Kafka` Unity'de çalışmazsa | Yerel köprü servis |
| Yıkım ve yol bulma uzun sürerse | Önce yıkımsız harita |
| Botlar yeterince farklı davranmazsa | Parametre farklarını büyüt, veriye erken bak |
| Hızlandırılmış zamanda davranış bozulursa | Zaman çarpanını düşür, sabit adımlı simülasyon |
| Kaynak yetmezse (7600X, 32 GB) | Maç sayısını ve konum sıklığını düşür |

---

## 16. Karar günlüğü

| Tarih | Karar |
|---|---|
| 2026-10-17 | Hoca konuyu onayladı. Gerçek oyuncu testi isteğe bağlı |
| 2026-11-27 | Önce veri üreten simülasyon, oynanabilirlik en son |
| 2026-11-27 | Izgara tabanlı blok yıkım, 2–3 silah, eşya yok, duvar arkası hilesi yok |
| 2026-11-27 | Bot eksenleri: tarz, beceri, hile ayrı. Motivasyon formülünü biz belirliyoruz |
| 2026-11-27 | Mimari: Lambda (Kafka → Spark Streaming/Batch → Delta → ClickHouse → Grafana) |
| 2026-11-27 | Hoca görüşmesi: hile tespiti projenin yıldızı, churn ikinci plan. 11 Aralık'ta çalışan demo |
| 2026-11-28 | Oyunun adı **Breakpoint**. Unity 6 + URP |
| 2026-11-28 | Tüm isimlendirmeler İngilizce |
| 2026-11-28 | Harita 48×48. Tema önemsiz. Çekirdek/kule = "al, koy, süre dolana kadar koru" (hocaya para kutusu + ATM diye anlatıldı) |
| 2026-12-03 | `Patrol` kaldırıldı, yerine genel `DoObjective` eylemi geldi. Online oyunda amaçsız devriye yok; botun ana görevini profili belirler |
| 2026-12-05 | Kuleler ortak ve rastgele yerde; yatıran takımın olur, çalınabilir. Geri sayımda %35 tutana akar, süre dolunca %65 o an tutana. Haritada 4 kule, 2 çekirdek. Puan yalnızca görevden |
| 2026-12-07 | Bot beyni yeniden tasarlandı (8.3): duyular + fark etme çubuğu, hafıza kartları, zil, öncelik → paket, ortak pano, yer seçici. Kişilik = beceri seviyesi + amaç + yöntem |
