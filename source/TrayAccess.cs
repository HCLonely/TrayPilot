namespace TrayPilot;

// 窗口或进程已消失时可以清理旧记录；一次读取失败只能认为身份暂时未知。
internal enum TrayOwner
{
    Unknown,
    Current,
    Gone
}

internal interface ITrayAccess
{
    TrayOwner Owner(TrayEntry entry, Dictionary<uint, (string Path, long Start)>? processes = null);
    int State(TrayEntry entry);
    bool SetHidden(TrayEntry entry, bool hidden);
}

internal sealed class WindowsTrayAccess : ITrayAccess
{
    internal static readonly WindowsTrayAccess Instance = new();

    public TrayOwner Owner(TrayEntry entry, Dictionary<uint, (string Path, long Start)>? processes = null)
        => Scanner.CheckOwner(entry, processes);

    public int State(TrayEntry entry) => Native.State(entry);

    public bool SetHidden(TrayEntry entry, bool hidden) => Native.SetHidden(entry, hidden);
}
