namespace TrayPilot;
internal sealed partial class MainForm
{
    readonly Queue<Func<Task>> pendingShortcuts = new();
    bool dispatchScheduled;
    bool retryShowAll;

    void CompleteOperation()
    {
        busy = false;
        if (closing || IsDisposed)
            return;
        UpdateDashboard();
        if (dispatchScheduled || (!exitRequested && pendingShortcuts.Count == 0))
            return;
        dispatchScheduled = true;
        // 在 UI 消息循环下一轮开始，避免在上一条命令的 finally 中重入。
        SynchronizationContext.Current!.Post(state =>
        {
            dispatchScheduled = false;
            if (closing || IsDisposed || busy)
                return;
            if (exitRequested)
            {
                pendingShortcuts.Clear();
                _ = ExitAsync();
                return;
            }
            if (pendingShortcuts.TryDequeue(out var next))
                _ = next();
        }, null);
    }

    internal async Task ApplyVisibilityPresetAsync(bool hideMatches)
    {
        if (closing || IsDisposed || exitRequested)
            return;
        if (busy || dispatchScheduled)
        {
            pendingShortcuts.Enqueue(() => ApplyVisibilityPresetAsync(hideMatches));
            return;
        }
        EnsureUiContext();
        busy = true;
        shortcutError = "";
        retryShowAll = false;
        try
        {
            bool previous = controller.Saved.RulesPaused;
            bool previousTray = controller.Saved.ShowTrayIcon;
            controller.Saved.RulesPaused = !hideMatches;
            if (!hideMatches)
                controller.Saved.ShowTrayIcon = true;
            try
            {
                controller.Save();
            }
            catch
            {
                controller.Saved.RulesPaused = previous;
                controller.Saved.ShowTrayIcon = previousTray;
                throw;
            }
            if (!hideMatches)
            {
                if (trayIcon != null)
                    trayIcon.Visible = true;
                SyncTrayIconPreference();
            }

            var errors = new List<string>();
            bool scanned = false;
            try
            {
                var snapshot = await Task.Run(visibilityScanner);
                if (IsDisposed || closing)
                    return;
                entries = snapshot.Where(x => x.Pid != Environment.ProcessId).ToList();
                scanned = true;
            }
            catch (Exception ex)
            {
                errors.Add(L.T("refreshFailedPrefix") + ex.Message);
            }

            try
            {
                if (hideMatches && scanned)
                {
                    controller.ResetManualVisibility();
                    await controller.ApplyAsync(entries);
                }
                else if (!hideMatches)
                {
                    // 发现列表可能没有返回已隐藏的图标。恢复日志必须单独纳入，
                    // 读取状态失败的条目才不会被误报为已恢复。
                    var hidden = scanned ? entries.Where(x => x.State == 1) : Enumerable.Empty<TrayEntry>();
                    await controller.ChangeManyAsync(hidden.Concat(controller.Saved.Recovery), false);
                }
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }

            // “显示所有”包含两个独立操作。某个普通图标失败时也要尝试系统图标。
            if (!hideMatches && !closing && !IsDisposed)
            {
                try
                {
                    await RestoreLiveSystemIconsAsync();
                }
                catch (Exception ex)
                {
                    errors.Add(ex.Message);
                }
            }
            if (errors.Count > 0)
                throw new IOException(string.Join(Environment.NewLine, errors));
        }
        catch (Exception ex)
        {
            retryShowAll = !hideMatches;
            shortcutError = L.T("operationIncomplete") + " · " + ex.Message;
        }
        finally
        {
            UpdateEntryStatesCore(false, showAll: !hideMatches);
            UpdateTimer();
            CompleteOperation();
        }
    }
    void ApplyTheme()
    {
        UiTheme.Set(WebSettingsDirty ? webSettingsDraft!.Theme : controller.Saved.Theme);
        UiTheme.Apply(this);
        if (webInterface != null) webInterface.DefaultBackgroundColor = UiTheme.Canvas;
        if (webStartupCover != null) { webStartupCover.BackColor = UiTheme.Canvas; webStartupCover.Invalidate(); }
        if (webTrayPanel != null) UiTheme.Apply(webTrayPanel);
        if (webTrayView != null) webTrayView.DefaultBackgroundColor = UiTheme.Canvas;
        PublishWebState();
    }
    void OnSystemThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        string mode = WebSettingsDirty ? webSettingsDraft!.Theme : controller.Saved.Theme;
        if (IsDisposed || !IsHandleCreated || mode != "system") return;
        try { BeginInvoke(() => { if (!IsDisposed) ApplyTheme(); }); } catch (InvalidOperationException) { }
    }
}
