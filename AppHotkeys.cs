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

    public Editor(Binding old, bool creating)
    {
        Text = old == null || creating ? "New shortcut" : "Edit shortcut";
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
            var app = Features.Pick(this, true, Features.Apps());
            if (app != null) { target.Text = app.Target; if (string.IsNullOrWhiteSpace(name.Text)) name.Text = app.Title; }
        };
        if (!palette && members.Count == 0)
        {
            panel.Controls.Add(new Label { Text = "App, file, folder or website", AutoSize = true });
            var images = new ShellImages();
            var preview = new PictureBox { Size = new Size(34, 34), SizeMode = PictureBoxSizeMode.Zoom };
            var delay = new System.Windows.Forms.Timer { Interval = 280 };
            target.TextChanged += delegate { delay.Stop(); delay.Start(); };
            delay.Tick += delegate { delay.Stop(); preview.Image = target.TextLength == 0 ? null : images.Get(target.Text); };
            Disposed += delegate { delay.Dispose(); images.Dispose(); };
            panel.Controls.Add(Row(preview, target, find, browse));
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
    private readonly ActionList list = new ActionList { AccessibleName = "Actions" };
    private readonly TextBox search = new TextBox { Dock = DockStyle.Top, AccessibleName = "Filter library" };
    private readonly Label heading = new Label { AutoSize = true, Font = LaunchStyle.Heading };
    private readonly Label empty = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
    private readonly Button launch = new Button { Text = "Open" };
    private readonly Button savedPage = new Button { Text = "My shortcuts" };
    private readonly Button appsPage = new Button { Text = "Browse apps" };
    private List<Binding> catalog;
    private bool browsing;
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
        Icon = Icon.ExtractAssociatedIcon(typeof(HotkeyWindow).Assembly.Location);
        StartPosition = FormStartPosition.CenterScreen;
        LaunchStyle.Style(this);
        ClientSize = new Size(970, 610);
        MinimumSize = new Size(700, 430);
        var rail = new TableLayoutPanel { Dock = DockStyle.Left, Width = 202, ColumnCount = 1, RowCount = 5,
            Padding = new Padding(14, 24, 14, 16), BackColor = SystemInformation.HighContrast ? SystemColors.Window : Color.FromArgb(240, 241, 249) };
        rail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var size in new[] { 62, 50, 50 }) rail.RowStyles.Add(new RowStyle(SizeType.Absolute, size));
        rail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var brand = new Label { Text = "Quick Launch", Font = new Font(Font,FontStyle.Bold), Dock = DockStyle.Fill,
            Image = Icon.ToBitmap(), ImageAlign = ContentAlignment.MiddleLeft, TextAlign = ContentAlignment.MiddleRight };
        rail.Controls.Add(brand,0,0);
        rail.Controls.Add(savedPage,0,1);
        rail.Controls.Add(appsPage,0,2);
        savedPage.Click += delegate { SwitchPage(false); };
        appsPage.Click += delegate { SwitchPage(true); };
        foreach (var nav in new[] { savedPage, appsPage }) { nav.Dock = DockStyle.Fill; nav.TextAlign = ContentAlignment.MiddleLeft; }
        var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 21, 24, 14) };
        var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(0,0,0,12) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Controls.Add(heading,0,0);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0,10,0,0) };
        var add = new Button { Text = "New shortcut" };
        add.Click += delegate { Edit(null); };
        launch.Click += delegate { if (Selected != null) Run(Selected); };
        edit.Click += delegate { EditSelected(); };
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
        header.Controls.Add(add, 1, 0);
        LaunchStyle.ButtonStyle(add, true);
        toolbar.Controls.AddRange(new Control[] { launch, edit, remove });
        list.SelectedIndexChanged += delegate { UpdateButtons(); };
        list.DoubleClick += delegate { if (Selected != null) Run(Selected); };
        list.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Enter && Selected != null) { Run(Selected); e.Handled = true; } };
        Setup(rail);
        foreach (Button button in toolbar.Controls) LaunchStyle.ButtonStyle(button, false);
        trayMenu.Font = LaunchStyle.Body;
        var searchBar = new Panel { Dock = DockStyle.Top, Height = search.PreferredHeight + 16 };
        searchBar.Controls.Add(search);
        search.TextChanged += delegate { RefreshList(); };
        search.KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.KeyCode == Keys.Down && list.Items.Count > 0) { list.Focus(); list.SelectedIndex = 0; e.SuppressKeyPress = true; }
        };
        content.Controls.Add(list);
        content.Controls.Add(empty);
        content.Controls.Add(toolbar);
        content.Controls.Add(searchBar);
        content.Controls.Add(header);
        Controls.Add(content);
        Controls.Add(rail);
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
            SwitchPage(!bindings.Any(b => !b.Palette));
        };
        UpdateButtons();
    }

    private Binding Selected
    {
        get { var row = list.SelectedItem as ActionRow; return row == null ? null : row.Action; }
    }

    private void EditSelected()
    {
        if (Selected == null) return;
        if (browsing)
            Edit(new Binding { Uid = Guid.NewGuid().ToString(), Target = Selected.Target, Name = Selected.Name }, true);
        else Edit(Selected);
    }

    private void SwitchPage(bool apps)
    {
        browsing = apps;
        if (apps && catalog == null)
            catalog = Features.Apps().ToList();
        heading.Text = apps ? "Browse apps" : "My shortcuts";
        LaunchStyle.ButtonStyle(savedPage, !apps);
        LaunchStyle.ButtonStyle(appsPage, apps);
        foreach (var nav in new[] { savedPage, appsPage })
        {
            nav.FlatAppearance.BorderSize = 0;
            if ((nav == appsPage) != apps) nav.BackColor = nav.Parent.BackColor;
        }
        search.Clear();
        Features.SearchCue(search, apps ? "Search installed apps" : "Search shortcuts");
        RefreshList();
    }

    private void UpdateButtons()
    {
        launch.Enabled = edit.Enabled = Selected != null;
        edit.Text = browsing ? "Assign shortcut" : "Edit";
        remove.Visible = !browsing;
        remove.Enabled = Selected != null && !Selected.Palette;
    }

    private void Edit(Binding old, bool creating = false)
    {
        using (var editor = new Editor(old, creating))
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
                SwitchPage(false);
                for (int i = 0; i < list.Items.Count; i++)
                    if (((ActionRow)list.Items[i]).Action == current) list.SelectedIndex = i;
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
        var selected = Selected;
        var top = list.TopIndex;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var binding in browsing ? catalog : bindings)
        {
            string detail = browsing ? Features.AppSource(binding) : Status(binding) + "   ?   " +
                (binding.Palette ? "Search saved actions" : binding.Group ? binding.Members.Count + " actions" : binding.Target);
            if (!string.IsNullOrEmpty(binding.Scope)) detail = binding.Scope + "   ?   " + detail;
            if ((binding.Title + " " + detail + " " + binding).IndexOf(search.Text, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
            var row = new ActionRow { Action = binding, Name = binding.Title, Detail = detail, Shortcut = browsing ? null : binding.ToString() };
            int index = list.Items.Add(row);
            if (binding == selected) list.SelectedIndex = index;
        }
        if (top > 0 && top < list.Items.Count) list.TopIndex = top;
        empty.Text = search.TextLength > 0 ? "No matches. Try another search." : "No apps found.";
        list.Visible = list.Items.Count > 0;
        empty.Visible = !list.Visible && list.Items.Count == 0;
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
