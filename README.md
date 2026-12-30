# Keldoryx Shell Menu — "Özel Özellikler"

Şero Teknoloji / Keldoryx. Windows 11 Explorer sağ tık menüsüne **tek bir "Özel Özellikler"** girdisi ekler.
Tıklandığında seçili dosya, klasör ve sürücüler kompakt bir yönetim penceresinde açılır.

## Mimari

```
Explorer sağ tık
   │  IExplorerCommand (COM, CLSID {7394CFC1-E3FC-4FD6-9153-F281A3186D9A})
   ▼
Keldoryx.ShellMenu.ShellExt.dll   C++20 / WRL, CRT statik bağlı, simge gömülü (~280 KB)
   │  seçimi %TEMP%\Keldoryx\ShellMenu\sel-*.json dosyasına yazar
   │  → Keldoryx.ShellMenu.App.exe --selection-file <json>
   ▼
Keldoryx.ShellMenu.App.exe         .NET 10 WPF (Fluent), tek örnek: Mutex + adlandırılmış kanal (CurrentUserOnly)
   │  OperationRunner ile işlemi normal yetkide dener
   │  erişim reddi → kullanıcı onayı → UAC
   ▼
Keldoryx.ShellMenu.Elevated.exe    requireAdministrator; istek JSON + SHA-256 özeti, beyaz listeli işlemler
   └─ hepsi aynı çekirdeği kullanır: Keldoryx.ShellMenu.Core (servisler, işlem günlüğü, geri alma)
```

| Proje | İçerik |
|---|---|
| `src/Keldoryx.ShellMenu.ShellExt` | `IExplorerCommand` + `IObjectWithSite`. Klasör arka planında da çalışır (etkin görünümün klasörünü alır). Sanal öğelerde (Denetim Masası vb.) gizlenir. |
| `src/Keldoryx.ShellMenu.Core` | Delete, FolderIcon, Permission, Hash, Link, Attribute ve Launcher servisleri; `OperationRunner`, JSONL işlem günlüğü, geri alma, yükseltme protokolü. AOT uyumlu (`IsAotCompatible`, kaynak üretimli JSON). |
| `src/Keldoryx.ShellMenu.App` | WPF Fluent arayüz. Sistem/Açık/Koyu tema (Sistem modu Windows Gündüz/Gece ayarını canlı izler); Turuncu / Mavi / Yeşil / Mor-Siyan / Windows aksanları. |
| `src/Keldoryx.ShellMenu.Elevated` | UAC yardımcısı (`ElevatedHost`): istek dosyası onaydan sonra değiştirilirse reddeder. |
| `tests/Keldoryx.ShellMenu.Core.Tests` | xUnit v3, 146 test (Microsoft.Testing.Platform). |
| `packaging/` | Sparse MSIX manifesti ve logolar. Logolar `source/logo.webp` dosyasından, exe/DLL simgesi `source/app-icon.webp` dosyasından üretilir. |

## Özellikler

