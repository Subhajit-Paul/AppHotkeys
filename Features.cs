using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Features
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    internal static string Foreground()
    {
        int pid;
        GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        try { using (var p = Process.GetProcessById(pid)) return p.ProcessName + ".exe"; }
        catch { return ""; }
    }
    internal static bool Focus(string target)
    {
        if (target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = shell.CreateShortcut(target);
            try { if (!string.IsNullOrEmpty(link.Arguments)) return false; target = link.TargetPath; }
            finally { Marshal.ReleaseComObject(link); Marshal.ReleaseComObject(shell); }
        }
        if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(target)))
            using (p) try {
                var h = p.MainWindowHandle;
                if (h == IntPtr.Zero || !string.Equals(p.MainModule.FileName, target, StringComparison.OrdinalIgnoreCase)) continue;
                if (IsIconic(h)) ShowWindowAsync(h, 9);
                return SetForegroundWindow(h);
            } catch { }
        return false;
    }
    internal const string PackagedPrefix = @"shell:AppsFolder\";

    internal static string AppSource(Binding b)
    {
        string path = b.Target ?? "";
        if (path.StartsWith(PackagedPrefix, StringComparison.OrdinalIgnoreCase)) return "Windows app";
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return "Desktop app";
        string parent = Path.GetFileName(Path.GetDirectoryName(path));
        return string.Equals(parent, "Programs", StringComparison.OrdinalIgnoreCase) ? "Start menu" : "Start menu   /   " + parent;
    }

    internal static IEnumerable<Binding> Apps()
    {
        var paths = new List<string>();
        foreach (var root in new[]{ Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
        {
            var dirs = new Stack<string>();
            dirs.Push(Environment.GetFolderPath(root));
            while (dirs.Count > 0)
                try {
                    var dir = dirs.Pop();
                    paths.AddRange(Directory.GetFiles(dir, "*.lnk"));
                    foreach (var sub in Directory.GetDirectories(dir))
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0) dirs.Push(sub);
                } catch (UnauthorizedAccessException) { } catch (IOException) { }
        }
        foreach (var p in Process.GetProcesses())
            using (p) try { if (p.MainWindowHandle != IntPtr.Zero) paths.Add(p.MainModule.FileName); } catch { }
        var apps = paths.Distinct(StringComparer.OrdinalIgnoreCase).Select(path => new Binding { Target = path }).ToList();
        // Packaged applications may have no .lnk file in either Start menu directory.
        dynamic shell = null, folder = null, entries = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            folder = shell.NameSpace("shell:AppsFolder");
            if (folder != null)
            {
                entries = folder.Items();
                for (int i = 0; i < entries.Count; i++)
                {
                    dynamic item = entries.Item(i);
                    try
                    {
                        string id = item.Path;
                        if (!string.IsNullOrEmpty(id) && id.Contains("!") && !Path.IsPathRooted(id))
                            apps.Add(new Binding { Name = item.Name, Target = PackagedPrefix + id });
                    }
                    finally { if (item != null) Marshal.ReleaseComObject(item); }
                }
            }
        }
        catch (COMException) { }
        finally
        {
            if (entries != null) Marshal.ReleaseComObject(entries);
            if (folder != null) Marshal.ReleaseComObject(folder);
            if (shell != null) Marshal.ReleaseComObject(shell);
        }
        return apps.OrderBy(b => b.Title, StringComparer.CurrentCultureIgnoreCase);
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr window, int message, IntPtr parameter, string text);
    internal static void SearchCue(TextBox box, string hint)
    {
        SendMessage(box.Handle, 0x1501, new IntPtr(1), hint);
    }

    internal static Binding Pick(Form owner, bool apps, IEnumerable<Binding> source, string title = null, string buttonText = null)
    {
        using (var f = new Form { Text = title ?? (apps ? "Find an app" : "Action palette"), StartPosition = FormStartPosition.CenterParent, Size = new Size(640, 490) })
        {
            LaunchStyle.Style(f);
            f.Padding = new Padding(18);
            var search = new TextBox { Dock = DockStyle.Top, AccessibleName = "Search" };
            var list = new ActionList { AccessibleName = apps ? "Installed apps" : "Saved actions" };
            var go = new Button { Text = buttonText ?? (apps ? "Choose app" : "Open"), Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
            LaunchStyle.ButtonStyle(go, true);
            var empty = new Label { Text = "No matching actions", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
            var items = source.Select(b => new ActionRow { Name = b.Title, Action = b,
                Detail = apps ? AppSource(b) : b.Group ? b.Members.Count + " actions" : b.Target, Shortcut = apps ? null : b.ToString() }).ToList();
            Action filter = delegate {
                list.BeginUpdate();
                list.Items.Clear();
                foreach (var row in items)
                    if ((row.Name + " " + row.Shortcut).IndexOf(search.Text, StringComparison.CurrentCultureIgnoreCase) >= 0) list.Items.Add(row);
                list.EndUpdate();
                bool found = list.Items.Count > 0;
                if (found) list.SelectedIndex = 0;
                go.Enabled = list.Visible = found;
                empty.Visible = !found;
            };
            filter();
            search.TextChanged += delegate { filter(); };
            search.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Down && list.Items.Count > 0) { list.Focus(); e.SuppressKeyPress = true; } };
            list.DoubleClick += delegate { go.PerformClick(); };
            var bar = new Panel { Dock = DockStyle.Top, Height = search.PreferredHeight + 12 };
            bar.Controls.Add(search);
            f.Controls.AddRange(new Control[]{ list, empty, bar, go });
            f.AcceptButton = go;
            f.Shown += delegate { SearchCue(search, apps ? "Search apps" : "Search saved actions"); search.Focus(); };
            return f.ShowDialog(owner) == DialogResult.OK && list.SelectedItem != null ? ((ActionRow)list.SelectedItem).Action : null;
        }
    }

    internal static Binding Record(Form owner, Action<Action<Binding>> setRecorder)
    {
        using (var f = new Form { Text = "Press a shortcut", ClientSize = new Size(470,100), StartPosition = FormStartPosition.CenterParent, KeyPreview = true })
        {
            LaunchStyle.Style(f);
            Binding result = null;
            f.Controls.Add(new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "Hold Ctrl, Alt, Shift or Win and press a key." });
            f.KeyDown += delegate(object sender, KeyEventArgs e) {
                var k = e.KeyCode;
                if (k == Keys.ControlKey || k == Keys.Menu || k == Keys.ShiftKey || k == Keys.LWin || k == Keys.RWin) return;
                uint flags = (uint)((e.Control?2:0) | (e.Alt?1:0) | (e.Shift?4:0) | ((GetAsyncKeyState(91)<0 || GetAsyncKeyState(92)<0)?8:0));
                e.SuppressKeyPress = true;
                if (flags != 0) { result = new Binding { Key = k, Modifiers = flags }; f.Close(); }
                else if (k == Keys.Escape) f.Close();
            };
            setRecorder(delegate(Binding chord) {
                result = chord;
                f.Close();
            });
            try { f.ShowDialog(owner); return result; }
            finally { setRecorder(null); }
        }
    }
}

