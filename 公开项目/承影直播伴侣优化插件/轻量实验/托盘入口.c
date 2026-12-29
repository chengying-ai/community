// Windows x64，C11。由桌面控制台启动，仅接收这一次交接的环境参数。
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#ifndef _WIN32_WINNT
#define _WIN32_WINNT 0x0601
#endif
#include <windows.h>
#include <shellapi.h>
#include "窗口策略.h"

#define APP_NAME L"承影直播伴侣优化插件"
#define TRAY_CLASS L"Chengying.Live.Tray.011"
enum { RUN = 1, HIDE_GAME = 2, RESTORE_GAME = 4, LOWER = 8, HOTKEY = 16 };
enum { TRAY_MSG = WM_APP + 1, TICK_ID = 1, KEY_ID = 0x4349 };
enum { OPEN_DESK = 1, PAUSE, RESUME, TOGGLE_WINDOW, EXIT_TRAY };

static struct {
    wchar_t launcher[CY_MAX_PATH], game[CY_GAMES];
    DWORD flags;
    BOOL running, registered, attached, returnToDesk, modernIcon;
    UINT taskbarCreated;
    NOTIFYICONDATAW icon;
} tray;

static BOOL setting(const wchar_t *name, wchar_t *out, DWORD size) {
    DWORD n = GetEnvironmentVariableW(name, out, size);
    if (!n || n >= size) {
        *out = 0;
        return FALSE;
    }
    return TRUE;
}

static BOOL decimal(const wchar_t *s, DWORD *number) {
    if (!*s) return FALSE;
    DWORD n = 0;
    for (; *s; ++s) {
        if (*s < L'0' || *s > L'9') return FALSE;
        DWORD digit = (DWORD)(*s - L'0');
        if (n > (MAXDWORD - digit) / 10) return FALSE;
        n = n * 10 + digit;
    }
    *number = n;
    return TRUE;
}

static void clearSettings(void) {
    // 不把交接信息再传回桌面进程。
    const wchar_t *keys[] = { L"CY_LAUNCHER", L"CY_GAME", L"CY_FLAGS",
                              L"CY_PARENT", L"CY_READY" };
    for (size_t i = 0; i < ARRAYSIZE(keys); ++i) SetEnvironmentVariableW(keys[i], NULL);
}

static BOOL addIcon(void) {
    tray.icon.uFlags = NIF_ICON | NIF_MESSAGE | NIF_TIP | NIF_SHOWTIP;
    if (!Shell_NotifyIconW(NIM_ADD, &tray.icon)) return FALSE;
    tray.icon.uVersion = NOTIFYICON_VERSION_4;
    tray.modernIcon = Shell_NotifyIconW(NIM_SETVERSION, &tray.icon);
    return TRUE;
}

static const wchar_t *state(void) {
    return tray.running ? CyStatus() : L"优化已暂停";
}

static void showTip(const wchar_t *status) {
    wchar_t tip[ARRAYSIZE(tray.icon.szTip)] = APP_NAME L" · ";
    size_t n = wcslen(tip);
    lstrcpynW(tip + n, status, (int)(ARRAYSIZE(tip) - n));
    if (wcscmp(tip, tray.icon.szTip) == 0) return;
    wcscpy(tray.icon.szTip, tip);
    tray.icon.uFlags = NIF_TIP | NIF_SHOWTIP;
    Shell_NotifyIconW(NIM_MODIFY, &tray.icon);
}

static void poll(void) {
    if (!tray.attached || !tray.running) return;
    CyTick(tray.flags & HIDE_GAME, tray.flags & RESTORE_GAME, tray.flags & LOWER);
    // 到期前补一次精确采样，避免 5 秒恢复被常规轮询拖成 6 秒。
    SetTimer(tray.icon.hWnd, TICK_ID, cyPolicy.nextDelay ? cyPolicy.nextDelay : 2000, NULL);
    showTip(state());
}

static void initPolicy(void) {
    CyInit(tray.launcher, tray.game);
}

static void stop(HWND hwnd) {
    if (!tray.attached) return;
    tray.attached = FALSE;
    KillTimer(hwnd, TICK_ID);
    if (tray.registered) UnregisterHotKey(hwnd, KEY_ID);
    tray.registered = FALSE;
    CyStop();
}

