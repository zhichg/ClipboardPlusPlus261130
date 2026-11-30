#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define _WIN32_WINNT 0x0601
#include <windows.h>
#include <shellapi.h>
#include <shlobj.h>
#include <string>
#include <vector>
#include <cstdint>
#include <cstring>
#include <algorithm>
// WIC GUIDs are defined in this translation unit; the codec is only loaded by the short-lived snapshot process.
#include <initguid.h>
#include <wincodec.h>

// The resident process contains no CLR, image decoder, history cache or UI engine.
static const UINT ATTACH = WM_APP + 10, DETACH = WM_APP + 11, REBIND = WM_APP + 12,
    RELOAD = WM_APP + 13, STOP = WM_APP + 14, STAGES = WM_APP + 15, TRAY = WM_APP + 1;
static HWND host = nullptr, editor = nullptr;
static HANDLE uiProcess = nullptr, imageCapture = nullptr, stageWorker = nullptr, stageYield = nullptr;
static std::wstring root, exe, ini, stage, stageYieldName;
static bool stageBatchScheduled = false, openAfterBatch = false;
static const UINT_PTR stageBatchTimer = 3;
static bool paused = false, stopping = false, keyRegistered = false, listening = false, snapshot = false, imageAgain = false;
static DWORD expectedSequence = 0;
static uint64_t expectedTime = 0;
static bool captureRejected = false;
static UINT modifiers = 3, key = 'V', attempt = 0;
static UINT maxItems = 500, maxMegabytes = 100;
static DWORD lastSequence = 0;
static HWND previous = nullptr;
static UINT showMessage, taskbarMessage;
static NOTIFYICONDATAW trayData = {};

