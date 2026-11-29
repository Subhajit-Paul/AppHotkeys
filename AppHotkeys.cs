using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Serialization;

public class Binding
{
    public string Uid { get; set; }
    public string Name { get; set; }
    public string Scope { get; set; }
    public bool AlwaysLaunch { get; set; }
    public bool Palette { get; set; }
    public List<string> Members { get; set; }
    [XmlIgnore] public bool Group { get { return Members != null && Members.Count > 0; } }
    [XmlIgnore] public string Title { get { return !string.IsNullOrWhiteSpace(Name) ? Name : Palette ? "Action palette" : Friendly(Target); } }
    public static string Friendly(string target)
    {
        if (string.IsNullOrEmpty(target)) return "";
        Uri uri;
        if (Uri.TryCreate(target, UriKind.Absolute, out uri) && !uri.IsFile)
            return string.IsNullOrEmpty(uri.Host) ? target : uri.Host;
        return Path.GetFileNameWithoutExtension(target.TrimEnd('\\')) ?? target;
    }
    public string Target { get; set; }
    public uint Modifiers { get; set; }
    public Keys Key { get; set; }
    [XmlIgnore] public int Id { get; set; }
    [XmlIgnore] public bool Active { get; set; }

    public static readonly string[] ModifierNames = { "Ctrl", "Alt", "Shift", "Win" };
    public static readonly uint[] ModifierFlags = { 2, 1, 4, 8 };

    public static string KeyName(Keys key)
    {
        if (key >= Keys.D0 && key <= Keys.D9) return (key - Keys.D0).ToString();
        return key.ToString();
    }

    public override string ToString()
    {
        if (Key == Keys.None) return "Palette only";
        var parts = new List<string>();
        for (int i = 0; i < ModifierFlags.Length; i++)
            if ((Modifiers & ModifierFlags[i]) != 0) parts.Add(ModifierNames[i]);
        parts.Add(KeyName(Key));
        return string.Join(" + ", parts);
    }
}

internal static class LaunchStyle
{
    internal static readonly Font Body = new Font("Segoe UI", Math.Max(12f, SystemFonts.MessageBoxFont.SizeInPoints));
    internal static readonly Font Heading = new Font(Body.FontFamily, Body.Size + 8, FontStyle.Bold);
    internal static readonly Color Accent = SystemInformation.HighContrast ? SystemColors.Highlight : Color.FromArgb(64, 61, 147);

    internal static void Style(Form form)
    {
        form.AutoScaleDimensions = new SizeF(96, 96);
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.Font = Body;
        form.BackColor = SystemColors.Window;
        form.ForeColor = SystemColors.WindowText;
    }

    internal static void ButtonStyle(Button button, bool primary)
    {
        button.AutoSize = true;
        button.MinimumSize = new Size(80, 38);
        button.Padding = new Padding(8, 2, 8, 2);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = primary ? Accent : SystemColors.ControlDark;
        button.BackColor = primary ? Accent : SystemColors.Window;
        button.ForeColor = primary ? SystemColors.HighlightText : SystemColors.WindowText;
    }
}

internal sealed class Editor : Form
{
    private readonly TextBox target = new TextBox { Width = 325 };
    public Binding Value { get; private set; }

