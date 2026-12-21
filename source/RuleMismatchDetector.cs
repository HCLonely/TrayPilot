namespace TrayPilot;

// 仅提供重新绑定建议。扫描、界面刷新都不能直接改写规则。
internal sealed class RuleMismatchDetector
{
    const int MinimumScans = 4;
    const long MinimumDuration = 30_000;
    const long MaximumGap = 20_000; // 后台通常每 10 秒完整扫描一次。

    readonly record struct Candidate(string Key, string Identity, uint Pid, long Started);

    readonly record struct Observation(long First, int Count);
    sealed class History(IconRule rule)
    {
        internal readonly HashSet<string> OtherIcons = new(rule.OtherIdentities ?? []);
        internal Dictionary<Candidate, Observation> Observations = new();
    }

    readonly Dictionary<IconRule, History> histories = new(ReferenceEqualityComparer.Instance);
    long lastScan;

    internal void ResetEvidence()
    {
        foreach (var history in histories.Values)
            history.Observations.Clear();
    }

    internal void Reconcile(SavedState saved)
    {
        var current = new HashSet<IconRule>(saved.HiddenIcons, ReferenceEqualityComparer.Instance);
        foreach (var rule in histories.Keys.ToArray())
        {
            if (!current.Contains(rule))
                histories.Remove(rule);
        }
        if (saved.RulesPaused)
            ResetEvidence();
    }

    internal void Observe(SavedState saved, List<TrayEntry> scanned, long now)
    {
        Reconcile(saved);
        if (saved.RulesPaused || saved.HiddenIcons.Count == 0)
            return;
        if (now - lastScan > MaximumGap)
            ResetEvidence();
        lastScan = now;

        var byPath = scanned.ToLookup(e => Controller.NormalizePath(e.Path), StringComparer.OrdinalIgnoreCase);
        foreach (var rule in saved.HiddenIcons)
        {
            if (!histories.TryGetValue(rule, out var history))
                histories.Add(rule, history = new History(rule));
            var samePath = byPath[Controller.NormalizePath(rule.Path)];
            // 恢复记录只能用于确认旧图标仍然存在，不能作为新图标的证据。
            if (samePath.Any(rule.Matches) || saved.Recovery.Any(e =>
                rule.Matches(e) && Scanner.SameOwner(e) && Native.State(e) is 0 or 1))
            {
                history.Observations.Clear();
                foreach (var entry in samePath)
                    history.OtherIcons.Add(IconRule.From(entry).Label);
                continue;
            }

            // 仅累积同一进程、同一图标的连续观测。缺席、重启或标识变化都会重新计时。
            var next = new Dictionary<Candidate, Observation>();
            foreach (var entry in samePath)
            {
                if (entry.Started <= 0 || entry.Pid == 0 || entry.State is not (0 or 1))
                    continue;
                var identity = IconRule.From(entry);
                if (entry.Guid == Guid.Empty && string.IsNullOrEmpty(identity.WindowClass))
                    continue;
                if (history.OtherIcons.Contains(identity.Label) || saved.HiddenIcons.Any(r => r.Matches(entry)))
                    continue;
                var candidate = new Candidate(entry.Key, identity.Label, entry.Pid, entry.Started);
                next[candidate] = history.Observations.TryGetValue(candidate, out var prior)
                    ? prior with { Count = prior.Count + 1 } : new Observation(now, 1);
            }
            history.Observations = next;
        }
    }

    internal bool IsCandidate(IconRule rule, TrayEntry entry) =>
        histories.TryGetValue(rule, out var history) && history.Observations.Count > 0 &&
        Controller.SamePath(rule.Path, entry.Path) &&
        history.Observations.TryGetValue(new(entry.Key, IconRule.From(entry).Label, entry.Pid, entry.Started), out var observation) &&
        observation.Count >= MinimumScans && lastScan - observation.First >= MinimumDuration;
}
