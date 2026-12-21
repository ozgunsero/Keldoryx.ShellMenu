// Keldoryx.ShellMenu.ShellExt
// Windows 11 Explorer bağlam menüsüne tek bir "Özel Özellikler" girdisi ekleyen IExplorerCommand.
// Seçimi JSON dosyasına yazar ve Keldoryx.ShellMenu.App.exe'yi "--selection-file" ile başlatır.
// Hem paketli (sparse MSIX, yeni Win11 menüsü) hem paketsiz (HKCU kayıt, klasik menü) çalışır.
// Menü özelleştirmesi: uygulama HKCU\Software\Keldoryx\ShellMenu\Menu altına başlık, alt menü
// bayrağı ve komut listesini yazar; alt menü açıksa her komut uygulamayı "--page <anahtar>" ile açar.

#include <windows.h>
#include <shobjidl_core.h>
#include <shlobj_core.h>
#include <shlwapi.h>
#include <shellapi.h>
#include <wrl/module.h>
#include <wrl/implements.h>
#include <wrl/client.h>
#include <string>
#include <vector>

#include "resource.h"

using Microsoft::WRL::ClassicCom;
using Microsoft::WRL::ComPtr;
using Microsoft::WRL::RuntimeClass;
using Microsoft::WRL::RuntimeClassFlags;

extern HMODULE g_module;

namespace
{
    constexpr wchar_t kTitle[] = L"Özel Özellikler";
    constexpr wchar_t kAppExe[] = L"Keldoryx.ShellMenu.App.exe";
    constexpr wchar_t kMenuKey[] = L"Software\\Keldoryx\\ShellMenu\\Menu";

    struct MenuEntry
    {
        std::wstring key;
        std::wstring title;
    };

    struct MenuConfig
    {
        std::wstring title = kTitle;
        bool submenu = false;
        std::vector<MenuEntry> items;
    };

    // Her menü açılışında okunur: ayar değişince Explorer'ı yeniden başlatmak gerekmez.
    MenuConfig LoadMenuConfig()
    {
        MenuConfig cfg;
        HKEY key = nullptr;
        if (RegOpenKeyExW(HKEY_CURRENT_USER, kMenuKey, 0, KEY_READ, &key) != ERROR_SUCCESS) return cfg;

        wchar_t title[256]{};
        DWORD size = sizeof(title);
        if (RegGetValueW(key, nullptr, L"Title", RRF_RT_REG_SZ, nullptr, title, &size) == ERROR_SUCCESS && title[0])
            cfg.title = title;

        DWORD submenu = 0;
        size = sizeof(submenu);
        if (RegGetValueW(key, nullptr, L"Submenu", RRF_RT_REG_DWORD, nullptr, &submenu, &size) == ERROR_SUCCESS)
            cfg.submenu = submenu != 0;

        size = 0;
        if (RegGetValueW(key, nullptr, L"Items", RRF_RT_REG_MULTI_SZ, nullptr, nullptr, &size) == ERROR_SUCCESS && size > 0)
        {
            std::wstring buffer(size / sizeof(wchar_t) + 1, L'\0');
            if (RegGetValueW(key, nullptr, L"Items", RRF_RT_REG_MULTI_SZ, nullptr, buffer.data(), &size) == ERROR_SUCCESS)
            {
                for (const wchar_t* p = buffer.c_str(); *p; p += wcslen(p) + 1)
                {
                    std::wstring line(p);
                    auto tab = line.find(L'\t');
                    if (tab == std::wstring::npos || tab == 0) continue;
                    cfg.items.push_back({ line.substr(0, tab), line.substr(tab + 1) });
                }
            }
        }
        RegCloseKey(key);
        if (cfg.items.empty()) cfg.submenu = false;
        return cfg;
    }

    // Anahtar yalnızca harf/rakam olabilir: komut satırına güvenle eklensin.
    bool IsSafeKey(const std::wstring& key)
    {
        if (key.empty() || key.size() > 32) return false;
        for (wchar_t c : key)
            if (!((c >= L'a' && c <= L'z') || (c >= L'A' && c <= L'Z') || (c >= L'0' && c <= L'9'))) return false;
        return true;
    }