    public Editor(Binding old)
    {
        Text = old == null ? "Add shortcut" : "Edit shortcut";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        LaunchStyle.Style(this);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var panel = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(20), FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var browse = new Button { Text = "Browse…", AutoSize = true };
        browse.Click += delegate {
            using (var picker = new OpenFileDialog { Filter = "Apps and shortcuts|*.exe;*.lnk;*.appref-ms|All files|*.*" })
                if (picker.ShowDialog(this) == DialogResult.OK) target.Text = picker.FileName;
        };
        var name = new TextBox { Width = 325 };
        var scope = new TextBox { Width = 190 };
        var always = new CheckBox { Text = "Always launch a new instance", AutoSize = true };
        bool palette = old != null && old.Palette;
        var members = old != null && old.Group ? new List<string>(old.Members) : new List<string>();
        var find = new Button { Text = "Find app", AutoSize = true };
        find.Click += delegate {
            var app = Features.Pick(this, "Find an app", Features.Apps(), Binding.Friendly);
            if (app != null) target.Text = app;
        };
        if (!palette && members.Count == 0)
        {
            panel.Controls.Add(new Label { Text = "App, file, folder or website", AutoSize = true });
            panel.Controls.Add(Row(target, browse, find));
            AllowDrop = true;
            DragEnter += delegate(object sender, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += delegate(object sender, DragEventArgs e) { target.Text = ((string[])e.Data.GetData(DataFormats.FileDrop))[0]; };
        }
        if (!palette)
        {
            panel.Controls.Add(new Label { Text = "Name (optional)", AutoSize = true });
            panel.Controls.Add(name);
        }
        var chord = new Button { Width = 320 };
        Keys recorded = old == null ? Keys.None : old.Key;
        uint flags = old == null ? 0 : old.Modifiers;
        Action display = delegate { chord.Text = recorded == Keys.None ? "Record shortcut (optional)" : new Binding { Key = recorded, Modifiers = flags }.ToString(); };
        display();
        chord.Click += delegate {
            var result = Features.Record(this);
            if (result != null) { recorded = result.Key; flags = result.Modifiers; display(); }
        };
        var clear = new Button { Text = "Clear" };
        clear.Click += delegate { recorded = Keys.None; flags = 0; display(); };
        panel.Controls.Add(new Label { Text = "Keyboard shortcut", AutoSize = true });
        panel.Controls.Add(Row(chord, clear));
        var advanced = new CheckBox { Text = "Advanced options", AutoSize = true };
        var options = Row(new Label { Text = "Active app (.exe)", AutoSize = true }, scope, always);
        if (!palette) { panel.Controls.Add(advanced); panel.Controls.Add(options); }
        always.Visible = members.Count == 0;
        advanced.CheckedChanged += delegate { options.Visible = advanced.Checked; };
        options.Visible = false;
        if (old != null) { name.Text = old.Name; scope.Text = old.Scope; always.Checked = old.AlwaysLaunch; advanced.Checked = always.Checked || scope.Text.Length > 0; }
        var save = new Button { Text = "Save" };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        save.Click += delegate {
            if (!palette && members.Count == 0 && string.IsNullOrWhiteSpace(target.Text)) { target.Focus(); return; }
            Value = new Binding { Uid = old == null ? Guid.NewGuid().ToString() : old.Uid, Palette = palette,
                Name = name.Text.Trim(), Target = target.Text.Trim(), Members = members, Scope = scope.Text.Trim(),
                AlwaysLaunch = always.Checked, Modifiers = flags, Key = recorded };
            DialogResult = DialogResult.OK;
        };
        panel.Controls.Add(Row(save, cancel));
        foreach (var button in new[] { browse, find, chord, clear, save, cancel })
            LaunchStyle.ButtonStyle(button, button == save);
        foreach (Control control in panel.Controls)
            control.Margin = new Padding(3, 2, 3, control is Label ? 2 : 9);
        Controls.Add(panel);
        AcceptButton = save;
        CancelButton = cancel;
        if (old != null)
        {
            target.Text = old.Target;

        }
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        row.Controls.AddRange(controls);
        return row;
    }
}

internal sealed partial class HotkeyWindow : Form
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);

    private const int HotkeyMessage = 0x0312;
    private const uint NoRepeat = 0x4000;
    private static readonly string Config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppHotkeys", "shortcuts.xml");
    private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(List<Binding>));
    private readonly ListView list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
    private readonly NotifyIcon tray = new NotifyIcon { Icon = SystemIcons.Application, Text = "Windows Quick Launch" };
    private readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
    private readonly Button edit = new Button { Text = "Edit", AutoSize = true };
    private readonly Button remove = new Button { Text = "Remove", AutoSize = true };
    private List<Binding> bindings = new List<Binding>();
    private bool exiting;
    private bool configReadable = true;

    public HotkeyWindow()
    {
        Text = "Windows Quick Launch";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        LaunchStyle.Style(this);
        Padding = new Padding(20);
        ClientSize = new Size(920, 510);
        MinimumSize = new Size(640, 360);
        list.Columns.Add("Action", 260);
        list.Columns.Add("Shortcut", 205);
        list.Columns.Add("Active app", 150);
        list.Columns.Add("Status", 156);
        list.BorderStyle = BorderStyle.FixedSingle;
        list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        list.ClientSizeChanged += delegate {
            list.Columns[0].Width = Math.Max(150, list.ClientSize.Width - list.Columns.Cast<ColumnHeader>().Skip(1).Sum(c => c.Width) - SystemInformation.VerticalScrollBarWidth - 4);
        };
        var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(0, 0, 0, 14) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Controls.Add(new Label { Text = "Shortcuts", Font = LaunchStyle.Heading, AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 10, 0, 0) };
        var add = new Button { Text = "Add shortcut", AutoSize = true };
        var retry = new Button { Text = "Retry unavailable", AutoSize = true };
        var hide = new Button { Text = "Hide to tray", AutoSize = true };
        add.Click += delegate { Edit(null); };
        edit.Click += delegate { if (Selected != null) Edit(Selected); };
        remove.Click += delegate {
            var old = Selected;
            if (old == null || old.Palette) return;
            if (bindings.Any(x => x.Group && x.Members.Contains(old.Uid))) { MessageBox.Show("Remove the containing launch group first."); return; }
            var updated = new List<Binding>(bindings);
            updated.Remove(old);
            if (!Save(updated)) return;
            Sync();
            RefreshList();
        };
        retry.Click += delegate {
            Sync();
            RefreshList();
        };
        hide.Click += delegate { Hide(); };
        header.Controls.Add(add, 1, 0);
        LaunchStyle.ButtonStyle(add, true);
        toolbar.Controls.AddRange(new Control[] { edit, remove, retry, hide });
        list.SelectedIndexChanged += delegate { UpdateButtons(); };
        list.DoubleClick += delegate { if (Selected != null) Edit(Selected); };
        Setup(toolbar);
        Controls.Add(list);
        foreach (Button button in toolbar.Controls) LaunchStyle.ButtonStyle(button, false);
        trayMenu.Font = LaunchStyle.Body;
        Controls.Add(toolbar);
        Controls.Add(header);
        trayMenu.Items.Add("Open Windows Quick Launch", null, delegate { RestoreWindow(); });
        trayMenu.Items.Add("Exit", null, delegate { exiting = true; Close(); });
        tray.ContextMenuStrip = trayMenu;
        tray.DoubleClick += delegate { RestoreWindow(); };
        Shown += delegate {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (key != null && key.GetValue("AppHotkeys") != null)
                        key.SetValue("AppHotkeys", "\"" + Application.ExecutablePath + "\" --tray");
            }
            catch (UnauthorizedAccessException) { }
            tray.Icon = Icon;
            tray.Visible = true;
            try
            {
                if (File.Exists(Config))
                    using (var stream = File.OpenRead(Config))
                        bindings = (List<Binding>)Serializer.Deserialize(stream);
            }
            catch (Exception error)
            {
                configReadable = false;
                add.Enabled = false;
                MessageBox.Show(this, "Could not read " + Config + Environment.NewLine + error.Message, Text);
            }
            Normalize(bindings);
            Sync();
            watcher.Start();
            if (Environment.GetCommandLineArgs().Contains("--tray")) Hide();
            RefreshList();
        };
        UpdateButtons();
    }

    private Binding Selected
    {
        get { return list.SelectedItems.Count == 0 ? null : (Binding)list.SelectedItems[0].Tag; }
    }

    private void UpdateButtons()
    {
        edit.Enabled = Selected != null;
        remove.Enabled = Selected != null && !Selected.Palette;
    }

    private void Edit(Binding old, bool creating = false)
    {
        using (var editor = new Editor(old))
        {
            while (editor.ShowDialog(this) == DialogResult.OK)
            {
                var current = editor.Value;
                if (!Available(current, old))
                {
                    var suggestion = Suggest(current, old);
                    if (suggestion == null || MessageBox.Show(this, "Shortcut unavailable. Use " + suggestion + "?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) continue;
                    current.Key = suggestion.Key;
                    current.Modifiers = suggestion.Modifiers;
                    if (!Available(current, old)) continue;
                }
                var updated = new List<Binding>(bindings);
                bool first = !updated.Any(x => !x.Palette);
                if (old == null || creating) updated.Add(current);
                else updated[updated.IndexOf(old)] = current;
                if (!Save(updated)) return;
                Sync();
                if (first && !current.Palette && !Startup && MessageBox.Show(this, "Keep shortcuts active after sign-in?", Text, MessageBoxButtons.YesNo) == DialogResult.Yes) ToggleStartup();
                RefreshList();
                return;
            }
        }
    }

    private bool Save(List<Binding> updated)
    {
        if (!configReadable) { MessageBox.Show(this, "Repair the unreadable shortcuts.xml and restart before saving.", Text); return false; }
        string temporary = Config + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Config));
            using (var stream = File.Create(temporary)) Serializer.Serialize(stream, updated);
            if (File.Exists(Config)) File.Replace(temporary, Config, null);
            else File.Move(temporary, Config);
            bindings = updated;
            return true;
        }
        catch (Exception error)
        {
            MessageBox.Show(this, "Could not save shortcuts." + Environment.NewLine + error.Message, Text);
            return false;
        }
    }

    private void RefreshList()
    {
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var binding in bindings)
        {
            var row = new ListViewItem(new[] { binding.Title, binding.ToString(), string.IsNullOrEmpty(binding.Scope) ? "Any app" : binding.Scope, Status(binding) });
            row.ImageKey = IconKey(binding);
            row.Tag = binding;
            list.Items.Add(row);
        }
        list.EndUpdate();
        UpdateButtons();
    }

    private void RestoreWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        tray.Dispose();
        trayMenu.Dispose();
        base.OnFormClosed(e);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == HotkeyMessage)
        {
            int id = message.WParam.ToInt32();
            string scope = Features.Foreground();
            var matches = bindings.Where(x => x.Active && x.Id == id);
            var binding = matches.FirstOrDefault(x => Scoped(x, scope) && !string.IsNullOrEmpty(x.Scope)) ?? matches.FirstOrDefault(x => string.IsNullOrEmpty(x.Scope));
            if (binding != null && !Paused) Run(binding);
        }
        base.WndProc(ref message);
    }

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using (var mutex = new Mutex(true, @"Local\AppHotkeys." + Environment.UserName, out first))
        {
            if (first) Application.Run(new HotkeyWindow());
            else MessageBox.Show("Windows Quick Launch is already running. Open it from the system tray.", "Windows Quick Launch");
        }
    }
}
