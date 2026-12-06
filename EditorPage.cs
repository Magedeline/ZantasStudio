using MountZantas;
using TopoEditor = CELMapViewer.MainForm;

namespace ZantasStudio;

/// <summary>Wires the Topo editor into the Mount Zantas window.</summary>
internal static class Shell
{
    private static EditorPage? _page;

    public static void Attach(MountZantas.MainForm main)
    {
        // Mount Zantas's main menu opens its Topo page (which launches Topo.exe); swap it for the embedded editor.
        var host = main.Controls.OfType<Panel>().First(p => p.Dock == DockStyle.Fill);
        host.ControlAdded += (_, e) =>
        {
            if (e.Control is TopoPage) main.BeginInvoke(() => main.Show(Page(main), "Topo editor"));
        };

        // Child forms get no FormClosing of their own when the window closes: ask the editor first (unsaved changes).
        main.FormClosing += (_, e) =>
        {
            if (_page != null && !_page.CloseEditor()) e.Cancel = true;
        };
    }

    private static EditorPage Page(MountZantas.MainForm main) => _page is { IsDisposed: false } p ? p : _page = new EditorPage(main);

    public static void OpenEditor(MountZantas.MainForm main, string? map, string? room = null)
    {
        var page = Page(main);
        main.Show(page, "Topo editor");
        page.Open(map, room);
    }
}

/// <summary>
/// The Topo editor as a Mount Zantas page: Topo's main window hosted as a child form (its menus, panels and the
/// MonoGame map canvas), plus Mount Zantas's map picker, which can open any map, including maps inside mod zips.
/// The page is kept alive while you visit other pages, so the open map and undo history stay.
/// </summary>
internal sealed class EditorPage : MountZantas.Page
{
    private readonly Panel _editorHost = new() { Dock = DockStyle.Fill };
    private readonly Panel _side = new() { Dock = DockStyle.Left, Width = 480, Visible = false };
    private readonly Label _status = Ui.Lbl("", 9.5f, false, Brand.Dim);
    private TopoEditor? _editor;

    public EditorPage(MountZantas.MainForm app) : base(app)
    {
        Padding = new Padding(0);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(6, 4, 6, 0), BackColor = Brand.Panel };
        bar.Controls.Add(Ui.Btn("Maps in mods…", () => _side.Visible = !_side.Visible, 150, 30));
        bar.Controls.Add(Ui.Btn("New editor window", () => Open(null, null, reuse: false), 170, 30));
        _status.AutoSize = true;
        _status.Margin = new Padding(12, 8, 0, 0);
        bar.Controls.Add(_status);

        _side.Controls.Add(new MapPanel(App, "Topo", map => Open(map, null)) { Dock = DockStyle.Fill });

        Controls.Add(_editorHost);
        Controls.Add(_side);
        Controls.Add(bar);
        Open(null, null);
    }

    /// <summary>Opens <paramref name="map"/> in the editor (a fresh editor; the current one is closed first and may ask to save).</summary>
    public void Open(string? map, string? room, bool reuse = true)
    {
        if (!reuse)
        {
            // A second editor in its own top-level window, like running Topo twice.
            var f = MakeEditor(map, room);
            f.Show();
            return;
        }
        if (_editor != null && !CloseEditor()) return;
        var ed = MakeEditor(map, room);
        ed.TopLevel = false;
        ed.FormBorderStyle = FormBorderStyle.None;
        ed.Dock = DockStyle.Fill;
        ed.Disposed += (_, _) => { if (_editor == ed) { _editor = null; ShowEmpty(); } };
        _editorHost.Controls.Clear();
        _editorHost.Controls.Add(ed);
        _editor = ed;
        TopoThemeHook.Apply(ed);
        ed.Show();
        UpdateStatus();
    }

    private TopoEditor MakeEditor(string? map, string? room)
    {
        // Topo finds the game through CELESTE_DIR first; point it at the install selected in Mount Zantas.
        if (Inst?.Path is { Length: > 0 } dir) Environment.SetEnvironmentVariable("CELESTE_DIR", dir);
        return new TopoEditor(map, room);
    }

    /// <summary>Closes the embedded editor; false when the user cancelled (unsaved changes).</summary>
    public bool CloseEditor()
    {
        if (_editor is not { IsDisposed: false } ed) return true;
        ed.Close();
        return ed.IsDisposed;
    }

    private void ShowEmpty()
    {
        if (IsDisposed) return;
        _editorHost.Controls.Clear();
        var reopen = Ui.Btn("Open the editor", () => Open(null, null), 220, 44);
        reopen.Location = new Point(24, 24);
        _editorHost.Controls.Add(reopen);
    }

    private void UpdateStatus()
    {
        _status.Text = "Celeste install: " + (Inst?.Name ?? "none selected") + GpuState();
    }

    private string GpuState()
    {
        var canvas = FindCanvas(_editor);
        if (canvas == null) return "";
        if (!canvas.IsHandleCreated) { canvas.HandleCreated += (_, _) => UpdateStatus(); return ""; }
        return canvas.GpuReady ? "    Map canvas: MonoGame (DirectX 11)" : "    Map canvas: GDI+ (" + canvas.GpuError + ")";
    }

    private static CELMapViewer.MapCanvas? FindCanvas(Control? c)
    {
        if (c == null) return null;
        if (c is CELMapViewer.MapCanvas m) return m;
        foreach (Control child in c.Controls)
            if (FindCanvas(child) is { } found) return found;
        return null;
    }
}
