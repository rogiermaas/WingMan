#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>
#include <winhttp.h>

#define PREVIEW_VERSION L"1.1.66"
static const WCHAR notice[] = L"WingMan will be released when ready.";
static WCHAR localPath[1024];
static WCHAR readyPath[1024];

static BOOL IsPlainDirectory(const WCHAR *path)
{
    DWORD attributes = GetFileAttributesW(path);
    return attributes != INVALID_FILE_ATTRIBUTES &&
        (attributes & (FILE_ATTRIBUTE_DIRECTORY | FILE_ATTRIBUTE_REPARSE_POINT)) == FILE_ATTRIBUTE_DIRECTORY;
}

static BOOL IsUpdateNonce(const WCHAR *value)
{
    for (unsigned i = 0; i < 32; ++i) {
        WCHAR ch = value[i];
        if (!((ch >= L'0' && ch <= L'9') || (ch >= L'a' && ch <= L'f') || (ch >= L'A' && ch <= L'F')))
            return FALSE;
    }
    return value[32] == L'\0';
}

static BOOL IsUpdaterMarker(const WCHAR *argument)
{
    DWORD rootLength = GetEnvironmentVariableW(L"LOCALAPPDATA", localPath, ARRAYSIZE(localPath));
    if (!rootLength || rootLength > ARRAYSIZE(localPath) - 65 || !IsPlainDirectory(localPath))
        return FALSE;
    lstrcatW(localPath, L"\\WingMan");
    if (!IsPlainDirectory(localPath))
        return FALSE;
    lstrcatW(localPath, L"\\updates");
    if (!IsPlainDirectory(localPath))
        return FALSE;
    lstrcatW(localPath, L"\\");
    unsigned prefix = (unsigned)lstrlenW(localPath);
    DWORD length = GetFullPathNameW(argument, ARRAYSIZE(readyPath), readyPath, NULL);
    if (length != prefix + 32 + 10 || lstrcmpiW(argument, readyPath) != 0 ||
        CompareStringOrdinal(readyPath, (int)prefix, localPath, (int)prefix, TRUE) != CSTR_EQUAL ||
        lstrcmpW(readyPath + prefix + 32, L"\\ready.txt") != 0)
        return FALSE;
    readyPath[prefix + 32] = L'\0';
    BOOL valid = IsUpdateNonce(readyPath + prefix) && IsPlainDirectory(readyPath);
    readyPath[prefix + 32] = L'\\';
    return valid;
}

static BOOL ConfirmStartup(void)
{
    // Only the old updater's newly created readiness marker is written.
    HANDLE file = CreateFileW(readyPath, GENERIC_WRITE, 0, NULL, CREATE_NEW,
        FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT, NULL);
    if (file == INVALID_HANDLE_VALUE)
        return FALSE;
    CloseHandle(file);
    return TRUE;
}

static BOOL IsNewerVersion(const CHAR *text, DWORD length)
{
    unsigned parts[3] = {0, 0, 0};
    DWORD pos = 0;
    for (unsigned part = 0; part < ARRAYSIZE(parts); ++part) {
        unsigned digits = 0;
        while (pos < length && text[pos] >= '0' && text[pos] <= '9') {
            if (++digits > 5)
                return FALSE;
            parts[part] = parts[part] * 10 + (unsigned)(text[pos++] - '0');
        }
        if (!digits || parts[part] > 65535)
            return FALSE;
        if (part != 2 && (pos == length || text[pos++] != '.'))
            return FALSE;
    }
    if (pos < length && text[pos] == '\n')
        ++pos;
    return pos == length && (parts[0] > 1 ||
        (parts[0] == 1 && (parts[1] > 1 || (parts[1] == 1 && parts[2] > 66))));
}

