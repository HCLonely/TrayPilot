namespace TrayPilot;

internal static partial class Diagnostics
{
    static void TestSystemBindingMonitor(string folder, List<string> checks)
    {
        void Check(bool passed, string message)
        {
            if (!passed)
                throw new IOException(message);
            checks.Add(message);
        }
        var controller = new Controller(Path.Combine(folder, "system-build-test"));
        var monitor = new SystemIconBindingMonitor();
        var missing = SystemDashboardSample() with { Found = 0, Requested = 1 | 2 | 8 | 16 | 4, Hidden = 0, ForcedShown = 256 };
        controller.SetSystemIconVisibility(missing.Requested, missing.ForcedShown);
        int tick = 0;
        long now = 0;
        void Sample(SystemIconsSnapshot snapshot, string? build, int count = 1)
        {
            for (int i = 0; i < count; i++)
            {
                now += 10_000;
                monitor.Observe(snapshot, ++tick, now, controller, build);
            }
        }
        Sample(missing, "100.1", 5);
        Check(monitor.Warnings == 0, "An older settings file has no inferred Windows update or missing-control warning.");
        var applied = missing with { Found = 15, Hidden = 15 };
        Sample(applied, "100.1");
        controller = new Controller(controller.SettingsFolder);
        Check(controller.Saved.SystemIconBuilds.Count == 3 && controller.Saved.SystemIconBuilds[8] == "100.1",
            "Only verified persistent controls retain their successful build across restarts.");
        Sample(missing, "100.1", 5);
        Sample(missing, null, 5);
        Check(monitor.Warnings == 0, "Missing controls alone do not imply an update on an unchanged or unknown Windows build.");
        Sample(missing, "100.2", 3);
        monitor.NewSession();
        Sample(missing, "100.2", 2);
        now += 60_000;
        Sample(missing, "100.2", 3);
        Check(monitor.Warnings == 0, "Neither restarted Explorer nor a scan gap bypasses the grace period.");
        Sample(missing, "100.2");
        Check(monitor.Warnings == 11, "A Windows revision change flags only the previously verified volume, network and clock.");
        Sample(applied, "100.2");
        Check(monitor.Warnings == 0 && controller.Saved.SystemIconBuilds[1] == "100.2",
            "Verified recovery clears warnings and advances the stored build.");
        var shared = missing with { Requested = 16, Found = 48, Shared = true };
        Sample(shared, "100.2", 5);
        Check(monitor.Warnings == 0, "Shared indicators and absent language controls remain in their normal waiting states.");
        Sample(shared with { Requested = 48, Found = 48 | 256, Hidden = 256 }, "100.2", 4);
        Check(monitor.Warnings == (48 | 256), "Persistent hide and force-show mismatches are tracked independently.");
        Sample(applied, "100.2");
        for (int i = 0; i < 4; i++)
        {
            now += 10_000;
            monitor.Observe(missing, tick, now, controller, "101.1");
        }
        Check(monitor.ConnectionWarning && monitor.Warnings == 0, "Frozen taskbar data raises a connection warning only.");
        Sample(applied, "100.2");
        Check(!monitor.ConnectionWarning, "A fresh healthy taskbar heartbeat clears the connection warning.");
        controller.SetSystemIconVisibility(0, 0);
        Check(new Controller(controller.SettingsFolder).Saved.SystemIconBuilds.Count == 0,
            "Removed system preferences leave no build history for later unrelated preferences.");
    }

    static void TestSystemVisibilityPreferences(string folder, List<string> checks)
    {
        void Check(bool passed, string message)
        {
            if (!passed) throw new IOException(message);
            checks.Add(message);
        }
        var preferences = new Controller(Path.Combine(folder, "visibility-preferences"));
        Check(preferences.Saved.ForcedShownSystemIcons == 0, "Existing settings default force show to off.");
        preferences.SetSystemIconVisibility(256, 512);
        var reloaded = new Controller(preferences.SettingsFolder);
        Check(reloaded.Saved.HiddenSystemIcons == 256 && reloaded.Saved.ForcedShownSystemIcons == 512,
            "Hide and force-show selections persist independently for the two language controls.");
        foreach (var (hidden, forced) in new[] { (256, 256), (0, 1), (0, 4096), (4096, 0) })
        {
            bool rejected = false;
            try { preferences.SetSystemIconVisibility(hidden, forced); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected && preferences.Saved.HiddenSystemIcons == 256 && preferences.Saved.ForcedShownSystemIcons == 512,
                $"Settings API rejects invalid visibility pair {hidden}/{forced} without mutation.");
            rejected = false;
            try { using var invalid = new SystemIconSession(initialMask: hidden, initialForcedShown: forced); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, $"Session API rejects invalid visibility pair {hidden}/{forced} before attaching to Explorer.");
        }
        preferences.SetHiddenSystemIcons(0);
        Check(preferences.Saved.ForcedShownSystemIcons == 512, "Clearing hide preferences preserves force-show selections.");
        Directory.CreateDirectory(Path.Combine(preferences.SettingsFolder, "settings.json.tmp"));
        try
        {
            bool rejected = false;
            try { preferences.SetSystemIconVisibility(512, 256); }
            catch (IOException) { rejected = true; }
            catch (UnauthorizedAccessException) { rejected = true; }
            reloaded = new Controller(preferences.SettingsFolder);
            Check(rejected && preferences.Saved.HiddenSystemIcons == 0 && preferences.Saved.ForcedShownSystemIcons == 512 &&
                reloaded.Saved.HiddenSystemIcons == 0 && reloaded.Saved.ForcedShownSystemIcons == 512,
                "Failed settings save restores both visibility masks in memory and on disk.");
        }
        finally { Directory.Delete(Path.Combine(preferences.SettingsFolder, "settings.json.tmp")); }
        preferences.Saved.HiddenSystemIcons = 256;
        preferences.Saved.ForcedShownSystemIcons = SystemIconCatalog.All;
        preferences.Save();
        reloaded = new Controller(preferences.SettingsFolder);
        Check(reloaded.Saved.HiddenSystemIcons == 256 && reloaded.Saved.ForcedShownSystemIcons == 512,
            "Settings loading removes unsupported force-show bits and resolves overlap in favor of hiding.");
        using var form = new MainForm(reloaded, initialize: false);
        Check(DashboardField<int>(form, "systemIconsRequested") == 256 && DashboardField<int>(form, "systemIconsForcedShown") == 512,
            "New windows initialize both saved visibility preferences for background enforcement.");
        using var mapping = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(null, SystemIconSession.MappingSize);
        using var view = mapping.CreateViewAccessor();
        const int offset = SystemIconSession.LanguageTraceOffset;
        Check(SystemIconSession.ReadLanguageTrace(view) == "", "Unpublished language diagnostic history is ignored.");
        byte[] trace = System.Text.Encoding.Unicode.GetBytes("force=512 found=0\nremoved\0");
        view.WriteArray(offset + 4, trace, 0, trace.Length);
        view.Write(offset, 1);
        Check(SystemIconSession.ReadLanguageTrace(view) == "", "In-progress language diagnostic history is ignored.");
        view.Write(offset, 2);
        Check(SystemIconSession.ReadLanguageTrace(view) == "force=512 found=0\nremoved", "Coherent language diagnostic history crosses the native/managed layout.");
    }
}
