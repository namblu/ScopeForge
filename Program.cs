using ScopeForge.UI;

namespace ScopeForge;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (Cli.IsCliMode(args))
            Environment.Exit(Cli.Run(args));

        if (args.Length >= 2 && args[0] == "--screenshot")
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            CaptureUi(args[1], args.Length >= 3 ? args[2] : null);
            return;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        Application.ThreadException += (_, e) => ShowFatal(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ShowFatal(e.ExceptionObject as Exception);

        Application.Run(new MainForm());
    }

    static void CaptureUi(string path, string? imagePath = null)
    {
        try
        {
            var form = new MainForm
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-4000, -4000),
                ShowInTaskbar = false,
            };
            form.Show();
            for (int i = 0; i < 40; i++)
            {
                Application.DoEvents();
                Thread.Sleep(50);
            }
            if (imagePath is not null)
                form.DebugAddImage(imagePath);
            using var bmp = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            form.Close();
        }
        catch (Exception ex)
        {
            File.WriteAllText(path + ".error.txt", ex.ToString());
        }
    }

    static void ShowFatal(Exception? ex)    {
        MessageBox.Show("ScopeForge hit an unexpected error:\n\n" + (ex?.ToString() ?? "unknown"),
            "ScopeForge", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
