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

    internal bool SharesAssignment(Binding other)
    {
        return Key != Keys.None && Key == other.Key && Modifiers == other.Modifiers &&
            string.Equals(Scope ?? "", other.Scope ?? "", StringComparison.OrdinalIgnoreCase);
    }

    internal Binding WithoutShortcut()
    {
        var copy = (Binding)MemberwiseClone();
        copy.Key = Keys.None;
        copy.Modifiers = 0;
        copy.Active = false;
        copy.Id = 0;
        return copy;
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

    public Editor(HotkeyWindow manager, Binding old, bool creating, Binding initialChord)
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
        var chord = new Button { MinimumSize = new Size(200, 40) };
        var assigned = new Button { Text = "View assignments" };
        var save = new Button();
        var feedback = new Label { AutoSize = true, MaximumSize = new Size(555, 0), Padding = new Padding(9), UseMnemonic = false };
        var alternative = new LinkLabel { AutoSize = true, LinkColor = LaunchStyle.Accent };
        Binding suggested = null;
        var seed = initialChord ?? old;
        Keys recorded = seed == null ? Keys.None : seed.Key;
        uint flags = seed == null ? 0 : seed.Modifiers;
        Func<Binding> candidate = () => new Binding { Key = recorded, Modifiers = flags, Scope = scope.Text.Trim() };
        Action display = delegate {
            var choice = candidate();
            var owners = manager.Owners(choice, old).ToList();
            bool available = manager.CanRegister(choice);
            Binding system;
            bool known = HotkeyWindow.WindowsDefaults.TryGetValue(((int)flags << 8) | (int)recorded, out system);
            chord.Text = recorded == Keys.None ? "Record keys" : choice.ToString();
            save.Text = owners.Count > 0 ? "Reassign shortcut" : known ? "Override shortcut" : "Save";
            save.Enabled = available && (palette || members.Count > 0 || !string.IsNullOrWhiteSpace(target.Text));
            assigned.Enabled = manager.HasAssignments;
            suggested = available ? null : manager.Suggest(choice, old);
            alternative.Visible = suggested != null;
            alternative.Text = suggested == null ? "" : "Use " + suggested;
            feedback.Visible = recorded != Keys.None;
            feedback.BackColor = SystemInformation.HighContrast ? SystemColors.Control : Color.FromArgb(240, 241, 249);
            if (HotkeyWindow.Protected(((int)flags << 8) | (int)recorded)) feedback.Text = "Windows protects this shortcut. Choose another combination.";
            else if (!available) feedback.Text = "Windows or another app is using these keys. Release them there or choose another combination.";
            else if (owners.Count > 0) feedback.Text = "Assigned to " + string.Join(", ", owners.Select(x => x.Title)) +
                ". Reassigning moves the keys here and keeps the previous action saved.";
            else if (known) feedback.Text = "Default action: " + system.Title + ". Quick Launch takes over these keys " +
                (scope.Text.Trim().Length == 0 ? "in all apps" : "in " + scope.Text.Trim()) + " while shortcuts are active.";
            else feedback.Text = (old != null && old.SharesAssignment(choice)) ? "Assigned to this action." : "Available for this action.";
            if (available && owners.Count > 0 && !creating && old != null && old.Key != Keys.None && !old.SharesAssignment(choice))
                feedback.Text += " This replaces " + old + " on " + old.Title + ".";
        };
        assigned.Click += delegate {
            bool moveToSaved;
            var owner = manager.PickAssignment(this, out moveToSaved);
            if (owner == null) return;
            recorded = owner.Key;
            flags = owner.Modifiers;
            scope.Text = owner.Scope ?? "";
            display();
        };
        alternative.LinkClicked += delegate {
            if (suggested == null) return;
            recorded = suggested.Key;
            flags = suggested.Modifiers;
            display();
        };
        chord.Click += delegate {
            var result = manager.RecordChord(this);
            if (result != null) { recorded = result.Key; flags = result.Modifiers; display(); }
        };
        var clear = new Button { Text = "Clear" };
        clear.Click += delegate { recorded = Keys.None; flags = 0; display(); };
        panel.Controls.Add(new Label { Text = "Keyboard shortcut", AutoSize = true });
        panel.Controls.Add(Row(chord, clear, assigned));
        panel.Controls.Add(feedback);
        panel.Controls.Add(alternative);
        var advanced = new CheckBox { Text = "Advanced options", AutoSize = true };
        var options = Row(new Label { Text = "Active app (.exe)", AutoSize = true }, scope, always);
        panel.Controls.Add(advanced); panel.Controls.Add(options);
        always.Visible = !palette && members.Count == 0;
        advanced.CheckedChanged += delegate { options.Visible = advanced.Checked; };
        options.Visible = false;
        if (old != null) { name.Text = old.Name; scope.Text = old.Scope; always.Checked = old.AlwaysLaunch; advanced.Checked = always.Checked || scope.Text.Length > 0; }
        if (initialChord != null) scope.Text = initialChord.Scope ?? "";
        advanced.Checked = always.Checked || scope.TextLength > 0;
        scope.TextChanged += delegate { if (scope.TextLength > 0) advanced.Checked = true; display(); };
        target.TextChanged += delegate { display(); };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        save.Click += delegate {
            display();
            if (!save.Enabled) return;
            Value = new Binding { Uid = old == null ? Guid.NewGuid().ToString() : old.Uid, Palette = palette,
                Name = name.Text.Trim(), Target = target.Text.Trim(), Members = members, Scope = scope.Text.Trim(),
                AlwaysLaunch = always.Checked, Modifiers = flags, Key = recorded };
            DialogResult = DialogResult.OK;
        };
        panel.Controls.Add(Row(save, cancel));
        foreach (var button in new[] { browse, find, chord, clear, assigned, save, cancel })
            LaunchStyle.ButtonStyle(button, button == save);
        foreach (Control control in panel.Controls)
            control.Margin = new Padding(3, 2, 3, control is Label ? 2 : 9);
        Controls.Add(panel);
        display();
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
    private bool showingAssignments;
    private readonly FlowLayoutPanel modifierBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Visible = false, Padding = new Padding(0,0,0,8) };
    private uint modifierFilter;
    private readonly Button assignments = new Button { Text = "Key assignments", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button restore = new Button { Text = "Release keys" };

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
        var rail = new TableLayoutPanel { Dock = DockStyle.Left, Width = 202, ColumnCount = 1, RowCount = 6,
            Padding = new Padding(14, 24, 14, 16), BackColor = SystemInformation.HighContrast ? SystemColors.Window : Color.FromArgb(240, 241, 249) };
        rail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var size in new[] { 62, 50, 50, 50 }) rail.RowStyles.Add(new RowStyle(SizeType.Absolute, size));
        rail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var brand = new Label { Text = "Quick Launch", Font = new Font(Font,FontStyle.Bold), Dock = DockStyle.Fill,
            Image = Icon.ToBitmap(), ImageAlign = ContentAlignment.MiddleLeft, TextAlign = ContentAlignment.MiddleRight };
        rail.Controls.Add(brand,0,0);
        rail.Controls.Add(savedPage,0,1);
        rail.Controls.Add(appsPage,0,2);
        rail.Controls.Add(assignments, 0, 3);
        assignments.Click += delegate { SwitchPage(false, true); };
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
        launch.Click += delegate { if (Selected == null) return; if (showingAssignments) Edit(null, true, Selected); else Run(Selected); };
        restore.Click += delegate {
            var old = Selected;
            if (old == null || !bindings.Contains(old)) return;
            var updated = bindings.Select(b => b == old ? old.WithoutShortcut() : b).ToList();
            if (Save(updated)) { Sync(); RefreshList(); }
        };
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
        toolbar.Controls.AddRange(new Control[] { launch, edit, remove, restore });
        list.SelectedIndexChanged += delegate { UpdateButtons(); };
        list.DoubleClick += delegate { if (showingAssignments) launch.PerformClick(); else if (Selected != null) Run(Selected); };
        list.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Enter && Selected != null) { launch.PerformClick(); e.Handled = true; } };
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
        for (int n = 0; n < Binding.ModifierNames.Length; n++)
        {
            uint flag = Binding.ModifierFlags[n];
            var toggle = new CheckBox { Text = Binding.ModifierNames[n], Appearance = Appearance.Button, AutoSize = true,
                AccessibleName = "Filter by " + Binding.ModifierNames[n], Padding = new Padding(8,2,8,2) };
            toggle.CheckedChanged += delegate {
                if (toggle.Checked) modifierFilter |= flag; else modifierFilter &= ~flag;
                RefreshList();
            };
            modifierBar.Controls.Add(toggle);
        }
        content.Controls.Add(modifierBar);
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
        if (showingAssignments)
        {
            var selected = Selected;
            if (Protected(Code(selected))) return;
            var destination = Features.Pick(this, false, bindings.Where(b => b != selected), "Assign " + selected + " to", "Choose action");
            if (destination != null) Edit(destination, false, selected);
            return;
        }
        if (!browsing) { Edit(Selected); return; }
        var matches = SavedFor(Selected).ToList();
        if (matches.Count == 0) { Edit(new Binding { Uid = Guid.NewGuid().ToString(), Target = Selected.Target, Name = Selected.Name }, true); return; }
        var owner = matches.Count == 1 ? matches[0] : Features.Pick(this, false, matches, "Edit a shortcut for " + Selected.Title, "Edit shortcut");
        if (owner != null) Edit(owner);
    }

    private IEnumerable<Binding> SavedFor(Binding app)
    {
        return bindings.Where(b => !b.Group && !b.Palette && string.Equals(b.Target, app.Target, StringComparison.OrdinalIgnoreCase));
    }

    private void SwitchPage(bool apps, bool keys = false)
    {
        browsing = apps;
        showingAssignments = keys;
        modifierBar.Visible = keys;
        if (apps && catalog == null)
            catalog = Features.Apps().ToList();
        heading.Text = keys ? "Key assignments" : apps ? "Browse apps" : "My shortcuts";
        LaunchStyle.ButtonStyle(savedPage, !apps && !keys);
        LaunchStyle.ButtonStyle(assignments, keys);
        LaunchStyle.ButtonStyle(appsPage, apps);
        foreach (var nav in new[] { savedPage, appsPage, assignments })
        {
            nav.FlatAppearance.BorderSize = 0;
            if (nav != (keys ? assignments : apps ? appsPage : savedPage)) nav.BackColor = nav.Parent.BackColor;
        }
        search.Clear();
        Features.SearchCue(search, keys ? "Search keys, modifiers, actions or Windows defaults" : apps ? "Search installed apps" : "Search shortcuts");
        RefreshList();
    }

    private void UpdateButtons()
    {
        launch.Text = showingAssignments ? "Use for new action" : "Open";
        restore.Visible = showingAssignments;
        restore.Enabled = showingAssignments && bindings.Contains(Selected);
        launch.Enabled = edit.Enabled = Selected != null && (!showingAssignments || !Protected(Code(Selected)));
        edit.Text = showingAssignments ? "Use for saved action" : !browsing ? "Edit" : Selected != null && SavedFor(Selected).Any() ? "Edit shortcut" : "Assign shortcut";
        remove.Visible = !browsing && !showingAssignments;
        remove.Enabled = Selected != null && !Selected.Palette;
    }

    private void Edit(Binding old, bool creating = false, Binding initialChord = null)
    {
        using (var editor = new Editor(this, old, creating, initialChord))
        {
            while (editor.ShowDialog(this) == DialogResult.OK)
            {
                var current = editor.Value;
                if (!CanRegister(current)) continue;
                // Stage copies so a failed write cannot clear the original owners' keys.
                var updated = bindings.Select(x => x != old && current.SharesAssignment(x) ? x.WithoutShortcut() : x).ToList();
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
        var entries = showingAssignments ? AssignmentEntries() : browsing ? catalog : bindings;
        foreach (var binding in entries)
        {
            if (showingAssignments && (binding.Modifiers & modifierFilter) != modifierFilter) continue;
            string detail = browsing ? Features.AppSource(binding) : Status(binding) + "   /   " +
                (binding.Palette ? "Search saved actions" : binding.Group ? binding.Members.Count + " actions" : binding.Target);
            if (!string.IsNullOrEmpty(binding.Scope)) detail = binding.Scope + "   /   " + detail;
            if (showingAssignments) detail = AssignmentDetail(binding);
            string searchable = (binding.Title + " " + detail + " " + binding).Replace(" ", "");
            if (searchable.IndexOf(search.Text.Replace(" ", ""), StringComparison.CurrentCultureIgnoreCase) < 0) continue;
            string shortcut = binding.ToString();
            if (browsing)
            {
                var keys = SavedFor(binding).Where(b => b.Key != Keys.None).Select(b => b.ToString()).Distinct().ToList();
                shortcut = keys.Count == 0 ? null : keys.Count == 1 ? keys[0] : keys.Count + " shortcuts";
            }
            var row = new ActionRow { Action = binding, Name = binding.Title, Detail = detail, Shortcut = shortcut };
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

    private IEnumerable<Binding> AssignmentEntries()
    {
        return bindings.Where(b => b.Key != Keys.None).Concat(WindowsDefaults.Values.OrderBy(b => b.Modifiers).ThenBy(b => b.Key));
    }

    private string AssignmentDetail(Binding b)
    {
        if (bindings.Contains(b)) return "Quick Launch / " + (string.IsNullOrEmpty(b.Scope) ? "All apps" : b.Scope) + " / " + Status(b);
        if (Protected(Code(b))) return "Windows / Protected";
        string source = (b.Modifiers & 8) != 0 || b.Key == Keys.Escape || b.Key == Keys.Tab && (b.Modifiers & 1) != 0 ? "Windows default" : "Common default (context dependent)";
        var owners = bindings.Where(x => Code(x) == Code(b)).Select(x => x.Title);
        return owners.Any() ? source + " / Assigned to " + string.Join(", ", owners) : source + " / Can override";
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
            if (binding != null && !Paused && !recording && Enabled) Run(binding);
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
internal sealed partial class HotkeyWindow
{
    internal Binding PickAssignment(Form owner, out bool moveToSaved)
    {
        moveToSaved = false;
        bool fromEditor = owner is Editor;
        using (var dialog = new Form { Text = "Key assignments", StartPosition = FormStartPosition.CenterParent })
        using (var icons = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(32, 32) })
        using (var shell = new ShellImages())
        {
            LaunchStyle.Style(dialog);
            dialog.ClientSize = new Size(780, 460);
            dialog.MinimumSize = new Size(570, 355);
            dialog.Padding = new Padding(22);
            var heading = new Label { Text = "Key assignments", Font = LaunchStyle.Heading, AutoSize = true };
            var description = new Label { Text = "Windows defaults and saved Quick Launch shortcuts", AutoSize = true };
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            top.Controls.AddRange(new Control[] { heading, description });
            var search = new TextBox { Dock = DockStyle.Top, AccessibleName = "Search assignments" };
            var bar = new Panel { Dock = DockStyle.Top, Height = search.PreferredHeight + 22, Padding = new Padding(0, 10, 0, 8) };
            bar.Controls.Add(search);
            var table = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false,
                MultiSelect = false, SmallImageList = icons, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable,
                AccessibleName = "Assigned keys, action, scope and status" };
            table.Columns.Add("Action", 210);
            table.Columns.Add("Shortcut", 194);
            table.Columns.Add("Applies in", 144);
            table.Columns.Add("Status", 156);
            table.SizeChanged += delegate {
                table.Columns[0].Width = Math.Max(154, table.ClientSize.Width - table.Columns.Cast<ColumnHeader>().Skip(1).Sum(c => c.Width) - SystemInformation.VerticalScrollBarWidth);
            };
            var none = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
            var use = new Button { Text = fromEditor ? "Use selected keys" : "Use for new action", DialogResult = DialogResult.OK };
            var existing = new Button { Text = "Move to saved action", DialogResult = DialogResult.Yes, Visible = !fromEditor };
            LaunchStyle.ButtonStyle(existing, false);
            var cancel = new Button { Text = "Close", DialogResult = DialogResult.Cancel };
            LaunchStyle.ButtonStyle(use, true);
            LaunchStyle.ButtonStyle(cancel, false);
            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0,12,0,0), FlowDirection = FlowDirection.RightToLeft };
            footer.Controls.AddRange(new Control[] { use, existing, cancel });
            icons.Images.Add("app", Icon);
            var entries = AssignmentEntries().ToList();
            Action updateButtons = delegate {
                use.Enabled = table.SelectedItems.Count == 1 && !Protected(Code((Binding)table.SelectedItems[0].Tag));
                existing.Enabled = use.Enabled && bindings.Count > 1;
            };
            Action filter = delegate {
                table.BeginUpdate();
                table.Items.Clear();
                foreach (var b in entries)
                {
                    string scope = string.IsNullOrEmpty(b.Scope) ? "All apps" : b.Scope;
                    string status = bindings.Contains(b) ? Status(b) : Protected(Code(b)) ? "Protected" : "Default";
                    string text = string.Join(" ", b.Title, b.ToString(), scope, status);
                    string query = search.Text.Replace(" ", "");
                    if (text.Replace(" ", "").IndexOf(query, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                    string key = "app";
                    if (!b.Group && !b.Palette && !string.IsNullOrEmpty(b.Target))
                    {
                        key = b.Target;
                        if (!icons.Images.ContainsKey(key))
                        {
                            var image = shell.Get(key);
                            if (image == null) key = "app";
                            else icons.Images.Add(key, image);
                        }
                    }
                    table.Items.Add(new ListViewItem(new[] { b.Title, b.ToString(), scope, status }) { Tag = b, ImageKey = key });
                }
                table.EndUpdate();
                bool found = table.Items.Count > 0;
                none.Text = entries.Count == 0 ? "Your assigned keys will appear here." : "No matching assignments.";
                none.Visible = !found;
                table.Visible = found;
                if (found) { table.Items[0].Selected = true; table.Items[0].Focused = true; }
                updateButtons();
            };
            table.SelectedIndexChanged += delegate { updateButtons(); };
            table.DoubleClick += delegate { use.PerformClick(); };
            search.TextChanged += delegate { filter(); };
            search.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Down && table.Items.Count > 0) { table.Focus(); e.SuppressKeyPress = true; }
            };
            dialog.Controls.AddRange(new Control[] { table, none, bar, top, footer });
            dialog.AcceptButton = use;
            dialog.CancelButton = cancel;
            dialog.Shown += delegate { Features.SearchCue(search, "Search by action, keys or active app"); filter(); search.Focus(); };
            var result = dialog.ShowDialog(owner);
            moveToSaved = result == DialogResult.Yes;
            return (moveToSaved || result == DialogResult.OK) && table.SelectedItems.Count == 1 ? (Binding)table.SelectedItems[0].Tag : null;
        }
    }
}
