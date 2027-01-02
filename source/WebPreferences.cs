using System.Text.Json;

namespace TrayPilot;

internal sealed partial class MainForm
{
    SettingsPreferences? webSettingsBaseline, webSettingsDraft;
    internal sealed record WebAppearance(int UiScale, string FontFamily, int FontSize);
    WebAppearance webAppearance = new(100, "system", 14);
    sealed record WebLanguage(string code, string name);
    WebLanguage[] webLanguages = [];
    long webSettingsVersion;
    bool webSettingsSaving, webStartupLoading;
    string webSettingsError = "", webStartupError = "";
    int webStartupGeneration, webUpdateGeneration;
    string webUpdateState = "idle";
    UpdateChecker.Release? webUpdateRelease;
    CancellationTokenSource? webUpdateCancellation;
    internal Func<Task<bool>>? WebStartupReadForDiagnostics;
    internal Func<CancellationToken, Task<UpdateChecker.Release?>>? WebUpdateCheckForDiagnostics;
    internal Action<string>? WebOpenLinkForDiagnostics;
    internal Func<Task>? WebSettingsBeforeSaveForDiagnostics;
    bool WebSettingsVisible => webReady && webPresented && webPageActive && webPage == "settings";
    bool WebSettingsDirty => webSettingsDraft != null && webSettingsDraft != webSettingsBaseline;

    void PreviewSettingsTheme(string mode) => ApplyTheme();
    static string AppearanceScript(WebAppearance value) =>
        "document.documentElement.style.setProperty('--tp-font-scale','" + (value.FontSize / 14.0).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + "');" +
        "document.documentElement.style.setProperty('--tp-font-family'," + System.Text.Json.JsonSerializer.Serialize(SavedState.FontFamilyCss(value.FontFamily)) + ");";
    void ApplyAppearanceToCore(WebAppearance value)
    {
        if (webInterface?.CoreWebView2 != null && !webInterface.IsDisposed)
        {
            try { webInterface.ZoomFactor = value.UiScale / 100.0; } catch { }
            webInterface.CoreWebView2.ExecuteScriptAsync(AppearanceScript(value)).ContinueWith(_ => { }, TaskScheduler.Default);
        }
        ApplyTrayAppearance(value);
    }
    // The tray popup uses the same variable-driven typography, so it follows the main
    // appearance. Its ZoomFactor and physical size are applied in ShowWebTrayAsync.
    void ApplyTrayAppearance(WebAppearance value)
    {
        if (webTrayView?.CoreWebView2 == null || webTrayView.IsDisposed) return;
        try { webTrayView.ZoomFactor = value.UiScale / 100.0; } catch { }
        webTrayView.CoreWebView2.ExecuteScriptAsync(AppearanceScript(value)).ContinueWith(_ => { }, TaskScheduler.Default);
    }
    void ApplyWebAppearance(WebAppearance value, bool publish = true)
    {
        webAppearance = value;
        ApplyAppearanceToCore(value);
        if (publish) PublishWebState(force: true);
    }
    void SettingsApplied(SettingsPreferences before, SettingsPreferences after)
    {
        if (after.Language != L.Current) { L.Set(after.Language); ApplyLanguage(); }
        if (after.Theme != before.Theme) ApplyTheme();
        ApplyWebAppearance(new(after.UiScale, after.FontFamily, after.FontSize), publish: false);
        UpdateStatus();
    }
    async Task SaveSettingsPreferencesAsync(SettingsPreferences draft, bool changeStartup)
    {
        if (busy || closing) throw new IOException(L.T("ruleOperationBusy"));
        EnsureUiContext(); busy = true;
        try
        {
            await Task.Yield();
            SettingsTransaction.Save(controller, draft, changeStartup, startup, () =>
            {
                RegisterShortcuts();
                if (HotkeyRegistrationError is string error)
                    throw new IOException(error);
                return true;
            });
            if (trayIcon != null) trayIcon.Visible = controller.Saved.ShowTrayIcon;
            if (draft.Startup.HasValue) CacheStartup(draft.Startup.Value);
        }
        finally { CompleteOperation(); }
    }

    static object WebPreferenceValue(SettingsPreferences value) => new
    {
        language = value.Language, theme = value.Theme, closeToTray = value.CloseToTray, showTrayIcon = value.ShowTrayIcon,
        restoreOnExit = value.RestoreOnExit, startup = value.Startup,
        uiScale = value.UiScale, fontFamily = value.FontFamily, fontSize = value.FontSize,
        hotkeys = value.Hotkeys.Select(h => new { enabled = h.Enabled, keys = (int)h.Keys, text = new KeysConverter().ConvertToString(h.Keys) ?? h.Keys.ToString() }).ToArray()
    };

