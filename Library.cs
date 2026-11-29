using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Use the same Shell icons as Explorer, including icons specified by Start menu links.
internal sealed class ShellImages : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileInfo
    {
        public IntPtr Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attributes, out FileInfo info, uint size, uint flags);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW")]
    static extern IntPtr GetItemInfo(IntPtr pidl, uint attributes, out FileInfo info, uint size, uint flags);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr pidl, uint attributes, out uint actual);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

    internal Bitmap Get(string target)
    {
        string path = Environment.ExpandEnvironmentVariables(target ?? "").Trim('"');
        Uri uri;
        bool packaged = path.StartsWith(Features.PackagedPrefix, StringComparison.OrdinalIgnoreCase);
        if (!packaged && Uri.TryCreate(path, UriKind.Absolute, out uri) && !uri.IsFile)
            path = uri.Scheme == "ms-settings" ? Path.Combine(Environment.SystemDirectory, "SystemSettingsAdminFlows.exe") : ".url";
        Bitmap image;
        if (cache.TryGetValue(path, out image)) return image;
        FileInfo info = new FileInfo();
        bool exists = File.Exists(path) || Directory.Exists(path);
        if (packaged)
        {
            IntPtr pidl;
            uint attributes;
            if (SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, out attributes) == 0)
                try { GetItemInfo(pidl, 0, out info, (uint)Marshal.SizeOf(typeof(FileInfo)), 0x108); }
                finally { Marshal.FreeCoTaskMem(pidl); }
        }
        else SHGetFileInfo(path, exists ? 0u : 0x80u, out info, (uint)Marshal.SizeOf(typeof(FileInfo)), exists ? 0x100u : 0x110u);
        if (info.Icon != IntPtr.Zero)
        {
            try { using (var icon = Icon.FromHandle(info.Icon)) image = icon.ToBitmap(); }
            finally { DestroyIcon(info.Icon); }
        }
        cache[path] = image;
        return image;
    }
    public void Dispose() { foreach (var image in cache.Values) if (image != null) image.Dispose(); }
}

internal sealed class ActionRow
{
    internal Binding Action;
    internal string Name, Detail, Shortcut;
    public override string ToString() { return Name; }
}

// Native selection, keyboard navigation and accessibility, with a two-line row.
internal sealed class ActionList : ListBox
{
    readonly ShellImages images = new ShellImages();
    readonly Font title = new Font(LaunchStyle.Body, FontStyle.Bold);
    readonly Font detail = new Font(LaunchStyle.Body.FontFamily, LaunchStyle.Body.Size - 1);
    internal ActionList()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        IntegralHeight = false;
        Dock = DockStyle.Fill;
        BorderStyle = BorderStyle.None;
        Font = LaunchStyle.Body;
        ItemHeight = Font.Height * 3 + 8;
        BackColor = SystemColors.Window;
    }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        var row = (ActionRow)Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        var bg = selected ? (SystemInformation.HighContrast ? SystemColors.Highlight : Color.FromArgb(239, 238, 252)) : BackColor;
        var fg = selected && SystemInformation.HighContrast ? SystemColors.HighlightText : SystemColors.WindowText;
        var secondary = selected || SystemInformation.HighContrast ? fg : Color.FromArgb(75, 84, 101);
        var r = e.Bounds;
        using (var brush = new SolidBrush(bg)) e.Graphics.FillRectangle(brush, r);
        if (selected)
            using (var marker = new SolidBrush(LaunchStyle.Accent)) e.Graphics.FillRectangle(marker, r.Left, r.Top + 5, 3, r.Height - 10);
        int pad = Math.Max(10, Font.Height / 2);
        int size = Math.Min(r.Height - 2 * pad, Font.Height * 2);
        var iconRect = new Rectangle(r.Left + pad, r.Top + (r.Height - size) / 2, size, size);
        var b = row.Action;
        if (b.Group || b.Palette)
        {
            using (var brush = new SolidBrush(LaunchStyle.Accent)) e.Graphics.FillRectangle(brush, iconRect);
            TextRenderer.DrawText(e.Graphics, b.Group ? "▦" : "⌘", title, iconRect, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        else
        {
            var bitmap = images.Get(b.Target);
            if (bitmap != null) e.Graphics.DrawImage(bitmap, iconRect);
            else e.Graphics.DrawIcon(SystemIcons.Application, iconRect);
        }
        int right = r.Right - pad;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        if (!string.IsNullOrEmpty(row.Shortcut) && r.Width > Font.Height * 18)
        {
            int width = Math.Min(r.Width / 3, TextRenderer.MeasureText(row.Shortcut, detail).Width + 2 * pad);
            var badge = new Rectangle(right - width, r.Top + (r.Height - Font.Height - 6) / 2, width, Font.Height + 6);
            using (var brush = new SolidBrush(selected ? bg : SystemColors.Control)) e.Graphics.FillRectangle(brush, badge);
            TextRenderer.DrawText(e.Graphics, row.Shortcut, detail, badge, fg, flags | TextFormatFlags.HorizontalCenter);
            right = badge.Left - pad;
        }
        int left = iconRect.Right + pad;
        int mid = r.Top + r.Height / 2;
        TextRenderer.DrawText(e.Graphics, row.Name, title, new Rectangle(left, mid - title.Height, Math.Max(0,right-left), title.Height), fg, flags);
        TextRenderer.DrawText(e.Graphics, row.Detail, detail, new Rectangle(left, mid, Math.Max(0,right-left), detail.Height+3), secondary, flags);
        e.Graphics.DrawLine(SystemPens.ControlLight, left, r.Bottom-1, r.Right-pad, r.Bottom-1);
        e.DrawFocusRectangle();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { images.Dispose(); title.Dispose(); detail.Dispose(); }
        base.Dispose(disposing);
    }
}
