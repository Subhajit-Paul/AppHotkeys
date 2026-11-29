using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Serialization;

public class Binding
{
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
        var parts = new List<string>();
        for (int i = 0; i < ModifierFlags.Length; i++)
            if ((Modifiers & ModifierFlags[i]) != 0) parts.Add(ModifierNames[i]);
        parts.Add(KeyName(Key));
        return string.Join(" + ", parts);
    }
}

internal sealed class Editor : Form
{
    private readonly TextBox target = new TextBox { Width = 325 };
    private readonly ComboBox key = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 108 };
    private readonly List<Keys> keys = new List<Keys>();
    private readonly List<CheckBox> modifiers = new List<CheckBox>();
    public Binding Value { get; private set; }

    public Editor(Binding old)
    {
        Text = old == null ? "Add shortcut" : "Edit shortcut";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ClientSize = new Size(460, 178);
        AutoScaleMode = AutoScaleMode.Dpi;
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var browse = new Button { Text = "Browse…", AutoSize = true };
        browse.Click += delegate {
            using (var picker = new OpenFileDialog { Filter = "Apps and shortcuts|*.exe;*.lnk;*.appref-ms|All files|*.*" })
                if (picker.ShowDialog(this) == DialogResult.OK) target.Text = picker.FileName;
        };
        panel.Controls.Add(new Label { Text = "App path or URI", AutoSize = true });
        panel.Controls.Add(Row(target, browse));
        panel.Controls.Add(new Label { Text = "Keyboard shortcut", AutoSize = true, Margin = new Padding(3, 8, 3, 0) });
        var combination = Row();
        for (int i = 0; i < Binding.ModifierFlags.Length; i++)
        {
            var modifier = new CheckBox { Text = Binding.ModifierNames[i], AutoSize = true };
            modifier.Checked = old != null && (old.Modifiers & Binding.ModifierFlags[i]) != 0;
            modifiers.Add(modifier);
            combination.Controls.Add(modifier);
        }
        AddKeys(Keys.A, Keys.Z);
        AddKeys(Keys.D0, Keys.D9);
        AddKeys(Keys.F1, Keys.F11);
        AddKeys(Keys.F13, Keys.F24);
        foreach (var extra in new[] { Keys.Space, Keys.Tab, Keys.Enter, Keys.Escape, Keys.Home, Keys.End, Keys.PageUp, Keys.PageDown, Keys.Left, Keys.Up, Keys.Right, Keys.Down, Keys.Insert, Keys.Delete })
            AddKeys(extra, extra);
        combination.Controls.Add(key);
        panel.Controls.Add(combination);
        var save = new Button { Text = "Save" };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        save.Click += delegate {
            uint flags = 0;
            for (int i = 0; i < modifiers.Count; i++)
                if (modifiers[i].Checked) flags |= Binding.ModifierFlags[i];
            if (flags == 0 || key.SelectedIndex < 0 || string.IsNullOrWhiteSpace(target.Text))
            {
                MessageBox.Show(this, "Enter an app target and choose at least one modifier and a key.", Text);
                return;
            }
            Value = new Binding { Target = target.Text.Trim(), Modifiers = flags, Key = keys[key.SelectedIndex] };
            DialogResult = DialogResult.OK;
        };
        panel.Controls.Add(Row(save, cancel));
        Controls.Add(panel);
        AcceptButton = save;
        CancelButton = cancel;
        if (old != null)
        {
            target.Text = old.Target;
            key.SelectedIndex = keys.IndexOf(old.Key);
        }
    }

    private void AddKeys(Keys first, Keys last)
    {
        for (int code = (int)first; code <= (int)last; code++)
        {
            keys.Add((Keys)code);
            key.Items.Add(Binding.KeyName((Keys)code));
        }
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        row.Controls.AddRange(controls);
        return row;
    }
}

