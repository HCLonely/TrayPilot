# Development and technical notes

[Back to the user guide](../README.md)

## Build and diagnostics

### Local build

On Windows, install Git, Visual Studio 2022 C++ x64 build tools and the Windows SDK, together with the .NET 10 SDK or a newer SDK supporting `net10.0-windows`. Double-click `build.bat` in the `scripts` directory to build; the window keeps the result visible until you press a key. The first build requires internet access to restore NuGet packages.

Alternatively, run in PowerShell:

```powershell
.\scripts\build.ps1

# Lite package (requires .NET 10 Desktop Runtime x64)
.\scripts\build.ps1 -Package lite -OutputDirectory output\lite

# Custom configuration and output directory
.\scripts\build.ps1 -Configuration Debug -OutputDirectory output\debug
```

The default builds the Windows x64 full package in Release mode at `app/TrayPilot.exe`, automatically building and embedding the C++ native helper. Relative output paths are resolved against the repository root. Failures return a nonzero exit code. If PowerShell execution policy blocks the script, use `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1`.

The publish output is a single `app/TrayPilot.exe`, including built-in languages and the native helper. The self-contained build includes .NET (native runtime components extract at launch); the lite build requires .NET 10 Desktop Runtime x64. Sources are under `source/`, using C#, WebView2 and Win32 APIs; Windows Forms hosts the window and tray icon. WebView2 Evergreen Runtime is required.

### Detection diagnostics

```powershell
.\app\TrayPilot.exe --system-icons-probe .\probe.txt
.\app\TrayPilot.exe --system-icons-probe-legacy .\probe-legacy.txt
.\app\TrayPilot.exe --symbol-cache-test .\symbol-cache-test.txt
.\app\TrayPilot.exe --explorer-images-test .\image-test.txt
.\app\TrayPilot.exe --explorer-images-probe .\image-probe.json
.\app\TrayPilot.exe --application-images-test .\application-image-test.txt
.\app\TrayPilot.exe --application-images-probe .\application-image-probe.json
.\app\TrayPilot.exe --application-model-test .\application-model-test.txt
.\app\TrayPilot.exe --application-model-probe .\application-model-probe.json
.\app\TrayPilot.exe --application-model-live-test .\application-model-live.json
```

The first two commands test the updated and original methods respectively, reporting the backend and detected controls. Failures are written to the corresponding `.error.txt` file. The third checks the current symbol cache and rejection of corrupt or mismatched PDBs.

`--application-images-test` uses synthetic notifications to check ordinary-software HICON copying, pixel decoding, UID/GUID separation, process identity, updates, invalidation and cleanup. `--application-images-probe` tests the ordinary-software `ITrayNotify` callback and an independent native C++ control. It creates, updates, hides and deletes only its own test icon; user icons remain read-only, with no screen capture or preference writes. Its JSON separates `connected` (registration succeeded) from `available` (matching images actually received). No matching image produces exit code 1.

### Ordinary application image resources

`ScanSession` owns `ApplicationIconSource`. It prepares exact-version taskbar.dll and SystemTray.dll symbols and attaches a read-only image session in the background, preserving the initial fallback render. Failures back off for 60 seconds; Explorer identity changes cause reconnection. Disposal cleans up current and pending sessions. Taskbar.pdb body downloads time out after 45 seconds; larger SystemTray.pdb downloads after 120 seconds. Valid caches are reused. All DbgHelp operations share one native mutex.

`native/ApplicationModelImages.h` traverses primary-taskbar `NotifyIconView` objects on their XAML thread. PDB-matched interface vtables and getters provide `IconViewModel.ContentVM`. Verified constructor/accessor instruction patterns identify its retained notification data model; `UDKObject` then provides `WindowsUdk.UI.Shell.NotificationAreaIcon`. Identity field layouts are also instruction-validated. Unknown layouts fall back without speculative field scanning or unverified interface-slot calls.

The image resource is a `SoftwareBitmap`. A short read-only lock copies BGRA pixels after plane/bounds/alpha validation, immediately closing the reference and lock. Explorer's original bitmap is never modified or closed; format conversion creates a separate copy. This path does not capture the screen or render controls. Bounded image-stream reading is retained for compatible resource types.

