#pragma once

// Windows x64，C11。只在托盘的消息线程调用。等待时不建进程快照、不加载签名验证库。
#include <windows.h>
#include <wincrypt.h>
#include <wintrust.h>
#include <softpub.h>
#include <winver.h>
#include <tlhelp32.h>
#include <wchar.h>
#include <stdlib.h>

#define CY_APP_DIR L"resources\\app\\app.content\\"
#define CY_MODULES CY_APP_DIR L"node_modules\\@byted\\"
#define CY_MEDIA CY_MODULES L"mediasdk-client\\lib\\"
static const wchar_t *const cyAllowed[] = {
    CY_APP_DIR L"processinfo.exe",
    CY_MEDIA L"GPU_Detect.exe",
    CY_MEDIA L"RemoteSystemStatisticHost.exe",
    CY_MODULES L"electron-systeminfo\\exe\\bin\\x64\\systeminfo.exe",
    CY_MODULES L"electron-systeminfo\\exe\\bin\\ia32\\systeminfo.exe",
    CY_MODULES L"electron-systeminfo\\exe\\bin\\arm64\\systeminfo.exe"
};
#undef CY_MEDIA
#undef CY_MODULES
#undef CY_APP_DIR

enum { CY_MAX_PATH = 1024, CY_MAX_AUX = 16, CY_GAMES = 32768 };
typedef struct { DWORD pid; FILETIME born; } CyIdentity;
typedef struct { HWND hwnd; DWORD thread; CyIdentity owner; } CyWindow;
typedef struct {
    HANDLE process;  // 保留原进程对象，恢复时不按旧 PID 重新打开。
    CyIdentity id;
    BOOL seen, changed;
} CyHelper;

static struct {
    wchar_t launcher[CY_MAX_PATH], folder[CY_MAX_PATH], mainExe[CY_MAX_PATH];
    const wchar_t *games; // 仅借用托盘在整个会话内持有的名单，不再分配第二份。
    DWORD session;
    BOOL ready, automatic, suppressed, wasGame;
    BOOL foregroundKnown;
    ULONGLONG foregroundSince, protectUntil;
    UINT nextDelay;
    CyIdentity verified;
    CyWindow owned;
    CyHelper helpers[CY_MAX_AUX];
    const wchar_t *status;
} cyPolicy;

static BOOL cyEqual(const wchar_t *a, const wchar_t *b) {
    return CompareStringOrdinal(a, -1, b, -1, TRUE) == CSTR_EQUAL;
}
static const wchar_t *cyName(const wchar_t *path) {
    const wchar_t *part = wcsrchr(path, L'\\');
    return part ? part + 1 : path;
}
static BOOL cySame(CyIdentity a, CyIdentity b) {
    return a.pid && a.pid == b.pid && !CompareFileTime(&a.born, &b.born);
}
static BOOL cySameWindow(CyWindow a, CyWindow b) {
    return a.hwnd && a.hwnd == b.hwnd && a.thread == b.thread && cySame(a.owner, b.owner);
}

// 只允许该版本主程序与启动器。变更版本时必须重新核实目录与调度白名单。
static BOOL cyVersion(const wchar_t *path) {
    HMODULE lib = LoadLibraryExW(L"version.dll", NULL, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!lib) return FALSE;
    DWORD (WINAPI *sizeOfInfo)(LPCWSTR, LPDWORD) = (void *)GetProcAddress(lib, "GetFileVersionInfoSizeW");
    BOOL (WINAPI *getInfo)(LPCWSTR,DWORD,DWORD,LPVOID) = (void *)GetProcAddress(lib, "GetFileVersionInfoW");
    BOOL (WINAPI *query)(LPCVOID,LPCWSTR,LPVOID *,PUINT) = (void *)GetProcAddress(lib, "VerQueryValueW");
    DWORD unused = 0, size = sizeOfInfo ? sizeOfInfo(path, &unused) : 0;
    void *data = size && size <= 1024 * 1024 ? malloc(size) : NULL;
    VS_FIXEDFILEINFO *f = NULL;
    UINT length = 0;
    BOOL ok = data && getInfo && query && getInfo(path, 0, size, data) &&
        query(data, L"\\", (void **)&f, &length) && f && length >= sizeof(*f) &&
        f->dwSignature == VS_FFI_SIGNATURE && f->dwFileVersionMS == MAKELONG(6,13) &&
        f->dwFileVersionLS == MAKELONG(0,2);
    free(data);
    FreeLibrary(lib);
    return ok;
}

