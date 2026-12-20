# Churn: kararlar ve plan

Teslim: **25 Aralık 2026 Cuma** (veri + tahmin). Konuşma: 19 Aralık. GDD 8.6 ve 8.7'nin üstüne gelir; çelişirse bu belge geçerli.
Şu an **hile kapsam dışı**, tek odak churn. Cumaya API sunucusu ve ekran yok.

## Parçalar

| Parça | Ne | Dil / yer |
|---|---|---|
| Oyun | Listedeki botlarla arka arkaya maç oynar, `world_id` ve `sim_day` alanlarını olaylara yazar | Unity, `Assets/` |
| Dünya yöneticisi | Havuz, günler, kişilik, heves, eşleştirme, maç listeleri. Komutla çalışan program | Python, `manager/` |
| Kafka + Spark | Olayları taşır, maç başına oyuncu karnesi ve özet tablo çıkarır | Python, `pipeline/` |

## Dünya ve zaman
- Dünya = oyuncu havuzu + zaman çizgisi (geçmiş değişmez) + tohum.
- **Zaman (v1):** Ayrıntılı saat yok; sadece `sim_day` (1, 2, 3...) ve gün içi maç sırası.
- **Hazır paketler (komut satırından):** `dengeli` (karışık seviye) ve `sert_ortam` (The Finals tarzı: deneyimli çok, yeni gelen kolay ezilir). İsteğe bağlı elle havuz tanımı.
- **Takım kurma (v1):** Yarı-beceriye göre (yakın beceridekileri eşleştirme eğilimi + küçük rastgelelik). Ayrı strateji olarak yazılır, ileride değiştirilebilir.
- Olaylar üç kaynaktan: maç içi, kişisel (dış hayat molası), dünya (ör. kısa süreli bug/kötü eşleşme günü).

## Kişilik, heves ve oturum (v1)
- Her oyuncunun doğuştan **0–1 arası 3 kişilik ekseni** var (gizli, modele gitmez):
  - **Sabır (`patience`):** Düşükse yenilgi/kötü olaylar hevesi hızlı kırar; maç içi görevden kopma eşiği düşer.
  - **Odak (`focus`):** Düşükse heves düştükçe tepki süresi uzar, nişan sapması artar.
  - **Rekabetçilik (`competitiveness`):** Galibiyet/ezilme puan farkının hevese çarpanı ve kaybederken oyun içi ağırlıkları.
- **Heves faktörleri (v1):** Galibiyet/mağlubiyet, üst üste yenilgi serisi, ezilerek kaybetme (büyük puan farkı), kendi normalinin altında kalma, son anda kule kaybetme, dış hayat molası, dünya olayı.
- **Oyun içi etki:** `heves = 1.0` iken bot bugünküyle aynı oynar. Heves düştükçe `(1 - heves)` ve kişilik eksenleri Utility AI ağırlıkları ile `BotAim` parametrelerini yumuşakça kaydırır.
- **Python davranış akışı (v1):**
  1. Gün başı: dış hayat zarı (rastgele mola) → heves × `normal_gunluk_mac` + küçük gürültü ile hedef maç sayısı.
  2. Yarı-beceriye göre 12'lik maçlar kurulur, Unity oynatır, maç sonu özeti döner.
  3. Maç sonu: olaylar × kişilik çarpanları + küçük gürültü ile heves güncellenir (0–1).
  4. Heves sert düştüyse oturum erken kapanabilir.
  5. Gün sonu: bırakma kuralı kontrol edilir; bırakanın yerine yeni oyuncu gelir.

## Bırakma (etiketleme)
- **Normalin oluşması:** İlk **7 gün** (en az 3 maç; 3'ten az oynadıysa tutunamamış sayılır).
- **Bırakma kuralı:** Oyuncu **21. günden** itibaren (7 gün normal + 14 gün gözlem) her gün kontrol edilir. Son 14 gün ortalaması ilk 7 gün ortalamasının **%25'inin (1/4) altına düştüğü ilk gün** kalıcı olarak "bıraktı" işaretlenir; yerine yeni oyuncu gelir.
- **Model hedefi:** Her oyuncu-gün satırında *"Önümüzdeki 7 gün içinde bırakacak mı?"* (`1` = 1–7 gün içinde bırakacak, `0` = devam). Bıraktıktan sonraki günler eğitime girmez.
- Model gizli değerleri (heves, kişilik, beceri, bırakma bilgisi) görmez.

## Veri sözleşmesi (şema)
1. **Yönetici → Unity (maç listesi JSON):** `world_id`, `seed`, `matches[]` (`match_id`, `sim_day`, `match_order`, `match_duration_s`, `tower_countdown_s`, `players[]`: `player_id`, `session_id`, `team_id`, `skill`, `goal`, `method`, `motivation`, `patience`, `focus`, `competitiveness`). Gizli alanlar Kafka'ya **asla** yazılmaz.
2. **Unity + Yönetici → Kafka (`game-events`, `schema_version = 2`):** Mevcut ortak zarfa `world_id` ve `sim_day` eklenir. Maç içi olayları Unity; `session_start`, `session_end` ve `world_event` olaylarını Yönetici yazar.
3. **Cevap anahtarı (`worlds/<world_id>/ground_truth.jsonl`, Kafka'ya girmez):** Oyuncu profilleri, günlük gizli heves seyri ve `churned_day`. Sadece değerlendirmede kullanılır.

## Model
- Soru: "Bu oyuncu önümüzdeki 7 gün içinde bırakacak mı?"
- İpuçları: giriş sıklığı, günlük maç sayısı, maçta yaşananlar, kendi eski haline göre oyunu.
- Modeller: lojistik regresyon, random forest, güçlendirilmiş ağaçlar. LSTM ve hayatta kalma analizi sonra.
- Ayrım **dünyalara** göre: N eğitim, X doğrulama, T test (sayılar hız ölçümünden sonra kesinleşir).
- Ölçü: yakalama oranı, alarm doğruluğu; basit kuralla ("3 gündür girmedi") karşılaştırma.
- Gösterilecek: dünyanın gidişatı, model ve basit kural, riskli oyuncular ve nedeni, birkaç oyuncu hikâyesi.

## Hız ölçümünden sonra kesinleşecek
- Maç süresi ve kule geri sayımı (ikisi de ayar).
- Dünyanın boyu (oyuncu sayısı, gün sayısı, N/X/T dünya sayıları).

## Uygulama sırası
1. **Oyun (Unity):** listeden maç, `world_id`/`sim_day`, arka arkaya ekransız maç, hız ölçümü
2. **Oyun (Unity AI):** kişilik + hevesin Utility AI ve `BotAim` formüllerine bağlanması
3. **Yönetici (Python):** havuz, kişilik/heves döngüsü, eşleştirme, maç listesi ve cevap anahtarı
4. **Spark (`pipeline/`):** maç karnesi, günlük özet tablo ve etiketleme
5. **Model ve sunum**