Companion IPC protocol 3 uses a 200-byte header and 128 records of 66088 bytes (8459464 total). Each image is limited to 65536 bytes and 128×128 raw pixels. Records carry HWND, UID, GUID, dimensions and diagnostic types. Sequence counters guard coherent reads; failed, invalid or older-than-three-second images select fallback. Matching prefers GUID, otherwise actual HWND/UID, and checks PID, start time and executable. Conflicting identities never choose an arbitrary image.

`TrayEntry.LiveIconSnapshot` is excluded from saved settings/recovery records. `TrayImages` loads live pixels → original IconSnapshot → executable → generic icon. Web cache signatures include the source and bytes, updating the main list, rule editor and quick panel on changes, failures and recovery. Read-only native sessions neither change system-control visibility nor consume preserved system-control original values.

`--application-model-test` covers pixels, transparency, identity, IPC and actual Web image fallback/recovery. `--application-model-probe` exports matched images and record diagnostics. `--application-model-live-test` exercises real scan integration. Live probes never alter icon visibility or preferences. Windows 11 25H2 testing obtained Weixin, QQ, PowerToys PowerDisplay and EarTrumpet images; entries without an instantiated model used fallback. The backend does not open overflow views or temporarily show hidden icons; unavailable overflow/hidden models may always fall back. Other Windows layouts remain unverified.

The early ITrayNotify route remains diagnostic-only: managed and independent native callbacks both returned zero records on the tested installation. Production image reading does not use it. Unregistration uses a pointer to a 32-bit cookie.

### Refresh and startup

Web pages update existing rows and preserve images, selection, focus and scroll. `WebStateCache.cs` shares the live icon index and rendered data between views. Only missing recovery targets need additional lookups. Unchanged state skips full serialization. The system page reads image details and diagnostic text while visible. Foreground automatic discovery runs every 2.5 seconds by default. With automatic refresh off, the application icons page retains a separate snapshot while background checks, the rule editor and the tray panel use current scans. Startup bundles embedded HTML, CSS and scripts in memory, and preloads the reusable quick-control view. Loading failures provide retry.

`RuleMismatchDetector` requires a missing single-icon target and a stable replacement at the same path and process instance for at least four consecutive full scans spanning 30 seconds. Pausing, a scan failure or a gap over 20 seconds resets the observation period. The optional `OtherIdentities` field records sibling icons when saving a rule. Icons seen alongside the original during this session and icons covered by other rules are also excluded. Confirming a rebind triggers a fresh scan and target validation. `--web-rules-live-test` exercises detection, rebinding and undo with controlled UID and GUID icons.

```powershell
.\app\TrayPilot.exe --web-startup-test .\startup.json
.\app\TrayPilot.exe --web-startup-live-test .\startup-live.json
.\app\TrayPilot.exe --web-feedback-preview .\interface.png
.\app\TrayPilot.exe --web-feedback-bridge-test .\feedback.json
.\app\TrayPilot.exe --web-preferences-bridge-test .\preferences.json
.\app\TrayPilot.exe --web-system-bridge-test .\system.json
.\app\TrayPilot.exe --web-rules-live-test .\rules.json
.\app\TrayPilot.exe --self-test .\self-test.txt
.\app\TrayPilot.exe --resilience-test .\resilience.txt
```

Startup timings measure window construction through first presentation in the current diagnostic session. Compare repeated runs on the same machine and environment. The live startup diagnostic uses isolated settings and normal read-only discovery. Visibility and termination bridge tests operate only on test-owned processes; startup registration uses isolated entries. System bridge tests use simulated controls.

## Add a language pack

Built-in language packs are embedded in the EXE; source packs are in `source/languages/`. Optional JSON files in a `languages/` folder beside the EXE add or override languages. They use UTF-8 JSON:

```json
{
  "Name": "English",
  "Strings": {
    "mainWindowTitle": "TrayPilot · Tray Icon Manager",
    "settings": "Settings"
  }
}
```

Keys are short, stable semantic English identifiers in `camelCase` (for example, `mainWindowTitle` and `trayIconDetails`), without display punctuation, line breaks or format placeholders. Copy an existing complete pack and translate only the values in `Strings`, retaining keys and placeholders such as `{0}` and `{1}`. The filename without its extension identifies the language; `Name` is its label in Settings. Reopen Settings to discover added packs. Missing translations fall back to built-in English. Missing or malformed packs do not prevent normal icon management.