// 取实际通过 WinVerifyTrust 校验的那条签名链的叶证书。只用本机缓存，不弹窗。
static BOOL cyTrusted(const wchar_t *path, BOOL checkVersion) {
    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL);
    if (file == INVALID_HANDLE_VALUE) return FALSE;
    BOOL ok = FALSE;
    HMODULE trust = LoadLibraryExW(L"wintrust.dll", NULL, LOAD_LIBRARY_SEARCH_SYSTEM32);
    HMODULE crypt = LoadLibraryExW(L"crypt32.dll", NULL, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (trust && crypt && (!checkVersion || cyVersion(path))) {
        LONG (WINAPI *verify)(HWND,GUID *,LPVOID) = (void *)GetProcAddress(trust,"WinVerifyTrust");
        CRYPT_PROVIDER_DATA *(WINAPI *provider)(HANDLE) =
            (void *)GetProcAddress(trust,"WTHelperProvDataFromStateData");
        CRYPT_PROVIDER_SGNR *(WINAPI *signer)(CRYPT_PROVIDER_DATA *,DWORD,BOOL,DWORD) =
            (void *)GetProcAddress(trust,"WTHelperGetProvSignerFromChain");
        DWORD (WINAPI *getName)(PCCERT_CONTEXT,DWORD,DWORD,void *,LPWSTR,DWORD) =
            (void *)GetProcAddress(crypt,"CertGetNameStringW");
        if (verify && provider && signer && getName) {
            GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
            WINTRUST_FILE_INFO info = {0};
            WINTRUST_DATA data = {0};
            info.cbStruct = sizeof(info);
            info.pcwszFilePath = path;
            info.hFile = file;
            data.cbStruct = sizeof(data);
            data.dwUIChoice = WTD_UI_NONE;
            data.fdwRevocationChecks = WTD_REVOKE_NONE;
            data.dwUnionChoice = WTD_CHOICE_FILE;
            data.pFile = &info;
            data.dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL;
            data.dwStateAction = WTD_STATEACTION_VERIFY;
            if (verify(INVALID_HANDLE_VALUE, &action, &data) == ERROR_SUCCESS && data.hWVTStateData) {
                CRYPT_PROVIDER_DATA *p = provider(data.hWVTStateData);
                CRYPT_PROVIDER_SGNR *s = p ? signer(p, 0, FALSE, 0) : NULL;
                wchar_t cn[128];
                if (s && s->csCertChain && s->pasCertChain && s->pasCertChain[0].pCert &&
                    getName(s->pasCertChain[0].pCert, CERT_NAME_ATTR_TYPE, 0, (void *)szOID_COMMON_NAME,
                            cn, ARRAYSIZE(cn)) > 1)
                    ok = cyEqual(cn, L"Douyin Vision Co., Ltd.");
            }
            data.dwStateAction = WTD_STATEACTION_CLOSE;
            verify(INVALID_HANDLE_VALUE, &action, &data);
        }
    }
    if (crypt) FreeLibrary(crypt);
    if (trust) FreeLibrary(trust);
    CloseHandle(file);
    return ok;
}

