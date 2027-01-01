using System.Runtime.InteropServices;

namespace ClientInstaller;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 0)
            AttachConsole(-1);
        try
        {
            using var bundle = new Bundle();
            if (args is ["--pack", var mods, var version, var loader, var output] &&
                !typeof(Program).Assembly.GetManifestResourceNames().Contains("client.zip"))
            {
                bundle.Build(mods, version, loader, output);
                return 0;
            }

            bundle.Extract();
            if (args is ["--verify"])
            {
                ApplicationConfiguration.Initialize();
                bundle.Verify();
                return 0;
            }
            if (args.Length == 0)
            {
                ApplicationConfiguration.Initialize();
                Application.Run(new InstallerForm(bundle));
                return 0;
            }

            if (args.Length < 2 || args[0] is not ("install" or "remove" or "plan") ||
                args.Length > 2 && !(args is ["install", _, "--setup"]))
                throw new ArgumentException("Use plan <REPO folder>, install <REPO folder> [--setup] or remove <REPO folder>.");

            var install = new Installation(bundle, args[1]);
            bool remove = args[0] == "remove";
            Console.WriteLine($"REPO Client {bundle.Version}  {Path.GetFullPath(args[1])}");
            if (!remove && install.NeedsLoader)
                Console.WriteLine("BepInEx setup required.");
            foreach (var change in install.Plan(remove))
                Console.WriteLine($"{change.Path}  {change.Before ?? "-"} -> {change.After ?? "-"}");
            if (args[0] != "plan")
            {
                install.Apply(remove, args.Length == 3);
                Console.WriteLine("Complete.");
            }
            return 0;
        }
        catch (Exception error)
        {
            if (args.Length == 0)
                MessageBox.Show(error.Message, "REPO Client", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else
                Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
