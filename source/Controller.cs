using System.Text.Json;

namespace TrayPilot;
internal sealed record IconRule(string Path, uint Id, Guid Guid, string WindowClass)
{
    // 曾与目标同时出现的图标不应被当成它的新标识。旧配置没有此字段。
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? OtherIdentities { get; init; }
    internal static IconRule From(TrayEntry entry) => new(Controller.NormalizePath(entry.Path), entry.Id, entry.Guid,
        entry.Guid == Guid.Empty ? Native.WindowClass((nint)entry.Window) : "");
    internal bool Matches(TrayEntry entry) => Controller.SamePath(Path, entry.Path) &&
        (Guid != System.Guid.Empty ? Guid == entry.Guid : entry.Guid == System.Guid.Empty && Id == entry.Id &&
            WindowClass == Native.WindowClass((nint)entry.Window));
    internal string Label => Guid != System.Guid.Empty ? Guid.ToString() : $"UID {Id} · {WindowClass}";
}
internal sealed record WindowPlacement(int X, int Y, int Width, int Height, int Dpi, int State);
internal sealed class SavedState
{
    internal const int MinUiScale = 80, MaxUiScale = 150, MinFontSize = 11, MaxFontSize = 20;
    internal const string SystemFont = "system";
    // Codes from the original fixed font list are migrated to real family names on load.
    static readonly Dictionary<string, string> LegacyFontCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["system"] = SystemFont, ["segoe"] = "Segoe UI", ["yahei"] = "Microsoft YaHei UI",
        ["simsun"] = "SimSun", ["dengxian"] = "DengXian", ["consolas"] = "Consolas", ["arial"] = "Arial"
    };
    internal static string NormalizeFontFamily(string? family)
    {
        if (string.IsNullOrWhiteSpace(family)) return SystemFont;
        family = family.Trim();
        if (LegacyFontCodes.TryGetValue(family, out string? resolved)) return resolved;
        // Keep the value safe to embed in a CSS font stack and in settings.json.
        if (family.Length > 120 || family.Any(c => char.IsControl(c) || c is ';' or '{' or '}' or '<' or '>' or '\\' or '"' or '\'' or ','))
            return SystemFont;
        return family;
    }
    internal static string FontFamilyCss(string family)
    {
        string resolved = NormalizeFontFamily(family);
        if (resolved == SystemFont) return "'Segoe UI','Microsoft YaHei UI',sans-serif";
        return "'" + resolved.Replace("\\", "\\\\").Replace("'", "\\'") + "','Segoe UI','Microsoft YaHei UI',sans-serif";
    }
    internal static IReadOnlyList<string> InstalledFonts()
    {
        try
        {
            return System.Drawing.FontFamily.Families.Select(f => f.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n) && n.Length <= 120)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch { return Array.Empty<string>(); }
    }
    public int Version { get; set; } = 1;
    public WindowPlacement? WindowPlacement { get; set; }
    public int UiScale { get; set; } = 100;
    public string FontFamily { get; set; } = "system";
    public int FontSize { get; set; } = 14;
    public List<string> HiddenPaths { get; set; } = new();
    public List<IconRule> HiddenIcons { get; set; } = new();
    public List<TrayEntry> Recovery { get; set; } = new();
    public Dictionary<string, int> ProgramHotkeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int HiddenSystemIcons { get; set; }
    public int ForcedShownSystemIcons { get; set; }
    public Dictionary<int, string> SystemIconBuilds { get; set; } = new();
    public bool UseLegacySystemIconDiscovery { get; set; }
    public string Language { get; set; } = L.SystemLanguage;
    public bool CloseToTray { get; set; } = true;
    public bool RestoreIconsOnExit { get; set; }
    public bool ShowTrayIcon { get; set; } = true;
    public bool WelcomeDismissed { get; set; }
    public bool MainHotkeyEnabled { get; set; }
    public int MainHotkey { get; set; } = (int)(Keys.Control | Keys.Alt | Keys.M);
    public string Theme { get; set; } = "system";
    public bool RulesPaused { get; set; }
    public bool ShowAllHotkeyEnabled { get; set; }
    public int ShowAllHotkey { get; set; } = (int)(Keys.Control | Keys.Alt | Keys.S);
    public bool HideRulesHotkeyEnabled { get; set; }
    public int HideRulesHotkey { get; set; } = (int)(Keys.Control | Keys.Alt | Keys.H);
}
internal sealed record ManualVisibility(HashSet<string> Paths, Dictionary<string, TrayEntry> Icons);