static DWORD WINAPI CheckPreviewUpdate(LPVOID parent)
{
    HINTERNET session = WinHttpOpen(L"WingMan Preview/" PREVIEW_VERSION, WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY,
        WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
    if (!session)
        return 0;
    WinHttpSetTimeouts(session, 2500, 4000, 4000, 4000);
    HINTERNET connection = WinHttpConnect(session, L"wingman.rogiermaas.nl", INTERNET_DEFAULT_HTTPS_PORT, 0);
    HINTERNET request = connection ? WinHttpOpenRequest(connection, L"GET",
        L"/v1/preview/update?version=" PREVIEW_VERSION, NULL, WINHTTP_NO_REFERER,
        WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTP_FLAG_SECURE) : NULL;

    BOOL offered = FALSE;
    DWORD features = WINHTTP_DISABLE_COOKIES | WINHTTP_DISABLE_REDIRECTS | WINHTTP_DISABLE_AUTHENTICATION;
    if (request && WinHttpSetOption(request, WINHTTP_OPTION_DISABLE_FEATURE, &features, sizeof(features)) &&
        WinHttpSendRequest(request, WINHTTP_NO_ADDITIONAL_HEADERS, 0, WINHTTP_NO_REQUEST_DATA, 0, 0, 0) &&
        WinHttpReceiveResponse(request, NULL)) {
        DWORD status = 0, statusLength = sizeof(status);
        if (WinHttpQueryHeaders(request, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
                WINHTTP_HEADER_NAME_BY_INDEX, &status, &statusLength, WINHTTP_NO_HEADER_INDEX) &&
            status == HTTP_STATUS_OK) {
            CHAR reply[32];
            DWORD total = 0, received = 0;
            while (total < sizeof(reply) &&
                WinHttpReadData(request, reply + total, (DWORD)sizeof(reply) - total, &received)) {
                if (!received) {
                    offered = IsNewerVersion(reply, total);
                    break;
                }
                total += received;
            }
        }
    }

    if (request) WinHttpCloseHandle(request);
    if (connection) WinHttpCloseHandle(connection);
    WinHttpCloseHandle(session);

    if (offered && MessageBoxW((HWND)parent, L"A newer WingMan preview is available. Open the download?",
            L"WingMan", MB_YESNO | MB_DEFBUTTON2 | MB_ICONINFORMATION) == IDYES)
        ShellExecuteW((HWND)parent, L"open", L"https://wingman.rogiermaas.nl/v1/preview/download", NULL, NULL, SW_SHOWNORMAL);
    return 0;
}

void WingManEntry(void)
{
    int argc = 0;
    LPWSTR *argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    if (!argv)
        ExitProcess(1);

    // STARTUPINFO positioning allows a launcher to place the notice on its own monitor.
    STARTUPINFOW startup;
    GetStartupInfoW(&startup);
    HWND owner = NULL;
    if (startup.dwFlags & STARTF_USEPOSITION)
        owner = CreateWindowExW(0, L"STATIC", L"", WS_POPUP, (int)startup.dwX, (int)startup.dwY,
            1, 1, NULL, NULL, GetModuleHandleW(NULL), NULL);
    if (argc != 1) {
        BOOL legacyHandoff = argc == 5 && lstrcmpW(argv[1], L"--resume-update") == 0 &&
            IsUpdateNonce(argv[2]) && lstrcmpW(argv[3], L"--update-ready") == 0 && IsUpdaterMarker(argv[4]);
        if (!legacyHandoff || MessageBoxW(owner,
                L"WingMan will be released when ready.\n\nThis update replaces flight-following with a public notice. "
                L"Keep the preview? Choose No to restore your previous version.",
                L"WingMan", MB_YESNO | MB_DEFBUTTON2 | MB_ICONINFORMATION) != IDYES || !ConfirmStartup()) {
            LocalFree(argv);
            ExitProcess(1);
        }
    }
    LocalFree(argv);

    HANDLE check = CreateThread(NULL, 0, CheckPreviewUpdate, owner, 0, NULL);
    if (check) CloseHandle(check);
    MessageBoxW(owner, notice, L"WingMan", MB_OK | MB_ICONINFORMATION);
    ExitProcess(0);
}
