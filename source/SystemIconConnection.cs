namespace TrayPilot;

internal sealed partial class MainForm
{
    SystemIconSession? systemIconSession;
    internal SystemIconSession? systemIconSessionForDiagnostics => systemIconSession is { Ticks: > 0 } ? systemIconSession : null;
    bool systemIconsConnecting;
    bool systemIconsChanging;
    bool systemIconDialogOpen, systemIconsReleasing;
    int systemIconsRequested;
    int systemIconsForcedShown;
    readonly SystemIconBindingMonitor systemBindings = new();
    string? systemIconBuild;
    readonly System.Windows.Forms.Timer systemIconWatch = new() { Interval = 5000 };
    void SetupSystemIconWatch()
    {
        systemIconWatch.Tick += async (_, _) => await ApplySavedSystemIcons();
        Shown += async (_, _) => await ApplySavedSystemIcons();
        systemIconWatch.Start();
    }
    async Task ApplySavedSystemIcons()
    {
        if (closing || IsDisposed) return;
        if ((systemIconsRequested | systemIconsForcedShown) == 0)
        {
            systemBindings.Reset();
            await ReleaseUnusedSystemIcons();
            return;
        }
        if (systemIconsConnecting || systemIconsChanging) return;
        if (systemIconSession is { IsDisposed: false, Ticks: > 0, Error: 0 } current &&
            current.Pid == SystemIconSession.ExplorerPid() && current.Requested == systemIconsRequested &&
            current.ForcedShown == systemIconsForcedShown &&
            current.Legacy == controller.Saved.UseLegacySystemIconDiscovery)
        {
            var previous = (systemBindings.Warnings, systemBindings.ConnectionWarning);
            if (current.RequestConfirmed && (systemIconsForcedShown == 0 || current.SourceStatus >= 0))
                systemBindings.Observe(ReadSystemIconsSnapshot(false), current.Ticks, Environment.TickCount64, controller, systemIconBuild);
            else
                systemBindings.ConnectionFailed(Environment.TickCount64);
            if (previous != (systemBindings.Warnings, systemBindings.ConnectionWarning))
                PublishWebState();
            return;
        }
        try
        {
            await ConnectSystemIcons();
            webSystemError = "";
            PublishWebState();
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !closing)
            {
                lastStatus = ex.Message;
                systemBindings.ConnectionFailed(Environment.TickCount64);
                webSystemError = ex.Message;
                PublishWebState();
            }
        }
    }
    async Task RestoreLiveSystemIconsAsync()
    {
        if (systemIconsRequested == 0 && controller.Saved.HiddenSystemIcons == 0)
            return;
        // 已连接时复用系统图标页的确认与回滚流程。尚未建立会话时，
        // 清除已保存的隐藏选择，保留两项语言控件原有的强制显示偏好。
        if (WebSystemChangeForDiagnostics != null)
        {
            await WebSystemChangeForDiagnostics(0, systemIconsRequested, systemIconsForcedShown);
        }
        else if (systemIconSession is { IsDisposed: false })
        {
            await ChangeSystemIconsPageAsync(0, systemIconsRequested, systemIconsForcedShown);
        }
        else
        {
            controller.SetHiddenSystemIcons(0);
        }
        systemIconsRequested = 0;
        systemBindings.Reset();
    }
    async Task ReleaseUnusedSystemIcons()
    {
        if ((systemIconsRequested | systemIconsForcedShown) != 0 || systemIconDialogOpen || systemIconsConnecting || systemIconsChanging ||
            systemIconsReleasing || systemIconSession is not { IsDisposed: false } session) return;
        systemIconsReleasing = true;
        try
        {
            int request = session.Set(0);
            for (int i = 0; i < 30 && !session.IsDisposed && session.Acknowledged != request && session.Error == 0; i++)
                await Task.Delay(100);
            if ((systemIconsRequested | systemIconsForcedShown) == 0 && !systemIconDialogOpen && !systemIconsConnecting && !systemIconsChanging &&
                ReferenceEquals(systemIconSession, session))
            { session.Dispose(); systemIconSession = null; }
        }
        finally { systemIconsReleasing = false; }
    }
    async Task<SystemIconSession> ConnectSystemIcons(bool force = false)
    {
        if (!force && systemIconSession is { IsDisposed: false } && systemIconSession.Pid == SystemIconSession.ExplorerPid() && systemIconSession.Ticks > 0 && systemIconSession.Error == 0 &&
            systemIconSession.Requested == systemIconsRequested && systemIconSession.ForcedShown == systemIconsForcedShown &&
            systemIconSession.Legacy == controller.Saved.UseLegacySystemIconDiscovery) return systemIconSession;
        if (systemIconsConnecting) throw new IOException(L.T("systemNativeConnecting"));
        systemIconsConnecting = true;
        try
        {
            if (systemIconSession != null) { systemIconSession.Dispose(); systemIconSession = null; await Task.Delay(500); }
            bool legacy = controller.Saved.UseLegacySystemIconDiscovery;
            int initialMask = systemIconsRequested;
            int initialForcedShown = systemIconsForcedShown;
            var session = await Task.Run(() => new SystemIconSession(legacy, initialMask, initialForcedShown: initialForcedShown));
            if (IsDisposed || closing) { session.Stop(!closing || controller.Saved.RestoreIconsOnExit); throw new ObjectDisposedException(nameof(MainForm)); }
            systemIconSession = session;
            session.SetAppearanceCapture(systemIconDialogOpen);
            for (int i = 0; i < 40 && session.Ticks == 0 && session.Error == 0; i++) await Task.Delay(100);
            if (session.Ticks == 0 || session.Error != 0 || (initialForcedShown != 0 && session.SourceStatus < 0))
            {
                int error = session.Error != 0 ? session.Error : session.SourceStatus; session.Dispose(); systemIconSession = null;
                throw new IOException(L.F("systemNativeFailed", $"0x{error:X8}"));
            }
            systemIconBuild = SystemIconBindingMonitor.WindowsBuild();
            if ((systemIconsRequested | systemIconsForcedShown) != 0)
            {
                int request = session.Set(systemIconsRequested, forcedShown: systemIconsForcedShown);
                await AwaitSystemIconRequest(session, request);
            }
            systemBindings.NewSession();
            return session;
        }
        finally { systemIconsConnecting = false; _ = ReleaseUnusedSystemIcons(); }
    }
}
