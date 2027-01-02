namespace TrayPilot;
internal sealed partial class MainForm : Form
{
    readonly Controller controller;
    readonly StartupRegistration startup;
    readonly Func<List<TrayEntry>> visibilityScanner;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 2500 };
    List<TrayEntry> entries = new();
    bool autoRefreshEnabled = true;
    List<TrayEntry>? manualSnapshot;
    string refreshError = "";
    string shortcutError = "";
    string lastStatus = "";
    readonly ScanSession scanSession;
    readonly RuleMismatchDetector ruleMismatches = new();
    readonly bool initialized;
    bool ListVisible => Visible && WindowState != FormWindowState.Minimized;
    bool RulesActive => !controller.Saved.RulesPaused && (controller.Saved.HiddenPaths.Count != 0 || controller.Saved.HiddenIcons.Count != 0);
    bool busy, closing, activatedBeforeShown;
    internal bool WebDiagnosticsSuspendScanning;
    internal MainForm(Controller controller, bool initialize = true, Func<List<TrayEntry>>? visibilityScanner = null, StartupRegistration? startup = null, bool startInTray = false, bool restoreOnStartup = false)
    {
        this.controller = controller;
        initialized = initialize;
        busy = restoreOnStartup;
        systemIconsRequested = controller.Saved.HiddenSystemIcons & SystemIconCatalog.All;
        systemIconsForcedShown = controller.Saved.ForcedShownSystemIcons & SystemIconCatalog.Language & ~systemIconsRequested;
        this.startup = startup ?? new StartupRegistration();
        this.visibilityScanner = visibilityScanner ?? Scanner.Scan;
        scanSession = new ScanSession(visibilityScanner);
        L.Set(controller.Saved.Language); UiTheme.Set(controller.Saved.Theme);
        Text = L.T("mainWindowTitle"); AutoScaleMode = AutoScaleMode.Dpi; Width = 1380; Height = 920; MinimumSize = new(1020, 740);
        StartPosition = FormStartPosition.CenterScreen; Font = new("Microsoft YaHei UI", 9.5f);
        if (initialize) RestoreWindowPlacement();
        BackColor = UiTheme.Canvas; ForeColor = UiTheme.Ink;
        SetupShell(initialize); ApplyTheme();
        if (initialize)
        {
            PrepareWebStartup();
            _ = EnableWebInterfaceAsync();
        }
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemThemeChanged;
        DpiChanged += (_, e) => { if (webInterface != null) PinWebViewScale(webInterface, e.DeviceDpiNew); };
        timer.Tick += async (_, _) => await RefreshSnapshotAsync(false);
        VisibleChanged += (_, _) => { if (initialize) { UpdateSystemPageActivation(); UpdateTimer(); if (ListVisible) { RenderList(); _ = RefreshAsync(); } } };
        Resize += (_, _) => { if (initialize) { UpdateSystemPageActivation(); UpdateTimer(); if (ListVisible) RenderList(); } };
        Shown += async (_, _) =>
        {
            // Startup launches always stay in the background. The tray icon (when
            // enabled) or launching the EXE again brings the window back, so no
            // hotkey needs to be registered for a trayless session.
            if (startInTray && !activatedBeforeShown) Hide();
            if (restoreOnStartup)
            {
                EnsureUiContext();
                lastStatus = L.T("restoringStartupIcons");
                await Task.Yield();
                try { await controller.RestoreManagedAsync(); }
                catch (OperationCanceledException) when (closing) { }
                catch (Exception ex)
                {
                    if (!closing && !IsDisposed)
                        MessageBox.Show(this, ex.Message + "\n" + L.T("recoveryRecordsRetainedMessage"), L.T("restoreIncomplete"));
                }
                finally { CompleteOperation(); }
                if (!closing && !IsDisposed && controller.LoadWarning is string warning)
                    MessageBox.Show(this, warning, L.T("mainWindowTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (initialize && !closing && !IsDisposed) { await RefreshAsync(); UpdateTimer(); }
        };
        FormClosing += (_, e) =>
        {
            if (initialize) SaveWindowPlacement();
            if (closing) return;
            // WM_QUERYENDSESSION asks for consent, not for an immediate exit.
            // Leave the window and ongoing work intact in case shutdown is canceled.
            if (e.CloseReason == CloseReason.WindowsShutDown) return;
            if (!exitRequested && e.CloseReason == CloseReason.UserClosing && controller.Saved.CloseToTray && trayIcon != null)
            { e.Cancel = true; Hide(); return; }
            if (e.CloseReason == CloseReason.UserClosing && webReady && webPresented && !webExitConfirmed)
            { e.Cancel = true; RequestHtmlExit(); return; }
            if (e.CloseReason == CloseReason.UserClosing && !TryLeaveSettings()) { e.Cancel = true; exitRequested = false; return; }
            if (!controller.Saved.RestoreIconsOnExit)
            {
                closing = true; controller.StopOperations(); timer.Stop(); systemIconWatch.Stop();
                return;
            }
            e.Cancel = true; exitRequested = true;
            if (!busy) _ = ExitAsync();
        };
        FormClosed += (_, _) => timer.Stop();
        if (initialize) SetupSystemIconWatch();
    }
    static bool PlacementMostlyVisible(Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return false;
        Rectangle visible = Rectangle.Intersect(bounds, SystemInformation.VirtualScreen);
        return (long)visible.Width * visible.Height >= (long)bounds.Width * bounds.Height / 2;
    }
    void RestoreWindowPlacement()
    {
        WindowPlacement? saved = controller.Saved.WindowPlacement;
        if (saved == null || saved.Width <= 0 || saved.Height <= 0) return;
        Rectangle bounds = new(saved.X, saved.Y, saved.Width, saved.Height);
        int dpi = DeviceDpi;
        if (saved.Dpi > 0 && dpi > 0 && dpi != saved.Dpi)
        {
            double scale = (double)dpi / saved.Dpi;
            bounds = new Rectangle((int)Math.Round(bounds.X * scale), (int)Math.Round(bounds.Y * scale),
                (int)Math.Round(bounds.Width * scale), (int)Math.Round(bounds.Height * scale));
        }
        if (!PlacementMostlyVisible(bounds)) return;
        Rectangle area = Screen.FromRectangle(bounds).WorkingArea;
        bounds = new Rectangle(
            Math.Clamp(bounds.X, area.Left, Math.Max(area.Left, area.Right - bounds.Width)),
            Math.Clamp(bounds.Y, area.Top, Math.Max(area.Top, area.Bottom - bounds.Height)),
            Math.Min(bounds.Width, area.Width), Math.Min(bounds.Height, area.Height));
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        if (saved.State == (int)FormWindowState.Maximized) WindowState = FormWindowState.Maximized;
    }
    void SaveWindowPlacement()
    {
        if (IsDisposed) return;
        try
        {
            Rectangle bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            FormWindowState state = WindowState == FormWindowState.Minimized ? FormWindowState.Normal : WindowState;
            controller.SaveWindowPlacement(bounds, state, DeviceDpi);
        }
        catch { /* Saving the window position must never block shutdown. */ }
    }
    void UpdateTimer()
    {
        if (WebDiagnosticsSuspendScanning) { timer.Stop(); return; }
        bool rulesVisible = ListVisible && WebRulesVisible;
        timer.Interval = (ListVisible && (autoRefreshEnabled || rulesVisible)) || RulesActive || controller.Saved.Recovery.Count != 0 ? 2500 : 15000;
        timer.Enabled = !closing && !IsDisposed && (autoRefreshEnabled || rulesVisible || RulesActive || controller.Saved.Recovery.Count != 0);
    }
    void EnsureUiContext()
    {
        if (InvokeRequired) throw new InvalidOperationException("UI operations must start on the window thread.");
        // Diagnostics also invoke handlers outside Application.Run. Install the UI
        // context there so asynchronous controller mutations remain serialized.
        if (SynchronizationContext.Current is not WindowsFormsSynchronizationContext)
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
    }
    async Task ExitAsync()
    {
        EnsureUiContext();
        busy = true; timer.Stop();
        try { await controller.RestoreManagedAsync(); closing = true; Close(); }
        catch (Exception ex)
        {
            exitRequested = false; webExitConfirmed = false; OpenMainWindow();
            if (webReady) webInterface?.CoreWebView2.PostWebMessageAsJson(System.Text.Json.JsonSerializer.Serialize(new { type = "operationError", error = ex.Message + "\n" + L.T("recoveryRecordsRetainedMessage") }));
            else MessageBox.Show(this, ex.Message + "\n" + L.T("recoveryRecordsRetainedMessage"), L.T("restoreIncomplete"));
        }
        finally { CompleteOperation(); UpdateTimer(); }
    }
    void EndWindowsSession()
    {
        closing = true;
        timer.Stop(); systemIconWatch.Stop();
        // WM_ENDSESSION(TRUE) is the final notification: do not schedule an async
        // continuation or display a dialog. Failed recovery keeps its journal.
        controller.StopOperations();
        try { if (controller.Saved.RestoreIconsOnExit) controller.RestoreManaged(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }
    Task RefreshAsync() => RefreshSnapshotAsync(true);
    async Task ScanEntriesAsync(bool full)
    {
        try
        {
            var scanned = await Task.Run(() => scanSession.Scan(full));
            if (closing || IsDisposed)
                return;
            entries = scanned.Where(x => x.Pid != Environment.ProcessId).ToList();
            if (scanSession.LastScanWasFull)
                ruleMismatches.Observe(controller.Saved, entries, Environment.TickCount64, controller.Tray);
        }
        catch
        {
            ruleMismatches.ResetEvidence();
            throw;
        }
    }

    // 关闭自动刷新只冻结普通图标页。后台规则、规则编辑器和托盘继续使用实时数据。
    void SetAutoRefresh(bool enabled)
    {
        if (enabled != autoRefreshEnabled)
        {
            manualSnapshot = enabled ? null : WebEntries();
            autoRefreshEnabled = enabled;
        }
        UpdateTimer();
    }

    void UpdateManualSnapshot(IReadOnlyDictionary<string, TrayEntry> changes)
    {
        if (manualSnapshot == null || changes.Count == 0)
            return;
        manualSnapshot = manualSnapshot.Select(entry =>
        {
            if (!changes.TryGetValue(entry.Key, out var changed) || !Controller.SameInstance(entry, changed))
                return entry;
            return entry with { State = changed.State };
        }).Where(e => e.State is 0 or 1).ToList();
    }

    async Task RefreshSnapshotAsync(bool forceFull, bool operationOwned = false)
    {
        if ((!operationOwned && busy) || closing)
            return;
        EnsureUiContext();
        busy = true;
        try
        {
            bool full = forceFull || (ListVisible && (autoRefreshEnabled || WebRulesVisible));
            await ScanEntriesAsync(full);
            if (closing || IsDisposed)
                return;
            var matches = controller.RuleMatcher();
            var affected = controller.Saved.RulesPaused ? new HashSet<string>() : entries
                .Where(x => x.State != 1 && matches(x) && !controller.IsTemporarilyShown(x)).Select(x => x.Key).ToHashSet();
            try
            {
                await controller.ApplyAsync(entries, freshSnapshot: true);
                refreshError = "";
            }
            finally
            {
                if (!closing && !IsDisposed)
                {
                    if (affected.Count > 0)
                    {
                        entries = entries.Select(x => affected.Contains(x.Key) ? x with { State = controller.Tray.State(x) } : x)
                            .Where(x => x.State is 0 or 1).ToList();
                    }
                    if (operationOwned && !autoRefreshEnabled)
                        manualSnapshot = WebEntries();
                }
            }
        }
        catch (OperationCanceledException) when (closing) { }
        catch (Exception ex)
        {
            refreshError = L.T("refreshFailedPrefix") + ex.Message;
            if (operationOwned)
                throw new IOException(refreshError, ex);
        }
        finally
        {
            if (!operationOwned)
            {
                UpdateTimer();
                CompleteOperation();
            }
        }
    }

    void UpdateEntryStates() => UpdateEntryStatesCore(true);
    void UpdateEntryStatesCore(bool render, string? program = null, bool showAll = false)
    {
        if (closing || IsDisposed)
            return;
        var changes = new Dictionary<string, TrayEntry>();
        var updated = new List<TrayEntry>(entries.Count);
        foreach (var entry in entries)
        {
            if (program != null && !Controller.SamePath(entry.Path, program))
            {
                updated.Add(entry);
                continue;
            }
            int state = controller.Tray.State(entry);
            if (state is not (0 or 1))
                continue;
            var current = entry with { State = state };
            updated.Add(current);
            if (manualSnapshot != null && (showAll || program != null || state != entry.State))
                changes[entry.Key] = current;
        }
        entries = updated;
        UpdateManualSnapshot(changes);
        if (render)
            RenderList();
    }
    async Task ChangeEntriesAsync(IEnumerable<TrayEntry> selected, bool hide, bool asynchronous = true)
    {
        await controller.ChangeManyAsync(selected, hide, asynchronous,
            completed: entry => controller.SetManualVisibility(entry, hide));
    }
    void ChangeEntries(IEnumerable<TrayEntry> selected, bool hide)
        => ChangeEntriesAsync(selected, hide, asynchronous: false).GetAwaiter().GetResult();
    void UpdateStatus() => PublishWebState();
    void RenderList() => PublishWebState();
    void UpdateDashboard() => PublishWebState();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            scanSession.Dispose();
            DisposeWebInterface();
            if (closing) systemIconSession?.Stop(controller.Saved.RestoreIconsOnExit); else systemIconSession?.Dispose();
            systemIconSession = null; systemIconWatch.Dispose(); timer.Dispose();
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemThemeChanged;
            DisposeProgramHotkeys();
            showAllHotkey?.Dispose(); hideRulesHotkey?.Dispose(); mainHotkey?.Dispose();
            if (trayIcon != null) { trayIcon.Visible = false; var icon = trayIcon.Icon; trayIcon.Dispose(); icon?.Dispose(); }
        }
        base.Dispose(disposing);
    }
}