    sealed record PreferenceState(SettingsPreferences Baseline, SettingsPreferences Draft, long Version,
        bool Saving, bool Loading, string Error, string StartupError, WebLanguage[] Languages);
    PreferenceState? cachedPreferences;
    object? cachedSettingsData;

    object? WebSettingsState()
    {
        if (webSettingsDraft == null || webSettingsBaseline == null)
            return null;
        var current = new PreferenceState(webSettingsBaseline, webSettingsDraft, webSettingsVersion,
            webSettingsSaving, webStartupLoading, webSettingsError, webStartupError, webLanguages);
        if (current == cachedPreferences)
            return cachedSettingsData;
        cachedPreferences = current;
        return cachedSettingsData = new
        {
            baseline = WebPreferenceValue(webSettingsBaseline), draft = WebPreferenceValue(webSettingsDraft),
            version = webSettingsVersion, dirty = WebSettingsDirty, saving = webSettingsSaving,
            error = webSettingsError, startupLoading = webStartupLoading, startupError = webStartupError,
            invalid = webSettingsDraft.InvalidHotkeys, languages = webLanguages,
            fonts = SavedState.InstalledFonts()
        };
    }

    object WebAboutState() => new
    {
        version = UpdateChecker.CurrentVersionText, updateState = webUpdateState,
        release = webUpdateRelease?.Tag ?? "", download = webUpdateState == "new",
        diagnostic = "TrayPilot " + UpdateChecker.CurrentVersionText + "\nHCLonely\n" + UpdateChecker.ProjectUrl
            + "\n\n" + L.T("operatingSystem") + ": " + Environment.OSVersion.VersionString
            + "\n" + L.T("applicationPath") + ": " + (Environment.ProcessPath ?? AppContext.BaseDirectory)
            + "\n" + L.T("settingsFolder") + ": " + controller.SettingsFolder
    };

    void StartWebSettingsPage()
    {
        if (webSettingsSaving) return;
        webLanguages = L.Packs().Select(p => new WebLanguage(p.Key, p.Value.Name)).ToArray();
        if (!WebSettingsDirty)
        {
            string language = webLanguages.Any(p => p.code == L.Current) ? L.Current : L.FallbackLanguage;
            webSettingsBaseline = webSettingsDraft = SettingsPreferences.Read(controller.Saved, cachedStartup) with { Language = language };
            webSettingsVersion++; webSettingsError = "";
        }
        if (!webStartupLoading) _ = ReadWebStartupAsync();
    }

    // 托盘面板和全局快捷键可以绕过设置页修改已保存的值。
    // 只同步原先没有改过的字段，保留草稿中的其他编辑和版本号。
    void SyncTrayIconPreference()
    {
        if (webSettingsBaseline == null || webSettingsDraft == null)
            return;
        bool visible = controller.Saved.ShowTrayIcon;
        if (webSettingsDraft.ShowTrayIcon == webSettingsBaseline.ShowTrayIcon)
            webSettingsDraft = webSettingsDraft with { ShowTrayIcon = visible };
        webSettingsBaseline = webSettingsBaseline with { ShowTrayIcon = visible };
    }

    void SyncStartupPreference(bool? enabled)
    {
        if (webSettingsBaseline == null || webSettingsDraft == null)
            return;
        if (enabled == null || webSettingsDraft.Startup == webSettingsBaseline.Startup)
            webSettingsDraft = webSettingsDraft with { Startup = enabled };
        webSettingsBaseline = webSettingsBaseline with { Startup = enabled };
    }

    void TrayStartupSaved(bool enabled)
    {
        // 使保存前发出的查询失效，晚到的旧值不能覆盖这次修改。
        webStartupGeneration++;
        webStartupLoading = false;
        webStartupError = "";
        SyncStartupPreference(enabled);
        CacheStartup(enabled);
    }

    async Task ReadWebStartupAsync()
    {
        int generation = ++webStartupGeneration;
        webStartupLoading = true; webStartupError = ""; PublishWebState();
        try
        {
            bool enabled = WebStartupReadForDiagnostics != null ? await WebStartupReadForDiagnostics() : await Task.Run(() => startup.Enabled);
            if (closing || IsDisposed || generation != webStartupGeneration) return;
            SyncStartupPreference(enabled);
            CacheStartup(enabled);
        }
        catch (Exception ex)
        {
            if (closing || IsDisposed || generation != webStartupGeneration) return;
            webStartupError = ex.Message;
            SyncStartupPreference(null);
            CacheStartup(null, ex.Message);
        }
        finally
        {
            if (!closing && !IsDisposed && generation == webStartupGeneration) { webStartupLoading = false; PublishWebState(force: true); }
        }
    }

