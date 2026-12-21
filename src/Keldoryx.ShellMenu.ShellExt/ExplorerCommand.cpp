// Keldoryx.ShellMenu.ShellExt
// Windows 11 Explorer bağlam menüsüne tek bir "Özel Özellikler" girdisi ekleyen IExplorerCommand.
// Seçimi JSON dosyasına yazar ve Keldoryx.ShellMenu.App.exe'yi "--selection-file" ile başlatır.
// Hem paketli (sparse MSIX, yeni Win11 menüsü) hem paketsiz (HKCU kayıt, klasik menü) çalışır.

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
}

class __declspec(uuid("7394CFC1-E3FC-4FD6-9153-F281A3186D9A")) KeldoryxExplorerCommand final
    : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand, IObjectWithSite>
{
public:
    // ---- IExplorerCommand ----
    IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* name) override
    {
        return SHStrDupW(kTitle, name);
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
        *state = ECS_ENABLED;
        if (items)
        {
            // Yalnızca dosya sistemi öğelerinde göster (Denetim Masası, Bu Bilgisayar sanal öğeleri vb. hariç).
            SFGAOF attrs = 0;
            if (SUCCEEDED(items->GetAttributes(SIATTRIBFLAGS_AND, SFGAO_FILESYSTEM, &attrs)) && !(attrs & SFGAO_FILESYSTEM))
                *state = ECS_HIDDEN;
        }
        return S_OK;
    }

    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override
    {
        *flags = ECF_DEFAULT;
        return S_OK;
    }

    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** commands) override
    {
        *commands = nullptr;
        return E_NOTIMPL;
    }

    IFACEMETHODIMP Invoke(IShellItemArray* items, IBindCtx*) override
    {
        std::vector<std::wstring> paths;
        CollectPaths(items, paths);
        if (paths.empty()) CollectFolderFromSite(paths);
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

        return LaunchApp(selectionFile);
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

    static void CollectPaths(IShellItemArray* items, std::vector<std::wstring>& paths)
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
    void CollectFolderFromSite(std::vector<std::wstring>& paths) const
    {
        if (!m_site) return;
        ComPtr<IShellBrowser> browser;
        if (FAILED(IUnknown_QueryService(m_site.Get(), SID_STopLevelBrowser, IID_PPV_ARGS(&browser)))) return;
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

    static HRESULT LaunchApp(const std::wstring& selectionFile)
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
};

CoCreatableClass(KeldoryxExplorerCommand);