    std::wstring ModuleDirectory()
    {
        std::wstring buffer(MAX_PATH, L'\0');
        for (;;)
        {
            DWORD len = GetModuleFileNameW(g_module, buffer.data(), static_cast<DWORD>(buffer.size()));
            if (len == 0) return {};
            if (len < buffer.size()) { buffer.resize(len); break; }
            buffer.resize(buffer.size() * 2);
        }
        auto slash = buffer.find_last_of(L'\\');
        return slash == std::wstring::npos ? std::wstring{} : buffer.substr(0, slash + 1);
    }

    std::wstring ModulePath()
    {
        wchar_t path[MAX_PATH * 4]{};
        GetModuleFileNameW(g_module, path, ARRAYSIZE(path));
        return path;
    }

    // RFC 8259 uyumlu JSON string kaçışı.
    void AppendJsonString(std::wstring& out, const std::wstring& value)
    {
        out.push_back(L'"');
        for (wchar_t c : value)
        {
            switch (c)
            {
            case L'"': out.append(L"\\\""); break;
            case L'\\': out.append(L"\\\\"); break;
            case L'\b': out.append(L"\\b"); break;
            case L'\f': out.append(L"\\f"); break;
            case L'\n': out.append(L"\\n"); break;
            case L'\r': out.append(L"\\r"); break;
            case L'\t': out.append(L"\\t"); break;
            default:
                if (c < 0x20)
                {
                    wchar_t esc[8];
                    swprintf_s(esc, L"\\u%04x", static_cast<unsigned>(c));
                    out.append(esc);
                }
                else out.push_back(c);
            }
        }
        out.push_back(L'"');
    }