static bool alive(HANDLE process) { return process && WaitForSingleObject(process, 0) == WAIT_TIMEOUT; }
static void notice(const wchar_t* text) {
    trayData.uFlags = NIF_INFO;
    wcscpy_s(trayData.szInfoTitle, L"Clipboard++"); wcsncpy_s(trayData.szInfo, text, _TRUNCATE);
    trayData.dwInfoFlags = NIIF_WARNING; Shell_NotifyIconW(NIM_MODIFY, &trayData);
}
// Loads the tray icon at the system small-icon size (16/20/24/32 px by display scale) so the hand-tuned frames
// stay sharp; resource 2 is the muted variant shown while recording is paused.
static HICON trayIcon(bool muted) {
    static HICON cache[2] = {};
    HICON& icon = cache[muted ? 1 : 0];
    if (!icon) icon = static_cast<HICON>(LoadImageW(GetModuleHandleW(nullptr), MAKEINTRESOURCEW(muted ? 2 : 1), IMAGE_ICON, GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), LR_DEFAULTCOLOR));
    if (!icon) icon = LoadIconW(GetModuleHandleW(nullptr), MAKEINTRESOURCEW(1));
    return icon;
}
static void tooltip() {
    trayData.uFlags = NIF_TIP | NIF_ICON; trayData.hIcon = trayIcon(paused);
    wcscpy_s(trayData.szTip, paused ? L"Clipboard++ · 已暂停" : L"Clipboard++ · 正在记录");
    Shell_NotifyIconW(NIM_MODIFY, &trayData);
}
static void addTray() {
    trayData.cbSize = sizeof(trayData); trayData.hWnd = host; trayData.uID = 1;
    trayData.uFlags = NIF_ICON | NIF_MESSAGE | NIF_TIP | NIF_SHOWTIP;
    trayData.uCallbackMessage = TRAY; trayData.hIcon = trayIcon(paused);
    wcscpy_s(trayData.szTip, paused ? L"Clipboard++ · 已暂停" : L"Clipboard++ · 正在记录");
    if (!Shell_NotifyIconW(NIM_ADD, &trayData)) notice(L"托盘图标创建失败，请重新运行程序。");
    trayData.uVersion = NOTIFYICON_VERSION_4; Shell_NotifyIconW(NIM_SETVERSION, &trayData);
}
static void settings() {
    paused = GetPrivateProfileIntW(L"Agent", L"Paused", 0, ini.c_str()) != 0;
    modifiers = GetPrivateProfileIntW(L"Agent", L"Modifiers", 3, ini.c_str());
    key = GetPrivateProfileIntW(L"Agent", L"Key", 'V', ini.c_str());
    maxItems = std::clamp(GetPrivateProfileIntW(L"Agent", L"MaxItems", 500, ini.c_str()), 50u, 5000u);
    maxMegabytes = std::clamp(GetPrivateProfileIntW(L"Agent", L"MaxMegabytes", 100, ini.c_str()), 20u, 2048u);
}
static bool rebind(UINT mods, UINT vk) {
    if ((mods & ~15u) || !(mods & 11) || !((vk >= '0' && vk <= '9') || (vk >= 'A' && vk <= 'Z') || (vk >= VK_F1 && vk <= VK_F24) || vk == VK_SPACE)) return false;
    UINT oldMods = modifiers, oldKey = key;
    UnregisterHotKey(host, 7201);
    if (RegisterHotKey(host, 7201, mods | MOD_NOREPEAT, vk)) { modifiers = mods; key = vk; keyRegistered = true; return true; }
    keyRegistered = RegisterHotKey(host, 7201, oldMods | MOD_NOREPEAT, oldKey) != 0; return false;
}
static HANDLE launch(const std::wstring& args, DWORD flags = 0) {
    std::wstring command = L"\"" + exe + L"\" " + args + L" --data-dir \"" + root + L"\"";
    STARTUPINFOW startup = {}; startup.cb = sizeof(startup); startup.dwFlags = STARTF_USESHOWWINDOW; startup.wShowWindow = SW_HIDE;
    PROCESS_INFORMATION process = {};
    if (!CreateProcessW(exe.c_str(), &command[0], nullptr, nullptr, FALSE, CREATE_NO_WINDOW | flags, nullptr, nullptr, &startup, &process)) return nullptr;
    CloseHandle(process.hThread); SetTimer(host, 2, 150, nullptr); return process.hProcess;
}
static bool trimStages() {
    struct File { std::wstring name; uint64_t bytes; };
    std::vector<File> files; uint64_t bytes = 0; WIN32_FIND_DATAW data;
    HANDLE find = FindFirstFileW((stage + L"\\*.clip").c_str(), &data);
    if (find == INVALID_HANDLE_VALUE) return false;
    do { uint64_t size = (static_cast<uint64_t>(data.nFileSizeHigh) << 32) | data.nFileSizeLow; files.push_back({data.cFileName, size}); bytes += size; } while (FindNextFileW(find, &data)); FindClose(find);
    size_t count = files.size(); UINT removed = 0;
    uint64_t budget = static_cast<uint64_t>(maxMegabytes) * 1048576;
    if (count <= maxItems && bytes <= budget) return count != 0;
    std::sort(files.begin(), files.end(), [](const File& a, const File& b) { return a.name < b.name; });
    for (const auto& file : files) {
        if (count <= maxItems && bytes <= budget) break;
        if (DeleteFileW((stage + L"\\" + file.name).c_str())) { --count; bytes -= file.bytes; ++removed; }
    }
    // Dropping queued copies loses data, so say so; at most once per 10 minutes to avoid a balloon per copy.
    static ULONGLONG lastNotice = 0;
    ULONGLONG now = GetTickCount64();
    if (removed && (!lastNotice || now - lastNotice > 10 * 60 * 1000)) {
        lastNotice = now; wchar_t text[160];
        swprintf_s(text, L"后台暂存已满，已删除 %u 条最早的待整理记录。", removed);
        notice(text);
    }
    return count != 0;
}
static void cancelStageBatch() {
    KillTimer(host, stageBatchTimer);
    stageBatchScheduled = false;
}
static void scheduleStageBatch(UINT delay) {
    if (stageYield && !stageBatchScheduled)
        stageBatchScheduled = SetTimer(host, stageBatchTimer, delay, nullptr) != 0;
}
static void processStages(UINT delay = 800) {
    if (stopping) return;
    if (editor && IsWindow(editor)) PostMessageW(editor, STAGES, 0, 0);
    else if (!uiProcess && !stageWorker && trimStages()) scheduleStageBatch(delay);
}
static void runStageBatch() {
    if (!stageBatchScheduled) return;
    cancelStageBatch();
    if (stopping || uiProcess || stageWorker || (editor && IsWindow(editor)) || !trimStages()) return;
    ResetEvent(stageYield);
    stageWorker = launch(L"--process-stages --yield-event \"" + stageYieldName + L"\"", BELOW_NORMAL_PRIORITY_CLASS);
    if (!stageWorker) scheduleStageBatch(5000);
}
static void openUi() {
    if (stopping) return;
    cancelStageBatch();
    if (stageWorker) {
        // Let the worker commit the records it has already read before the UI loads history.
        openAfterBatch = true;
        SetEvent(stageYield);
        return;
    }
    if (editor && IsWindow(editor)) { AllowSetForegroundWindow(GetProcessId(uiProcess)); PostMessageW(editor, showMessage, reinterpret_cast<WPARAM>(previous), 0); return; }
    if (alive(uiProcess)) return;
    if (uiProcess) { CloseHandle(uiProcess); uiProcess = nullptr; editor = nullptr; }
    uiProcess = launch(L"--ui --foreground-hwnd " + std::to_wstring(reinterpret_cast<uintptr_t>(previous)));
    if (uiProcess) AllowSetForegroundWindow(GetProcessId(uiProcess));
    else { notice(L"无法启动主界面，请检查便携文件是否完整。"); processStages(); }
}
#pragma pack(push, 1)
struct StageHeader { uint32_t magic, kind; uint64_t copied; uint32_t bytes; };
#pragma pack(pop)
static bool writeStage(UINT kind, const void* data, DWORD size, uint64_t copied) {
    GUID guid; if (FAILED(CoCreateGuid(&guid))) return false;
    wchar_t name[64]; swprintf_s(name, L"%016llx-%08x%04x%04x", static_cast<unsigned long long>(copied), guid.Data1, guid.Data2, guid.Data3);
    std::wstring path = stage + L"\\" + name + L".tmp";
    HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) { captureRejected = true; if (!snapshot) notice(L"历史暂存无法写入，请检查数据文件夹和磁盘空间。"); return false; }
    StageHeader header = { 0x32505043, kind, copied, size }; DWORD written = 0;
    bool ok = WriteFile(file, &header, sizeof(header), &written, nullptr) && written == sizeof(header);
    if (ok) ok = WriteFile(file, data, size, &written, nullptr) && written == size;
    if (ok) ok = FlushFileBuffers(file) != 0; CloseHandle(file);
    if (ok) ok = MoveFileExW(path.c_str(), (stage + L"\\" + name + L".clip").c_str(), MOVEFILE_WRITE_THROUGH) != 0;
    if (!ok) { captureRejected = true; DeleteFileW(path.c_str()); if (!snapshot) notice(L"历史暂存写入失败，请检查磁盘空间。"); } return ok;
}
static void copyGlobal(UINT format, UINT kind, DWORD maximum, std::vector<BYTE>& bytes) {
    HGLOBAL memory = GetClipboardData(format); if (!memory) { captureRejected = true; return; }
    SIZE_T size = GlobalSize(memory); if (!size || size > maximum) { captureRejected = true; notice(L"复制内容超过容量限制，本次已跳过。"); return; }
    const BYTE* pointer = static_cast<const BYTE*>(GlobalLock(memory)); if (!pointer) { captureRejected = true; return; }
    if (kind == 1) {
        size_t chars = size / sizeof(wchar_t), count = 0; const wchar_t* text = reinterpret_cast<const wchar_t*>(pointer);
        while (count < chars && text[count]) ++count;
        size = count <= 1000000 ? count * sizeof(wchar_t) : 0;
    }
    if (size) bytes.assign(pointer, pointer + size);
    GlobalUnlock(memory);
}
// Markers that only need IsClipboardFormatAvailable: the documented history opt-out, the de facto
// "Clipboard Viewer Ignore" used by password managers, and copies made by Clipboard++ itself.
static bool markedPrivate() {
    static const UINT exclude = RegisterClipboardFormatW(L"ExcludeClipboardContentFromMonitorProcessing");
    static const UINT viewerIgnore = RegisterClipboardFormatW(L"Clipboard Viewer Ignore");
    static const UINT internal = RegisterClipboardFormatW(L"ClipboardPlusPlus.Internal");
    return IsClipboardFormatAvailable(exclude) || IsClipboardFormatAvailable(viewerIgnore) || IsClipboardFormatAvailable(internal);
}
// CanIncludeInClipboardHistory carries a DWORD; 0 opts the content out. Requires an open clipboard.
// An unreadable value is treated as an opt-out because only privacy-aware sources set this format.
static bool historyOptOut() {
    static const UINT history = RegisterClipboardFormatW(L"CanIncludeInClipboardHistory");
    if (!IsClipboardFormatAvailable(history)) return false;
    HGLOBAL memory = GetClipboardData(history);
    if (!memory || GlobalSize(memory) < sizeof(DWORD)) return true;
    const DWORD* value = static_cast<const DWORD*>(GlobalLock(memory));
    if (!value) return true;
    bool optOut = *value == 0; GlobalUnlock(memory); return optOut;
}
template <class T> class Com {
    T* value = nullptr;
public:
    Com() = default; Com(const Com&) = delete; Com& operator=(const Com&) = delete;
    ~Com() { if (value) value->Release(); }
    T** put() { if (value) { value->Release(); value = nullptr; } return &value; }
    T* get() const { return value; }
    T* operator->() const { return value; }
};
static bool indexedFormat(const WICPixelFormatGUID& format) {
    return IsEqualGUID(format, GUID_WICPixelFormat1bppIndexed) || IsEqualGUID(format, GUID_WICPixelFormat2bppIndexed)
        || IsEqualGUID(format, GUID_WICPixelFormat4bppIndexed) || IsEqualGUID(format, GUID_WICPixelFormat8bppIndexed);
}
// Encodes an in-memory BMP file to PNG with WIC, the same decoder the UI uses for raw DIB stages.
// A screenshot DIB is usually several times larger than its PNG, so the pending queue holds far more images.
static bool encodePng(std::vector<BYTE>& bmp, std::vector<BYTE>& png) {
    Com<IWICImagingFactory> factory; Com<IWICStream> input; Com<IWICBitmapDecoder> decoder; Com<IWICBitmapFrameDecode> frame;
    Com<IStream> output; Com<IWICBitmapEncoder> encoder; Com<IWICBitmapFrameEncode> target; Com<IPropertyBag2> options; Com<IWICFormatConverter> converter;
    if (FAILED(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_IWICImagingFactory, reinterpret_cast<void**>(factory.put())))) return false;
    if (FAILED(factory->CreateStream(input.put())) || FAILED(input->InitializeFromMemory(bmp.data(), static_cast<DWORD>(bmp.size())))) return false;
    if (FAILED(factory->CreateDecoderFromStream(input.get(), nullptr, WICDecodeMetadataCacheOnDemand, decoder.put())) || FAILED(decoder->GetFrame(0, frame.put()))) return false;
    UINT width = 0, height = 0; WICPixelFormatGUID source = {};
    if (FAILED(frame->GetSize(&width, &height)) || !width || !height || static_cast<uint64_t>(width) * height > 20000000 || FAILED(frame->GetPixelFormat(&source))) return false;
    if (FAILED(CreateStreamOnHGlobal(nullptr, TRUE, output.put()))) return false;
    if (FAILED(factory->CreateEncoder(GUID_ContainerFormatPng, nullptr, encoder.put())) || FAILED(encoder->Initialize(output.get(), WICBitmapEncoderNoCache))) return false;
    if (FAILED(encoder->CreateNewFrame(target.put(), options.put())) || FAILED(target->Initialize(options.get())) || FAILED(target->SetSize(width, height))) return false;
    // Expand palettes so the encoder never needs a separate palette; otherwise keep the decoded format.
    WICPixelFormatGUID wanted = indexedFormat(source) ? GUID_WICPixelFormat32bppBGRA : source;
    if (FAILED(target->SetPixelFormat(&wanted))) return false;
    IWICBitmapSource* pixels = frame.get();
    if (!IsEqualGUID(wanted, source)) {
        if (FAILED(factory->CreateFormatConverter(converter.put())) || FAILED(converter->Initialize(frame.get(), wanted, WICBitmapDitherTypeNone, nullptr, 0.0, WICBitmapPaletteTypeCustom))) return false;
        pixels = converter.get();
    }
    if (FAILED(target->WriteSource(pixels, nullptr)) || FAILED(target->Commit()) || FAILED(encoder->Commit())) return false;
    STATSTG stat = {}; HGLOBAL global = nullptr;
    if (FAILED(output->Stat(&stat, STATFLAG_NONAME)) || FAILED(GetHGlobalFromStream(output.get(), &global)) || !stat.cbSize.QuadPart) return false;
    const BYTE* bytes = static_cast<const BYTE*>(GlobalLock(global)); if (!bytes) return false;
    png.assign(bytes, bytes + static_cast<size_t>(stat.cbSize.QuadPart)); GlobalUnlock(global); return true;
}
// Copies a clipboard DIB behind a BMP file header (same layout rules as the UI's WrapDib), so the
// clipboard can be closed before the comparatively slow PNG encoding runs.
static bool copyDib(UINT format, std::vector<BYTE>& bmp) {
    HGLOBAL memory = GetClipboardData(format); if (!memory) { captureRejected = true; return false; }
    SIZE_T size = GlobalSize(memory);
    if (!size || size > 85 * 1024 * 1024) { captureRejected = true; notice(L"复制内容超过容量限制，本次已跳过。"); return false; }
    const BYTE* pointer = static_cast<const BYTE*>(GlobalLock(memory)); if (!pointer) { captureRejected = true; return false; }
    bool ok = false;
    if (size >= sizeof(BITMAPINFOHEADER)) {
        const BITMAPINFOHEADER* info = reinterpret_cast<const BITMAPINFOHEADER*>(pointer);
        uint64_t pixels = static_cast<uint64_t>(abs(info->biWidth)) * static_cast<uint64_t>(abs(info->biHeight));
        uint64_t colors = info->biClrUsed;
        if (info->biBitCount <= 8 && colors == 0) colors = 1ull << info->biBitCount;
        uint64_t offset = info->biSize + colors * 4 + (info->biSize == 40 && info->biCompression == BI_BITFIELDS ? 12 : info->biSize == 40 && info->biCompression == 6 ? 16 : 0);
        if (info->biSize >= 40 && info->biSize <= size && pixels && pixels <= 20000000 && offset <= size) {
            BITMAPFILEHEADER file = {}; file.bfType = 0x4D42;
            file.bfSize = static_cast<DWORD>(sizeof(file) + size); file.bfOffBits = static_cast<DWORD>(sizeof(file) + offset);
            bmp.resize(sizeof(file) + size);
            memcpy(bmp.data(), &file, sizeof(file)); memcpy(bmp.data() + sizeof(file), pointer, size); ok = true;
        }
    }
    if (!ok) { captureRejected = true; notice(L"图片尺寸或格式不受支持，本次已跳过。"); }
    GlobalUnlock(memory); return ok;
}
static void capture() {
    KillTimer(host, 1);
    if (paused || stopping) return;
    DWORD sequence = GetClipboardSequenceNumber(); if (sequence == lastSequence) return;
    if (snapshot && expectedSequence && sequence != expectedSequence) return;
    // Skip copies from our own history and other marked content without taking the clipboard lock.
    if (markedPrivate()) { lastSequence = sequence; return; }
    if (!snapshot && !IsClipboardFormatAvailable(CF_HDROP) && (IsClipboardFormatAvailable(RegisterClipboardFormatW(L"PNG")) || IsClipboardFormatAvailable(CF_DIBV5) || IsClipboardFormatAvailable(CF_DIB))) {
        if (alive(imageCapture)) { imageAgain = true; return; }
        if (imageCapture) { CloseHandle(imageCapture); imageCapture = nullptr; }
        wchar_t agentPath[32768]; GetModuleFileNameW(nullptr, agentPath, 32768);
        FILETIME copied; GetSystemTimeAsFileTime(&copied); uint64_t timestamp = (static_cast<uint64_t>(copied.dwHighDateTime) << 32) | copied.dwLowDateTime;
        std::wstring command = L"\"" + std::wstring(agentPath) + L"\" --snapshot --sequence " + std::to_wstring(sequence) + L" --copy-time " + std::to_wstring(timestamp) + L" --data-dir \"" + root + L"\"";
        STARTUPINFOW startup = {}; startup.cb = sizeof(startup); startup.dwFlags = STARTF_USESHOWWINDOW; startup.wShowWindow = SW_HIDE;
        PROCESS_INFORMATION process = {};
        if (CreateProcessW(agentPath, &command[0], nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &startup, &process)) {
            CloseHandle(process.hThread); imageCapture = process.hProcess; lastSequence = sequence; SetTimer(host, 2, 100, nullptr);
        } else notice(L"图片采集程序无法启动。");
        return;
    }
    bool opened = OpenClipboard(host) != 0;
    if (snapshot) for (int i = 0; i < 7 && !opened; ++i) { Sleep(25); opened = OpenClipboard(host) != 0; }
    if (!opened) { captureRejected = true; if (!snapshot && ++attempt < 8) SetTimer(host, 1, 60, nullptr); else if (!snapshot) notice(L"剪贴板被占用，本次记录未能读取。"); return; }
    sequence = GetClipboardSequenceNumber();
    if (sequence == lastSequence || (snapshot && expectedSequence && sequence != expectedSequence)) { CloseClipboard(); return; }
    std::vector<wchar_t> paths;
    std::vector<BYTE> bytes, bmp;
    UINT kind = 0;
    FILETIME time; GetSystemTimeAsFileTime(&time); uint64_t copied = expectedTime ? expectedTime : (static_cast<uint64_t>(time.dwHighDateTime) << 32) | time.dwLowDateTime;
    if (!markedPrivate() && !historyOptOut()) {
        if (IsClipboardFormatAvailable(CF_HDROP)) {
            HDROP drop = static_cast<HDROP>(GetClipboardData(CF_HDROP));
            UINT count = drop ? DragQueryFileW(drop, 0xffffffff, nullptr, 0) : 0;
            if (count > 0 && count <= 1000) {
                for (UINT i = 0; i < count; ++i) {
                    UINT length = DragQueryFileW(drop, i, nullptr, 0);
                    if (length > 32767 || paths.size() + length + 2 > 1000000) { paths.clear(); break; }
                    size_t start = paths.size(); paths.resize(start + length + 1);
                    DragQueryFileW(drop, i, paths.data() + start, length + 1);
                }
                if (!paths.empty()) paths.push_back(0);
            } else notice(L"文件数量超过限制或文件列表无法读取。");
        } else {
            UINT png = RegisterClipboardFormatW(L"PNG");
            if (IsClipboardFormatAvailable(png)) { kind = 4; copyGlobal(png, kind, 25 * 1024 * 1024, bytes); }
            else if (IsClipboardFormatAvailable(CF_DIBV5)) copyDib(CF_DIBV5, bmp);
            else if (IsClipboardFormatAvailable(CF_DIB)) copyDib(CF_DIB, bmp);
            else if (IsClipboardFormatAvailable(CF_UNICODETEXT)) { kind = 1; copyGlobal(CF_UNICODETEXT, kind, 2000002, bytes); }
        }
    }
    lastSequence = sequence; CloseClipboard();
    // Only hold the clipboard while reading; filesystem and encoding work happens after closing it.
    bool saved = false;
    if (!paths.empty()) saved = writeStage(2, paths.data(), static_cast<DWORD>(paths.size() * sizeof(wchar_t)), copied);
    else if (!bytes.empty()) saved = writeStage(kind, bytes.data(), static_cast<DWORD>(bytes.size()), copied);
    else if (!bmp.empty()) {
        // Only the short-lived reader encodes PNG. Keep the raw DIB if encoding fails.
        std::vector<BYTE> encoded;
        if (snapshot && encodePng(bmp, encoded) && encoded.size() <= 25 * 1024 * 1024) saved = writeStage(4, encoded.data(), static_cast<DWORD>(encoded.size()), copied);
        else saved = writeStage(3, bmp.data() + sizeof(BITMAPFILEHEADER), static_cast<DWORD>(bmp.size() - sizeof(BITMAPFILEHEADER)), copied);
    }
    if (saved) {
        if (snapshot) { HWND parent = FindWindowW(L"ClipboardPlusPlus.Monitor", nullptr); if (parent) PostMessageW(parent, STAGES, 0, 0); }
        else processStages();
    }
}
static void menu() {
    HMENU popup = CreatePopupMenu();
    AppendMenuW(popup, MF_STRING, 1, L"打开 Clipboard++");
    AppendMenuW(popup, MF_STRING, 2, paused ? L"恢复记录" : L"暂停记录");
    AppendMenuW(popup, MF_SEPARATOR, 0, nullptr); AppendMenuW(popup, MF_STRING, 3, L"退出");
    POINT point; GetCursorPos(&point); SetForegroundWindow(host);
    UINT command = TrackPopupMenu(popup, TPM_RETURNCMD | TPM_RIGHTBUTTON, point.x, point.y, 0, host, nullptr);
    DestroyMenu(popup); PostMessageW(host, WM_NULL, 0, 0);
    if (command == 1) { previous = GetForegroundWindow(); openUi(); }
    else if (command == 2) {
        paused = !paused; WritePrivateProfileStringW(L"Agent", L"Paused", paused ? L"1" : L"0", ini.c_str()); tooltip();
        if (editor) PostMessageW(editor, RELOAD, 0, 0);
    } else if (command == 3) PostMessageW(host, STOP, 0, 0);
}
static LRESULT CALLBACK procedure(HWND hwnd, UINT message, WPARAM wparam, LPARAM lparam) {
    if (message == showMessage) { previous = reinterpret_cast<HWND>(wparam); openUi(); return 0; }
    if (message == taskbarMessage) { addTray(); return 0; }
    switch (message) {
        case WM_CLIPBOARDUPDATE: if (!paused) { attempt = 0; capture(); } return 0;
        case WM_TIMER:
            if (wparam == 1) capture();
            if (wparam == stageBatchTimer) runStageBatch();
            if (wparam == 2) {
                bool uiFinished = false, batchFinished = false;
                DWORD batchCode = 0;
                if (imageCapture && !alive(imageCapture)) {
                    DWORD code; GetExitCodeProcess(imageCapture, &code);
                    CloseHandle(imageCapture); imageCapture = nullptr; processStages();
                    if (code) notice(L"图片未能记录，请检查图片尺寸、格式和数据目录。");
                    if (imageAgain && !stopping) { imageAgain = false; capture(); }
                }
                if (uiProcess && !alive(uiProcess)) { CloseHandle(uiProcess); uiProcess = nullptr; editor = nullptr; uiFinished = true; }
                if (stageWorker && !alive(stageWorker)) {
                    GetExitCodeProcess(stageWorker, &batchCode);
                    CloseHandle(stageWorker); stageWorker = nullptr; batchFinished = true;
                }
                if (stopping) {
                    if (!uiProcess && !imageCapture && !stageWorker) DestroyWindow(host);
                } else if (openAfterBatch && !stageWorker) {
                    openAfterBatch = false;
                    openUi();
                } else if (batchFinished) processStages(batchCode == 0 ? 200 : 5000);
                else if (uiFinished) processStages();
                if (!imageCapture && !uiProcess && !stageWorker && !stopping) KillTimer(host, 2);
            } return 0;
        case WM_HOTKEY: previous = GetForegroundWindow(); openUi(); return 0;
        case TRAY: {
            UINT event = LOWORD(lparam);
            if (event == WM_LBUTTONDBLCLK || event == NIN_SELECT || event == NIN_KEYSELECT) { previous = GetForegroundWindow(); openUi(); }
            else if (event == WM_CONTEXTMENU || event == WM_RBUTTONUP) menu(); return 0;
        }
        case ATTACH: cancelStageBatch(); editor = reinterpret_cast<HWND>(wparam); if (editor) PostMessageW(editor, STAGES, 0, 0); return 1;
        case DETACH: editor = nullptr; return 1;
        case STAGES: processStages(); return 1;
        case REBIND: return rebind(static_cast<UINT>(wparam), static_cast<UINT>(lparam)) ? 1 : 0;
        case WM_APP + 16: return (listening ? 1 : 0) | (keyRegistered ? 2 : 0) | (paused ? 4 : 0);
        case WM_APP + 17: return alive(uiProcess) ? GetProcessId(uiProcess) : 0;
        case WM_APP + 18: return reinterpret_cast<LRESULT>(editor);
        case WM_APP + 19: return alive(stageWorker) ? GetProcessId(stageWorker) : 0;
        case RELOAD: { UINT oldMods = modifiers, oldKey = key; settings(); if (oldMods != modifiers || oldKey != key) { UINT newMods = modifiers, newKey = key; modifiers = oldMods; key = oldKey; rebind(newMods, newKey); } tooltip(); return 1; }
        case STOP:
            stopping = true; cancelStageBatch(); RemoveClipboardFormatListener(host); UnregisterHotKey(host, 7201);
            if (stageWorker) SetEvent(stageYield);
            if (editor) PostMessageW(editor, STOP, 0, 0);
            if (!uiProcess && !imageCapture && !stageWorker) DestroyWindow(host); else SetTimer(host, 2, 150, nullptr); return 1;
        case WM_QUERYENDSESSION: return TRUE;
        case WM_ENDSESSION: if (wparam) DestroyWindow(host); return 0;
        case WM_DESTROY: RemoveClipboardFormatListener(host); UnregisterHotKey(host, 7201); Shell_NotifyIconW(NIM_DELETE, &trayData); PostQuitMessage(0); return 0;
    }
    return DefWindowProcW(hwnd, message, wparam, lparam);
}
int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR, int) {
    int argc; wchar_t** argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    bool minimized = false;
    wchar_t module[32768]; GetModuleFileNameW(nullptr, module, 32768); std::wstring folder(module); folder.resize(folder.find_last_of(L"\\"));
    root = folder + L"\\data"; exe = folder + L"\\Clipboard++.exe";
    for (int i = 1; i < argc; ++i) {
        if (wcscmp(argv[i], L"--data-dir") == 0 && i + 1 < argc) root = argv[++i];
        else if (wcscmp(argv[i], L"--minimized") == 0) minimized = true;
        else if (wcscmp(argv[i], L"--snapshot") == 0) snapshot = true;
        else if (wcscmp(argv[i], L"--sequence") == 0 && i + 1 < argc) expectedSequence = wcstoul(argv[++i], nullptr, 10);
        else if (wcscmp(argv[i], L"--copy-time") == 0 && i + 1 < argc) expectedTime = wcstoull(argv[++i], nullptr, 10);
    }
    LocalFree(argv); ini = root + L"\\agent.ini"; stage = root + L"\\pending";
    showMessage = RegisterWindowMessageW(L"ClipboardPlusPlus.Show.v1"); taskbarMessage = RegisterWindowMessageW(L"TaskbarCreated");
    if (snapshot) {
        host = CreateWindowExW(0, L"STATIC", L"Clipboard image reader", WS_POPUP, 0, 0, 0, 0, nullptr, nullptr, instance, nullptr);
        if (!host) return 1;
        HRESULT com = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE);
        capture(); DestroyWindow(host);
        if (SUCCEEDED(com)) CoUninitialize();
        return captureRejected ? 1 : 0;
    }
    HANDLE singleton = CreateMutexW(nullptr, FALSE, L"Local\\ClipboardPlusPlus.Native.v2");
    if (GetLastError() == ERROR_ALREADY_EXISTS) {
        HWND existing = FindWindowW(L"ClipboardPlusPlus.Monitor", nullptr);
        if (existing && !minimized) {
            DWORD residentPid = 0;
            GetWindowThreadProcessId(existing, &residentPid);
            if (residentPid) AllowSetForegroundWindow(residentPid);
            PostMessageW(existing, showMessage, reinterpret_cast<WPARAM>(GetForegroundWindow()), 0);
        }
        CloseHandle(singleton); return 0;
    }
    CreateDirectoryW(root.c_str(), nullptr); CreateDirectoryW(stage.c_str(), nullptr);
    settings();
    WNDCLASSEXW cls = {}; cls.cbSize = sizeof(cls); cls.lpfnWndProc = procedure; cls.hInstance = instance; cls.lpszClassName = L"ClipboardPlusPlus.Monitor";
    RegisterClassExW(&cls); host = CreateWindowExW(WS_EX_TOOLWINDOW, cls.lpszClassName, L"Clipboard++ 后台", WS_POPUP, 0, 0, 0, 0, nullptr, nullptr, instance, nullptr);
    if (!host) { CloseHandle(singleton); return 1; }
    stageYieldName = L"Local\\ClipboardPlusPlus.StageYield." + std::to_wstring(GetCurrentProcessId());
    stageYield = CreateEventW(nullptr, TRUE, FALSE, stageYieldName.c_str());
    addTray(); lastSequence = GetClipboardSequenceNumber();
    listening = AddClipboardFormatListener(host) != 0;
    if (!listening) { notice(L"剪贴板监听注册失败，请退出后重试。"); paused = true; }
    keyRegistered = RegisterHotKey(host, 7201, modifiers | MOD_NOREPEAT, key) != 0;
    if (!keyRegistered) notice(L"唤出快捷键被占用，可以通过托盘打开并重新设置。");
    if (!minimized) { previous = GetForegroundWindow(); openUi(); } else processStages();
    MSG message;
    while (GetMessageW(&message, nullptr, 0, 0) > 0) { TranslateMessage(&message); DispatchMessageW(&message); }
    if (stageWorker) { SetEvent(stageYield); CloseHandle(stageWorker); }
    if (stageYield) CloseHandle(stageYield);
    if (imageCapture) CloseHandle(imageCapture); if (uiProcess) CloseHandle(uiProcess); CloseHandle(singleton); return 0;
}