internal sealed partial class HotkeyWindow
{
    // Documented desktop defaults; availability varies by Windows version and settings.
    internal static readonly Dictionary<int, Binding> WindowsDefaults = new[] {
        new Binding { Modifiers = 8, Key = Keys.A, Name = "Quick settings" },
        new Binding { Modifiers = 8, Key = Keys.B, Name = "Focus notification area" },
        new Binding { Modifiers = 8, Key = Keys.C, Name = "Copilot (depends on Windows settings)" },
        new Binding { Modifiers = 8, Key = Keys.D, Name = "Show desktop" },
        new Binding { Modifiers = 8, Key = Keys.E, Name = "Open File Explorer" },
        new Binding { Modifiers = 8, Key = Keys.G, Name = "Game Bar" },
        new Binding { Modifiers = 8, Key = Keys.H, Name = "Voice typing" },
        new Binding { Modifiers = 8, Key = Keys.I, Name = "Settings" },
        new Binding { Modifiers = 8, Key = Keys.K, Name = "Cast" },
        new Binding { Modifiers = 8, Key = Keys.L, Name = "Lock computer" },
        new Binding { Modifiers = 8, Key = Keys.M, Name = "Minimize windows" },
        new Binding { Modifiers = 8, Key = Keys.N, Name = "Notification center" },
        new Binding { Modifiers = 8, Key = Keys.P, Name = "Projection settings" },
        new Binding { Modifiers = 8, Key = Keys.R, Name = "Run dialog" },
        new Binding { Modifiers = 8, Key = Keys.S, Name = "Windows Search" },
        new Binding { Modifiers = 8, Key = Keys.T, Name = "Cycle taskbar apps" },
        new Binding { Modifiers = 8, Key = Keys.U, Name = "Accessibility settings" },
        new Binding { Modifiers = 8, Key = Keys.V, Name = "Clipboard history" },
        new Binding { Modifiers = 8, Key = Keys.W, Name = "Widgets" },
        new Binding { Modifiers = 8, Key = Keys.X, Name = "Quick Link menu" },
        new Binding { Modifiers = 8, Key = Keys.Z, Name = "Snap layouts" },
        new Binding { Modifiers = 8, Key = Keys.Tab, Name = "Task View" },
        new Binding { Modifiers = 8, Key = Keys.Up, Name = "Maximize window" },
        new Binding { Modifiers = 8, Key = Keys.Down, Name = "Restore or minimize window" },
        new Binding { Modifiers = 8, Key = Keys.Left, Name = "Snap window left" },
        new Binding { Modifiers = 8, Key = Keys.Right, Name = "Snap window right" },
        new Binding { Modifiers = 8, Key = Keys.Space, Name = "Change input language" },
        new Binding { Modifiers = 8, Key = Keys.OemPeriod, Name = "Emoji panel" },
        new Binding { Modifiers = 12, Key = Keys.S, Name = "Screen snipping" },
        new Binding { Modifiers = 12, Key = Keys.M, Name = "Restore minimized windows" },
        new Binding { Modifiers = 10, Key = Keys.D, Name = "New virtual desktop" },
        new Binding { Modifiers = 10, Key = Keys.F4, Name = "Close virtual desktop" },
        new Binding { Modifiers = 10, Key = Keys.Left, Name = "Previous virtual desktop" },
        new Binding { Modifiers = 10, Key = Keys.Right, Name = "Next virtual desktop" },
        new Binding { Modifiers = 1, Key = Keys.Tab, Name = "Switch apps" },
        new Binding { Modifiers = 5, Key = Keys.Tab, Name = "Switch apps in reverse" },
        new Binding { Modifiers = 1, Key = Keys.F4, Name = "Close active window" },
        new Binding { Modifiers = 2, Key = Keys.Escape, Name = "Start menu" },
        new Binding { Modifiers = 6, Key = Keys.Escape, Name = "Task Manager" },
        new Binding { Modifiers = 3, Key = Keys.Delete, Name = "Windows security screen" },
        new Binding { Modifiers = 8, Key = Keys.D0, Name = "Open taskbar app 10" },
        new Binding { Modifiers = 8, Key = Keys.D1, Name = "Open taskbar app 1" },
        new Binding { Modifiers = 8, Key = Keys.D2, Name = "Open taskbar app 2" },
        new Binding { Modifiers = 8, Key = Keys.D3, Name = "Open taskbar app 3" },
        new Binding { Modifiers = 8, Key = Keys.D4, Name = "Open taskbar app 4" },
        new Binding { Modifiers = 8, Key = Keys.D5, Name = "Open taskbar app 5" },
        new Binding { Modifiers = 8, Key = Keys.D6, Name = "Open taskbar app 6" },
        new Binding { Modifiers = 8, Key = Keys.D7, Name = "Open taskbar app 7" },
        new Binding { Modifiers = 8, Key = Keys.D8, Name = "Open taskbar app 8" },
        new Binding { Modifiers = 8, Key = Keys.D9, Name = "Open taskbar app 9" },
        new Binding { Modifiers = 4, Key = Keys.Delete, Name = "Delete without Recycle Bin" },
        new Binding { Modifiers = 4, Key = Keys.F10, Name = "Context menu" },
        new Binding { Modifiers = 4, Key = Keys.Tab, Name = "Previous control" },
        new Binding { Modifiers = 4, Key = Keys.Left, Name = "Extend selection left" },
        new Binding { Modifiers = 4, Key = Keys.Right, Name = "Extend selection right" },
        new Binding { Modifiers = 4, Key = Keys.Home, Name = "Select to start of line" },
        new Binding { Modifiers = 4, Key = Keys.End, Name = "Select to end of line" },
        new Binding { Modifiers = 1, Key = Keys.Escape, Name = "Cycle open windows" },
        new Binding { Modifiers = 1, Key = Keys.Space, Name = "Window menu" },
        new Binding { Modifiers = 1, Key = Keys.Enter, Name = "Item properties" },
        new Binding { Modifiers = 1, Key = Keys.Left, Name = "Go back" },
        new Binding { Modifiers = 1, Key = Keys.Right, Name = "Go forward" },
        new Binding { Modifiers = 1, Key = Keys.PrintScreen, Name = "Copy active window image" },
        new Binding { Modifiers = 2, Key = Keys.A, Name = "Select all" },
        new Binding { Modifiers = 2, Key = Keys.C, Name = "Copy" },
        new Binding { Modifiers = 2, Key = Keys.V, Name = "Paste" },
        new Binding { Modifiers = 2, Key = Keys.X, Name = "Cut" },
        new Binding { Modifiers = 2, Key = Keys.Z, Name = "Undo" },
        new Binding { Modifiers = 2, Key = Keys.Y, Name = "Redo" },
        new Binding { Modifiers = 2, Key = Keys.F, Name = "Find" },
        new Binding { Modifiers = 2, Key = Keys.S, Name = "Save document" },
        new Binding { Modifiers = 2, Key = Keys.P, Name = "Print" },
        new Binding { Modifiers = 2, Key = Keys.N, Name = "New document or window" },
        new Binding { Modifiers = 2, Key = Keys.O, Name = "Open document" },
        new Binding { Modifiers = 2, Key = Keys.W, Name = "Close tab or document" },
        new Binding { Modifiers = 2, Key = Keys.T, Name = "New tab" },
        new Binding { Modifiers = 2, Key = Keys.Tab, Name = "Next tab" },
        new Binding { Modifiers = 6, Key = Keys.Tab, Name = "Previous tab" },
        new Binding { Modifiers = 6, Key = Keys.N, Name = "New folder in File Explorer" },
        new Binding { Modifiers = 3, Key = Keys.Tab, Name = "Show app switcher" },
        new Binding { Modifiers = 10, Key = Keys.O, Name = "On-screen keyboard" },
        new Binding { Modifiers = 9, Key = Keys.R, Name = "Start or stop game recording" },
        new Binding { Modifiers = 12, Key = Keys.Left, Name = "Move window to previous monitor" },
        new Binding { Modifiers = 12, Key = Keys.Right, Name = "Move window to next monitor" },
        new Binding { Modifiers = 14, Key = Keys.B, Name = "Refresh graphics driver" },
    }.ToDictionary(Code);

