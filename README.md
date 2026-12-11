<div align="center">

# ✦ N O V A ✦
### Discord Rich Presence Studio

Kendi Discord hesabın için tamamen özelleştirilebilir, yerel (native) bir Rich Presence uygulaması.<br>
Profil durumları, canlı değişkenler ve **YouTube Music** paylaşımı: kapak, sanatçı, ilerleme çubuğu.

[**⬇ Nova'yı indir (Setup.exe)**](https://github.com/rimukyizm/nova/releases/latest/download/Nova-win-Setup.exe)

![C#](https://img.shields.io/badge/C%23-.NET%2010-7c3aed?style=flat-square) ![WPF](https://img.shields.io/badge/UI-WPF-d6b67a?style=flat-square) ![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011-0a0a0d?style=flat-square) ![Lisans](https://img.shields.io/badge/lisans-PolyForm%20Noncommercial-d6b67a?style=flat-square)

<img src="docs/studio.png" width="860" alt="Nova Stüdyo">

</div>

C# / .NET 10 / WPF ile yazıldı: Electron, Node.js veya HTML yok. Discord ile doğrudan yerel kanal (`discord-ipc`) üzerinden konuşur, harici bir RPC kütüphanesi kullanmaz. Bot değildir: senin hesabının durumunu bilgisayarındaki Discord uygulaması üzerinden değiştirir.

## Kurulum

[Releases](https://github.com/rimukyizm/nova/releases/latest) sayfasından `Nova-win-Setup.exe`'yi indir ve çalıştır. Nova `%LocalAppData%\Nova` klasörüne kurulur ve masaüstü ile Başlat menüsüne kısayol ekler.
Kaldırmak için: Ayarlar › Uygulamalar › Nova › Kaldır.

## İlk kullanım

1. https://discord.com/developers/applications adresinde **New Application** oluştur ve adını **Nova** koy. Discord'da “… oynuyor” kısmında görünen ad budur.
2. **Application ID**'yi kopyala ve Stüdyo'daki *Uygulama Kimliği* alanına yapıştır.
3. İstersen **Rich Presence › Art Assets**'e görsel yükle; adını *Görseller* alanına yaz ya da ▾ ile seç. `https://` ile başlayan bir görsel bağlantısı da kullanabilirsin.
4. **Yayını Başlat**. Discord masaüstü uygulaması açık olmalı.

## Özellikler

- Sınırsız profil: oluştur, kopyala, sil, içe ve dışa aktar.
- Aktivite türleri: Oynuyor, Dinliyor, İzliyor, Yarışıyor. Üye listesinde uygulama adı, durum ya da detay satırı gösterilebilir.
- Detay ve durum satırları canlı değişken alır: `{saat}`, `{tarih}`, `{gun}`, `{ay}`, `{sure}`, `{profil}`, `{kullanici}`.
- Büyük ve küçük görsel (yüklenmiş görsel adı veya bağlantı) ile üzerine gelince çıkan yazılar.
- Zaman: yok, oturum süresi, anlık saat, özel başlangıç, geri sayım.
- Parti boyutu (2 / 4) ve iki buton.
- Discord'da nasıl görüneceğini gösteren canlı önizleme.
- Discord kapanıp açılınca kendiliğinden yeniden bağlanır ve hız sınırına (20 saniyede 5 güncelleme) uyar.
- Tepside çalışır, Windows açılışında sessizce başlayabilir.
- Görünüm ayarları: 6 Nowa arka planı veya kendi görselin, vurgu rengi, karartma, bulanıklık ve parıltı efekti.
- Otomatik güncelleme (Velopack): yalnızca değişen kısım indirilir (fark paketi).

## Müzik (YouTube Music)

Müzik sayfasında **Müzik Paylaşımını Başlat**'a bas. YouTube Music'te çalan şarkı Discord'da "… dinliyor" olarak görünür: kapak, şarkı, sanatçı, ilerleme çubuğu ve "YouTube Music'te dinle" butonu.

- Şarkı Windows medya kontrollerinden okunur. Tarayıcı sekmesi, YouTube Music web uygulaması (PWA) ve masaüstü uygulamaları desteklenir; eklenti gerekmez.
- Tarayıcıda YouTube Music penceresi veya sekmesi bir kez görüldükten sonra, sekme arka plana alınsa da paylaşım sürer. Başka bir oynatıcıyı da paylaşmak için listede **Her zaman paylaş**'ı aç.
- Kapak, şarkı adı ve sanatçıyla iTunes'ta, bulunamazsa Deezer'da aranır. Sanatçı eşleşmezse yanlış kapak yerine yedek görsel kullanılır.
- Discord'da "YouTube Music dinliyor" yazması için Developer Portal'da adı **YouTube Music** olan ikinci bir uygulama oluştur ve kimliğini Müzik sayfasına yapıştır.
- Müzik çalarken müzik etkinliği profil durumunun yerine geçer. Müzik durunca profil durumu geri gelir.

<div align="center"><img src="docs/settings.png" width="760" alt="Nova Ayarlar"></div>

## Düşük RAM

- Pencere kapatıldığında arayüz tamamen yok edilir: görseller bellekten atılır, çöp toplanır ve çalışma kümesi kırpılır. Tepsideki Nova yalnızca Discord bağlantısını taşır.
- Ölçülen değerler: tepside yaklaşık **11 MB** çalışma kümesi. Windows açılışında başlarsa pencere hiç oluşturulmaz (yaklaşık **12 MB**).
- WinForms yüklenmez; tepsi simgesi doğrudan Windows API'siyle (`Shell_NotifyIcon`) çizilir.
- Çöp toplayıcı ayarları: iş istasyonu GC, eşzamanlı GC kapalı, `ConserveMemory`.
- Arka planda saniyelik zamanlayıcı çalışmaz. Dinamik metin varsa en fazla 30 saniyede bir uyanır, yoksa tamamen bekler.

## Yeni sürüm yayınlamak (otomatik güncelleme)

```powershell
.\build\publish.ps1
```

Komut sürümü otomatik artırır (1.0.1 → 1.0.2), derler ve `releases\` klasörüne kurulum ile güncelleme paketlerini yazar. Kurulu Nova bu klasörü açılışta ve 3 saatte bir denetler. Yeni sürümü bulunca arka planda indirir:
- Nova tepsideyse sürümü sessizce kurar ve yayına kaldığı yerden devam eder.
- Pencere açıksa üst çubukta “Yeniden başlat” düğmesi çıkar. Düğmeye basılmazsa güncelleme bir sonraki açılışta kurulur.

### Başka bilgisayarlara dağıtmak (GitHub)

Güncellemelerin arkadaşlarının bilgisayarına da gitmesi için bir GitHub deposu kullan:

```powershell
.\build\publish.ps1 -Feed https://github.com/rimukyizm/nova -GitHubToken (gh auth token)
```

Kaynak `build\update-feed.txt` dosyasında saklanır, sonraki yayınlarda tekrar yazman gerekmez. Bu kaynakla derlenen sürümler güncellemeleri GitHub Releases'tan alır. Mevcut kurulumlar için kaynak Ayarlar › Güncellemeler › *Güncelleme kaynağı* alanından da değiştirilebilir.

## Klasörler

| Yol | İçerik |
| --- | --- |
| `src/Nova` | Uygulama kaynak kodu (C# / WPF) |
| `src/Nova/Discord` | IPC istemcisi, aktivite oluşturucu, yayın döngüsü |
| `src/Nova/Assets` | Yazı tipleri (Manrope, Cinzel, OFL lisanslı), Nowa arka planları, ikon |
| `tools/make_assets.py` | Arka planları ve ikonu `Desktop\nowa` klasöründen yeniden üretir |
| `build/publish.ps1` | Derleme, paketleme ve yayınlama |
| `releases/` | Setup.exe ve güncelleme paketleri (yerel güncelleme kaynağı) |
| `%AppData%\Nova` | Ayarlar, profiller ve günlük (`nova.log`) |

## Geliştirme

```powershell
dotnet run --project src\Nova
```

Gereken: .NET 10 SDK. Paketleme için `vpk` (betik eksikse kendisi kurar).

## Lisans

Nova, [PolyForm Noncommercial 1.0.0](LICENSE.md) lisansıyla paylaşılır. © 2026 **NovaSpower**

- ✅ Kişisel ve ticari olmayan kullanım serbest: indir, kullan, incele, değiştir, paylaş.
- ✅ Kodu kendi projende kullanabilirsin; ancak dağıttığın her kopyada lisans metni ve **NovaSpower** bildirim satırları (`Required Notice:`) yer almalı.
- ❌ Nova'yı veya ondan türetilen bir projeyi **ücretli satmak** ya da ticari amaçla kullanmak yasaktır.
- Ticari kullanım için izin almak isteyenler GitHub üzerinden iletişime geçebilir.

Üçüncü taraf bileşenler ve yazı tipleri için: [NOTICE.md](NOTICE.md)
