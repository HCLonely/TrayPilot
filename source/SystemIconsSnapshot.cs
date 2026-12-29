namespace TrayPilot;

internal sealed record SystemIconsSnapshot(bool Connected, bool Connecting, int Requested, int Found, int Hidden,
    bool Shared, bool Legacy, string Error, string Diagnostic, (string Text, string Font)[] Appearances)
{
    internal int ForcedShown { get; init; }
    internal ExplorerIconImage?[] Images { get; init; } = new ExplorerIconImage?[12];
    internal SystemIconsSnapshot CopyDisplay()
    {
        // 读取方可能复用数组或替换其中的图像。保留发布当时的内容，比较时才不会读取到新值。
        if (Appearances.Length == 0 && Images.Length == 0)
            return this;
        return this with
        {
            Appearances = Appearances.ToArray(),
            Images = Images.Select(image => image == null ? null : image with { Pixels = image.Pixels.ToArray() }).ToArray()
        };
    }

    internal bool SameDisplay(SystemIconsSnapshot? previous)
    {
        if (previous == null || this with { Appearances = previous.Appearances, Images = previous.Images } != previous)
            return false;
        if (!Appearances.AsSpan().SequenceEqual(previous.Appearances) || Images.Length != previous.Images.Length)
            return false;
        for (int i = 0; i < Images.Length; i++)
        {
            var current = Images[i];
            var old = previous.Images[i];
            if (current == old)
                continue;
            if (current == null || old == null || current.Width != old.Width || current.Height != old.Height ||
                !current.Pixels.AsSpan().SequenceEqual(old.Pixels))
                return false;
        }
        return true;
    }

    internal string StateKey(int bit) => Connecting ? "systemPageIdentifying" : !Connected ? "systemNativeUnavailable"
        : (Found & bit) == 0 ? (Requested & bit) != 0 ? "systemNativeWaiting" : (ForcedShown & bit) != 0 ? "systemForceShowWaiting" : "systemNativeNotFound"
        : (Hidden & bit) != 0 ? (ForcedShown & bit) != 0 ? "systemPagePending" : "systemNativeHidden"
        : (ForcedShown & bit) != 0 ? "systemForceShowActive"
        : Shared && (bit & 48) != 0 && (Requested & bit) != 0 && (Requested & 48) != 48 ? "systemSharedIndicator"
        : (Requested & bit) != 0 ? "systemPagePending" : "systemNativeVisible";
}
