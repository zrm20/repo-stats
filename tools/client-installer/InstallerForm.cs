using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace ClientInstaller;

internal sealed class InstallerForm : Form
{
    private readonly Bundle bundle;
    private readonly ComboBox folder = new() { Width = 440, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(530, 0) };
    private readonly CheckBox loader = new() { Text = "Set up BepInEx", AutoSize = true };
    private readonly Button install = new() { Text = "Install / update", AutoSize = true };
    private readonly Button remove = new() { Text = "Remove", AutoSize = true };
    private readonly Func<string, bool> confirm;

    internal InstallerForm(Bundle bundle, Func<string, bool>? confirm = null)
    {
        this.bundle = bundle;
        this.confirm = confirm ?? (message => MessageBox.Show(this, message, Text,
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK);
        Text = $"REPO Client {bundle.Version}";
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        var layout = new FlowLayoutPanel { AutoSize = true, Padding = new Padding(16), FlowDirection = FlowDirection.TopDown };
        var browse = new Button { Text = "Browse...", AutoSize = true };
        var details = new Button { Text = "Details", AutoSize = true };
        var cancel = new Button { Text = "Close", AutoSize = true };
        var destination = new FlowLayoutPanel { AutoSize = true };
        destination.Controls.AddRange([folder, browse]);
        var actions = new FlowLayoutPanel { AutoSize = true };
        actions.Controls.AddRange([install, remove, details, cancel]);
        layout.Controls.AddRange([new Label { Text = "Steam REPO folder", AutoSize = true }, destination, status, loader, actions]);
        Controls.Add(layout);
        CancelButton = cancel;
        cancel.Click += (_, _) => Close();
        browse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { ShowNewFolderButton = false };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                SelectFolder(dialog.SelectedPath);
        };
        folder.SelectedIndexChanged += (_, _) => Preview();
        loader.CheckedChanged += (_, _) => install.Enabled = loader.Checked;
        install.Click += (_, _) => Run(false);
        remove.Click += (_, _) => Run(true);
        details.Click += (_, _) => ShowDetails();
        if (confirm != null)
            return;
        try
        {
            foreach (var path in SteamFolders())
                folder.Items.Add(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A missing or unreadable library list still allows manual selection.
        }
        if (folder.Items.Count > 0)
            folder.SelectedIndex = 0;
        else
            Preview();
    }

    private static IEnumerable<string> SteamFolders()
    {
        var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (string.IsNullOrEmpty(steam))
            return [];
        var libraries = new List<string> { steam };
        var file = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(file))
        {
            foreach (Match match in Regex.Matches(File.ReadAllText(file), @"""path""\s+""([^""]+)"""))
                libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
        }
        return libraries.Select(path => Path.GetFullPath(Path.Combine(path, "steamapps", "common", "REPO")))
            .Where(path => File.Exists(Path.Combine(path, "REPO.exe"))).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private void SelectFolder(string path)
    {
        if (!folder.Items.Contains(path))
            folder.Items.Add(path);
        folder.SelectedItem = path;
    }

    private void Preview()
    {
        status.Tag = null;
        loader.Checked = false;
        loader.Visible = install.Enabled = remove.Enabled = false;
        status.Text = "Choose your REPO folder to preview changes.";
        if (folder.SelectedItem is not string path)
            return;
        try
        {
            var target = new Installation(bundle, path);
            remove.Enabled = true;
            var changes = target.Plan(false);
            loader.Visible = target.NeedsLoader;
            install.Enabled = !target.NeedsLoader;
            status.Text = $"{changes.Count(c => c.Before == null)} new, {changes.Count(c => c.Before != null && c.After != null)} updated, " +
                $"{changes.Count(c => c.After == null)} removed.";
        }
        catch (Exception error)
        {
            status.Text = "Unable to prepare installation. See Details.";
            status.Tag = error.Message;
        }
    }

    private void ShowDetails()
    {
        var lines = bundle.Catalog.Entries.Values.Select(entry => entry.Id).ToList();
        if (status.Tag is string errorMessage)
            lines.Add(errorMessage);
        else if (folder.SelectedItem is string path)
        {
            try
            {
                lines.AddRange(new Installation(bundle, path).Plan(false).Select(change => change.Path));
            }
            catch (Exception error)
            {
                lines.Add(error.Message);
            }
        }
        MessageBox.Show(this, string.Join(Environment.NewLine, lines), "Details");
    }

    private void Run(bool uninstall)
    {
        try
        {
            var target = new Installation(bundle, folder.Text);
            var changes = target.Plan(uninstall);
            var action = uninstall ? "Remove shared mods" : "Install or update shared mods";
            var setup = !uninstall && target.NeedsLoader ? "\nSet up BepInEx." : "";
            if (!confirm($"{action} in {folder.Text}?\n{changes.Count} file changes.{setup}"))
                return;
            target.Apply(uninstall, loader.Checked);
            Preview();
            status.Text = "Complete.";
        }
        catch (Exception error)
        {
            status.Text = "Operation failed. See Details.";
            status.Tag = error.Message;
        }
    }

    internal static void Verify(Bundle bundle, string game)
    {
        bool accepted = false;
        using var form = new InstallerForm(bundle, _ => accepted);
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-10000, -10000);
        form.Show();
        form.SelectFolder(game);
        if (form.install.Enabled || !form.loader.Visible)
            throw new InvalidOperationException("Missing loader consent prompt.");
        form.loader.Checked = true;
        form.install.PerformClick();
        if (Directory.Exists(Path.Combine(game, "BepInEx")))
            throw new InvalidOperationException("Cancellation changed the target.");
        accepted = true;
        form.install.PerformClick();
        if (form.status.Text != "Complete.")
            throw new InvalidOperationException("Guest installation failed.");
    }
}
