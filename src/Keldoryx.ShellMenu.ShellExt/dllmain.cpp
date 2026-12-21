#include <windows.h>
#include <wrl/module.h>

HMODULE g_module = nullptr;

using Microsoft::WRL::InProc;
using Microsoft::WRL::Module;

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = module;
        DisableThreadLibraryCalls(module);
    }
    return TRUE;
}

STDAPI DllGetClassObject(_In_ REFCLSID clsid, _In_ REFIID iid, _Outptr_ LPVOID* ppv)
{
    return Module<InProc>::GetModule().GetClassObject(clsid, iid, ppv);
}

STDAPI DllCanUnloadNow()
{
    return Module<InProc>::GetModule().GetObjectCount() == 0 ? S_OK : S_FALSE;
}