    bool WriteUtf8File(const std::wstring& path, const std::wstring& text)
    {
        int bytes = WideCharToMultiByte(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), nullptr, 0, nullptr, nullptr);
        std::string utf8(static_cast<size_t>(bytes), '\0');
        WideCharToMultiByte(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), utf8.data(), bytes, nullptr, nullptr);

        HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_TEMPORARY, nullptr);
        if (file == INVALID_HANDLE_VALUE) return false;
        DWORD written = 0;
        BOOL ok = WriteFile(file, utf8.data(), static_cast<DWORD>(utf8.size()), &written, nullptr);
        CloseHandle(file);
        return ok && written == utf8.size();
    }

    std::wstring SelectionFilePath()
    {
        wchar_t temp[MAX_PATH + 1]{};
        GetTempPathW(ARRAYSIZE(temp), temp);
        std::wstring dir = std::wstring(temp) + L"Keldoryx";
        CreateDirectoryW(dir.c_str(), nullptr);
        dir += L"\\ShellMenu";
        CreateDirectoryW(dir.c_str(), nullptr);

        wchar_t name[96];
        swprintf_s(name, L"\\sel-%llu-%lu.json", GetTickCount64(), GetCurrentProcessId());
        return dir + name;
    }

    void CollectPaths(IShellItemArray* items, std::vector<std::wstring>& paths)
    {
        if (!items) return;
        DWORD count = 0;
        if (FAILED(items->GetCount(&count))) return;
        for (DWORD i = 0; i < count; ++i)
        {
            ComPtr<IShellItem> item;
            if (FAILED(items->GetItemAt(i, &item))) continue;
            PWSTR path = nullptr;
            if (SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH, &path)) && path)
            {
                paths.emplace_back(path);
                CoTaskMemFree(path);
            }
        }
    }

    // Klasör arka planına sağ tıklandığında öğe dizisi boş gelebilir: etkin görünümün klasörünü al.
    void CollectFolderFromSite(IUnknown* site, std::vector<std::wstring>& paths)
    {
        if (!site) return;
        ComPtr<IShellBrowser> browser;
        if (FAILED(IUnknown_QueryService(site, SID_STopLevelBrowser, IID_PPV_ARGS(&browser)))) return;
        ComPtr<IShellView> view;
        if (FAILED(browser->QueryActiveShellView(&view))) return;
        ComPtr<IFolderView> folderView;
        if (FAILED(view.As(&folderView))) return;
        ComPtr<IPersistFolder2> folder;
        if (FAILED(folderView->GetFolder(IID_PPV_ARGS(&folder)))) return;
        PIDLIST_ABSOLUTE pidl = nullptr;
        if (FAILED(folder->GetCurFolder(&pidl)) || !pidl) return;
        PWSTR path = nullptr;
        if (SUCCEEDED(SHGetNameFromIDList(pidl, SIGDN_FILESYSPATH, &path)) && path)
        {
            paths.emplace_back(path);
            CoTaskMemFree(path);
        }
        CoTaskMemFree(pidl);
    }

    HRESULT LaunchApp(const std::wstring& selectionFile, const std::wstring& page)
    {
        std::wstring app = ModuleDirectory() + kAppExe;
        if (GetFileAttributesW(app.c_str()) == INVALID_FILE_ATTRIBUTES)
        {
            std::wstring msg = L"Keldoryx.ShellMenu.App.exe bulunamadı:\n" + app;
            MessageBoxW(nullptr, msg.c_str(), kTitle, MB_ICONERROR | MB_OK);
            DeleteFileW(selectionFile.c_str());
            return HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND);
        }

        std::wstring cmd = L"\"" + app + L"\" --selection-file \"" + selectionFile + L"\"";
        if (!page.empty() && IsSafeKey(page)) cmd += L" --page " + page;
        // Uygulamanın ön plana gelebilmesi için Explorer'ın odak hakkını devret.
        AllowSetForegroundWindow(ASFW_ANY);

        STARTUPINFOW si{ sizeof(si) };
        PROCESS_INFORMATION pi{};
        if (!CreateProcessW(app.c_str(), cmd.data(), nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi))
        {
            DWORD err = GetLastError();
            DeleteFileW(selectionFile.c_str());
            return HRESULT_FROM_WIN32(err);
        }
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        return S_OK;
    }

    // Seçimi dosyaya yazıp uygulamayı (isteğe bağlı sayfayla) başlatır.
    HRESULT InvokeWithSelection(IShellItemArray* items, IUnknown* site, const std::wstring& page)
    {
        std::vector<std::wstring> paths;
        CollectPaths(items, paths);
        if (paths.empty()) CollectFolderFromSite(site, paths);
        if (paths.empty()) return S_OK;

        std::wstring json = L"{\"version\":1,\"source\":\"explorer\",\"paths\":[";
        for (size_t i = 0; i < paths.size(); ++i)
        {
            if (i) json.push_back(L',');
            AppendJsonString(json, paths[i]);
        }
        json.append(L"]}");

        std::wstring selectionFile = SelectionFilePath();
        if (!WriteUtf8File(selectionFile, json)) return HRESULT_FROM_WIN32(GetLastError());

        return LaunchApp(selectionFile, page);
    }

    bool OnlyFileSystemItems(IShellItemArray* items)
    {
        if (!items) return true;
        // Yalnızca dosya sistemi öğelerinde göster (Denetim Masası, Bu Bilgisayar sanal öğeleri vb. hariç).
        SFGAOF attrs = 0;
        return !(SUCCEEDED(items->GetAttributes(SIATTRIBFLAGS_AND, SFGAO_FILESYSTEM, &attrs)) && !(attrs & SFGAO_FILESYSTEM));
    }

    // ---- alt menü komutu ----
    class KeldoryxSubCommand final : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand>
    {
    public:
        HRESULT RuntimeClassInitialize(const MenuEntry& entry, IUnknown* site)
        {
            m_entry = entry;
            m_site = site;
            return S_OK;
        }

        IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* name) override { return SHStrDupW(m_entry.title.c_str(), name); }
        IFACEMETHODIMP GetIcon(IShellItemArray*, PWSTR* icon) override { *icon = nullptr; return E_NOTIMPL; }
        IFACEMETHODIMP GetToolTip(IShellItemArray*, PWSTR* tip) override { *tip = nullptr; return E_NOTIMPL; }
        IFACEMETHODIMP GetCanonicalName(GUID* guid) override { *guid = GUID_NULL; return S_OK; }
        IFACEMETHODIMP GetState(IShellItemArray*, BOOL, EXPCMDSTATE* state) override { *state = ECS_ENABLED; return S_OK; }
        IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override { *flags = ECF_DEFAULT; return S_OK; }
        IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** commands) override { *commands = nullptr; return E_NOTIMPL; }

        IFACEMETHODIMP Invoke(IShellItemArray* items, IBindCtx*) override
        {
            return InvokeWithSelection(items, m_site.Get(), m_entry.key == L"open" ? std::wstring{} : m_entry.key);
        }

    private:
        MenuEntry m_entry;
        ComPtr<IUnknown> m_site;
    };

    class KeldoryxSubCommandEnum final : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IEnumExplorerCommand>
    {
    public:
        HRESULT RuntimeClassInitialize(const MenuConfig& cfg, IUnknown* site)
        {
            for (const auto& e : cfg.items)
            {
                ComPtr<KeldoryxSubCommand> cmd;
                HRESULT hr = Microsoft::WRL::MakeAndInitialize<KeldoryxSubCommand>(&cmd, e, site);
                if (FAILED(hr)) return hr;
                m_commands.emplace_back(std::move(cmd));
            }
            return S_OK;
        }

        IFACEMETHODIMP Next(ULONG celt, IExplorerCommand** out, ULONG* fetched) override
        {
            ULONG n = 0;
            while (n < celt && m_index < m_commands.size())
            {
                m_commands[m_index].CopyTo(&out[n]);
                ++n;
                ++m_index;
            }
            if (fetched) *fetched = n;
            return n == celt ? S_OK : S_FALSE;
        }

        IFACEMETHODIMP Skip(ULONG celt) override
        {
            m_index = (std::min)(m_index + celt, static_cast<size_t>(m_commands.size()));
            return m_index < m_commands.size() ? S_OK : S_FALSE;
        }

        IFACEMETHODIMP Reset() override { m_index = 0; return S_OK; }
        IFACEMETHODIMP Clone(IEnumExplorerCommand** out) override { *out = nullptr; return E_NOTIMPL; }

    private:
        std::vector<ComPtr<KeldoryxSubCommand>> m_commands;
        size_t m_index = 0;
    };
}