External `Strings` cover text supplied by `L.T` and `L.F`, including the native window title, system icon names and states, and some operation messages. Static labels in the web scripts have two translations. Chinese identifiers such as `zh`, `zh-CN` and `zh_CN` select Chinese. Other identifiers select English. For sorting, `web/locale.js` converts underscores to hyphens and falls back to `en-US` if the browser cannot use the resulting locale. The saved pack identifier keeps its original filename.

## Configuration and recovery

Per-program bindings use `ProgramHotkeys`, a normalized executable-path to Windows Forms Keys integer map; missing fields in older settings default to an empty map. `ProgramHotkeys.cs` owns Win32 registration, save rollback and visibility toggles. During scans, program and global visibility shortcuts queue in order. Each toggle rescans its targets before changing visibility. Global settings also reject conflicting program bindings. Handle destruction and disposal release registrations. `programhotkeys.js` reuses the shortcut editor and provides rule context menus. `--web-rules-live-test` covers persistence, occupied-key rollback, native program toggles, rule exceptions, menu positioning, keyboard access and clearing.

Settings, hide rules and recovery records are stored in:

```text
%LOCALAPPDATA%\TrayPilot\settings.json
```

`Controller.ChangeBatchAsync` saves all new recovery records before hiding the first icon in a batch. A failed initial save stops that batch. Each change verifies the owner before writing and waits for taskbar confirmation. The controller clears records only for confirmed visible icons or expired identities. Transient read errors keep the records available for retry. On startup, TrayPilot attempts to restore recorded icons before applying the current rules. `RestoreIconsOnExit` defaults to `false`, including settings files that lack the field: quitting keeps icon states and recovery records. Enable **Restore icons on exit** to restore before a normal exit; restoration failures retain the records and cancel that exit for retry. Shutdown/sign-out queries do not restore or close anything. Confirmed session termination follows the same preference without displaying a blocking dialog.

Normal system-icon session cleanup still restores original values. An explicit no-restore exit uses native `stop=2`, stops polling and retains the current visibility. Weak element references and original property values remain in Explorer for a later session to restore, without an active timer or old session handles. Unexpected crashes retain the existing recovery behavior. Windows rebuilding the taskbar or an owning application updating its icons may change visibility after exit.

After a forced termination, reopen TrayPilot and choose **Restore all**, or restart the affected application so it recreates its icons. Do not delete recovery records while icons remain hidden.

TrayPilot does not modify other applications' settings or write to Windows tray `NotifyIconSettings`. Startup uses a per-user scheduled task. Enabling/disabling removes only TrayPilot's legacy Run and StartupApproved entries.

Settings include a format version; older files without it remain supported, while unsupported future versions are never downgraded. Saving flushes a temporary file to disk before replacement and retains the previous file as `settings.json.bak`. Invalid JSON or malformed rules/recovery records trigger backup loading; the original is preserved as `settings.json.corrupt-<unique ID>`. A warning explains that the previous backup can omit recent changes. If neither file is valid, startup stops without replacing recovery records with empty defaults.

Single-instance activation precedes settings loading. Startup recovery runs serially and asynchronously after the window is shown; failures retain records and allow retry from the window. Refresh reuses scanned states and rechecks icons targeted by automatic hiding, while mutations still verify process identity. The executable-name cache holds at most 256 entries and expires metadata after five minutes, including updates at the same path.

## Compatibility and implementation

This project is a prototype targeting **Windows 11 25H2**. Other Windows versions, future patches and unusual applications require validation on the actual system.

- Application icons prefer Explorer's current image, then the Windows cache, executable and generic fallback. Cached icons and tooltips may be stale. Names mainly come from executable file descriptions, so scripts may display their host application's name.
- Explorer's built-in controls have the **System icons** page; see its compatibility and activation limitations above.
- Missing tray records, unmatched paths, protected processes and special implementations may prevent discovery or control.

## System icon implementation