    SettingsPreferences ParseWebPreferences(JsonElement message)
    {
        var value = message.GetProperty("value");
        string language = value.GetProperty("language").GetString() ?? "";
        string theme = value.GetProperty("theme").GetString() ?? "";
        if (!webLanguages.Any(p => p.code == language) || theme is not ("light" or "dark" or "system")) throw new InvalidDataException("Unknown preference value.");
        var hotkeys = value.GetProperty("hotkeys");
        if (hotkeys.ValueKind != JsonValueKind.Array || hotkeys.GetArrayLength() != 3) throw new InvalidDataException("Invalid shortcut count.");
        var keys = hotkeys.EnumerateArray().Select(h =>
        {
            int key = h.GetProperty("keys").GetInt32();
            if ((key & ~((int)Keys.KeyCode | (int)Keys.Control | (int)Keys.Alt | (int)Keys.Shift)) != 0 || (key & (int)Keys.KeyCode) > 254)
                throw new InvalidDataException("Invalid shortcut code.");
            return (Enabled: h.GetProperty("enabled").GetBoolean(), Key: (Keys)key);
        }).ToArray();
        var startupValue = value.GetProperty("startup");
        bool? enabled = startupValue.ValueKind == JsonValueKind.Null ? null : startupValue.GetBoolean();
        bool showTrayIcon = value.GetProperty("showTrayIcon").GetBoolean();
        // 页面可能在收到托盘更新之前已经提交编辑。按提交时的基线合并未编辑项。
        if (webSettingsBaseline != null && message.TryGetProperty("baseline", out var baseline))
        {
            if (baseline.GetProperty("showTrayIcon").GetBoolean() == showTrayIcon)
                showTrayIcon = webSettingsBaseline.ShowTrayIcon;
            var originalStartup = baseline.GetProperty("startup");
            bool? previous = originalStartup.ValueKind == JsonValueKind.Null ? null : originalStartup.GetBoolean();
            if (previous == enabled)
                enabled = webSettingsBaseline.Startup;
        }
        if (webSettingsBaseline?.Startup == null && enabled.HasValue) throw new IOException(L.T("settingsStartupUnavailable"));
        if (webSettingsBaseline?.Startup != null && !enabled.HasValue) enabled = webSettingsBaseline.Startup;
        int uiScale = value.GetProperty("uiScale").GetInt32();
        int fontSize = value.GetProperty("fontSize").GetInt32();
        string fontFamily = SavedState.NormalizeFontFamily(value.GetProperty("fontFamily").GetString());
        if (uiScale is < SavedState.MinUiScale or > SavedState.MaxUiScale || fontSize is < SavedState.MinFontSize or > SavedState.MaxFontSize)
            throw new InvalidDataException("Invalid appearance preference value.");
        return new(language, theme, value.GetProperty("closeToTray").GetBoolean(), showTrayIcon,
            value.GetProperty("restoreOnExit").GetBoolean(), enabled, keys[0].Enabled, keys[0].Key, keys[1].Enabled, keys[1].Key, keys[2].Enabled, keys[2].Key,
            uiScale, fontFamily, fontSize);
    }

    void CancelWebSettingsChanges()
    {
        if (webSettingsSaving || webSettingsBaseline == null) return;
        webSettingsDraft = webSettingsBaseline; webSettingsVersion++; webSettingsError = "";
        PreviewSettingsTheme(webSettingsBaseline.Theme);
        ApplyWebAppearance(new(webSettingsBaseline.UiScale, webSettingsBaseline.FontFamily, webSettingsBaseline.FontSize));
    }