class __declspec(uuid("7394CFC1-E3FC-4FD6-9153-F281A3186D9A")) KeldoryxExplorerCommand final
    : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand, IObjectWithSite>
{
public:
    // ---- IExplorerCommand ----
    IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* name) override
    {
        return SHStrDupW(LoadMenuConfig().title.c_str(), name);
    }

    IFACEMETHODIMP GetIcon(IShellItemArray*, PWSTR* icon) override
    {
        std::wstring spec = ModulePath() + L",-" + std::to_wstring(IDI_KELDORYX);
        return SHStrDupW(spec.c_str(), icon);
    }

    IFACEMETHODIMP GetToolTip(IShellItemArray*, PWSTR* tip) override
    {
        *tip = nullptr;
        return E_NOTIMPL;
    }

    IFACEMETHODIMP GetCanonicalName(GUID* guid) override
    {
        *guid = __uuidof(KeldoryxExplorerCommand);
        return S_OK;
    }

    IFACEMETHODIMP GetState(IShellItemArray* items, BOOL /*okToBeSlow*/, EXPCMDSTATE* state) override
    {
        *state = OnlyFileSystemItems(items) ? ECS_ENABLED : ECS_HIDDEN;
        return S_OK;
    }

    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override
    {
        *flags = LoadMenuConfig().submenu ? ECF_HASSUBCOMMANDS : ECF_DEFAULT;
        return S_OK;
    }

    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** commands) override
    {
        *commands = nullptr;
        MenuConfig cfg = LoadMenuConfig();
        if (!cfg.submenu) return E_NOTIMPL;
        ComPtr<KeldoryxSubCommandEnum> e;
        HRESULT hr = Microsoft::WRL::MakeAndInitialize<KeldoryxSubCommandEnum>(&e, cfg, m_site.Get());
        if (FAILED(hr)) return hr;
        return e.CopyTo(commands);
    }

    IFACEMETHODIMP Invoke(IShellItemArray* items, IBindCtx*) override
    {
        return InvokeWithSelection(items, m_site.Get(), std::wstring{});
    }

    // ---- IObjectWithSite ----
    IFACEMETHODIMP SetSite(IUnknown* site) override
    {
        m_site = site;
        return S_OK;
    }

    IFACEMETHODIMP GetSite(REFIID riid, void** ppv) override
    {
        if (!m_site) { *ppv = nullptr; return E_FAIL; }
        return m_site.CopyTo(riid, ppv);
    }

private:
    ComPtr<IUnknown> m_site;
};

CoCreatableClass(KeldoryxExplorerCommand);
