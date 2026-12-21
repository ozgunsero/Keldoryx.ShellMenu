using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core.Interop;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class AboutPage : PageBase
{
    public sealed record Feature(string Glyph, string Title, string Summary, IReadOnlyList<string> Points);

    public static readonly IReadOnlyList<Feature> AllFeatures =
    [
        new("", "Silmeye Zorla",
            "Explorer'ın \"silinemiyor\" dediği dosya ve klasörleri kaldırır.",
            [
                "Kilitli dosyalar: dosyayı kullanan programları bulur (Restart Manager) ve isterseniz kapatır.",
                "Salt okunur, gizli ve sistem öznitelikleri silmeden önce kendiliğinden temizlenir.",
                "260 karakteri aşan yollar, sonu nokta ya da boşlukla biten adlar ve con, aux, nul gibi ayrılmış adlar silinir.",
                "\"Erişim engellendi\" veren öğelerde yönetici onayıyla sahiplik alınır, tam denetim verilir ve yeniden denenir.",
                "Hâlâ kullanımda olanlar bir sonraki yeniden başlatmada silinmek üzere zamanlanabilir.",
                "Junction ve sembolik bağlantıların hedefine asla dokunulmaz; sürücü kökleri silinmez.",
                "İsteğe bağlı Geri Dönüşüm Kutusu modu; kalıcı silmeden önce onay istenir.",
            ]),
        new("", "Klasör Simgesi",
            "Klasörlere ICO, DLL ya da EXE içindeki herhangi bir simgeyi atar.",
            [
                "Simge ızgarasından seçim; shell32, imageres, ddores ve Keldoryx hazır kaynakları.",
                "desktop.ini UTF-16 olarak, gizli ve sistem öznitelikli yazılır; dosyadaki diğer ayarlar korunur.",
                "Explorer'a değişiklik bildirilir, gerekirse simge önbelleği derinlemesine yenilenir.",
                "Önceki durum yedeklenir; Günlük sayfasından tek tıkla geri alınır.",
            ]),
        new("", "Yetkiler",
            "Sahiplik ve erişim izinlerini (ACL) güvenle değiştirir.",
            [
                "Sahipliği alma: tek öğe ya da tüm alt öğeler, isteğe bağlı tam denetim.",
                "İzin kuralı ekleme ve kaldırma (Herkes, Kullanıcılar, Yöneticiler, SYSTEM, siz ya da SID).",
                "Kalıtımı açma, kapatma ve varsayılan izinlere sıfırlama.",
                "Her değişiklikten önce sahip ve izinler SDDL olarak yedeklenir; tek tıkla geri yüklenir.",
            ]),
        new("", "Akıllı Yol Kopyalama",
            "Seçili yolları ihtiyacınız olan biçimde panoya kopyalar.",
            [
                "Windows, eğik çizgili (/), tırnaklı ve tırnaklı eğik çizgili biçimler.",
                "Uzun yol (\\\\?\\), kaçışlı, WSL (/mnt/c/…), file:// adresi ve yalnızca dosya adı.",
                "Çoklu seçimde ayırıcı seçimi; her biçimin önizlemesi.",
            ]),
        new("", "Hash",
            "Dosya bütünlüğünü SHA-256 ve BLAKE3 ile hesaplar ve doğrular.",
            [
                "Büyük dosyalarda akışlı, ilerlemeli ve iptal edilebilir hesaplama.",
                "Beklenen değerle doğrulama; eşleşmezse diğer algoritma da denenir.",
                "sha256sum / b3sum biçimli kontrol dosyalarını okur, .sha256 / .b3 yan dosyası yazar.",
            ]),
        new("", "Bağlantılar",
            "Sembolik bağlantı, junction ve hard link oluşturur ve denetler.",
            [
                "Sembolik bağlantı (göreli hedef seçeneğiyle), klasör junction'ı ve hard link oluşturma.",
                "Bağlantı türü ve hedefini inceleme; hard link'in diğer adlarını listeleme.",
                "Klasör ağacında kırık bağlantı taraması ve güvenli kaldırma (hedefe dokunmadan).",
            ]),
        new("", "Öznitelikler",
            "Gizli, Sistem ve Salt okunur özniteliklerini toplu olarak değiştirir.",
            [
                "Üç durumlu seçim: aç, kapat ya da olduğu gibi bırak.",
                "Alt klasörlere özyinelemeli uygulama; uzun yol desteği.",
                "Önceki değerler kaydedilir; değişiklik geri alınabilir.",
            ]),
        new("", "Terminal ve Araçlar",
            "Seçili klasörde terminal ya da tercih ettiğiniz aracı açar.",
            [
                "Windows Terminal, PowerShell 7, Windows PowerShell, Komut İstemi ve VS Code hazır gelir.",
                "Yönetici olarak açma seçeneği.",
                "Araç listesi ayarlar dosyasından düzenlenir ({dir}, {path}, {paths} yer tutucuları).",
            ]),
        new("", "Günlük ve Geri Al",
            "Yapılan her işlem kaydedilir; geri alınabilenler tek tıkla geri alınır.",
            [
                "Simge, yetki (ACL), öznitelik ve bağlantı işlemleri geri alınabilir.",
                "Günlük JSONL olarak saklanır; yedekler veri klasöründedir.",
            ]),
        new("\uE72E", "Güvenli Silme",
            "Dosyaların üzerine rastgele veri yazıp adlarını gizleyerek siler.",
            [
                "1, 3 ya da 7 geçiş; Geri Dönüşüm Kutusu kullanılmaz.",
                "Junction ve sembolik bağlantıların hedefine dokunulmaz.",
                "SSD'lerde etkisi sınırlıdır (aşınma dengeleme, TRIM); orada BitLocker önerilir.",
            ]),
        new("\uE9F5", "Dosyayı Kim Kilitliyor?",
            "Seçili dosyaları kullanan programları Restart Manager ile listeler.",
            [
                "Program adı, PID, hizmet ve dosya yolu.",
                "Seçili programa kapatma isteği gönderme ya da işlemi sonlandırma.",
            ]),
        new("\uEB05", "Klasör Boyutu Analizi",
            "Alt klasörleri ve en büyük dosyaları boyuta göre sıralar.",
            [
                "Oran çubukları, dosya ve klasör sayıları; çift tıkla alt klasöre inme.",
                "Bağlantıların hedeflerine inmez, erişilemeyen klasörleri atlar.",
            ]),
        new("\uE8AC", "Toplu Yeniden Adlandırma",
            "Kalıp, bul/değiştir ve sıra numarasıyla çok sayıda öğeyi yeniden adlandırır.",
            [
                "{name}, {n:3}, {date:yyyyMMdd}, {parent} gibi belirteçler; düzenli ifade desteği.",
                "Canlı önizleme ve çakışma denetimi; ad değiş tokuşu güvenle yapılır.",
                "İşlem tek tıkla geri alınabilir.",
            ]),
        new("\uE787", "Dosya Tarihleri",
            "Oluşturulma, değiştirilme ve erişim tarihlerini toplu değiştirir.",
            [
                "Yalnızca işaretli tarihler değişir; alt öğelere de uygulanabilir.",
                "Eski tarihler kaydedilir ve geri alınabilir.",
            ]),
        new("\uE77F", "İçeriği Panoya Kopyala",
            "Metin dosyasının içeriğini ya da resmi açmadan panoya kopyalar.",
            [
                "UTF-8, UTF-16 ve Türkçe ANSI kodlamaları tanınır.",
                "Birden çok metin dosyası art arda, isteğe bağlı başlıklarla eklenir.",
            ]),
        new("\uE700", "Sağ Tık Menüsü ve Dil",
            "Menü komutlarını ve arayüz dilini ayarlayın.",
            [
                "Komutlar alt menüde gösterilebilir; hangilerinin görüneceği ve sırası Ayarlar'dan seçilir.",
                "Türkçe ve İngilizce arayüz; otomatik seçenek Windows dilini izler.",
            ]),
        new("", "Güvenlik ve Yönetici İşlemleri",
            "Yönetici yetkisi yalnızca gerektiğinde ve sizin onayınızla istenir.",
            [
                "İşlemler önce normal yetkiyle denenir; erişim reddedilirse UAC ile ayrı bir yardımcı çalışır.",
                "Yardımcıya giden istek SHA-256 özetiyle korunur; değiştirilmiş istekler reddedilir.",
                "Yalnızca izin verilen işlemler yönetici olarak çalıştırılabilir.",
            ]),
        new("", "Güncellemeler",
            "Yeni sürümler GitHub Releases üzerinden denetlenir ve kurulur.",
            [
                "Açılışta günde bir kez otomatik denetim; Ayarlar'dan elle denetleme düğmesi.",
                "İndirilen paketin SHA-256 özeti doğrulanmadan hiçbir şey kurulmaz.",
                "Explorer'ın kullandığı menü eklentisi güvenle değiştirilir; yeni sürüm Explorer yeniden başlayınca devreye girer.",
            ]),
        new("", "Görünüm",
            "Windows 11 Fluent tasarımıyla uyumlu, kompakt tek pencere.",
            [
                "Sistem modu Windows'un Gündüz/Gece ayarını otomatik izler; Açık ya da Koyu da seçilebilir.",
                "Turuncu, Mavi, Yeşil, Mor-Siyan ya da Windows vurgu rengi.",
                "Tek pencere: Explorer'dan art arda açılan seçimler aynı pencereye gelir; sürükle-bırak desteklenir.",
            ]),
    ];

    public AboutPage()
    {
        InitializeComponent();
        string version = Updater.CurrentVersion.ToString(3);
        VersionText.Text = Loc.T($"Sürüm {version}  •  .NET {Environment.Version}  •  {RuntimeInformation.OSDescription}");
        RepoText.Text = "github.com/" + Updater.Repository;
        Features.ItemsSource = AllFeatures.Select(f => f with
        {
            Title = Loc.T(f.Title), Summary = Loc.T(f.Summary), Points = f.Points.Select(Loc.T).ToList(),
        }).ToList();
        TechText.Text = string.Join(Environment.NewLine, new[]
        {
            "Menü eklentisi: IExplorerCommand (C++/WRL), Windows 11 yeni menüsü için sparse MSIX, klasik menü için HKCU kaydı.",
            $"Uygulama: .NET {Environment.Version.Major} WPF (Fluent), tek örnek, yönetici yardımcısı Keldoryx.ShellMenu.Elevated.",
            $"Kurulum klasörü: {Updater.InstallDir.TrimEnd('\\')}",
            $"Veri klasörü: {AppHost.Paths.Root}",
            $"Yönetici olarak çalışıyor: {(Privileges.IsElevated ? Loc.T("evet") : Loc.T("hayır"))}",
        }.Select(Loc.T));
    }

    private void OnGitHub(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo("https://github.com/" + Updater.Repository) { UseShellExecute = true });

    private void OnUpdates(object sender, RoutedEventArgs e) => Main.Navigate("settings");

    private void OnDataFolder(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppHost.Paths.Root);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppHost.Paths.Root}\"") { UseShellExecute = true });
    }
}