`SystemIconBindingMonitor` checks active preferences every five seconds. Warnings require at least four consecutive observations spanning 30 seconds. Connection failures are tracked separately from visibility mismatches. Only detected controls are checked for visibility, with an exception for a shared microphone/location indicator when only one is selected. `SystemIconBuilds` stores the last verified Windows build and revision (UBR) for hidden volume, network and clock controls. Only a persistent absence after a build change triggers a missing-control warning. Rebinding reuses the current discovery method and waits for taskbar acknowledgement. `--web-system-bridge-test` simulates taskbar callbacks across an update and rebind.

Language and supplementary language controls (masks 256 and 512) register `VisibilityProperty` callbacks on Explorer's XAML thread. Hidden controls are synchronously collapsed when Windows shows them; force-shown controls are synchronously made visible when Windows hides them. A root `LayoutUpdated` handler runs language-only discovery without reading images to find replacement controls. The existing 250 ms scan remains responsible for status publication, stale-control cleanup, root reconnection and recovery. Live RDP tracing showed Windows removing language items from the model collection, beyond XAML visibility guards.


`native/LanguageSource.h` verifies language/IME model vtables and `get_CurrentData`, plus `IIconData.ContentMetadata.RequestingDisplay`, against the exact SystemTray PDB, image timestamp and size. Up to 16 weak model identities retain their latest genuine visible IconData. Only an active force-show preference substitutes saved data for a known non-displaying update; unknown layouts and failed HRESULTs pass through. Local updates refresh the cache. Owner termination or stop immediately disables retention; final session cleanup restores vtables and releases retained data. Startup primes existing icons through verified `IconViewModel.Configuration.DataModel` getters, without guessed object fields, synthesized icons or input-method configuration changes. Live tracing and user confirmation verified supplementary icon retention during RDP; a separate startup check verified both models were primed on the first scan. Other Windows versions still require verification.

Delegates hold weak Context references and check the current hide/force-show masks, session stop state and owner lifetime. Reclassified controls receive a new callback. Property handlers are removed before restoring values; session shutdown, including no-restore `stop=2`, removes property and layout handlers. No-restore shutdown retains only weak control identities and original values. Read-only image sessions do not install these handlers, and no input-method or Windows language-bar settings are changed.

`GuardLanguageContent` protects the actual content path, while `GuardLanguageAncestors` protects parents up to `NonActivatableStack`, without overriding the taskbar root or auto-hide. Shared parent guards remain active while either relevant force-show bit is enabled and never propagate hide requests to ancestors. The same known `SystemTrayIcon` can retain its identity for an unlisted nonempty glyph. Empty hosts retain their guard without contributing to `Found`; positively reclassified controls do not inherit an old identity.

`RecordLanguageState` retains the last 8 structural changes, each limited to 1800 characters and 24 language-region nodes. It records known-host lifetime/attachment, class, visibility, child counts and text presence, plus the foreground window class. It does not record input text, titles or images. `DebugInfo()` exposes previous removal/empty-content transitions after returning from RDP; diagnostic failures do not affect visibility control.

`ForcedShownSystemIcons` defaults to 0 and accepts only masks 256 and 512, disjoint from `HiddenSystemIcons`. Loading older settings keeps force show off; unsupported or conflicting forced bits are cleared on load. `Controller.SetSystemIconVisibility` saves and rolls back both preferences together. The `systemForceShow` bridge accepts only either individual language bit and a boolean `enabled`; both hide and force-show actions reject conflicts. The details switch and hiding controls disable conflicting operations. Undo records both masks; Restore all/Show all clear only hidden preferences. Background session release, startup and reconnect account for both preferences.

The 32-bit `requested` at offset 8 atomically packs hidden bits in its low 12 bits and the force-show mask in its high 16 bits (`hidden | forcedShown << 16`). Image offsets remain unchanged; protocol 4 appends bounded diagnostics and language-source symbols after the image slots. `SystemIconSession.Requested` and `ForcedShown` decode them separately. Native acknowledgement and visibility verification precede persistence. Failures resend both original masks. The native helper applies `restoreRequested` only while `requestId` differs from `responseId`. Later layout passes and replacement controls honor persistent hide and force-show settings. Disabling force show restores the original local property; shutdown and crash recovery follow the existing policy.

