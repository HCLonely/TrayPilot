using System.Text.Json;

namespace TrayPilot;

internal sealed partial class MainForm
{
    sealed record VisibilityTarget(TrayEntry Entry, int Before, bool Hidden, bool WasIndividual);
    sealed record VisibilityFailure(VisibilityTarget Target, string Error);
    readonly List<VisibilityTarget> webVisibilityUndo = new();
    readonly List<VisibilityFailure> webVisibilityFailures = new();
    string? webVisibilitySignature;
    long webVisibilitySerial;
    int webVisibilityTotal, webVisibilityCompleted;
    string webVisibilityPhase = "idle";
    bool webVisibilityRetryUndo;
    readonly Dictionary<string, (TrayEntry Entry, long Expires)> webTerminateTokens = new();
    string? webExitToken;
    bool webExitConfirmed;
    internal Func<TrayEntry, bool, Task>? WebVisibilityChangeForDiagnostics;
    internal Func<TrayEntry, Task>? WebTerminateForDiagnostics;
    internal Action? WebExitForDiagnostics;

    bool VisibilityUndoAvailable => webVisibilityUndo.Count != 0 && webVisibilityPhase != "working";

    // 刷新时复用已经验证的扫描结果。点击撤销时再读一次系统状态，防止操作过期目标。
    void ValidateVisibilityUndo(IReadOnlyDictionary<string, TrayEntry>? snapshot = null)
    {
        if (!VisibilityUndoAvailable)
            return;
        bool Matches(VisibilityTarget target)
        {
            if (WebVisibilityChangeForDiagnostics != null)
                return true;
            int expected = target.Hidden ? 1 : 0;
            if (snapshot != null)
                return snapshot.TryGetValue(target.Entry.Key, out var live) &&
                    Controller.SameInstance(live, target.Entry) && live.State == expected;
            return controller.Tray.Owner(target.Entry) == TrayOwner.Current &&
                controller.Tray.State(target.Entry) == expected;
        }
        if (webVisibilitySignature != WebRuleSignature() || !webVisibilityUndo.All(Matches))
            webVisibilityUndo.Clear();
    }

    object WebVisibilityState() => new
    {
        serial = webVisibilitySerial,
        phase = webVisibilityPhase,
        total = webVisibilityTotal,
        completed = webVisibilityCompleted,
        failed = webVisibilityFailures.Select(f => new { id = f.Target.Entry.Key, name = f.Target.Entry.Name, error = f.Error }),
        canRetry = webVisibilityPhase == "failed" && webVisibilityFailures.Count != 0,
        canUndo = VisibilityUndoAvailable,
        restoredCount = controller.RestoredIcons.Count
    };

    void PublishVisibilityProgress(int processed)
    {
        if (closing || IsDisposed)
            return;
        var message = JsonSerializer.Serialize(new { type = "visibilityProgress", serial = webVisibilitySerial, processed });
        if (webReady)
            webInterface?.CoreWebView2?.PostWebMessageAsJson(message);
        if (webTrayReady)
            webTrayView?.CoreWebView2?.PostWebMessageAsJson(message);
    }

    async Task ApplyVisibilityBatchAsync(List<IconChange> changes)
    {
        if (WebVisibilityChangeForDiagnostics != null)
        {
            foreach (var change in changes)
            {
                change.Before = change.Entry.State;
                try
                {
                    await WebVisibilityChangeForDiagnostics(change.Entry, change.Hidden);
                }
                catch (Exception ex)
                {
                    change.Error = ex.Message;
                }
            }
            return;
        }

        long lastProgress = Environment.TickCount64;
        await controller.ChangeBatchAsync(changes, requireLive: true, progress: processed =>
        {
            long now = Environment.TickCount64;
            if (processed < changes.Count && now - lastProgress >= 100)
            {
                lastProgress = now;
                PublishVisibilityProgress(processed);
            }
        });
    }