internal sealed class IconChange(TrayEntry entry, bool hidden)
{
    internal TrayEntry Entry { get; } = entry;
    internal bool Hidden { get; } = hidden;
    internal int Before { get; set; } = -1;
    internal int? Observed { get; set; }
    internal string? Error { get; set; }
}

internal sealed class Controller
{
    readonly string file;
    static readonly JsonSerializerOptions SaveOptions = new() { WriteIndented = true };
    bool stopping;
    internal void StopOperations() => stopping = true;
    void CheckStopping(bool asynchronous) { if (asynchronous && stopping) throw new OperationCanceledException(); }
    readonly HashSet<string> manuallyShown = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, TrayEntry> individuallyShown = new();
    // “再次隐藏”只在本次运行中有效。恢复日志保存待恢复项，两者的生命周期不同。
    readonly Dictionary<string, TrayEntry> restoredIcons = new();
    internal SavedState Saved { get; }
    internal string SettingsFolder => Path.GetDirectoryName(file)!;
    internal string? LoadWarning { get; private set; }
    internal ITrayAccess Tray { get; }
    // 页面要同时感知已保存的设置和只在本次运行有效的手动例外。
    internal long Revision { get; private set; }

    internal Controller(string folder, ITrayAccess? tray = null)
    {
        Tray = tray ?? WindowsTrayAccess.Instance;
        Directory.CreateDirectory(folder);
        file = System.IO.Path.Combine(folder, "settings.json");
        // Never silently discard an unreadable recovery journal.
        Saved = Load();
    }
    SavedState ReadState(string path)
    {
        var state = JsonSerializer.Deserialize<SavedState>(File.ReadAllText(path))
            ?? throw new InvalidDataException(L.T("emptySettingsFileMessage"));
        if (state.Version != 1) throw new NotSupportedException($"Unsupported settings version: {state.Version}");
        if (state.ProgramHotkeys == null || state.ProgramHotkeys.Count > 512 ||
            state.ProgramHotkeys.Keys.Select(NormalizePath).Distinct(StringComparer.OrdinalIgnoreCase).Count() != state.ProgramHotkeys.Count ||
            state.ProgramHotkeys.Any(x => string.IsNullOrWhiteSpace(x.Key) || !GlobalHotkey.Valid((Keys)x.Value)) ||
            state.HiddenPaths == null || state.HiddenIcons == null || state.Recovery == null ||
            state.HiddenPaths.Any(string.IsNullOrWhiteSpace) ||
            state.HiddenIcons.Any(x => x == null || string.IsNullOrWhiteSpace(x.Path) || x.WindowClass == null) ||
            state.Recovery.Any(x => x == null || string.IsNullOrWhiteSpace(x.Path) || x.Name == null || x.Tooltip == null))
            throw new InvalidDataException(L.T("invalidSettingsMessage"));
        state.ProgramHotkeys = state.ProgramHotkeys.ToDictionary(x => NormalizePath(x.Key), x => x.Value, StringComparer.OrdinalIgnoreCase);
        state.Language = string.IsNullOrWhiteSpace(state.Language) ? L.SystemLanguage : state.Language;
        state.Theme = state.Theme is "light" or "dark" ? state.Theme : "system";
        state.UiScale = state.UiScale is >= SavedState.MinUiScale and <= SavedState.MaxUiScale ? state.UiScale : 100;
        state.FontSize = state.FontSize is >= SavedState.MinFontSize and <= SavedState.MaxFontSize ? state.FontSize : 14;
        state.FontFamily = SavedState.NormalizeFontFamily(state.FontFamily);
        state.HiddenSystemIcons &= SystemIconCatalog.All;
        state.SystemIconBuilds ??= new();
        state.ForcedShownSystemIcons &= SystemIconCatalog.Language & ~state.HiddenSystemIcons;
        return state;
    }
    SavedState Load()
    {
        if (!File.Exists(file) && !File.Exists(file + ".bak")) return new();
        try { return ReadState(file); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or FileNotFoundException)
        {
            // Never replace an unreadable journal with empty defaults.
            var backup = ReadState(file + ".bak");
            string preserved = file + ".corrupt-" + Guid.NewGuid().ToString("N");
            if (File.Exists(file)) File.Copy(file, preserved);
            File.Copy(file + ".bak", file + ".tmp", true);
            File.Move(file + ".tmp", file, true);
            LoadWarning = L.F("settingsBackupRestoredMessage", preserved);
            return backup;
        }
    }
    internal void SaveWindowPlacement(Rectangle bounds, FormWindowState state, int dpi)
    {
        var previous = Saved.WindowPlacement;
        Saved.WindowPlacement = new WindowPlacement(bounds.X, bounds.Y, bounds.Width, bounds.Height, dpi, (int)state);
        try { Save(); } catch { Saved.WindowPlacement = previous; throw; }
    }
    internal static string NormalizePath(string path)
    {
        try { return Path.GetFullPath(path.Trim()).Replace('/', '\\'); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path.Trim(); }
    }
    internal static bool SamePath(string first, string second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(NormalizePath(first), NormalizePath(second), StringComparison.OrdinalIgnoreCase);
    internal bool HasRule(string path) => Saved.HiddenPaths.Any(x => SamePath(x, path));
    internal bool HasIconRule(TrayEntry entry) => Saved.HiddenIcons.Any(x => x.Matches(entry));
    internal bool HasRule(TrayEntry entry) => HasRule(entry.Path) || HasIconRule(entry);
    internal Func<TrayEntry, bool> RuleMatcher()
    {
        var paths = Saved.HiddenPaths.Select(NormalizePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var icons = Saved.HiddenIcons.ToLookup(x => NormalizePath(x.Path), StringComparer.OrdinalIgnoreCase);
        return entry =>
        {
            string path = NormalizePath(entry.Path);
            if (paths.Contains(path)) return true;
            string? windowClass = null;
            return icons[path].Any(rule => rule.Guid != Guid.Empty ? rule.Guid == entry.Guid :
                entry.Guid == Guid.Empty && rule.Id == entry.Id && rule.WindowClass == (windowClass ??= Native.WindowClass((nint)entry.Window)));
        };
    }
    internal IReadOnlyCollection<TrayEntry> RestoredIcons => restoredIcons.Values;

    internal bool IsRestored(TrayEntry entry) =>
        entry.State == 0 && restoredIcons.TryGetValue(entry.Key, out var restored) && SameInstance(entry, restored);

    // 后台可能复用恢复前的扫描列表。只补查其中缺失的图标，其余项直接用扫描状态。
    // 旧进程退出，或新进程复用相同 GUID 时，不能继承旧的操作范围。
    internal void ReconcileRestored(IReadOnlyDictionary<string, TrayEntry> live)
    {
        foreach (var (key, restored) in restoredIcons)
        {
            if (live.TryGetValue(key, out var entry))
            {
                if (entry.State == 0 && SameInstance(entry, restored))
                    continue;
            }
            else if (Tray.Owner(restored) == TrayOwner.Current && Tray.State(restored) == 0)
            {
                // 补查仅用于保留再次隐藏资格，不能改变规则匹配和重新绑定所依据的扫描列表。
                continue;
            }
            restoredIcons.Remove(key);
            Revision++;
        }
    }

    void RecordVisibility(IconChange change)
    {
        var entry = change.Entry;
        if (change.Hidden)
        {
            if (restoredIcons.Remove(entry.Key))
                Revision++;
        }
        else if (change.Before == 1)
        {
            // 批量恢复可能包含原本可见的同程序图标，只记录真正从隐藏变为可见的项。
            restoredIcons[entry.Key] = entry with { State = 0, IconSnapshot = null, LiveIconSnapshot = null };
            Revision++;
        }
    }

    internal bool IsTemporarilyShown(TrayEntry entry) => IsTemporarilyShown(entry.Path) || individuallyShown.ContainsKey(entry.Key);
    internal void SetManualVisibility(TrayEntry entry, bool hidden)
    {
        if (hidden || HasRule(entry))
            RestoreIndividualException(entry, !hidden);
    }
    internal bool HasIndividualException(TrayEntry entry) => individuallyShown.ContainsKey(entry.Key);

    internal void RestoreIndividualException(TrayEntry entry, bool shown)
    {
        if (shown)
        {
            individuallyShown[entry.Key] = entry;
            Revision++;
        }
        else if (individuallyShown.Remove(entry.Key))
            Revision++;
    }

    internal bool IsTemporarilyShown(string path) => manuallyShown.Contains(NormalizePath(path));
    internal void SetManualVisibility(string path, bool hidden)
    {
        Revision++;
        foreach (var key in individuallyShown.Where(x => SamePath(x.Value.Path, path)).Select(x => x.Key).ToList()) individuallyShown.Remove(key);
        if (hidden) manuallyShown.Remove(NormalizePath(path));
        else if (HasRule(path) || Saved.HiddenIcons.Any(x => SamePath(x.Path, path))) manuallyShown.Add(NormalizePath(path));
    }
    internal void ResetManualVisibility()
    {
        manuallyShown.Clear();
        individuallyShown.Clear();
        Revision++;
    }
    internal ManualVisibility CaptureManualVisibility() => new(
        new HashSet<string>(manuallyShown, StringComparer.OrdinalIgnoreCase),
        new Dictionary<string, TrayEntry>(individuallyShown));

    // 只反向应用本次编辑实际改动过的例外，保留之后对其他程序的操作。
    internal void UndoManualChanges(ManualVisibility before, ManualVisibility after)
    {
        Revision++;
        foreach (string path in before.Paths)
        {
            if (!after.Paths.Contains(path))
                manuallyShown.Add(path);
        }
        foreach (string path in after.Paths)
        {
            if (!before.Paths.Contains(path))
                manuallyShown.Remove(path);
        }
        foreach (var (key, entry) in before.Icons)
        {
            if (!after.Icons.ContainsKey(key))
                individuallyShown.TryAdd(key, entry);
        }
        foreach (var key in after.Icons.Keys)
        {
            if (!before.Icons.ContainsKey(key))
                individuallyShown.Remove(key);
        }
    }
    internal void ActivateIconRule(TrayEntry entry)
    {
        individuallyShown.Remove(entry.Key);
        manuallyShown.Remove(NormalizePath(entry.Path));
        Revision++;
    }
    internal void AddIconRule(TrayEntry entry)
    {
        if (HasIconRule(entry)) return;
        var rule = IconRule.From(entry);
        Saved.HiddenIcons.Add(rule);
        try { Save(); } catch { Saved.HiddenIcons.Remove(rule); throw; }
        individuallyShown.Remove(entry.Key);
        manuallyShown.Remove(NormalizePath(entry.Path));
    }
    internal void RemoveIconRule(IconRule rule)
    {
        var previous = Saved.HiddenIcons.ToList();
        if (!Saved.HiddenIcons.Remove(rule)) return;
        try { Save(); } catch { Saved.HiddenIcons = previous; throw; }
    }
    internal void Save()
    {
        using (var stream = new FileStream(file + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, Saved, SaveOptions);
            stream.Flush(flushToDisk: true);
        }
        if (File.Exists(file)) File.Replace(file + ".tmp", file, file + ".bak");
        else File.Move(file + ".tmp", file);
        Revision++;
    }
    internal void SetHiddenSystemIcons(int mask)
    {
        SetSystemIconVisibility(mask, Saved.ForcedShownSystemIcons);
    }
    internal void SetSystemIconVisibility(int hidden, int forcedShown)
    {
        SystemIconCatalog.ValidateVisibility(hidden, forcedShown);
        int previousHidden = Saved.HiddenSystemIcons, previousForced = Saved.ForcedShownSystemIcons;
        var previousBuilds = Saved.SystemIconBuilds;
        Saved.SystemIconBuilds = previousBuilds.Where(pair => (pair.Key & hidden & previousHidden) != 0)
            .ToDictionary();
        Saved.HiddenSystemIcons = hidden;
        Saved.ForcedShownSystemIcons = forcedShown;
        try { Save(); }
        catch
        {
            Saved.HiddenSystemIcons = previousHidden;
            Saved.ForcedShownSystemIcons = previousForced;
            Saved.SystemIconBuilds = previousBuilds;
            throw;
        }
    }
    internal void AddRule(string path)
    {
        path = NormalizePath(path);
        if (HasRule(path)) return;
        Saved.HiddenPaths.Add(path);
        try { Save(); } catch { Saved.HiddenPaths.Remove(path); throw; }
        SetManualVisibility(path, hidden: true);
    }
    internal void RemoveRule(string path)
    {
        var previous = Saved.HiddenPaths.ToList();
        if (Saved.HiddenPaths.RemoveAll(x => SamePath(x, path)) == 0) return;
        try { Save(); } catch { Saved.HiddenPaths = previous; throw; }
        manuallyShown.Remove(NormalizePath(path));
    }
    internal void Hide(TrayEntry entry) => ChangeManyAsync([entry], true, false).GetAwaiter().GetResult();

    internal void Show(TrayEntry entry) => ChangeManyAsync([entry], false, false).GetAwaiter().GetResult();

    internal void Apply(List<TrayEntry> entries)
        => ApplyAsync(entries, false).GetAwaiter().GetResult();

    internal async Task ApplyAsync(List<TrayEntry> entries, bool asynchronous = true, bool freshSnapshot = false)
    {
        CheckStopping(asynchronous);
        if (Saved.Recovery.Count > 0)
        {
            var processes = new Dictionary<uint, (string Path, long Start)>();
            var known = freshSnapshot ? entries.ToDictionary(x => x.Key) : null;
            // Explorer 重建时，即使进程和图标仍在，快照也可能缺项或暂时读不到状态。
            // 只有已经确认的失效身份才可清理。其余记录留给下次恢复或重试。
            var retained = Saved.Recovery.Where(entry =>
                (known != null && known.TryGetValue(entry.Key, out var live) && SameInstance(live, entry)) ||
                Tray.Owner(entry, processes) != TrayOwner.Gone).ToList();
            if (retained.Count != Saved.Recovery.Count)
                SaveRecovery(retained);
        }
        if (Saved.RulesPaused)
            return;

        var matches = RuleMatcher();
        await ChangeManyAsync(entries.Where(x => (!freshSnapshot || x.State != 1) && matches(x) && !IsTemporarilyShown(x)), true, asynchronous);
    }

    internal static bool SameInstance(TrayEntry first, TrayEntry second) =>
        first.Key == second.Key && first.Pid == second.Pid && first.Started == second.Started &&
        SamePath(first.Path, second.Path);

    void SaveRecovery(List<TrayEntry> next)
    {
        var previous = Saved.Recovery;
        Saved.Recovery = next;
        try
        {
            Save();
        }
        catch
        {
            Saved.Recovery = previous;
            throw;
        }
    }

    async Task<bool> WaitForState(TrayEntry entry, int state, bool asynchronous)
    {
        for (int i = 0; i < 20; i++)
        {
            CheckStopping(asynchronous);
            if (Tray.State(entry) == state)
                return true;
            if (asynchronous)
                await Task.Delay(40);
            else
                Thread.Sleep(40);
        }
        return Tray.State(entry) == state;
    }

    internal async Task ChangeManyAsync(IEnumerable<TrayEntry> entries, bool hidden, bool asynchronous = true,
        Action<TrayEntry>? completed = null, bool rememberRestored = true)
    {
        var changes = entries.DistinctBy(e => e.Key).Select(e => new IconChange(e, hidden)).ToList();
        await ChangeBatchAsync(changes, asynchronous, rememberRestored: rememberRestored);
        var errors = new List<string>();
        foreach (var change in changes)
        {
            if (change.Error != null)
                errors.Add(change.Error);
            else if (change.Before is 0 or 1)
                completed?.Invoke(change.Entry);
        }
        if (errors.Count != 0)
            throw new IOException(string.Join(Environment.NewLine, errors));
    }

    // 普通操作、快捷键和撤销共用同一条写入路径。一次撤销可同时包含隐藏和恢复。
    // 每一项都记录自己的操作前状态与错误，便于只重试失败项。
    internal async Task ChangeBatchAsync(IReadOnlyList<IconChange> changes, bool asynchronous = true,
        bool requireLive = false, Action<int>? progress = null, bool rememberRestored = true)
    {
        CheckStopping(asynchronous);
        if (changes.Count == 0)
            return;

        var journal = Saved.Recovery.DistinctBy(e => e.Key).ToDictionary(e => e.Key);
        bool added = false;
        foreach (var change in changes)
        {
            var entry = change.Entry;
            if (!change.Hidden)
                continue;
            try
            {
                if (Tray.Owner(entry) != TrayOwner.Current || Tray.State(entry) != 0)
                    continue;
            }
            catch (Exception ex)
            {
                // 单个目标的查询异常不应阻塞其余目标，也不能跳过该项的日志预写。
                change.Error = ex.Message;
                continue;
            }
            if (journal.TryGetValue(entry.Key, out var prior) && SameInstance(prior, entry))
                continue;
            journal[entry.Key] = entry;
            added = true;
        }
        if (added)
        {
            // 第一项隐藏前先持久化整批记录。预写失败时不改变任何图标。
            try
            {
                SaveRecovery(journal.Values.ToList());
            }
            catch (Exception ex)
            {
                foreach (var change in changes)
                    change.Error = ex.Message;
                return;
            }
        }

        var restored = new Dictionary<string, IconChange>();
        int processed = 0;
        foreach (var change in changes)
        {
            CheckStopping(asynchronous);
            processed++;
            if (change.Error != null)
            {
                progress?.Invoke(processed);
                continue;
            }
            var entry = change.Entry;
            try
            {
                // 前一项可能等待过多轮任务栏确认，操作前必须重新核对身份。
                var owner = Tray.Owner(entry);
                if (owner == TrayOwner.Unknown)
                    throw new IOException(L.F("iconStateUnavailable", entry.Name));
                if (requireLive && owner == TrayOwner.Gone)
                    throw new IOException(L.T("processUnavailableMessage"));
                if (owner == TrayOwner.Current)
                {
                    change.Before = Tray.State(entry);
                    if (change.Before is not (0 or 1))
                        throw new IOException(L.F("iconStateUnavailable", entry.Name));
                    int desired = change.Hidden ? 1 : 0;
                    if (change.Before != desired)
                    {
                        // 预检时已隐藏、现在刚变为可见的图标可能没有日志。让下次操作重新预写。
                        if (change.Hidden && (!journal.TryGetValue(entry.Key, out var saved) || !SameInstance(saved, entry)))
                            throw new IOException(L.T("iconUnavailableMessage"));
                        if (!Tray.SetHidden(entry, change.Hidden) || !await WaitForState(entry, desired, asynchronous))
                        {
                            change.Observed = Tray.State(entry);
                            throw new IOException(change.Hidden
                                ? L.F("iconHideFailedMessage", entry.Name, entry.Id, entry.Guid)
                                : L.F("iconRestoreFailedMessage", entry.Name));
                        }
                    }
                    change.Observed = desired;
                    if (change.Hidden || rememberRestored)
                        RecordVisibility(change);
                }
                if (!change.Hidden && journal.TryGetValue(entry.Key, out var record) && SameInstance(record, entry))
                    restored[entry.Key] = change;
            }
            catch (OperationCanceledException) when (stopping)
            {
                throw;
            }
            catch (Exception ex)
            {
                change.Error = ex.Message;
            }
            progress?.Invoke(processed);
            // 大批量即时确认时仍让 WebView 和窗口消息有机会更新进度。
            if (asynchronous && progress != null && processed < changes.Count && processed % 16 == 0)
                await Task.Yield();
        }

        if (restored.Count == 0)
            return;
        try
        {
            // 已显示或确认进程退出的记录一次清理。读取失败的项目不在此集合中。
            SaveRecovery(Saved.Recovery.Where(e => !restored.ContainsKey(e.Key)).ToList());
        }
        catch (Exception ex)
        {
            foreach (var change in restored.Values)
                change.Error = ex.Message;
        }
    }
    internal void RestoreManaged(bool temporarilyShow = false)
        => RestoreManagedAsync(temporarilyShow, false).GetAwaiter().GetResult();
    internal Task RestoreManagedAsync(bool temporarilyShow = false, bool asynchronous = true)
    {
        // 启动和退出时的自动恢复只清理日志，不能成为下一次手动隐藏的目标。
        return ChangeManyAsync(Saved.Recovery.ToList(), false, asynchronous,
            entry => { if (temporarilyShow) SetManualVisibility(entry.Path, hidden: false); },
            rememberRestored: temporarilyShow);
    }
}