The local isolated XAML regression harness is `tests/native/LanguageVisibility.cpp`; run `powershell -NoProfile -ExecutionPolicy Bypass -File tests/native/build.ps1`. It uses isolated ABI fixtures and its own off-screen controls to cover data retention, live refresh, disabled preferences, unknown layouts, failed HRESULTs and reference release, as well as synchronous hiding/force show, original hidden-state restoration, independent language preferences, cleared requests, reclassification, replacement discovery, restoration, owner termination and handler cleanup. Under the project's ignore policy, `tests/`, including source files, is excluded from normal Git commits. `--web-system-bridge-test` also covers settings/API conflicts, old defaults, persistence, undo, failed-save rollback, reconnect and actual Web switch states, exporting `.force-show.png` for visual review.

Images are independent of visibility control. `native/IconImages.h` renders identified controls inside Explorer on its XAML thread using `RenderTargetBitmap.RenderAsync` / `GetPixelsAsync`, with no screen capture or temporary unhiding. Each control has at most one pending operation and starts at most once per second while appearance reading is enabled. Transparent layout padding is removed; glyph layers and colors are preserved.

Shared-memory protocol version 4 places 12 image slots at offset 2024. Each 49176-byte slot holds a 24-byte header and up to 192×64×4 premultiplied BGRA bytes. Offset 592136 holds the language diagnostic sequence followed by 16384 UTF-16 characters; 14 source-symbol values start at offset 624912 and the source HRESULT at 625024; final alignment brings the mapping size to 625032 bytes. Separate sequence counters guard coherent image and diagnostic reads. Managed code rejects failed HRESULTs, empty/transparent images, invalid dimensions, future timestamps and images older than three seconds. Coroutines retain their original session and do not publish after stop; image failures never set the visibility session's error field.

`ExplorerIconImage.cs` validates and converts pixels. `WebSystemIcons.cs` caches PNGs by pixel hash, automatically uses `SystemIconImages.Create` on failure or expiry and resumes internal images after a successful retry. Native images retain their colors and transparent backgrounds, without a gray backing or border in cards or details; fallback masks retain page-theme tinting. Collapsed or absent controls and controls without visible graphics, such as Show desktop, may always use fallback. Ordinary application icons use the separate resource-reading and fallback path described above.

`--explorer-images-test` checks IPC validation and premultiplied colors. The read-only `--explorer-images-probe` writes per-control availability, dimensions, HRESULTs and extracted PNGs beside its JSON report; it returns nonzero if no valid image is obtained. Neither command captures the screen. `--web-system-bridge-test` also covers image priority, fallback and retry. A live Windows 11 25H2 probe obtained network, clock and supplementary language images. Volume and language controls were already hidden; absent categories remain unverified.

The system-icons dialog offers two **Detection method** choices. Selection reconnects immediately and is saved across launches:

- **Updated compatibility method (recommended)** is the default. It reads the installed `taskbar.dll` symbol identity, downloads the exact Microsoft PDB over HTTPS, validates its GUID and DBI age, and caches it before using the existing control discovery. It requires no additional `symsrv.dll`, addressing the original method's “Element not found” (`0x80070490`) when symbol downloading is unavailable. Ordinary application tray scanning is unchanged.
- **Original method** preserves the existing DbgHelp symbol-server path. It remains selectable and depends on the local symbol-download components and network configuration.

The updated method may need a download on first connection or after a Windows update (45-second download timeout). Valid caches work offline; damaged or mismatched caches are downloaded again. Unpublished symbols, network failures, or incompatible internal layouts produce a connection error without guessing offsets. Switching methods restores the old session's controls and reapplies saved hide choices after a successful connection.

The native helper is embedded in the EXE and extracted on demand into `%LOCALAPPDATA%/TrayPilot/native/<SHA256>/`; no companion DLL is needed. This is single-file distribution, not a pure managed implementation: the XAML diagnostics API loads an in-process COM DLL into Explorer. Building from source still requires the C++ toolchain. This implementation targets the primary taskbar on Windows 11 x64; secondary-taskbar clocks and ARM64 are unverified. The updated method passed individual, combined and crash-restoration checks for volume, network, battery, clock, supplementary language icons and Show desktop on **Windows 11 25H2, build 26200.9457**. Other categories were absent and still need testing on a desktop displaying them.
