using System.Reflection;
using System.Runtime.InteropServices;

namespace ZantasStudio;

/// <summary>
/// Zantas Studio starts the Mount Zantas window and puts the Topo editor inside it (the Topo page of the main
/// menu opens <see cref="EditorPage"/> instead of launching a separate Topo.exe).
///   ZantasStudio.exe                      the merged app
///   ZantasStudio.exe --map x.bin [--room r] opens straight into the editor
///   ZantasStudio.exe --topo &lt;args&gt;          Topo's own command line (selftest, --world, --mcp, ...)
///   ZantasStudio.exe --zantas &lt;args&gt;        Mount Zantas's own command line (--selftest, --shot, ...)
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--topo") return RunOther(typeof(CELMapViewer.MainForm), args[1..]);
        if (args.Length > 0 && args[0] == "--zantas") return RunOther(typeof(MountZantas.MainForm), args[1..]);

        string? map = null, room = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--map" && i + 1 < args.Length) map = args[++i];
            else if (args[i] == "--room" && i + 1 < args.Length) room = args[++i];
            else if (map == null && args[i].EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) map = args[i];
        }

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowError(e.Exception);

        // GameBanana 1-Click link (Options > 1-Click installs registered this exe for everest: links).
        if (MountZantas.OneClickForm.TryRun(args)) return 0;

        // Topo's theme, applied only to Topo's own windows (Mount Zantas keeps its look).
        CELMapViewer.Themes.Select(CELMapViewer.AppSettings.Load().Theme);
        TopoThemeHook.Install();

        var splash = new MountZantas.SplashForm("Starting Zantas Studio...");
        splash.Show();
        Application.DoEvents();
        var main = new MountZantas.MainForm { Text = "Zantas Studio" };
        Shell.Attach(main);
        main.Shown += async (_, _) =>
        {
            await Task.Delay(600);
            splash.Close();
            main.Activate();
            if (map != null) Shell.OpenEditor(main, map, room);
        };
        Application.Run(main);
        return 0;
    }

    /// <summary>Runs the original Main of Topo or Mount Zantas (both are private), for their command lines.</summary>
    private static int RunOther(Type inAssemblyNamespace, string[] args)
    {
        var program = inAssemblyNamespace.Assembly.GetType(inAssemblyNamespace.Namespace + ".Program")
                      ?? throw new InvalidOperationException("Program class not found for " + inAssemblyNamespace.Namespace);
        var entry = program.GetMethod("Main", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        try
        {
            return entry.Invoke(null, new object[] { args }) is int code ? code : 0;
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfoThrow(ex.InnerException);
            throw;
        }
    }

    private static void ExceptionDispatchInfoThrow(Exception ex) =>
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex).Throw();

    private static bool _showingError;
    private static void ShowError(Exception ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZantasStudio");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "error.log"), $"[{DateTime.Now:s}] {ex}\r\n\r\n");
        }
        catch { }
        if (_showingError) return;
        _showingError = true;
        MessageBox.Show("Something went wrong, but Zantas Studio is still running.\r\n\r\n" + ex.Message +
                        "\r\n\r\nDetails were saved to %LOCALAPPDATA%\\ZantasStudio\\error.log.", "Zantas Studio",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
        _showingError = false;
    }
}

/// <summary>
/// Themes Topo's windows (its dialogs and the embedded editor) with Topo's theme when they first activate, the way
/// Topo's ThemeApplier.Install does, but leaves Mount Zantas's windows alone.
/// </summary>
internal static class TopoThemeHook
{
    private const int WH_CBT = 5, HCBT_ACTIVATE = 5;
    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    private static HookProc? _proc;
    private static IntPtr _hook;
    private static readonly HashSet<Form> Done = new();

    public static void Install()
    {
        _proc = Proc;
        _hook = SetWindowsHookEx(WH_CBT, _proc, IntPtr.Zero, GetCurrentThreadId());
    }

    public static void Apply(Form f)
    {
        if (!Done.Add(f)) return;
        f.Disposed += (_, _) => Done.Remove(f);
        try { CELMapViewer.ThemeApplier.Apply(f); } catch { }
    }

    private static IntPtr Proc(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code == HCBT_ACTIVATE && Control.FromHandle(wParam) is Form f && f.GetType().Namespace == "CELMapViewer")
            Apply(f);
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