static BOOL cyLive(HANDLE p) {
    return p && WaitForSingleObject(p, 0) == WAIT_TIMEOUT;
}
static HANDLE cyInspect(DWORD pid, DWORD extra, CyIdentity *id, wchar_t path[CY_MAX_PATH]) {
    DWORD session, length = CY_MAX_PATH;
    FILETIME end, kernel, user;
    if (!pid || !ProcessIdToSessionId(pid, &session) || session != cyPolicy.session) return NULL;
    HANDLE p = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE | extra, FALSE, pid);
    if (p && cyLive(p) && QueryFullProcessImageNameW(p, 0, path, &length) &&
        GetProcessTimes(p, &id->born, &end, &kernel, &user)) {
        id->pid = pid;
        return p;
    }
    if (p) CloseHandle(p);
    return NULL;
}
static BOOL cyHome(HWND hwnd) {
    wchar_t title[32];
    return IsWindowVisible(hwnd) && !GetWindow(hwnd, GW_OWNER) &&
        GetWindowTextW(hwnd, title, ARRAYSIZE(title)) > 0 &&
        (!wcscmp(title, L"直播伴侣") || !wcscmp(title, L"抖音直播伴侣"));
}
static BOOL cyWindowIdentity(CyWindow w) {
    DWORD pid = 0;
    return w.hwnd && GetWindowThreadProcessId(w.hwnd, &pid) == w.thread && pid == w.owner.pid &&
           cyHome(w.hwnd);
}
typedef struct { CyWindow window; BOOL ambiguous, untrusted; } CySearch;
static BOOL cyCandidate(HWND hwnd, CySearch *search) {
    CyWindow w = {0};
    DWORD pid = 0;
    w.thread = GetWindowThreadProcessId(hwnd, &pid);
    if (!w.thread || pid == GetCurrentProcessId() || !cyHome(hwnd)) return TRUE;
    wchar_t path[CY_MAX_PATH];
    HANDLE p = cyInspect(pid, 0, &w.owner, path);
    if (!p) return TRUE;
    w.hwnd = hwnd;
    if (cyEqual(path, cyPolicy.mainExe)) {
        if (!cySame(cyPolicy.verified, w.owner)) {
            if (cyTrusted(cyPolicy.launcher, TRUE) && cyTrusted(path, TRUE))
                cyPolicy.verified = w.owner;
            else search->untrusted = TRUE;
        }
        if (cySame(cyPolicy.verified, w.owner) && cyLive(p) && cyWindowIdentity(w)) {
            if (search->window.hwnd) search->ambiguous = TRUE;
            else search->window = w;
        }
    }
    CloseHandle(p);
    return !search->ambiguous;
}
static CyWindow cyFind(void) {
    CySearch search = {0};
    if (!cyPolicy.ready) return search.window;
    // 让窗口管理器按名称筛选，应用无须取得其他程序的标题或遍历所有进程。
    static const wchar_t *const titles[] = { L"直播伴侣", L"抖音直播伴侣" };
    for (size_t i = 0; i < ARRAYSIZE(titles) && !search.ambiguous; ++i) {
        HWND prev = NULL;
        for (unsigned n = 0; ; ++n) {
            HWND next = FindWindowExW(NULL, prev, NULL, titles[i]);
            if (!next) break;
            if (n == 32 || next == prev) { search.ambiguous = TRUE; break; }
            if (!cyCandidate(next, &search)) break;
            prev = next;
        }
    }
    if (search.ambiguous) cyPolicy.status = L"发现多个主窗口，已暂停操作";
    else if (search.untrusted) cyPolicy.status = L"伴侣版本或签名未通过核验";
    else if (!search.window.hwnd) cyPolicy.status = L"等待受支持的直播伴侣主窗口";
    else return search.window;
    return (CyWindow){0};
}
static BOOL cyShow(CyWindow w, BOOL minimize) {
    if (!cySame(w.owner, cyPolicy.verified)) return FALSE;
    wchar_t path[CY_MAX_PATH];
    CyIdentity now = {0};
    HANDLE p = cyInspect(w.owner.pid, 0, &now, path);
    if (!p) return FALSE;
    BOOL ok = cySame(now, w.owner) && cyEqual(path, cyPolicy.mainExe) && cyWindowIdentity(w) &&
        cyLive(p) && ShowWindowAsync(w.hwnd, minimize ? SW_SHOWMINNOACTIVE : SW_SHOWNOACTIVATE);
    CloseHandle(p);
    return ok;
}

typedef struct { DWORD pid, parent; BOOL candidate; } CyLink;
static BOOL cyListed(const wchar_t *path) {
    size_t n = wcslen(cyPolicy.folder);
    if (!n || wcslen(path) <= n || CompareStringOrdinal(path, (int)n, cyPolicy.folder, (int)n, TRUE) != CSTR_EQUAL)
        return FALSE;
    for (size_t i = 0; i < ARRAYSIZE(cyAllowed); ++i)
        if (cyEqual(path+n, cyAllowed[i])) return TRUE;
    return FALSE;
}