    async Task<object> RunWebVisibilityAsync(List<TrayEntry> entriesToChange, bool hidden, bool retry = false, bool undo = false)
    {
        if (WebReadOnlyPreview)
            throw new InvalidOperationException("Read-only preview.");
        if (busy || webSettingsSaving)
            throw new IOException(L.T("ruleOperationBusy"));
        EnsureUiContext();
        List<VisibilityTarget> targets;
        if (undo)
        {
            ValidateVisibilityUndo();
            if (!VisibilityUndoAvailable)
                throw new IOException(L.T("operationIncomplete"));
            targets = webVisibilityUndo.Select(x => x with { Hidden = x.Before == 1 }).ToList();
        }
        else if (retry)
        {
            targets = webVisibilityFailures.Select(f => f.Target).ToList();
            undo = webVisibilityRetryUndo;
        }
        else
        {
            webVisibilityUndo.Clear();
            targets = entriesToChange.DistinctBy(e => e.Key)
                .Select(e => new VisibilityTarget(e, -1, hidden, controller.HasIndividualException(e))).ToList();
        }

        busy = webForegroundOperation = true;
        try
        {
            timer.Stop();
            webVisibilityRetryUndo = undo;
            webVisibilityFailures.Clear();
            webVisibilitySerial++;
            webVisibilityTotal = targets.Count;
            webVisibilityCompleted = 0;
            webVisibilityPhase = "working";
            PublishWebState();
            // 隐藏的图标可能只靠恢复记录出现在页面上。先保留这份列表，避免恢复后
            // 删除日志的同时丢失刚显示的图标，导致随后的撤销找不到目标。
            WebEntries();
            var next = new Dictionary<string, TrayEntry>(liveById);
            var changes = targets.Select(t => new IconChange(t.Entry, t.Hidden)).ToList();
            await ApplyVisibilityBatchAsync(changes);
            var states = new Dictionary<string, TrayEntry>();
            var history = webVisibilityUndo.ToDictionary(t => t.Entry.Key);
            for (int i = 0; i < changes.Count; i++)
            {
                var change = changes[i];
                var entry = change.Entry;
                var target = targets[i];
                if (target.Before < 0)
                    target = target with { Before = change.Before };
                if (change.Error != null)
                {
                    webVisibilityFailures.Add(new(target, change.Error));
                    if (change.Observed is 0 or 1)
                        states[entry.Key] = entry with { State = change.Observed.Value };
                    continue;
                }

                webVisibilityCompleted++;
                states[entry.Key] = entry with { State = change.Hidden ? 1 : 0 };
                if (undo)
                {
                    // 只撤销成功项自己的例外。失败项可单独重试，期间其他操作的例外不受影响。
                    controller.RestoreIndividualException(entry, target.WasIndividual);
                    history.Remove(entry.Key);
                }
                else
                {
                    controller.SetManualVisibility(entry, change.Hidden);
                    history.TryAdd(entry.Key, target);
                }
            }
            webVisibilityUndo.Clear();
            webVisibilityUndo.AddRange(history.Values);
            foreach (var (key, changed) in states)
            {
                if (!next.TryGetValue(key, out var current))
                    next[key] = changed;
                else if (Controller.SameInstance(current, changed))
                    next[key] = current with { State = changed.State };
            }
            entries = next.Values.ToList();
            UpdateManualSnapshot(states);
            webVisibilityPhase = webVisibilityFailures.Count != 0 ? "failed" : undo ? "undone" : "done";
            webVisibilitySignature = WebRuleSignature();
            return WebVisibilityState();
        }
        finally
        {
            webForegroundOperation = false;
            UpdateTimer();
            CompleteOperation();
        }
    }