    // Windows can reserve new Win-key combinations independently of our reference catalog.
    internal static bool UsesKeyboardHook(int id)
    {
        return (id & (8 << 8)) != 0 || WindowsDefaults.ContainsKey(id);
    }

    internal static bool Protected(int id)
    {
        return id == ((8 << 8) | (int)Keys.L) || id == ((3 << 8) | (int)Keys.Delete);
    }
    delegate IntPtr KeyboardProc(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int type, KeyboardProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Auto)] static extern IntPtr GetModuleHandle(string module);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    IntPtr keyboardHook;
    KeyboardProc keyboardCallback;
    Action<Binding> recordChord;
    readonly HashSet<int> heldKeys = new HashSet<int>();
    void SetKeyboardHook(bool needed)
    {
        if (needed && keyboardHook == IntPtr.Zero)
        {
            keyboardCallback = OnKeyboard;
            keyboardHook = SetWindowsHookEx(13, keyboardCallback, GetModuleHandle(null), 0);
        }
        else if (!needed && keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(keyboardHook);
            keyboardHook = IntPtr.Zero;
            heldKeys.Clear();
        }
    }

    IntPtr OnKeyboard(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            int key = Marshal.ReadInt32(data);
            bool down = message.ToInt32() == 0x100 || message.ToInt32() == 0x104;
            if (heldKeys.Contains(key))
            {
                if (!down) heldKeys.Remove(key);
                return new IntPtr(1);
            }
            if (down && key != 0xE8 && key != 91 && key != 92 && (key < 160 || key > 165) && (key < 16 || key > 18))
            {
                uint mods = (uint)((GetAsyncKeyState(18)<0 ? 1 : 0) | (GetAsyncKeyState(17)<0 ? 2 : 0) |
                    (GetAsyncKeyState(16)<0 ? 4 : 0) | (GetAsyncKeyState(91)<0 || GetAsyncKeyState(92)<0 ? 8 : 0));
                int id = ((int)mods << 8) | key;
                Action action = null;
                if (mods != 0 && !Protected(id))
                {
                    var capture = recordChord;
                    if (capture != null) action = delegate { capture(new Binding { Key = (Keys)key, Modifiers = mods }); };
                    else if (!recording && !Paused && Enabled && UsesKeyboardHook(id))
                    {
                        var matches = bindings.Where(b => Code(b) == id);
                        var scoped = matches.Any(b => !string.IsNullOrEmpty(b.Scope)) ? Features.Foreground() : "";
                        var match = matches.Where(b => Scoped(b, scoped)).OrderByDescending(b => !string.IsNullOrEmpty(b.Scope)).FirstOrDefault();
                        if (match != null) action = delegate { Run(match); };
                    }
                }
                if (action != null)
                {
                    heldKeys.Add(key);
                    if ((mods & 9) != 0)
                    {
                        keybd_event(0xE8, 0, 0, UIntPtr.Zero);
                        keybd_event(0xE8, 0, 2, UIntPtr.Zero);
                    }
                    BeginInvoke(action);
                    return new IntPtr(1);
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }
    readonly Timer watcher = new Timer { Interval = 250 };
    readonly HashSet<int> registered = new HashSet<int>();
    DateTime until;
    string foreground;
    bool paletteOpen;
    bool Paused { get { return until > DateTime.UtcNow; } }
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    bool Startup { get { using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) return key != null && key.GetValue("AppHotkeys") != null; } }
    void ToggleStartup()
    {
        try { bool enabled = Startup; using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            if (enabled) key.DeleteValue("AppHotkeys", false); else key.SetValue("AppHotkeys", "\"" + Application.ExecutablePath + "\" --tray"); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
    }
    static void Normalize(List<Binding> items)
    {
        foreach (var b in items) if (string.IsNullOrEmpty(b.Uid)) b.Uid = Guid.NewGuid().ToString();
        if (!items.Any(b => b.Palette)) items.Add(new Binding { Uid = "palette", Palette = true, Key = Keys.Space, Modifiers = 3 });
    }
    static bool Scoped(Binding b, string app) { return string.IsNullOrEmpty(b.Scope) || string.Equals(b.Scope, app, StringComparison.OrdinalIgnoreCase); }
    static int Code(Binding b) { return ((int)b.Modifiers << 8) | (int)b.Key; }
    void Sync()
    {
        foreground = Features.Foreground();
        var desired = new HashSet<int>(bindings.Where(b => !recording && !Paused && b.Key != Keys.None && Scoped(b, foreground)).Select(Code));
        SetKeyboardHook(recording || desired.Any(id => UsesKeyboardHook(id) && !Protected(id)));
        desired.RemoveWhere(UsesKeyboardHook);
        foreach (var id in registered.Except(desired).ToArray()) { UnregisterHotKey(Handle,id); registered.Remove(id); }
        foreach (var id in desired.Except(registered).ToArray())
            if (RegisterHotKey(Handle,id,(uint)(id >> 8) | NoRepeat,(uint)(id & 255))) registered.Add(id);
        foreach (var b in bindings) { b.Id = Code(b); b.Active = Scoped(b, foreground) && (UsesKeyboardHook(b.Id) ? !Protected(b.Id) && !Paused && !recording && keyboardHook != IntPtr.Zero : registered.Contains(b.Id)); }
        tray.Icon = Paused ? SystemIcons.Warning : Icon;
        tray.Text = Paused ? "Windows Quick Launch (paused)" : "Windows Quick Launch";
    }
    bool recording;
    internal bool HasAssignments { get { return WindowsDefaults.Count > 0; } }
    internal IEnumerable<Binding> Owners(Binding candidate, Binding old)
    {
        return bindings.Where(x => x != old && candidate.SharesAssignment(x));
    }
    internal Binding RecordChord(Form editor)
    {
        recording = true;
        try { Sync(); return Features.Record(editor, callback => recordChord = callback); }
        finally { recording = false; Sync(); }
    }
    internal bool CanRegister(Binding b)
    {
        if (b.Key == Keys.None) return true;
        if (Protected(Code(b))) return false;
        if (UsesKeyboardHook(Code(b)))
        {
            bool temporary = keyboardHook == IntPtr.Zero;
            SetKeyboardHook(true);
            bool available = keyboardHook != IntPtr.Zero;
            if (temporary) SetKeyboardHook(false);
            return available;
        }
        if (registered.Contains(Code(b))) return true;
        if (!RegisterHotKey(Handle, 0x5000,b.Modifiers | NoRepeat,(uint)b.Key)) return false;
        UnregisterHotKey(Handle, 0x5000); return true;
    }
    internal Binding Suggest(Binding current, Binding old)
    {
        var suggestion = new Binding { Key = current.Key, Scope = current.Scope };
        foreach (uint flags in new uint[]{3,6,5,7,10,11,14})
        { suggestion.Modifiers = flags; if (!Owners(suggestion,old).Any() && CanRegister(suggestion)) return suggestion; }
        return null;
    }
    static bool Missing(Binding b)
    {
        if (b.Group || b.Palette || string.IsNullOrEmpty(b.Target)) return false;
        string path = Environment.ExpandEnvironmentVariables(b.Target);
        return Path.IsPathRooted(path) && !File.Exists(path) && !Directory.Exists(path);
    }
    string Status(Binding b)
    {
        if (Missing(b)) return "Missing target";
        if (Paused) return "Paused";
        if (b.Key == Keys.None) return "Palette only";
        if (!Scoped(b,foreground)) return "Waiting for app";
        return b.Active ? "Active" : "Unavailable";
    }
    void Pause(TimeSpan span)
    {
        until = span == TimeSpan.MaxValue ? DateTime.MaxValue : DateTime.UtcNow.Add(span);
        Sync(); RefreshList();
    }
    void Setup(TableLayoutPanel rail)
    {
        var more = new Button { Text = "More actions", Dock = DockStyle.Fill };
        LaunchStyle.ButtonStyle(more, false);
        var menu = new ContextMenuStrip { Font = LaunchStyle.Body };
        menu.Items.Add("Open palette",null,delegate { Palette(); });
        menu.Items.Add("Create launch group",null,delegate { CreateGroup(); });
        var repair = menu.Items.Add("Locate missing file",null,delegate { Repair(Selected); });
        var start = menu.Items.Add("Start with Windows",null,delegate { ToggleStartup(); }) as ToolStripMenuItem;
        menu.Items.Add("Retry unavailable shortcuts",null,delegate { Sync(); RefreshList(); });
        menu.Items.Add("Hide to tray",null,delegate { Hide(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Export assignments",null,delegate { Backup(false); });
        menu.Items.Add("Import assignments",null,delegate { Backup(true); });
        menu.Opening += delegate { repair.Enabled = !browsing && Selected != null && Missing(Selected); start.Checked = Startup; };
        more.Click += delegate { menu.Show(more,0,more.Height); }; rail.Controls.Add(more, 0, 5);
        trayMenu.Items.Add("Open palette",null,delegate { Palette(); });
        trayMenu.Items.Add("Pause for 15 minutes",null,delegate { Pause(TimeSpan.FromMinutes(15)); });
        trayMenu.Items.Add("Pause for one hour",null,delegate { Pause(TimeSpan.FromHours(1)); });
        trayMenu.Items.Add("Pause until resumed",null,delegate { Pause(TimeSpan.MaxValue); });
        trayMenu.Items.Add("Resume",null,delegate { Pause(TimeSpan.Zero); });
        watcher.Tick += delegate {
            if ((until != default(DateTime) && !Paused) || (bindings.Any(b => !string.IsNullOrEmpty(b.Scope)) && Features.Foreground() != foreground))
            { if (!Paused) until = default(DateTime); Sync(); RefreshList(); }
        };
        FormClosed += delegate { SetKeyboardHook(false); watcher.Dispose(); menu.Dispose(); };
    }
    void Palette()
    {
        if (paletteOpen) return;
        Binding selected;
        paletteOpen = true;
        try { selected = Features.Pick(this,false,bindings.Where(x => !x.Palette)); }
        finally { paletteOpen = false; }
        if (selected != null) Run(selected);
    }
    void Run(Binding b)
    {
        if (b.Palette) { BeginInvoke(new Action(Palette)); return; }
        if (b.Group) { foreach (var uid in b.Members) { var item = bindings.Find(x => x.Uid == uid && !x.Group && !x.Palette); if (item != null) Run(item); } return; }
        if (Missing(b)) { RestoreWindow(); Repair(b); return; }
        try {
            string path = Environment.ExpandEnvironmentVariables(b.Target);
            if (path.StartsWith(Features.PackagedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                using (Process.Start("explorer.exe", "\"" + path.Replace("\"", "") + "\"")) { }
                return;
            }
            if (!b.AlwaysLaunch && Features.Focus(path)) return;
            using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) { }
        } catch (Exception ex) { tray.ShowBalloonTip(5000,"Could not open action",ex.Message,ToolTipIcon.Error); }
    }
    void Repair(Binding b)
    {
        using (var picker = new OpenFileDialog { Title = "Locate " + b.Title })
        {
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            string previous = b.Target, name = b.Name;
            b.Name = b.Title; b.Target = picker.FileName;
            if (!Save(bindings)) { b.Target = previous; b.Name = name; }
            RefreshList();
        }
    }
    void CreateGroup()
    {
        var items = bindings.Where(x => !x.Group && !x.Palette).ToList();
        using (var f = new Form { Text = "Choose actions for group",StartPosition = FormStartPosition.CenterParent })
        {
            LaunchStyle.Style(f);
            f.ClientSize = new Size(520, 370);
            f.Padding = new Padding(16);
            var choices = new ActionList { AccessibleName = "Group members", SelectionMode = SelectionMode.MultiSimple };
            foreach (var item in items)
                choices.Items.Add(new ActionRow { Action = item, Name = item.Title, Detail = item.Target, Shortcut = item.ToString() });
            var next = new Button { Text = "Continue",Dock = DockStyle.Bottom,DialogResult = DialogResult.OK };
            LaunchStyle.ButtonStyle(next, true);
            f.Controls.AddRange(new Control[]{ choices,next });
            if (f.ShowDialog(this) != DialogResult.OK || choices.SelectedIndices.Count == 0) return;
            Edit(new Binding { Uid = Guid.NewGuid().ToString(), Name = "Launch group", Members = choices.SelectedIndices.Cast<int>().Select(i => items[i].Uid).ToList() },true);
        }
    }
    void Backup(bool import)
    {
        using (FileDialog picker = import ? (FileDialog)new OpenFileDialog() : new SaveFileDialog())
        {
            picker.Filter = "Windows Quick Launch backup|*.xml";
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            try {
                if (!import) { using (var stream = File.Create(picker.FileName)) Serializer.Serialize(stream,bindings); return; }
                List<Binding> incoming;
                using (var stream = File.OpenRead(picker.FileName)) incoming = (List<Binding>)Serializer.Deserialize(stream);
                Normalize(incoming);
                var merged = new List<Binding>(bindings);
                foreach (var b in incoming) {
                    if ((!b.Palette && !b.Group && string.IsNullOrWhiteSpace(b.Target)) || b.Modifiers > 15 || (int)b.Key < 0 || (int)b.Key > 255 || (b.Key != Keys.None && b.Modifiers == 0)) throw new InvalidDataException("Invalid action in backup.");
                    int i = merged.FindIndex(x => x.Uid == b.Uid || (x.Palette && b.Palette));
                    if (i < 0) merged.Add(b); else merged[i] = b;
                }
                var conflicts = new List<string>();
                var used = new List<Binding>();
                foreach (var b in merged.OrderBy(x => incoming.Contains(x))) {
                    if (b.Key != Keys.None && used.Any(x => x.Key == b.Key && x.Modifiers == b.Modifiers && string.Equals(x.Scope ?? "",b.Scope ?? "",StringComparison.OrdinalIgnoreCase)))
                    { conflicts.Add(b.Title); b.Key = Keys.None; b.Modifiers = 0; }
                    used.Add(b);
                }
                if (!Save(merged)) return;
                Sync(); RefreshList();
                var issues = merged.Where(b => Missing(b) || Status(b) == "Unavailable").Select(b => b.Title + " - " + Status(b)).Concat(conflicts.Select(x => x + " - conflicting shortcut, palette only")).ToArray();
                MessageBox.Show(this,issues.Length == 0 ? "Assignments imported." : string.Join(Environment.NewLine,issues),Text);
            } catch (Exception ex) { MessageBox.Show(this,ex.Message,Text); }
        }
    }
}