    bool RequestWebSettingsLeave(string destination)
    {
        if (initialized && (!Visible || WindowState == FormWindowState.Minimized)) OpenMainWindow();
        webInterface?.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "settingsLeave", page = destination }));
        return false;
    }

    async Task<object?> ExecuteWebPreferenceCommand(string action, JsonElement root)
    {
        if (action.StartsWith("settings", StringComparison.Ordinal))
        {
            if (!WebSettingsVisible || webSettingsSaving || webSettingsDraft == null || webSettingsBaseline == null) throw new IOException(L.T("ruleOperationBusy"));
            if (action == "settingsStartupRetry") { if (!webStartupLoading) await ReadWebStartupAsync(); return null; }
            if (action == "settingsCancel") { CancelWebSettingsChanges(); return null; }
            if (action is not ("settingsDraft" or "settingsSave")) throw new InvalidDataException("Unknown settings action.");
            var submitted = ParseWebPreferences(root);
            long version = root.GetProperty("version").GetInt64();
            if (version < 0 || version > 1_000_000_000) throw new InvalidDataException("Invalid draft version.");
            if (version < webSettingsVersion) { if (action == "settingsSave") throw new IOException(L.T("settingsUnsaved")); return null; }
            string previousTheme = webSettingsDraft.Theme;
            webSettingsVersion = version; webSettingsDraft = submitted; webSettingsError = "";
            if (action == "settingsDraft")
            {
                if (previousTheme != submitted.Theme) PreviewSettingsTheme(submitted.Theme);
                ApplyWebAppearance(new(submitted.UiScale, submitted.FontFamily, submitted.FontSize));
                return null;
            }
            if (WebReadOnlyPreview) throw new InvalidOperationException("Read-only preview.");
            if (webStartupLoading) throw new IOException(L.T("settingsStartupLoading"));
            if (submitted.InvalidHotkeys.Length > 0) throw new IOException(L.T("settingsHotkeyConflict"));
            var before = webSettingsBaseline;
            webSettingsSaving = true; webForegroundOperation = true; PublishWebState();
            try
            {
                if (WebSettingsBeforeSaveForDiagnostics != null) await WebSettingsBeforeSaveForDiagnostics();
                await SaveSettingsPreferencesAsync(submitted, submitted.Startup != before.Startup);
                webSettingsBaseline = webSettingsDraft = submitted; webSettingsError = "";
                SettingsApplied(before, submitted);
            }
            catch (Exception ex) { webSettingsError = ex.Message; throw; }
            finally { webSettingsSaving = false; webForegroundOperation = false; PublishWebState(force: true); }
            return null;
        }
        if (action == "aboutCheck")
        {
            if (WebReadOnlyPreview || webPage != "about" || !webPageActive || webUpdateState == "checking") throw new IOException(L.T("ruleOperationBusy"));
            await CheckWebUpdateAsync(); return null;
        }
        if (action == "aboutLink")
        {
            if (WebReadOnlyPreview || webPage != "about" || !webPageActive) throw new InvalidOperationException("Read-only or inactive page.");
            string url = root.GetProperty("kind").GetString() switch
            {
                "project" => UpdateChecker.ProjectUrl, "usage" => UpdateChecker.ProjectUrl + "#readme",
                "issues" => UpdateChecker.ProjectUrl + "/issues", "releases" => UpdateChecker.ProjectUrl + "/releases",
                "credits" => "https://github.com/ramensoftware/windhawk-mods/blob/main/mods/taskbar-tray-system-icon-tweaks.wh.cpp",
                "download" when webUpdateState == "new" && webUpdateRelease != null => webUpdateRelease.Url,
                _ => throw new InvalidDataException("Unknown link.")
            };
            if (WebOpenLinkForDiagnostics != null) WebOpenLinkForDiagnostics(url);
            else System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            return null;
        }
        if (action == "aboutCopy")
        {
            if (WebReadOnlyPreview || webPage != "about" || !webPageActive) throw new InvalidOperationException("Read-only or inactive page.");
            using var value = JsonDocument.Parse(JsonSerializer.Serialize(WebAboutState()));
            Clipboard.SetText(value.RootElement.GetProperty("diagnostic").GetString()!); return null;
        }
        throw new InvalidDataException("Unknown preferences action.");
    }

    async Task CheckWebUpdateAsync()
    {
        CancelWebUpdate(); int generation = webUpdateGeneration;
        var cancellation = webUpdateCancellation = new CancellationTokenSource();
        webUpdateState = "checking"; webUpdateRelease = null; PublishWebState();
        try
        {
            var release = WebUpdateCheckForDiagnostics != null ? await WebUpdateCheckForDiagnostics(cancellation.Token) : await UpdateChecker.CheckAsync(cancellation.Token);
            if (generation != webUpdateGeneration || closing || IsDisposed || cancellation.IsCancellationRequested) return;
            webUpdateRelease = release; webUpdateState = release == null ? "noRelease" : release.IsNewer ? "new" : "current";
        }
        catch (Exception ex)
        {
            if (generation != webUpdateGeneration || closing || IsDisposed || cancellation.IsCancellationRequested) return;
            webUpdateState = ex is OperationCanceledException ? "timeout" : "failed";
        }
        finally
        {
            if (generation == webUpdateGeneration) { cancellation.Dispose(); webUpdateCancellation = null; PublishWebState(); }
        }
    }

    void CancelWebUpdate()
    {
        webUpdateGeneration++;
        if (webUpdateCancellation == null) return;
        webUpdateCancellation.Cancel(); webUpdateCancellation.Dispose(); webUpdateCancellation = null;
        webUpdateState = "idle"; webUpdateRelease = null;
    }
}
