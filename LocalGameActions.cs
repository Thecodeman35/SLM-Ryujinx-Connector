using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace SLMDesktopConnector;

static class LocalGameActions
{
    static bool SafeFile(string root, string path)
    {
        string full = Path.GetFullPath(path);
        string baseDir = Path.GetFullPath(root);
        string relative = Path.GetRelativePath(baseDir, full);
        if (Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return false;
        if (!File.Exists(full) || (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) return false;
        for (var dir = Directory.GetParent(full); dir != null; dir = dir.Parent)
        {
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            if (string.Equals(dir.FullName.TrimEnd(Path.DirectorySeparatorChar),
                baseDir.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static List<string> FindRelatedFiles(string root, string id, List<string> copies)
    {
        if (!Regex.IsMatch(id, "^[0-9A-Fa-f]{16}$") || !id.EndsWith("000", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid base title ID.");
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string copy in copies)
        {
            if (!SafeFile(root, copy)) continue;
            string directory = Path.GetDirectoryName(copy)!;
            foreach (string path in Directory.EnumerateFiles(directory))
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext is not (".nsp" or ".nsz" or ".xci" or ".xcz")) continue;
                var match = Regex.Match(Path.GetFileName(path), @"\[([0-9A-Fa-f]{16})\]");
                if (!match.Success || !match.Groups[1].Value.StartsWith(id[..^3], StringComparison.OrdinalIgnoreCase)) continue;
                if (SafeFile(root, path)) found.Add(Path.GetFullPath(path));
            }
        }
        return found.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string? ChooseFile(IWin32Window owner, List<string> files)
    {
        using var dialog = new Form { Text = "Choose base game file", StartPosition = FormStartPosition.CenterParent,
            Size = new Size(720, 300), MinimizeBox = false, ShowInTaskbar = false };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 2 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var list = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
        list.Items.AddRange(files.Cast<object>().ToArray());
        list.SelectedIndex = 0;
        var ok = new Button { Text = "Play selected", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange(new Control[] { ok, cancel });
        layout.Controls.Add(list, 0, 0);
        layout.Controls.Add(buttons, 0, 1);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(owner) == DialogResult.OK ? list.SelectedItem as string : null;
    }

    public static List<string> ConfirmDelete(IWin32Window owner, string name, List<string> files, List<string> copies)
    {
        if (files.Count == 0) throw new FileNotFoundException("No matching local files were found. Scan local games again.");
        using var dialog = new Form { Text = "Delete files · " + name, StartPosition = FormStartPosition.CenterParent,
            Size = new Size(790, 390), MinimizeBox = false, ShowInTaskbar = false };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { AutoSize = true, Text = "Select the files to delete. Related updates and DLC are unchecked by default.\nWindows may permanently delete files on network drives." }, 0, 0);
        var list = new CheckedListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, CheckOnClick = true };
        foreach (var file in files) list.Items.Add(file);
        var firstBase = copies.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        int index = firstBase == null ? -1 : files.FindIndex(p => string.Equals(p, Path.GetFullPath(firstBase), StringComparison.OrdinalIgnoreCase));
        if (index >= 0) list.SetItemChecked(index, true);
        layout.Controls.Add(list, 0, 1);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var delete = new Button { Text = "Delete selected", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var selectAll = new Button { Text = "Select all", AutoSize = true };
        selectAll.Click += (_, _) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, true); };
        delete.Enabled = list.CheckedItems.Count > 0;
        list.ItemCheck += (_, e) => {
            int count = list.CheckedItems.Count + (e.NewValue == CheckState.Checked ? 1 : -1);
            delete.Enabled = count > 0;
        };
        buttons.Controls.AddRange(new Control[] { selectAll, delete, cancel });
        layout.Controls.Add(buttons, 0, 2);
        dialog.Controls.Add(layout);
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(owner) == DialogResult.OK ? list.CheckedItems.Cast<string>().ToList() : new List<string>();
    }

    public static List<string> DeleteFiles(string root, List<string> files)
    {
        var errors = new List<string>();
        foreach (string path in files)
        {
            try
            {
                if (!SafeFile(root, path)) throw new IOException("File is missing or outside the configured folder.");
                FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
            }
            catch (Exception ex) { errors.Add(path + " — " + ex.Message); }
        }
        return errors;
    }
}