internal sealed class HotkeyWindow : Form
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
    private readonly NotifyIcon tray = new NotifyIcon { Icon = SystemIcons.Application, Text = "App Hotkeys" };
    private readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
    private readonly Button edit = new Button { Text = "Edit", AutoSize = true };
    private readonly Button remove = new Button { Text = "Remove", AutoSize = true };
    private List<Binding> bindings = new List<Binding>();
    private bool exiting;

    public HotkeyWindow()
    {
        Text = "App Hotkeys";
        Icon = SystemIcons.Application;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(720, 360);
        MinimumSize = new Size(520, 240);
        list.Columns.Add("Shortcut", 150);
        list.Columns.Add("App", 420);
        list.Columns.Add("Status", 115);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        var add = new Button { Text = "Add shortcut", AutoSize = true };
        var retry = new Button { Text = "Retry unavailable", AutoSize = true };
        var hide = new Button { Text = "Hide to tray", AutoSize = true };
        add.Click += delegate { Edit(null); };
        edit.Click += delegate { if (Selected != null) Edit(Selected); };
        remove.Click += delegate {
            var old = Selected;
            if (old == null) return;
            var updated = new List<Binding>(bindings);
            updated.Remove(old);
            if (!Save(updated)) return;
            Release(old);
            RefreshList();
        };
        retry.Click += delegate {
            foreach (var binding in bindings)
                if (!binding.Active) Register(binding);
            RefreshList();
        };
        hide.Click += delegate { Hide(); };
        toolbar.Controls.AddRange(new Control[] { add, edit, remove, retry, hide });
        list.SelectedIndexChanged += delegate { UpdateButtons(); };
        list.DoubleClick += delegate { if (Selected != null) Edit(Selected); };
        Controls.Add(list);
        Controls.Add(toolbar);
        trayMenu.Items.Add("Open App Hotkeys", null, delegate { RestoreWindow(); });
        trayMenu.Items.Add("Exit", null, delegate { exiting = true; Close(); });
        tray.ContextMenuStrip = trayMenu;
        tray.DoubleClick += delegate { RestoreWindow(); };
        Shown += delegate {
            tray.Visible = true;
            try
            {
                if (File.Exists(Config))
                    using (var stream = File.OpenRead(Config))
                        bindings = (List<Binding>)Serializer.Deserialize(stream);
            }
            catch (Exception error)
            {
                add.Enabled = false;
                MessageBox.Show(this, "Could not read " + Config + Environment.NewLine + error.Message, Text);
            }
            foreach (var binding in bindings) Register(binding);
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
        edit.Enabled = remove.Enabled = Selected != null;
    }

    private bool Register(Binding binding)
    {
        // A modifier/key pair maps to a unique ID in the application's registered hotkey range.
        binding.Id = ((int)binding.Modifiers << 8) | (int)binding.Key;
        binding.Active = RegisterHotKey(Handle, binding.Id, binding.Modifiers | NoRepeat, (uint)binding.Key);
        return binding.Active;
    }

    private void Release(Binding binding)
    {
        if (binding.Active) UnregisterHotKey(Handle, binding.Id);
        binding.Active = false;
    }

    private void Edit(Binding old)
    {
        using (var editor = new Editor(old))
        {
            while (editor.ShowDialog(this) == DialogResult.OK)
            {
                var current = editor.Value;
                bool sameCombination = old != null && old.Key == current.Key && old.Modifiers == current.Modifiers;
                bool reuse = sameCombination && old.Active;
                if (bindings.Exists(item => item != old && item.Key == current.Key && item.Modifiers == current.Modifiers) ||
                    (!reuse && !Register(current) && !sameCombination))
                {
                    MessageBox.Show(this, current + " is unavailable. Choose a different shortcut.", Text);
                    continue;
                }
                if (reuse)
                {
                    current.Id = old.Id;
                    current.Active = true;
                }
                var updated = new List<Binding>(bindings);
                if (old == null) updated.Add(current);
                else updated[updated.IndexOf(old)] = current;
                if (!Save(updated))
                {
                    if (!reuse) Release(current);
                    return;
                }
                if (old != null && !reuse) Release(old);
                RefreshList();
                return;
            }
        }
    }

    private bool Save(List<Binding> updated)
    {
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
            var row = new ListViewItem(new[] { binding.ToString(), binding.Target, binding.Active ? "Active" : "Unavailable" });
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
            var binding = bindings.Find(item => item.Active && item.Id == id);
            if (binding != null)
            {
                try
                {
                    var start = new ProcessStartInfo(Environment.ExpandEnvironmentVariables(binding.Target)) { UseShellExecute = true };
                    using (Process.Start(start)) { }
                }
                catch (Exception error)
                {
                    tray.ShowBalloonTip(5000, "Could not open app", error.Message, ToolTipIcon.Error);
                }
            }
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
            else MessageBox.Show("App Hotkeys is already running. Open it from the system tray.", "App Hotkeys");
        }
    }
}