static void menu(HWND hwnd) {
    if (!tray.attached) return;
    HMENU list = CreatePopupMenu();
    if (!list) return;
    AppendMenuW(list, MF_STRING | MF_GRAYED, 0, state());
    AppendMenuW(list, MF_SEPARATOR, 0, NULL);
    AppendMenuW(list, MF_STRING, OPEN_DESK, L"切回完整控制台");
    SetMenuDefaultItem(list, OPEN_DESK, FALSE);
    AppendMenuW(list, MF_STRING, tray.running ? PAUSE : RESUME,
                tray.running ? L"暂停优化" : L"恢复优化");
    AppendMenuW(list, MF_STRING, TOGGLE_WINDOW, tray.registered ?
        L"收起或还原伴侣\tCtrl+Shift+F10" : L"收起或还原伴侣");
    if ((tray.flags & HOTKEY) && !tray.registered)
        AppendMenuW(list, MF_STRING | MF_GRAYED, 0, L"快捷键注册失败");
    AppendMenuW(list, MF_SEPARATOR, 0, NULL);
    AppendMenuW(list, MF_STRING, EXIT_TRAY, L"退出并还原");
    POINT pos = {0};
    GetCursorPos(&pos);
    SetForegroundWindow(hwnd);
    int cmd = TrackPopupMenu(list, TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY,
                             pos.x, pos.y, 0, hwnd, NULL);
    DestroyMenu(list);
    if (!tray.attached) return;
    PostMessageW(hwnd, WM_NULL, 0, 0);
    switch (cmd) {
    case PAUSE:
        tray.running = FALSE;
        CyStop();
        showTip(CyStatus());
        initPolicy();  // 暂停期间只接受用户主动请求的窗口操作。
        break;
    case RESUME:
        initPolicy();
        tray.running = TRUE;
        poll();
        break;
    case TOGGLE_WINDOW:
        showTip(CyToggle());
        break;
    case OPEN_DESK:
        tray.returnToDesk = TRUE;
        DestroyWindow(hwnd);
        break;
    case EXIT_TRAY:
        DestroyWindow(hwnd);
        break;
    }
}

static LRESULT CALLBACK windowProc(HWND hwnd, UINT msg, WPARAM w, LPARAM l) {
    if (tray.taskbarCreated && msg == tray.taskbarCreated && tray.icon.hWnd == hwnd) {
        if (!addIcon()) DestroyWindow(hwnd);
        return 0;
    }
    switch (msg) {
    case WM_TIMER:
        if (w == TICK_ID) poll();
        return 0;
    case WM_HOTKEY:
        if (tray.attached && tray.registered && w == KEY_ID)
            showTip(CyToggle());
        return 0;
    case TRAY_MSG:
        if (tray.attached) {
            switch (LOWORD(l)) {
            case WM_CONTEXTMENU:
                if (tray.modernIcon) menu(hwnd);
                break;
            case WM_RBUTTONUP:
                if (!tray.modernIcon) menu(hwnd);
                break;
            case NIN_KEYSELECT:
                menu(hwnd);
                break;
            case WM_LBUTTONDBLCLK:
                tray.returnToDesk = TRUE;
                DestroyWindow(hwnd);
                break;
            }
        }
        return 0;
    case WM_ENDSESSION:
        if (w) DestroyWindow(hwnd);
        return 0;
    case WM_CLOSE:
        DestroyWindow(hwnd);
        return 0;
    case WM_DESTROY:
        stop(hwnd);
        if (tray.icon.hWnd) Shell_NotifyIconW(NIM_DELETE, &tray.icon);
        tray.icon.hWnd = NULL;
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, w, l);
}