// 每层祖先进程必须仍存在、位于本版本目录下，并且不晚于相应子进程创建。
static BOOL cyDescendant(const CyLink *links, size_t count, DWORD parent, CyIdentity child, CyIdentity root) {
    size_t n = wcslen(cyPolicy.folder);
    for (unsigned depth = 0; parent && depth < 16; ++depth) {
        CyIdentity id = {0};
        wchar_t path[CY_MAX_PATH];
        HANDLE h = cyInspect(parent, 0, &id, path);
        if (!h) return FALSE;
        CloseHandle(h);
        if (CompareFileTime(&id.born, &child.born) > 0) return FALSE;
        if (parent == root.pid) return cySame(id, root) && cyEqual(path, cyPolicy.mainExe);
        if (wcslen(path) <= n || CompareStringOrdinal(path,(int)n,cyPolicy.folder,(int)n,TRUE) != CSTR_EQUAL)
            return FALSE;
        size_t j = 0;
        while (j < count && links[j].pid != parent) ++j;
        if (j == count || links[j].parent == parent) return FALSE;
        child = id;
        parent = links[j].parent;
    }
    return FALSE;
}
static BOOL cyRelease(BOOL all, BOOL finish) {
    BOOL ok = TRUE;
    for (size_t i = 0; i < ARRAYSIZE(cyPolicy.helpers); ++i) {
        CyHelper *h = &cyPolicy.helpers[i];
        if (!h->process || (!all && h->seen)) continue;
        if (h->changed && cyLive(h->process)) {
            DWORD priority = GetPriorityClass(h->process);
            if (!priority || (priority == BELOW_NORMAL_PRIORITY_CLASS &&
                !SetPriorityClass(h->process, NORMAL_PRIORITY_CLASS))) {
                ok = FALSE;
                if (!finish) continue;  // 保留句柄，下次重试。
            }
        }
        CloseHandle(h->process);
        *h = (CyHelper){0};
    }
    return ok;
}
static BOOL cyConsider(const CyLink *links, size_t count, CyLink link, CyWindow root) {
    CyIdentity id = {0};
    wchar_t path[CY_MAX_PATH];
    if (link.pid == root.owner.pid) return TRUE;
    HANDLE p = cyInspect(link.pid, PROCESS_SET_INFORMATION, &id, path);
    if (!p) return TRUE;
    BOOL ok = TRUE;
    if (cyListed(path) && cyDescendant(links, count, link.parent, id, root.owner)) {
        CyHelper *empty = NULL;
        for (size_t i = 0; i < ARRAYSIZE(cyPolicy.helpers); ++i) {
            CyHelper *h = &cyPolicy.helpers[i];
            if (!h->process && !empty) empty = h;
            if (cySame(h->id, id)) {
                h->seen = TRUE;
                // 别的调度工具改过优先级后，本次不再抢回或还原。
                DWORD priority = GetPriorityClass(h->process);
                if (priority && priority != BELOW_NORMAL_PRIORITY_CLASS) h->changed = FALSE;
                CloseHandle(p);
                return TRUE;
            }
        }
        if (GetPriorityClass(p) == NORMAL_PRIORITY_CLASS) {
            if (empty && cyTrusted(path, FALSE) && cyWindowIdentity(root) && cyLive(p) &&
                GetPriorityClass(p) == NORMAL_PRIORITY_CLASS && SetPriorityClass(p, BELOW_NORMAL_PRIORITY_CLASS)) {
                *empty = (CyHelper){p, id, TRUE, TRUE};
                return TRUE;
            }
            ok = FALSE;
        }
    }
    CloseHandle(p);
    return ok;
}
static BOOL cyTune(CyWindow root) {
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) return FALSE;
    PROCESSENTRY32W entry = {0};
    entry.dwSize = sizeof(entry);
    size_t count = 0, capacity = 0;
    CyLink *links = NULL;
    BOOL complete = Process32FirstW(snap, &entry);
    while (complete) {
        if (count == capacity) {
            capacity = capacity ? capacity*2 : 512;
            CyLink *more = capacity <= 65536 ? realloc(links, capacity * sizeof(*links)) : NULL;
            if (!more) { complete = FALSE; break; }
            links = more;
        }
        BOOL candidate = FALSE;
        for (size_t i = 0; i < ARRAYSIZE(cyAllowed); ++i)
            if (cyEqual(entry.szExeFile, cyName(cyAllowed[i]))) { candidate = TRUE; break; }
        links[count++] = (CyLink){entry.th32ProcessID, entry.th32ParentProcessID, candidate};
        if (!Process32NextW(snap, &entry)) {
            complete = GetLastError() == ERROR_NO_MORE_FILES;
            break;
        }
    }
    CloseHandle(snap);
    BOOL ok = complete;
    if (complete) {
        for (size_t i = 0; i < ARRAYSIZE(cyPolicy.helpers); ++i) cyPolicy.helpers[i].seen = FALSE;
        for (size_t j = 0; j < count; ++j)
            if (links[j].candidate && !cyConsider(links, count, links[j], root)) ok = FALSE;
        if (!cyRelease(FALSE, FALSE)) ok = FALSE;
    }
    free(links);
    return ok;
}

