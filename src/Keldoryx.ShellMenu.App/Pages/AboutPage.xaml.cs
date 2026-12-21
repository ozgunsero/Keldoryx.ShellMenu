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
        VersionText.Text = $"Sürüm {version}  •  .NET {Environment.Version}  •  {RuntimeInformation.OSDescription}";
        RepoText.Text = "github.com/" + Updater.Repository;
        Features.ItemsSource = AllFeatures;
        TechText.Text = string.Join(Environment.NewLine,
        [
            "Menü eklentisi: IExplorerCommand (C++/WRL), Windows 11 yeni menüsü için sparse MSIX, klasik menü için HKCU kaydı.",
            $"Uygulama: .NET {Environment.Version.Major} WPF (Fluent), tek örnek, yönetici yardımcısı Keldoryx.ShellMenu.Elevated.",
            $"Kurulum klasörü: {Updater.InstallDir.TrimEnd('\\')}",
            $"Veri klasörü: {AppHost.Paths.Root}",
            $"Yönetici olarak çalışıyor: {(Privileges.IsElevated ? "evet" : "hayır")}",
        ]);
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
