using System.Windows;
using System.Windows.Media;
using Keldoryx.ShellMenu.Core;
using Microsoft.Win32;

namespace Keldoryx.ShellMenu.App.Infrastructure;

/// <summary>
/// WPF Fluent tema modu (Sistem/Açık/Koyu; Sistem modu Windows'un Gündüz/Gece ayarını otomatik izler)
/// ve Keldoryx aksanları: Turuncu, Mavi, Yeşil, Mor-Siyan ya da Windows vurgu rengi.
/// </summary>
/// <remarks>
/// Fluent kontrol stilleri aksan fırçalarını tema sözlüğü içinden StaticResource ile çözdüğünden,
/// uygulama düzeyinde anahtar geçersiz kılmak yetmez. Bunun yerine tema sözlüklerindeki her aksan
/// tonu (SystemAccentColor, Light1-3, Dark1-3 ve bunlardan türeyen fırçalar) paletin karşılık gelen
/// tonuyla yerinde değiştirilir; özgün değerler saklanır ve aksan değişince geri yüklenir.
/// </remarks>
public static class ThemeManager
{
    public sealed record AccentPalette(string Name, Color Primary, Color Secondary);

    public static readonly IReadOnlyDictionary<AccentChoice, AccentPalette> Palettes = new Dictionary<AccentChoice, AccentPalette>
    {
        [AccentChoice.Orange] = new("Turuncu", Hex("#F97316"), Hex("#FB923C")),
        [AccentChoice.Blue] = new("Mavi", Hex("#2563EB"), Hex("#38BDF8")),
        [AccentChoice.Green] = new("Yeşil", Hex("#16A34A"), Hex("#4ADE80")),
        [AccentChoice.PurpleCyan] = new("Mor-Siyan", Hex("#8B5CF6"), Hex("#06B6D4")),
    };

    private static readonly (string Key, double Light, double Dark)[] Shades =
    [
        ("SystemAccentColor", 0, 0),
        ("SystemAccentColorLight1", 0.22, 0), ("SystemAccentColorLight2", 0.42, 0), ("SystemAccentColorLight3", 0.62, 0),
        ("SystemAccentColorDark1", 0, 0.18), ("SystemAccentColorDark2", 0, 0.36), ("SystemAccentColorDark3", 0, 0.54),
    ];

    private static readonly List<(ResourceDictionary Dict, object Key, object Original)> Patched = [];
    private static bool _hooked;

    public static void Apply(AppSettings settings)
    {
        var app = Application.Current;
        var mode = settings.Theme switch
        {
            ThemeChoice.Light => ThemeMode.Light,
            ThemeChoice.Dark => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
        if (app.ThemeMode != mode)
        {
            Patched.Clear();   // tema sözlükleri yeniden yüklenecek
            app.ThemeMode = mode;
        }

        RestorePatched();
        Color primary, secondary;
        if (settings.Accent != AccentChoice.System && Palettes.TryGetValue(settings.Accent, out var palette))
        {
            primary = palette.Primary;
            secondary = palette.Secondary;
            PatchThemeDictionaries(app.Resources, primary);
        }
        else
        {
            primary = SystemColors.AccentColor;
            secondary = SystemColors.AccentColorLight2;
        }

        var res = app.Resources;
        res["KAccentBrush"] = Frozen(new SolidColorBrush(IsDark ? Blend(primary, Colors.White, 0.12) : primary));
        res["KAccentForegroundBrush"] = Frozen(new SolidColorBrush(Luminance(primary) > 0.6 ? Colors.Black : Colors.White));
        res["KAccentGradientBrush"] = Frozen(new LinearGradientBrush(primary, secondary, 0));

        if (!_hooked)
        {
            _hooked = true;
            // Windows Gündüz/Gece ya da vurgu rengi değişince tonları yeniden eşle.
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                    app.Dispatcher.BeginInvoke(() => { Patched.Clear(); Apply(AppHost.Settings); });
            };
        }
    }

    private static void PatchThemeDictionaries(ResourceDictionary root, Color primary)
    {
        var dicts = new List<ResourceDictionary>();
        Collect(root, dicts, isRoot: true);

        // 1) Windows'un çözülmüş aksan tonlarını (tema sözlüğündeki fırçalar bunları taşır) palet tonlarıyla eşle.
        var map = new Dictionary<Color, Color>();
        foreach (var (key, light, dark) in Shades)
        {
            var target = light > 0 ? Blend(primary, Colors.White, light) : dark > 0 ? Blend(primary, Colors.Black, dark) : primary;
            map.TryAdd(Opaque(SystemShade(key)), target);
            // SystemAccentColor* anahtarları DynamicResource referansıdır: doğrudan palet rengini yaz.
            foreach (var d in dicts.Where(d => d.Contains(key)))
            {
                Patched.Add((d, key, d[key]));
                d[key] = target;
            }
        }
        if (map.Count == 0) return;

        // 2) Bu tonları kullanan tüm renk ve fırça kaynaklarını yerinde değiştir.
        foreach (var d in dicts)
        {
            foreach (object key in d.Keys.Cast<object>().ToList())
            {
                object value;
                try { value = d[key]; }
                catch (Exception ex) when (ex is InvalidOperationException or System.Windows.Markup.XamlParseException) { continue; }

                object? replacement = value switch
                {
                    Color c when map.TryGetValue(Opaque(c), out var m) => Color.FromArgb(c.A, m.R, m.G, m.B),
                    SolidColorBrush b when map.TryGetValue(Opaque(b.Color), out var m) =>
                        Frozen(new SolidColorBrush(Color.FromArgb(b.Color.A, m.R, m.G, m.B)) { Opacity = b.Opacity }),
                    _ => null,
                };
                if (replacement is null) continue;
                Patched.Add((d, key, value));
                d[key] = replacement;
            }
        }
    }

    private static Color SystemShade(string key) => key switch
    {
        "SystemAccentColorLight1" => SystemColors.AccentColorLight1,
        "SystemAccentColorLight2" => SystemColors.AccentColorLight2,
        "SystemAccentColorLight3" => SystemColors.AccentColorLight3,
        "SystemAccentColorDark1" => SystemColors.AccentColorDark1,
        "SystemAccentColorDark2" => SystemColors.AccentColorDark2,
        "SystemAccentColorDark3" => SystemColors.AccentColorDark3,
        _ => SystemColors.AccentColor,
    };

    private static void RestorePatched()
    {
        for (int i = Patched.Count - 1; i >= 0; i--)
        {
            var (d, key, original) = Patched[i];
            d[key] = original;
        }
        Patched.Clear();
    }

    private static void Collect(ResourceDictionary d, List<ResourceDictionary> acc, bool isRoot)
    {
        if (!isRoot) acc.Add(d);
        foreach (var m in d.MergedDictionaries) Collect(m, acc, isRoot: false);
    }

    public static bool IsDark => Application.Current.ThemeMode == ThemeMode.Dark ||
                                 (Application.Current.ThemeMode == ThemeMode.System && SystemUsesDarkTheme());

    private static bool SystemUsesDarkTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
    }

    private static Color Opaque(Color c) => Color.FromRgb(c.R, c.G, c.B);

    private static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    private static Color Blend(Color a, Color b, double t)
        => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
}