static BOOL cySuffix(const wchar_t *s, const wchar_t *suffix) {
    size_t n = wcslen(s), m = wcslen(suffix);
    return n >= m && cyEqual(s+n-m, suffix);
}
static BOOL cyContains(const wchar_t *s, const wchar_t *needle) {
    size_t n = wcslen(s), m = wcslen(needle);
    for (size_t i = 0; i + m <= n; ++i)
        if (s[i] == *needle &&
            CompareStringOrdinal(s+i, (int)m, needle, (int)m, TRUE) == CSTR_EQUAL)
            return TRUE;
    return FALSE;
}

// 使用与完整控制台相同的常见游戏、手动添加名单和游戏目录 + 窗口类型判据。
static BOOL cyMatchGame(const wchar_t *path, const wchar_t *cls) {
    static const wchar_t *const known[] = {
        L"narakabladepoint.exe", L"deltaforceclient-win64-shipping.exe", L"deltaforceclient.exe",
        L"tslgame.exe", L"cs2.exe", L"valorant-win64-shipping.exe", L"r5apex.exe", L"r5apex_dx12.exe",
        L"overwatch.exe", L"crossfire.exe", L"league of legends.exe", L"fortniteclient-win64-shipping.exe",
        L"rainbowsix.exe", L"marvel-win64-shipping.exe", L"marvelrivals_win64_shipping.exe",
        L"cod.exe", L"cod22-cod.exe", L"bf6.exe", L"arena_breakout_infinite.exe", L"u3game.exe",
        L"escapefromtarkov.exe", L"dota2.exe", L"gta5_enhanced.exe", L"gta5.exe", L"battlefield.exe",
        L"pioneergame-win64-shipping.exe"
    };
    static const wchar_t *const excluded[] = {
        L"explorer.exe", L"applicationframehost.exe", L"shellexperiencehost.exe", L"searchhost.exe",
        L"taskmgr.exe", L"steam.exe", L"steamwebhelper.exe", L"gamebar.exe", L"gamebarftserver.exe",
        L"wegame.exe", L"discord.exe", L"chrome.exe", L"msedge.exe", L"firefox.exe", L"brave.exe",
        L"opera.exe", L"vivaldi.exe", L"iexplore.exe", L"obs64.exe", L"obs32.exe", L"mediasdk_server.exe",
        L"apex live.exe", L"vlc.exe", L"mpv.exe", L"steamdeck.exe", L"startgame.exe", L"neacclient.exe",
        L"unity.exe", L"unrealeditor.exe", L"java.exe", L"cmd.exe", L"powershell.exe", L"pwsh.exe",
        L"直播伴侣.exe", L"承影直播伴侣优化插件.exe", L"承影轻量托盘.exe"
    };
    static const wchar_t *const helpers[] = {
        L"launcher.exe", L"updater.exe", L"crashhandler.exe", L"crashreportclient.exe",
        L"helper.exe", L"anticheat.exe", L"uninstaller.exe"
    };
    const wchar_t *name = cyName(path);
    size_t length = wcslen(name);
    if (length <= 4 || length > 255 || !cySuffix(name,L".exe")) return FALSE;
    for (size_t i=0; i < ARRAYSIZE(excluded); ++i)
        if (cyEqual(name,excluded[i])) return FALSE;
    for (size_t i=0; i < ARRAYSIZE(helpers); ++i)
        if (cySuffix(name,helpers[i])) return FALSE;
    const wchar_t *entry = cyPolicy.games;
    for (size_t i=0; entry && *entry && i<128; ++i) {
        const wchar_t *end = wcschr(entry,L'|');
        size_t size = end ? (size_t)(end-entry) : wcslen(entry);
        if (size == length && CompareStringOrdinal(entry,(int)size,name,(int)length,TRUE)==CSTR_EQUAL)
            return TRUE;
        entry = end ? end+1 : NULL;
    }
    for (size_t i=0; i < ARRAYSIZE(known); ++i)
        if (cyEqual(name,known[i])) return TRUE;
    return (cyEqual(cls,L"UnrealWindow") || cyEqual(cls,L"UnrealWindowClass") ||
        cyEqual(cls,L"UnityWndClass") || cyEqual(cls,L"SDL_app") || cyEqual(cls,L"SDLWindowClass")) &&
        (cySuffix(name,L"-Win64-Shipping.exe") || cyContains(path,L"\\steamapps\\common\\") ||
         cyContains(path,L"\\xboxgames\\") || cyContains(path,L"\\wegameapps\\") ||
         cyContains(path,L"\\epic games\\") || cyContains(path,L"\\binaries\\win64\\"));
}

