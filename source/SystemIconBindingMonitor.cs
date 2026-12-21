namespace TrayPilot;

// 只把长期稳定的音量、网络、时钟用于跨 Windows 版本的缺失判断。
// 电池、输入法、隐私提示等控件缺席时，没有足够证据区分系统设置、硬件变化与识别失败。
internal sealed class SystemIconBindingMonitor
{
    const int PersistentControls = 1 | 2 | 8;
    const int Connection = 1 << 16;
    readonly Dictionary<int, (long First, int Count)> samples = new();
    int lastTick;
    long lastSample;
    internal int Warnings { get; private set; }
    internal bool ConnectionWarning { get; private set; }

    internal static string? WindowsBuild()
    {
        try
        {
            const string key = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            if (Microsoft.Win32.Registry.GetValue(key, "UBR", null) is int revision)
                return $"{Environment.OSVersion.Version.Build}.{revision}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
        return null;
    }

    internal void NewSession()
    {
        samples.Clear();
        lastTick = 0;
    }

    internal void Reset()
    {
        NewSession();
        Warnings = 0;
        ConnectionWarning = false;
    }

    bool Repeated(int bit, long now)
    {
        var (first, count) = samples.GetValueOrDefault(bit, (now, 0));
        samples[bit] = (first, count + 1);
        return count + 1 >= 4 && now - first >= 30_000;
    }

    internal void ConnectionFailed(long now)
    {
        // 下载兼容资源可能耗时数分钟。连接故障与具体控件的缺失分别累计。
        var failure = samples.GetValueOrDefault(Connection, (now, 0));
        samples.Clear();
        if (now - lastSample <= 300_000)
            samples[Connection] = failure;
        lastSample = now;
        ConnectionWarning |= Repeated(Connection, now);
    }

    internal static int Mismatches(SystemIconsSnapshot snapshot, Dictionary<int, string> builds, string? build)
    {
        int mismatch = snapshot.Found & ((snapshot.Requested & ~snapshot.Hidden) |
            (snapshot.ForcedShown & snapshot.Hidden));
        if (snapshot.Shared && (snapshot.Requested & 48) != 48)
            mismatch &= ~48;
        if (build == null)
            return mismatch;
        int missing = PersistentControls & snapshot.Requested & ~snapshot.Found;
        foreach (var item in SystemIconCatalog.Items)
        {
            if ((missing & item.Mask) != 0 && builds.TryGetValue(item.Mask, out var previous) &&
                !string.IsNullOrEmpty(previous) && previous != build)
                mismatch |= item.Mask;
        }
        return mismatch;
    }

    // 仅由后台检查和已确认的任务栏操作调用。重复绘制页面不增加样本。
    internal void Observe(SystemIconsSnapshot snapshot, int tick, long now, Controller controller, string? build)
    {
        if (!snapshot.Connected || snapshot.Connecting || tick <= 0)
            return;
        if (tick == lastTick)
        {
            // 任务栏应每 250 毫秒更新一次。心跳停止只计入连接故障。
            ConnectionFailed(now);
            return;
        }
        if (now - lastSample > 15_000 || tick < lastTick)
            samples.Clear();
        lastTick = tick;
        lastSample = now;
        ConnectionWarning = false;
        samples.Remove(Connection);
        var builds = controller.Saved.SystemIconBuilds;
        int mismatch = Mismatches(snapshot, builds, build);
        Warnings &= mismatch;
        Dictionary<int, string>? next = null;
        foreach (var item in SystemIconCatalog.Items)
        {
            int bit = item.Mask;
            if ((mismatch & bit) != 0)
            {
                if (Repeated(bit, now))
                    Warnings |= bit;
                continue;
            }
            samples.Remove(bit);
            // 只有实际找到并成功隐藏的常驻控件才能建立基线。旧配置不推断更新前的状态。
            if (build != null && (PersistentControls & bit & snapshot.Found & snapshot.Requested & snapshot.Hidden) != 0 &&
                builds.GetValueOrDefault(bit) != build)
            {
                next ??= new(builds);
                next[bit] = build;
            }
        }
        if (next == null)
            return;
        controller.Saved.SystemIconBuilds = next;
        try { controller.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            controller.Saved.SystemIconBuilds = builds;
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }
}
