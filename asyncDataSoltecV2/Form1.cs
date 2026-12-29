using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Configuration;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace asyncDataSoltecV2
{
    public partial class Form1 : Form
    {
        string file_path = ConfigurationManager.AppSettings["path_soltec"];
        static string Machine = System.Environment.MachineName;
        private int _hourlyProcessingInProgress;
        private bool _sourcePathWarningShown;
        public Form1()
        {
            InitializeComponent();
            Rectangle workingArea = Screen.GetWorkingArea(this);
            this.Location = new Point(workingArea.Right - Size.Width, workingArea.Bottom - Size.Height);
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.WindowState = FormWindowState.Minimized;
            this.ShowInTaskbar = false;
            this.notifyIcon1.Text = "asyncDataSoltec - đang chạy";
        }
        public void checkUpdate()
        {
            try
            {
                #region Update chuong trinh moi (Neu co)
                //Đọc đường dẫn cập nhật từ PathUpdate.txt cạnh file chạy chương trình
                string appDirectory = AppDomain.CurrentDomain.BaseDirectory;
                string pathFile = Path.Combine(appDirectory, "PathUpdate.txt");
                string pathsource = File.Exists(pathFile)
                    ? File.ReadAllText(pathFile).Trim()
                    : null;
                if (string.IsNullOrWhiteSpace(pathsource))
                    return;

                string localExe = Process.GetCurrentProcess().MainModule.FileName;
                string targetExecutable = Path.GetFileName(localExe);
                string sourceExe = Directory.Exists(pathsource)
                    ? Path.Combine(pathsource, targetExecutable)
                    : pathsource;
                if (!Path.GetFileName(sourceExe).Equals(targetExecutable, StringComparison.OrdinalIgnoreCase))
                    return;

                if (!File.Exists(sourceExe) || !File.Exists(localExe))
                    return;

                DateTime sourceLastWriteTime = File.GetLastWriteTimeUtc(sourceExe);
                DateTime localLastWriteTime = File.GetLastWriteTimeUtc(localExe);
                if (sourceLastWriteTime > localLastWriteTime)
                {
                    DialogResult dialogResult = MessageBox.Show("Đã có phiên bản mới, bạn có muốn cập nhật?", "Cập nhật", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    if (dialogResult == DialogResult.Yes)
                    {
                        Process currentProcess = Process.GetCurrentProcess();
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = Path.Combine(appDirectory, "AutoUpdate.exe"),
                            Arguments = "--wait-for-pid " + currentProcess.Id + " --target-exe " + targetExecutable,
                            UseShellExecute = true
                        });
                        Application.Exit();
                        currentProcess.Kill();
                    }
                }
                #endregion
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi kiểm tra cập nhật: " + ex.Message, "Cập nhật", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        private void Form1_Load(object sender, EventArgs e)
        {
            checkUpdate();
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized)
            {
                this.Hide();
            }
        }
        private void notifyIcon1_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            this.Show();
            this.WindowState = FormWindowState.Normal;
        }
    }
}