    async Task<object?> ExecuteWebFeedbackCommand(string action, JsonElement root)
    {
        if (action == "trayClose") { HideWebTray(); return null; }
        if (action == "trayOpen") { HideWebTray(); OpenMainWindow(); return null; }
        if (action == "exitPrepare") return PrepareWebExit();
        if (action == "terminatePrepare")
        {
            var entry = ResolveWebEntry(root.GetProperty("id").GetString());
            if (entry.Pid == Environment.ProcessId || Scanner.IsShellEntry(entry)) throw new InvalidOperationException(L.T("systemTrayEndTaskUnsupportedMessage"));
            webTerminateTokens.Clear(); string token = Guid.NewGuid().ToString("N");
            webTerminateTokens[token] = (entry, Environment.TickCount64 + 120000);
            var image = WebImage(entry);
            return new { token, id = entry.Key, name = entry.Name, proc = Path.GetFileName(entry.Path), pid = entry.Pid, image = image.Image, darkPlate = image.DarkPlate, lightPlate = image.LightPlate };
        }
        if (WebReadOnlyPreview) throw new InvalidOperationException("Read-only preview.");
        if (webSettingsSaving) throw new IOException(L.T("ruleOperationBusy"));
        if (action == "rehide")
        {
            // 两个界面共用实时目标，搜索、分页或关闭自动刷新都不改变操作范围。
            WebEntries();
            var restored = controller.RestoredIcons
                .Select(entry => liveById.GetValueOrDefault(entry.Key, entry))
                .Where(controller.IsRestored).ToList();
            if (restored.Count == 0)
                throw new IOException(L.T("iconUnavailableMessage"));
            return await RunWebVisibilityAsync(restored, true);
        }
        if (action == "visibilityUndo") return await RunWebVisibilityAsync(new(), false, undo: true);
        if (action == "visibilityRetry")
        {
            if (webVisibilityFailures.Count == 0) throw new InvalidOperationException(L.T("operationIncomplete"));
            return await RunWebVisibilityAsync(new(), false, retry: true);
        }
        if (action == "welcomeDismiss")
        {
            bool before = controller.Saved.WelcomeDismissed; controller.Saved.WelcomeDismissed = true;
            try { controller.Save(); } catch { controller.Saved.WelcomeDismissed = before; throw; }
        }
        else if (action == "trayStartup")
        {
            if (WebSettingsDirty) throw new IOException(L.UseEnglish ? "Save or discard your settings draft first." : "请先保存或放弃设置页的更改。");
            bool value = root.GetProperty("value").GetBoolean();
            EnsureUiContext(); busy = webForegroundOperation = true; PublishWebState(force: true);
            try
            {
                await Task.Run(() => startup.SetEnabled(value));
                TrayStartupSaved(value);
            }
            finally { webForegroundOperation = false; CompleteOperation(); }
        }
        else if (action == "traySelf")
        {
            if (WebSettingsDirty) throw new IOException(L.UseEnglish ? "Save or discard your settings draft first." : "请先保存或放弃设置页的更改。");
            bool before = controller.Saved.ShowTrayIcon; controller.Saved.ShowTrayIcon = root.GetProperty("value").GetBoolean();
            try { controller.Save(); } catch { controller.Saved.ShowTrayIcon = before; throw; }
            SyncTrayIconPreference();
            if (trayIcon != null)
                trayIcon.Visible = controller.Saved.ShowTrayIcon;
        }
        else if (action == "terminate")
        {
            string token = root.GetProperty("token").GetString() ?? "";
            if (!webTerminateTokens.Remove(token, out var target) || target.Expires < Environment.TickCount64 || root.GetProperty("id").GetString() != target.Entry.Key)
                throw new InvalidDataException(L.T("processUnavailableMessage"));
            EnsureUiContext(); busy = webForegroundOperation = true; PublishWebState(force: true);
            try
            {
                if (WebTerminateForDiagnostics != null) await WebTerminateForDiagnostics(target.Entry); else await ProgramActions.EndAsync(target.Entry);
                controller.Saved.Recovery.RemoveAll(e => e.Pid == target.Entry.Pid && e.Started == target.Entry.Started);
                bool StillRunning(TrayEntry entry) => entry.Pid != target.Entry.Pid || entry.Started != target.Entry.Started;
                entries = entries.Where(StillRunning).ToList();
                manualSnapshot = manualSnapshot?.Where(StillRunning).ToList();
                webVisibilityUndo.Clear();
                try { controller.Save(); }
                catch (Exception ex) { return new { ended = true, persistenceError = ex.Message }; }
            }
            finally { webForegroundOperation = false; CompleteOperation(); }
        }
        else if (action == "exitConfirm")
        {
            string token = root.GetProperty("token").GetString() ?? "";
            if (webExitToken == null || token != webExitToken || WebSettingsDirty) throw new InvalidDataException(L.T("operationIncomplete"));
            webExitToken = null;
            if (WebExitForDiagnostics != null) WebExitForDiagnostics();
            else { webExitConfirmed = true; HideWebTray(); exitRequested = true; BeginInvoke(Close); }
        }
        else throw new InvalidDataException("Unknown feedback action.");
        return null;
    }

    object PrepareWebExit()
    {
        if (WebSettingsDirty) throw new IOException(L.UseEnglish ? "Save or discard your settings draft first." : "请先保存或放弃设置页的更改。");
        webExitToken = Guid.NewGuid().ToString("N");
        return new { token = webExitToken, restore = controller.Saved.RestoreIconsOnExit, ordinary = controller.Saved.Recovery.Count, system = controller.Saved.HiddenSystemIcons != 0 };
    }
    void RequestHtmlExit()
    {
        HideWebTray(); OpenMainWindow();
        webInterface?.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "exitPrompt" }));
    }
    internal void CloseWebDiagnosticsWindow()
    { webExitConfirmed = exitRequested = true; controller.Saved.RestoreIconsOnExit = false; if (!webSettingsSaving) CancelWebSettingsChanges(); Close(); }
}