- **Silmeye Zorla:** Explorer'ın silemediği öğeleri kaldırır.
  - Kilitli dosyalar: Restart Manager ile kilitleyen işlemi bulur, isteğe bağlı kapatır.
  - ReadOnly, Hidden ve System öznitelikleri temizlenir.
  - 260 karakteri aşan yollar ve sonu nokta/boşluk olan ya da `con`/`aux` gibi adlar `\\?\` ile silinir.
  - "Erişim engellendi" durumunda yönetici modda sahiplik alınır, tam denetim verilir ve yeniden denenir.
  - Kullanımdaki öğeler yeniden başlatmada silinmek üzere zamanlanabilir.
  - Junction ve symlink hedeflerine asla inilmez.
  - Kalıcı silmeden önce onay istenir; Geri Dönüşüm Kutusu seçeneği de var.
- **Güvenli Silme:** Dosyaların üzerine 1, 3 ya da 7 geçişle rastgele veri yazılır, adları rastgele bir adla değiştirilir ve silinir. **SSD notu:** aşınma dengeleme ve TRIM nedeniyle eski veri diskin başka bir bölgesinde kalabilir; SSD'de en güvenli yöntem BitLocker ya da üreticinin güvenli silme aracıdır. Bu yöntem en çok HDD ve USB belleklerde etkilidir.
- **Dosyayı Kim Kilitliyor?:** Seçili dosyaları (klasörlerde içindeki dosyaları) kullanan programları Restart Manager ile listeler; programa kapatma isteği gönderir ya da işlemi sonlandırır.
- **Klasör Boyutu Analizi:** Alt klasörleri ve en büyük dosyaları boyuta göre sıralar; çift tıkla alt klasöre inilir. Bağlantıların hedeflerine inmez.
- **Toplu Yeniden Adlandırma:** `{name}`, `{n:3}`, `{date:yyyyMMdd}`, `{created}`, `{now}`, `{parent}`, `{ext}` belirteçleri; bul/değiştir (düzenli ifade), harf dönüşümü, canlı önizleme, çakışma denetimi ve geri alma.
- **Dosya Tarihleri:** Oluşturulma, değiştirilme ve erişim tarihlerini toplu (isteğe bağlı özyinelemeli) değiştirir; eski tarihler geri alınabilir.
- **İçeriği Panoya Kopyala:** Metin dosyasının içeriğini (UTF-8, UTF-16, Türkçe ANSI) ya da resmi dosyayı açmadan panoya kopyalar.
- **Kopyala / Taşı:** Seçili öğeleri kaydedilmiş sık kullanılan klasörlere tek tıkla kopyalar ya da taşır. Ad çakışmasında "ikisini de tut", "üzerine yaz" ya da "atla". Aynı sürücüde taşıma anında yapılır; farklı sürücüde önce kopyalanır, sonra kaynak silinir.
- **Arşiv:** Seçimden ZIP oluşturma (sıkıştırma düzeyi, isteğe bağlı tarih damgası) ve ZIP / TAR / TAR.GZ açma. Var olan dosyaların üzerine yazılmaz; hedef klasörün dışına çıkan girdiler reddedilir.
- **Toplu Dönüştürme:** Resimleri PNG, JPEG (kalite ayarlı), BMP, TIFF ya da GIF'e çevirir ve oranı koruyarak küçültür. Kaynak olarak WIC'in okuyabildiği her biçim kullanılabilir (WebP ve HEIC, codec kuruluysa). Metin dosyalarının kodlamasını (UTF-8, UTF-8 BOM, UTF-16 LE, Windows-1254) ve satır sonunu (CRLF/LF) değiştirir; özgünler yedeklenir ve geri alınabilir.
- **Dosya Böl / Birleştir:** Büyük dosyayı `ad.001`, `ad.002` … parçalarına ayırır ve `ad.sha256` özet dosyası yazar. Birleştirmede özet varsa sonuç doğrulanır; uyuşmazsa çıktı silinir.
- **Klasör Rengi ve Açıklaması:** 11 hazır renkte klasör simgesi (uygulama içinde çizilir, `%LOCALAPPDATA%\Keldoryx\ShellMenu\folder-colors` altına yazılır) ve Explorer ipucunda görünen açıklama (`desktop.ini` InfoTip). Geri alınabilir.
- **Ana sayfa:** Tüm özellikler gruplar halinde küçük ikonlu butonlarla tek ekranda.
- **Hızlı arama:** Kenar çubuğundaki arama kutusu (Ctrl+K); Türkçe karakterler ve büyük/küçük harf yok sayılır.
- **Sağ tık menüsünü özelleştirme:** Ayarlar > Sağ tık menüsü bölümünde komutlar alt menüde gösterilebilir; hangilerinin görüneceği ve sırası seçilir. Ayar `HKCU\Software\Keldoryx\ShellMenu\Menu` altında tutulur ve menü her açılışta okur.
- **Dil:** Türkçe ve İngilizce arayüz (Ayarlar > Dil). "Otomatik" Windows dilini izler.
- **Klasör Simgesi:** ICO/DLL/EXE seçici ve simge ızgarası. `desktop.ini` UTF-16 olarak, gizli+sistem öznitelikle yazılır ve diğer ayarlar korunur. Explorer'a bildirim gönderilir, isteğe bağlı `ie4uinit -show` çalıştırılır. Önceki durum yedeklenir ve geri alınabilir.
- **Yetkiler:** Sahiplik alma (özyinelemeli, SeTakeOwnership). İzin ekleme/kaldırma, kalıtımı açma/kapatma ve varsayılana sıfırlama (`icacls /reset` benzeri). Her değişiklikten önce SDDL tabanlı ACL yedeği alınır; tek tıkla geri yüklenir.
- **Akıllı Yol Kopyalama:** Windows, `/`, tırnaklı, `\\?\`, kaçışlı, WSL, `file://` ve yalnızca ad biçimleri.
- **Hash:** SHA-256 ve BLAKE3 (akışlı, ilerlemeli, iptal edilebilir). Doğrulamada diğer algoritma da denenir. `sha256sum`/`b3sum` biçimli kontrol dosyaları okunur ve yan dosya yazılabilir.
- **Bağlantılar:** Symlink (göreli seçeneğiyle), Junction (`FSCTL_SET_REPARSE_POINT`) ve Hard link. Bağlantı inceleme, hard link'in diğer adlarını listeleme, kırık bağlantı taraması ve kaldırma.
- **Öznitelikler:** Üç durumlu Hidden/System/ReadOnly, özyinelemeli uygulama ve geri alma.
- **Terminal / Araçlar:** Windows Terminal, PowerShell 7, Windows PowerShell, cmd ve VS Code; yönetici olarak açma seçeneği. Araç listesi `settings.json` içinden düzenlenir.
- **Güncellemeler:** GitHub Releases üzerinden. Açılışta günde bir kez otomatik denetim ve Ayarlar > Güncellemeler bölümünde "Güncellemeleri denetle" düğmesi. İndirilen paketin SHA-256 özeti doğrulanmadan kurulmaz. Yeni pakette olmayan eski sürüm dosyaları (önceki dosya listesi `app-files.txt` ya da kurulum kaydından okunur) güncellemede silinir; kurulum programının dosyalarına ve listede olmayan dosyalara dokunulmaz.
- **Hakkında:** Tüm özelliklerin ayrıntılı açıklaması, sürüm ve kurulum bilgileri.
- **Günlük ve Geri Al:** Tüm işlemler `%LOCALAPPDATA%\Keldoryx\ShellMenu\logs\operations.jsonl` dosyasına yazılır. Simge, ACL, öznitelik ve bağlantı işlemleri tek tıkla geri alınır.

