namespace TrayPilot;

internal sealed class ScanSession(Func<List<TrayEntry>>? scanner = null) : IDisposable
{
    readonly ApplicationIconSource images = new();
    List<TrayEntry> previous = new();
    long lastFull;
    internal bool LastScanWasFull { get; private set; }
    internal List<TrayEntry> Scan(bool forceFull)
    {
        if (scanner != null)
        {
            LastScanWasFull = true;
            return scanner();
        }
        long now = Environment.TickCount64;
        LastScanWasFull = false;
        if (!forceFull && lastFull != 0 && now - lastFull < 10000)
        {
            var current = new List<TrayEntry>(previous.Count);
            var processes = new Dictionary<uint, (string Path, long Start)>();
            foreach (var entry in previous)
            {
                if (!Scanner.SameOwner(entry, processes)) continue;
                int state = Native.State(entry);
                if (state is 0 or 1) current.Add(entry with { State = state });
            }
            if (current.Count == previous.Count)
            {
                previous = current;
                return images.Apply(previous);
            }
        }
        previous = Scanner.Scan();
        lastFull = now;
        LastScanWasFull = true;
        return images.Apply(previous);
    }
    public void Dispose() => images.Dispose();
}
