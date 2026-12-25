// HPEngine Launcher (Windows/Linux). Finds HPEngine and HP1Setup in the HPEngine/ folder next to itself; the game data lives in the data folder
// (hpengine/packaging/DataLocation.cs: the per-user directory of Logic.cs DataDir unless the player chose another or portable mode), so nothing needs admin rights; unpacked into a game folder, that game is used (DataDir.OwnGame). Built by hpengine/packaging/make_launcher.sh.
using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace HPEngine.Launcher;

public sealed class App : Application
{
    public override void Initialize() { RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark; Styles.Add(new FluentTheme()); }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
        {
            var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
            // Where the data lives (issue #28, hpengine/packaging/DataLocation.cs): portable.txt next to the Launcher, else the folder
            // the player chose, else the per-user folder. A folder that cannot be used (its drive is not connected) is said, never replaced.
            var defaultRoot = Path.GetDirectoryName(DataDir.Game(DataDir.Current, Environment.GetEnvironmentVariable, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
            foreach (string l in HPEngine.Packaging.DataLocation.Recover(exeDir, defaultRoot)) Console.Error.WriteLine(l);   // a move that was killed: settled before the folder is used
            var location = HPEngine.Packaging.DataLocation.Resolve(exeDir, defaultRoot);
            if (location.Problem != null) { d.MainWindow = new DataProblemWindow(location, exeDir, defaultRoot); base.OnFrameworkInitializationCompleted(); return; }
            var w = new MainWindow(Path.Combine(location.Root, "game"), exeDir, Program.Version, true, location, defaultRoot);
            w.StartSlideshow();   // the framed shot advances (Shots)
            w.StartGamepad();   // the SDL3 library beside the engine (Gamepad.cs); none: mouse and keyboard only
            d.MainWindow = w;
        }
        base.OnFrameworkInitializationCompleted();
    }
}

public static class Program
{
    // launcher/VERSION through the assembly version ("0.1.0-beta"; the SDK appends "+<commit>", ignored by the comparison).
    public static string Version => (typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0").Split('+')[0];

    // The release public key pinned in at build time (make_launcher.sh, HPENGINE_UPDATE_KEY); null: this build cannot self-update.
    public static byte[] UpdateKey => typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(m => m.Key == "HPEngineUpdateKey")?.Value is string k ? Convert.FromBase64String(k) : null;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--version") { Console.WriteLine(Version); return 0; }
        if (args.Length == 5 && args[0] == "--apply-update") return SelfUpdate.Helper(args);   // pid, install dir, stage, launcher name (a copy of this exe in temp)
        PortableTemp(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, Environment.SetEnvironmentVariable);
        SelfUpdate.CleanHelpers(Path.GetTempPath(), DateTime.UtcNow);   // the helper copies earlier updates left in temp
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Portable mode (issue #28) writes nothing to the PC's profile: the temporary files of this process and of the ones it
    // starts (the update's download, helper copy and log, HP1Setup's and the engine's scratch folders) go to PortableData/Temp
    // through the variables Path.GetTempPath reads. Returns that folder; null: not portable, or the folder cannot be made
    // (a write-protected drive: DataProblemWindow says so) and the system's temp stays. Not covered: what the single-file
    // host unpacks before this code runs (%TEMP%\.net on Windows).
    public static string PortableTemp(string exeDir, Action<string, string> setEnv)
    {
        if (!File.Exists(Path.Combine(exeDir, HPEngine.Packaging.DataLocation.PortableMarker))) return null;
        string dir = Path.Combine(HPEngine.Packaging.DataLocation.PortableRoot(exeDir), "Temp");
        try { Directory.CreateDirectory(dir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        foreach (string v in OperatingSystem.IsWindows() ? new[] { "TMP", "TEMP" } : new[] { "TMPDIR" }) setEnv(v, dir);
        return dir;
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();
}