static BOOL openDesktop(void) {
    wchar_t path[CY_MAX_PATH];
    DWORD n = GetModuleFileNameW(NULL, path, ARRAYSIZE(path));
    if (!n || n >= ARRAYSIZE(path)) return FALSE;
    wchar_t *base = wcsrchr(path, L'\\');
    if (!base || (size_t)(base + 1 - path) + ARRAYSIZE(APP_NAME L".exe") > ARRAYSIZE(path))
        return FALSE;
    wcscpy(base + 1, APP_NAME L".exe");
    STARTUPINFOW start = {0};
    PROCESS_INFORMATION child = {0};
    start.cb = sizeof(start);
    if (!CreateProcessW(path, NULL, NULL, NULL, FALSE, 0, NULL, NULL, &start, &child))
        return FALSE;
    CloseHandle(child.hThread);
    CloseHandle(child.hProcess);
    return TRUE;
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, PWSTR args, int show) {
    (void)previous; (void)args; (void)show;
    wchar_t flags[16], parentText[16], eventName[512];
    DWORD pid = 0;
    BOOL hasLauncher = setting(L"CY_LAUNCHER", tray.launcher, ARRAYSIZE(tray.launcher));
    setting(L"CY_GAME", tray.game, ARRAYSIZE(tray.game));
    BOOL hasFlags = setting(L"CY_FLAGS", flags, ARRAYSIZE(flags)) && decimal(flags, &tray.flags) && tray.flags <= 31;
    BOOL parentId = setting(L"CY_PARENT", parentText, ARRAYSIZE(parentText)) &&
        decimal(parentText, &pid) && pid && pid != GetCurrentProcessId();
    BOOL eventGiven = setting(L"CY_READY", eventName, ARRAYSIZE(eventName));
    clearSettings();
    if (!hasLauncher || !hasFlags || !eventGiven || !parentId) {
        MessageBoxW(NULL, L"请先打开承影直播伴侣优化插件，再从完整控制台切换到轻量托盘。",
                    APP_NAME, MB_OK | MB_ICONINFORMATION);
        return 1;
    }
    HANDLE parent = OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    HANDLE ready = eventGiven ? OpenEventW(EVENT_MODIFY_STATE, FALSE, eventName) : NULL;
    HANDLE mutex = NULL;
    HWND hwnd = NULL;
    int result = 2;
    if (!parent || !ready) goto done;
    WNDCLASSW wc = {0};
    wc.lpfnWndProc = windowProc;
    wc.hInstance = instance;
    wc.lpszClassName = TRAY_CLASS;
    if (!RegisterClassW(&wc)) goto done;
    tray.taskbarCreated = RegisterWindowMessageW(L"TaskbarCreated");
    hwnd = CreateWindowExW(WS_EX_TOOLWINDOW, TRAY_CLASS, APP_NAME, WS_POPUP,
                           0, 0, 0, 0, NULL, NULL, instance, NULL);
    if (!hwnd) goto done;
    tray.icon.cbSize = sizeof(tray.icon);
    tray.icon.hWnd = hwnd;
    tray.icon.uID = 1;
    tray.icon.uCallbackMessage = TRAY_MSG;
    tray.icon.hIcon = LoadIconW(instance, MAKEINTRESOURCEW(101));
    if (!tray.icon.hIcon) tray.icon.hIcon = LoadIconW(NULL, IDI_APPLICATION);
    wcscpy(tray.icon.szTip, APP_NAME L" · 正在切换到轻量托盘");
    if (!addIcon() || !SetTimer(hwnd, TICK_ID, 2000, NULL)) goto done;

    // 先确认图标和定时器可用，再允许旧进程还原并退出。交接期间不处理策略。
    if (!SetEvent(ready)) goto done;
    if (parent) {
        DWORD exitCode = 1;
        if (WaitForSingleObject(parent, 6000) != WAIT_OBJECT_0 ||
            !GetExitCodeProcess(parent, &exitCode) || exitCode != 0) goto done;
        CloseHandle(parent);
        parent = NULL;
    }
    mutex = CreateMutexW(NULL, TRUE, L"Local\\Chengying.LiveMate.Desktop");
    if (!mutex || GetLastError() == ERROR_ALREADY_EXISTS) {
        if (mutex) CloseHandle(mutex);
        mutex = NULL;
        goto done;
    }
    tray.attached = TRUE;
    tray.running = (tray.flags & RUN) != 0;
    if ((tray.flags & HOTKEY))
        tray.registered = RegisterHotKey(hwnd, KEY_ID, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_F10);
    initPolicy();
    showTip(state());
    if (ready) {
        CloseHandle(ready);
        ready = NULL;
    }
    MSG message;
    int received;
    while ((received = GetMessageW(&message, NULL, 0, 0)) > 0) {
        TranslateMessage(&message);
        DispatchMessageW(&message);
    }
    result = received == 0 ? 0 : 3;
done:
    if (hwnd && IsWindow(hwnd)) DestroyWindow(hwnd);
    if (mutex) { ReleaseMutex(mutex); CloseHandle(mutex); }
    if (parent) CloseHandle(parent);
    if (ready) CloseHandle(ready);
    if (tray.returnToDesk && !openDesktop()) {
        MessageBoxW(NULL, L"打开完整控制台失败，请检查同目录下的承影直播伴侣优化插件.exe。",
                    APP_NAME, MB_OK | MB_ICONWARNING);
        return 4;
    }
    return result;
}