## Derleme

Gereksinimler: .NET 10 SDK, Visual Studio 2026 (MSVC v145, "C++ ile masaüstü geliştirme") ve Windows SDK 10.0.26100.

```powershell
pwsh ./build.ps1                 # C++ + .NET + testler → artifacts\bin\Release
pwsh ./build.ps1 -Register       # derle, test et, Classic kayıt
```

## Kayıt / kaldırma

**Classic (önerilen geliştirme modu, yönetici gerekmez):** HKCU'ya COM sınıfı ve `*`, `Directory`, `Directory\Background`, `Drive` fiilleri yazılır. Windows 11'de girdi "Daha fazla seçenek göster" menüsünde görünür.

```powershell
pwsh scripts/register.ps1
pwsh scripts/unregister.ps1 -Verify               # kalıntı kontrolüyle kaldır
pwsh scripts/unregister.ps1 -RestartExplorer      # DLL Explorer'da yüklüyse kilidi bırak
pwsh scripts/unregister.ps1 -RemoveUserData       # günlük, yedekler ve ayarları da sil
```

**Sparse MSIX (Windows 11'in yeni, üst seviye menüsü):** Paket kimliği gerekir. Windows imzasız paketlerde `Executable`'a izin vermediği için paket kendinden imzalı bir geliştirici sertifikasıyla imzalanır. Sertifikaya güven eklemek bir kez yönetici PowerShell'i gerektirir:

```powershell
pwsh scripts/register.ps1 -Mode Sparse -TrustCertificate
```

Üretimde paketi güvenilir bir kod imzalama sertifikasıyla imzalayın. `desktop5:ItemType` sürücüleri kapsamadığından sparse modda sürücü kökleri için klasik `Drive` fiili de kaydedilir.

Dosyalar `%LOCALAPPDATA%\Programs\Keldoryx\ShellMenu` klasörüne kopyalanır. Böylece Explorer'ın yüklediği DLL derleme çıktısını kilitlemez. DLL Explorer'da yüklüyken yeniden derlemek için önce `unregister.ps1 -RestartExplorer` çalıştırın.

## Komut satırı

```powershell
Keldoryx.ShellMenu.App.exe "C:\yol\bir" "D:\yol\iki"            # doğrudan yollar
Keldoryx.ShellMenu.App.exe --selection-file sel.json --page hash   # shell eklentisinin kullandığı biçim
```

`--page` değerleri: `home`, `delete`, `icon`, `acl`, `path`, `hash`, `links`, `attrs`, `tools`, `log`, `settings`. Pencere açıkken yapılan ikinci başlatma, seçimi çalışan pencereye iletir.

## Güncellemeler ve sürüm yayımlama

Uygulama `github.com/ozgunsero/Keldoryx.ShellMenu` deposunun en son sürümünü denetler. Release'te `Keldoryx.ShellMenu-<sürüm>-win-x64.zip` paketi ve özeti (GitHub varlık özeti ya da `.sha256` yan dosyası) bulunmalıdır.

Güncelleme akışı:
1. Paket `%TEMP%\Keldoryx\ShellMenu\updates` altına indirilir, özeti doğrulanır ve açılır.
2. Pencere kapanır. Paketteki yeni sürüm dosyaları kurulum klasörüne kopyalar ve uygulamayı yeniden açar.
3. Explorer'ın yüklediği menü DLL'inin üzerine yazılamaz. Bu yüzden eski DLL yeniden adlandırılıp kenara alınır; yeni menü Explorer yeniden başlayınca devreye girer. Kenara alınan dosya sonraki açılışta silinir.

Yeni sürüm yayımlamak için tek komut:

```powershell
pwsh scripts/publish-release.ps1 -Version 0.11.0           # yayımla
pwsh scripts/publish-release.ps1 -Version 0.11.0 -DryRun   # her şeyi üret ama commit/gönderim yapma
```

Betik sırasıyla şunları yapar:
1. Denetler: `master` dalı, temiz çalışma ağacı, `origin` ile eşit, etiket ve release yok, sürüm büyük.
2. Sürümü `Directory.Build.props` ve eklenti DLL'inin sürüm bilgisine (`resource.rc`) yazar.
3. Derler, testleri çalıştırır, güncelleme zip'ini ve Setup.exe'yi üretir.
4. Zip'te imzalı sparse paket yoksa durur (`-AllowNoSparse` ile geçilebilir).
5. "Sürüm X" commit'ini ve `vX` etiketini gönderir. GitHub Actions release'i oluşturur.
6. CI bitince onun imzasız zip'ini yerel imzalı zip ile değiştirir, Setup.exe'yi ekler ve boyutları doğrular.

Gönderimden sonra bir adım başarısız olursa, düzeltip `pwsh scripts/publish-release.ps1 -UploadOnly` ile yalnızca yüklemeyi tekrarlayın. `-Prerelease` ön sürüm olarak işaretler; güncelleyici ön sürümleri görmez.

## Kurulum paketi (Setup.exe)

Son kullanıcı için tek dosyalık kurulum paketi, Setup Builder ile üretilir:

```powershell
pwsh scripts/build-setup.ps1            # derle, paketle: artifacts\release\Keldoryx.ShellMenu-<sürüm>-Setup.exe
pwsh scripts/build-setup.ps1 -Upload    # Setup.exe'yi mevcut v<sürüm> release'ine de yükle
```

- **Kurulum yeri ve yetki:** Kurulum kullanıcıya özeldir: `%LOCALAPPDATA%\Programs\Keldoryx\ShellMenu`. Yönetici izni gerekmez. Güncelleyici de bu klasöre yönetici izni olmadan yazabilir.
- **Kurulumdan sonra:** `Keldoryx.ShellMenu.App.exe --register` menüyü kaydeder. Paket içinde imzalı sparse paket (`Keldoryx.ShellMenu.Sparse.msix`) ve açık imza sertifikası (`Keldoryx.ShellMenu.Dev.cer`) vardır. Sertifika bu bilgisayarda güvenilir değilse bir kez yönetici onayı (UAC) istenir ve sertifika `LocalMachine\TrustedPeople` deposuna eklenir; girdi Windows 11'in yeni menüsünde üst seviyede görünür. Onay verilmezse menü klasik menüye ("Daha fazla seçenek göster") kaydolur.
- **Kaldırmadan önce:** `--unregister --release` kaydı siler, sertifikaya verilen güveni geri alır (yine UAC ister) ve Explorer'ın kilitli tuttuğu DLL'i kurulum klasöründen çıkarır; böylece klasör tamamen silinir.
- **Sessiz kurulum:** `Keldoryx.ShellMenu-<sürüm>-Setup.exe /silent [--dir=<klasör>]`
- **Sessiz kaldırma:** `"%LOCALAPPDATA%\Programs\Keldoryx\ShellMenu\Uninstall.exe" --uninstall /silent`
- **Setup Builder'ın yeri:** Betik Setup Builder'ı bu deponun yanındaki `SetupBuilder` klasöründe arar. Başka bir yerdeyse `-SetupBuilderDir` parametresini ya da `KELDORYX_SETUPBUILDER` ortam değişkenini kullanın.
- **.NET gereksinimi:** Uygulama .NET 10 Desktop Runtime gerektirir. Kurulum sihirbazı bunu denetler; eksikse Microsoft'un resmî adresinden indirip (yönetici onayıyla) kurar.
- **İmza sertifikası:** Yükseltilmiş yardımcı yalnızca parmak izi `KeldoryxCertificate.Thumbprint` (Core\Registration\CertificateTrust.cs) olan sertifikayı ekler/kaldırır. `package-release.ps1` sparse paketi yalnızca bu sertifikayla imzalanmışsa pakete koyar. Sertifika yenilenirse bu sabiti güncelleyin.

## winget

Yayımlanan her sürüm için `pwsh scripts/winget-manifest.ps1 [-Version x.y.z]` winget manifestlerini `packaging/winget/manifests/s/SeroTeknoloji/KeldoryxShellMenu/<sürüm>/` klasörüne yazar (Setup.exe'nin SHA-256 özetiyle). Klasör, microsoft/winget-pkgs deposundaki yolla aynıdır. Yerelde denemek için: `winget install --manifest <klasör>`. Kurulum kullanıcıya özeldir (`/silent`); .NET 10 Desktop Runtime bağımlılık olarak tanımlıdır.

## Lisans

MIT. Ayrıntılar için [LICENSE](LICENSE) dosyasına bakın.