// -1 表示前台无法确认，此时不把短暂的焦点丢失当作切出。
static int cyGame(void) {
    HWND fg = GetForegroundWindow();
    DWORD pid = 0;
    if (!fg || !GetWindowThreadProcessId(fg, &pid)) return -1;
    CyIdentity id = {0};
    wchar_t path[CY_MAX_PATH];
    HANDLE p = cyInspect(pid, 0, &id, path);
    if (!p) return -1;
    CloseHandle(p);
    wchar_t cls[128] = {0};
    GetClassNameW(fg, cls, ARRAYSIZE(cls));
    DWORD confirm = 0;
    if (GetForegroundWindow() != fg || !GetWindowThreadProcessId(fg,&confirm) || confirm!=pid) return -1;
    return cyMatchGame(path, cls) ? 1 : 0;
}
static const wchar_t *CyStatus(void) {
    return cyPolicy.status ? cyPolicy.status : L"策略未启动";
}
static void CyStop(void) {
    BOOL restored = cyRelease(TRUE, TRUE);
    if (cyPolicy.owned.hwnd && cyWindowIdentity(cyPolicy.owned))
        restored = cyShow(cyPolicy.owned, FALSE) && restored;
    ZeroMemory(&cyPolicy, sizeof(cyPolicy));
    cyPolicy.status = restored ? L"策略已停止" : L"部分操作未能还原";
}
static void CyInit(const wchar_t *launcher, const wchar_t *gameExe) {
    CyStop();
    cyPolicy.status = L"请选择受支持的直播伴侣启动器";
    if (!launcher || !launcher[0]) return;
    DWORD len = GetFullPathNameW(launcher, CY_MAX_PATH, cyPolicy.launcher, NULL);
    if (!len || len >= CY_MAX_PATH || !cyEqual(launcher, cyPolicy.launcher) ||
        cyPolicy.launcher[1] != L':' || !cyEqual(cyName(launcher), L"直播伴侣 Launcher.exe") ||
        !ProcessIdToSessionId(GetCurrentProcessId(), &cyPolicy.session)) return;
    size_t base = (size_t)(cyName(launcher) - launcher);
    if (base + 160 >= CY_MAX_PATH) return;
    wmemcpy(cyPolicy.folder, launcher, base);
    wcscpy(cyPolicy.folder + base, L"13.6.2.638791055\\");
    wcscpy(cyPolicy.mainExe, cyPolicy.folder);
    wcscat(cyPolicy.mainExe, L"直播伴侣.exe");
    cyPolicy.games = gameExe;
    cyPolicy.ready = TRUE;
    cyPolicy.status = L"等待受支持的直播伴侣主窗口";
}
static const wchar_t *CyToggle(void) {
    CyWindow w = cyFind();
    if (!w.hwnd) return CyStatus();
    BOOL hide = !IsIconic(w.hwnd);
    if (!cyShow(w, hide)) return cyPolicy.status = L"窗口操作未成功，请检查程序权限";
    cyPolicy.owned = hide ? w : (CyWindow){0};
    cyPolicy.automatic = FALSE;
    cyPolicy.suppressed = !hide && (cyPolicy.wasGame || cyGame() == 1);
    return cyPolicy.status = hide ? L"已请求收起直播伴侣" : L"已请求还原直播伴侣";
}
// 把时间与窗口操作分开。切出十秒内仍属保护期；轻量托盘始终不主动清理内存。
enum { CY_NONE, CY_HIDE, CY_RESTORE };
static int cyTimedWindow(ULONGLONG now, CyWindow w, BOOL iconic, int game, BOOL autoHide, BOOL restoreOnLeave) {
    cyPolicy.nextDelay=2000;
    if (game >= 0) {
        if (!cyPolicy.foregroundKnown || cyPolicy.wasGame != (game == 1)) cyPolicy.foregroundSince = now;
        if (!game && cyPolicy.wasGame) cyPolicy.protectUntil=now+10000;
        if (game) cyPolicy.protectUntil=0;
        cyPolicy.foregroundKnown = TRUE;
        cyPolicy.wasGame = game == 1;
        if (!game) cyPolicy.suppressed = FALSE;
    } else cyPolicy.foregroundKnown = FALSE;
    if (cyPolicy.owned.hwnd && !cySameWindow(cyPolicy.owned, w)) {
        cyPolicy.owned = (CyWindow){0};
        cyPolicy.suppressed = FALSE;
    }
    if (cyPolicy.owned.hwnd && !iconic) {
        cyPolicy.owned = (CyWindow){0};
        cyPolicy.suppressed = cyPolicy.wasGame;
    }
    if (game < 0) return CY_NONE;
    ULONGLONG elapsed=now-cyPolicy.foregroundSince;
    if (!game && cyPolicy.automatic && cyPolicy.owned.hwnd && (restoreOnLeave || !autoHide)) {
        if (!autoHide || elapsed>=5000) return CY_RESTORE;
        if (elapsed>3000) cyPolicy.nextDelay=(UINT)(5000-elapsed);
    }
    if (game == 1 && autoHide && !cyPolicy.suppressed && !iconic) {
        if (elapsed>=2000) return CY_HIDE;
        cyPolicy.nextDelay=(UINT)(2000-elapsed);
    }
    return CY_NONE;
}
static void CyTick(BOOL autoHide, BOOL restoreOnLeave, BOOL lowerHelpers) {
    CyWindow w = cyFind();
    BOOL tuned = lowerHelpers && w.hwnd ? cyTune(w) : cyRelease(TRUE, FALSE);
    if (!w.hwnd) {
        cyPolicy.foregroundKnown=FALSE;
        cyPolicy.nextDelay=2000;
        if (!tuned) cyPolicy.status = L"仍在尝试恢复辅助任务";
        return;
    }
    BOOL iconic = IsIconic(w.hwnd);
    int game = autoHide ? cyGame() : 0;
    ULONGLONG now=GetTickCount64();
    int action=cyTimedWindow(now,w,iconic,game,autoHide,restoreOnLeave);
    cyPolicy.status = iconic ? L"伴侣窗口已收起" : L"伴侣窗口已展开";
    if (game==1 && !iconic && !cyPolicy.suppressed) cyPolicy.status=L"已进入游戏，等待收起伴侣";
    if (cyPolicy.protectUntil>now) cyPolicy.status=L"已切出游戏，10 秒内暂停清理内存";
    if (action==CY_RESTORE) {
        if (cyShow(w, FALSE)) {
            cyPolicy.owned = (CyWindow){0};
            cyPolicy.status = L"已请求还原直播伴侣";
        } else cyPolicy.status = L"未能还原窗口";
    } else if (action==CY_HIDE) {
        if (cyShow(w, TRUE)) {
            cyPolicy.owned = w;
            cyPolicy.automatic = TRUE;
            cyPolicy.status = L"已请求收起直播伴侣";
        } else {
            cyPolicy.suppressed = TRUE;
            cyPolicy.status = L"未能收起窗口，请检查程序权限";
        }
    }
    if (!tuned) cyPolicy.status = L"部分辅助任务未能调整";
}
