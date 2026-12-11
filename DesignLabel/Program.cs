using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace WindowsFormsApp5
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (!TryStartUpdate())
                Application.Run(new PrintEDP());
        }

        private static bool TryStartUpdate()
        {
            try
            {
                var localExecutable = Application.ExecutablePath;
                var executableName = Path.GetFileName(localExecutable);
                var pathFile = Path.Combine(Application.StartupPath, "PathUpdate.txt");
                if (!File.Exists(pathFile))
                    return false;

                var sourcePath = File.ReadAllText(pathFile).Trim();
                if (string.IsNullOrWhiteSpace(sourcePath))
                    return false;

                var sourceExecutable = Directory.Exists(sourcePath)
                    ? Path.Combine(sourcePath, executableName)
                    : sourcePath;
                if (!string.Equals(Path.GetFileName(sourceExecutable), executableName, StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(sourceExecutable) ||
                    File.GetLastWriteTimeUtc(sourceExecutable) <= File.GetLastWriteTimeUtc(localExecutable))
                    return false;

                if (MessageBox.Show("Đã có phiên bản PrintEDP mới. Bạn có muốn cập nhật?",
                    "Cập nhật PrintEDP", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
                    return false;

                using (var currentProcess = Process.GetCurrentProcess())
                using (var updater = Process.Start(new ProcessStartInfo
                {
                    FileName = Path.Combine(Application.StartupPath, "AutoUpdate.exe"),
                    Arguments = "--wait-for-pid " + currentProcess.Id + " --target-exe \"" + executableName + "\"",
                    WorkingDirectory = Application.StartupPath,
                    UseShellExecute = true
                }))
                    return updater != null;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể kiểm tra hoặc khởi động cập nhật PrintEDP: " + ex.Message,
                    "Cập nhật PrintEDP", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }
    }
}
