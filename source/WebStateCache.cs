namespace TrayPilot;

internal sealed partial class MainForm
{
    // entries 在每次扫描或手动改动后整体替换。缓存只用于显示和查找候选，
    // 实际写入前仍由 Controller 重新验证所属进程和当前状态。
    List<TrayEntry>? cachedScan;
    TrayEntry[] cachedRecovery = [];
    List<TrayEntry> liveEntries = new();
    Dictionary<string, TrayEntry> liveById = new();

    static bool SameEntries(List<TrayEntry> previous, List<TrayEntry> next)
    {
        if (previous.Count != next.Count)
            return false;
        for (int i = 0; i < previous.Count; i++)
        {
            var a = previous[i];
            var b = next[i];
            if (a == b)
                continue;
            // 扫描时常会生成内容相同的新字节数组，按内容比较避免重复生成 PNG。
            if (a.Window != b.Window || a.Id != b.Id || a.Guid != b.Guid || a.Pid != b.Pid ||
                a.Started != b.Started || a.Path != b.Path || a.Name != b.Name ||
                a.Tooltip != b.Tooltip || a.State != b.State ||
                !a.IconSnapshot.AsSpan().SequenceEqual(b.IconSnapshot) ||
                !a.LiveIconSnapshot.AsSpan().SequenceEqual(b.LiveIconSnapshot))
                return false;
        }
        return true;
    }

    List<TrayEntry> WebEntries()
    {
        var recovery = controller.Saved.Recovery;
        if (ReferenceEquals(cachedScan, entries) && recovery.SequenceEqual(cachedRecovery))
            return liveEntries;

        var index = new Dictionary<string, TrayEntry>(entries.Count);
        foreach (var entry in entries)
            index.TryAdd(entry.Key, entry);

        // 隐藏的图标可能暂时不在发现列表中。只补查扫描没有覆盖的恢复记录。
        foreach (var entry in recovery)
        {
            if (index.ContainsKey(entry.Key) || controller.Tray.Owner(entry) != TrayOwner.Current)
                continue;
            int state = controller.Tray.State(entry);
            if (state is 0 or 1)
                index.Add(entry.Key, entry with { State = state });
        }

        controller.ReconcileRestored(index);
        var next = index.Values.ToList();
        if (!SameEntries(liveEntries, next))
        {
            liveEntries = next;
            liveById = index;
        }
        cachedScan = entries;
        cachedRecovery = recovery.ToArray();
        return liveEntries;
    }

    TrayEntry ResolveWebEntry(string? key)
    {
        WebEntries();
        var entry = FindWebEntry(key);
        if (webPage == "icons" && manualSnapshot != null)
        {
            var displayed = manualSnapshot.FirstOrDefault(item => item.Key == key);
            if (displayed == null || !Controller.SameInstance(displayed, entry))
                throw new IOException(L.T("processUnavailableMessage"));
        }
        return entry;
    }

    TrayEntry FindWebEntry(string? key)
    {
        if (key == null || !liveById.TryGetValue(key, out var entry))
            throw new IOException(L.T("processUnavailableMessage"));
        return entry;
    }

    // 同一个实时快照供规则、主窗口和快捷面板共用。普通图标页可单独冻结。
    sealed record WebIcon(string id, string name, string proc, string path, string tooltip, string identity,
        uint pid, bool hidden, bool restored, string image, bool darkPlate, bool lightPlate, string rule, bool temporary, bool canTerminate);

    WebIcon[] RenderWebIcons(List<TrayEntry> source)
    {
        return source.Select(entry =>
        {
            var image = WebImage(entry);
            string rule = controller.HasRule(entry.Path) ? "program" : controller.HasIconRule(entry) ? "single" : "";
            return new WebIcon(entry.Key, entry.Name, Path.GetFileName(entry.Path), entry.Path,
                entry.Tooltip, IconRule.From(entry).Label, entry.Pid, entry.State == 1, controller.IsRestored(entry),
                image.Image, image.DarkPlate, image.LightPlate, rule, controller.IsTemporarilyShown(entry),
                entry.Pid != Environment.ProcessId && !Scanner.IsShellEntry(entry));
        }).ToArray();
    }

    sealed record IconData(List<TrayEntry> Source, long Revision, WebIcon[] Items);
    IconData? cachedLiveIcons, cachedManualIcons;
    long cachedRuleRevision = -1;
    List<object>? cachedRules;

    IconData LiveIcons()
    {
        var source = WebEntries();
        if (cachedLiveIcons == null || cachedLiveIcons.Source != source || cachedLiveIcons.Revision != controller.Revision)
        {
            cachedLiveIcons = new(source, controller.Revision, RenderWebIcons(source));
            cachedRules = null;
            ValidateVisibilityUndo(liveById);
        }
        return cachedLiveIcons;
    }

    IconData DisplayedIcons(IconData live)
    {
        if (manualSnapshot == null)
        {
            cachedManualIcons = null;
            return live;
        }
        if (webPage != "icons")
            return live;
        if (cachedManualIcons == null || cachedManualIcons.Source != manualSnapshot || cachedManualIcons.Revision != controller.Revision)
        {
            var items = manualSnapshot == live.Source ? live.Items : RenderWebIcons(manualSnapshot);
            cachedManualIcons = new(manualSnapshot, controller.Revision, items);
        }
        return cachedManualIcons;
    }

    List<object> DisplayedRules(IconData live)
    {
        if (cachedRules != null && cachedRuleRevision == ruleMismatches.Revision)
            return cachedRules;
        cachedRules = WebRuleRecords(live.Source);
        cachedRuleRevision = ruleMismatches.Revision;
        var keep = liveById.Keys.ToHashSet();
        if (manualSnapshot != null)
            keep.UnionWith(manualSnapshot.Select(e => e.Key));
        keep.UnionWith(RuleEditing.Catalog(controller).Select(WebRuleImageKey));
        foreach (string key in webImages.Keys.Where(key => !keep.Contains(key)).ToArray())
            webImages.Remove(key);
        return cachedRules;
    }

    // 先比较小的状态值以及各展示片段的引用，再决定是否构造整页消息。
    readonly record struct OperationState(long Serial, string Phase, int Total, int Completed, int Failures, bool CanUndo, int RestoredCount);
    OperationState CurrentOperation => new(webVisibilitySerial, webVisibilityPhase, webVisibilityTotal,
        webVisibilityCompleted, webVisibilityFailures.Count, VisibilityUndoAvailable, controller.RestoredIcons.Count);

    sealed record DashboardState(string Page, string Language, bool Dark, bool Busy, bool Paused, bool AutoRefresh,
        bool CloseToTray, string? Notice, bool RetryShowAll, bool Welcome, IconData Icons, List<object> Rules, bool RuleUndo,
        object System, object? Settings, string Update, string? Release, OperationState Operation);
    DashboardState? publishedDashboard;

    sealed record TrayPanelState(string Language, bool Dark, bool Busy, bool Paused, int Capacity, bool? Startup,
        string? StartupError, bool ShowTray, string? Notice, WebIcon[] Icons, OperationState Operation);
    TrayPanelState? publishedTray;
}
