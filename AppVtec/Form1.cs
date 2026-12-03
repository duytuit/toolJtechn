using System;
using System.Configuration;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AppVtec
{
    public partial class Form1 : Form
    {
        private const string PdfBasePathEnvironmentVariable = "APPVTEC_PDF_BASE_PATH";

        public Form1()
        {
            checkUpdate();
            InitializeComponent();

            var savedBasePath = Environment.GetEnvironmentVariable(
                PdfBasePathEnvironmentVariable, EnvironmentVariableTarget.User);
            basePathTextBox.Text = string.IsNullOrWhiteSpace(savedBasePath)
                ? ConfigurationManager.AppSettings["PathDefault"] ?? string.Empty
                : savedBasePath;
        }

        private void Form1_Shown(object sender, EventArgs e)
        {
            scanTextBox.Focus();
        }

        private async void ScanTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter)
                return;

            e.SuppressKeyPress = true;
            var folder = basePathTextBox.Text.Trim();
            pdfPathTextBox.Clear();
            string scanCode;
            if (!TryExtractScanCode(scanTextBox.Text, out scanCode))
            {
                messageLabel.Text = "Nhập mã sản phẩm hoặc quét mã QR có mã sản phẩm ở trường thứ ba.";
                scanTextBox.Clear();
                return;
            }

            if (string.IsNullOrWhiteSpace(folder))
            {
                messageLabel.Text = "Chưa nhập thư mục PDF.";
                return;
            }

            scanTextBox.Enabled = false;
            openPdfButton.Enabled = false;
            messageLabel.Text = "Đang tìm PDF cho mã " + scanCode + "...";
            try
            {
                var pdfPath = await Task.Run(() => FindPdfPath(folder, scanCode));
                if (pdfPath == null)
                {
                    messageLabel.Text = "Không tìm thấy PDF cho mã " + scanCode + ".";
                    return;
                }

                pdfPathTextBox.Text = pdfPath;
                OpenPdf();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException)
            {
                messageLabel.Text = "Không thể truy cập thư mục PDF: " + ex.Message;
            }
            finally
            {
                openPdfButton.Enabled = true;
                scanTextBox.Enabled = true;
                scanTextBox.Clear();
                scanTextBox.Focus();
            }
        }

        private static bool TryExtractScanCode(string input, out string scanCode)
        {
            var fields = input.Split(',');
            scanCode = fields.Length >= 3 ? fields[2].Trim() : input.Trim();
            return fields.Length != 2 && scanCode.Length > 0 &&
                scanCode.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }

        private static string FindPdfPath(string folder, string scanCode)
        {
            var versionPrefix = scanCode + "-v";
            string bestPath = null;
            var bestVersion = -2;

            foreach (var path in Directory.EnumerateFiles(Path.GetFullPath(folder), "*.pdf"))
            {
                if (!string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase))
                    continue;

                var name = Path.GetFileNameWithoutExtension(path);
                var version = -1;
                if (!string.Equals(name, scanCode, StringComparison.OrdinalIgnoreCase) &&
                    (!name.StartsWith(versionPrefix, StringComparison.OrdinalIgnoreCase) ||
                     !int.TryParse(name.Substring(versionPrefix.Length), NumberStyles.None,
                         CultureInfo.InvariantCulture, out version)))
                {
                    continue;
                }

                if (version > bestVersion)
                {
                    bestVersion = version;
                    bestPath = path;
                }
            }

            return bestPath;
        }


        private void OpenPdfButton_Click(object sender, EventArgs e)
        {
            OpenPdf();
        }

        private void SaveBasePathButton_Click(object sender, EventArgs e)
        {
            var path = basePathTextBox.Text.Trim();
            var value = string.IsNullOrWhiteSpace(path) ? null : path;

            try
            {
                Environment.SetEnvironmentVariable(
                    PdfBasePathEnvironmentVariable, value, EnvironmentVariableTarget.User);
                Environment.SetEnvironmentVariable(
                    PdfBasePathEnvironmentVariable, value, EnvironmentVariableTarget.Process);
                messageLabel.Text = value == null
                    ? "Đã xóa đường dẫn PDF đã lưu."
                    : "Đã lưu đường dẫn PDF vào biến môi trường của tài khoản Windows.";
            }
            catch (ArgumentException ex)
            {
                messageLabel.Text = "Đường dẫn không thể lưu: " + ex.Message;
            }
            catch (System.Security.SecurityException ex)
            {
                messageLabel.Text = "Không có quyền lưu biến môi trường: " + ex.Message;
            }
        }

        private void OpenPdf()
        {
            var pdfLocation = pdfPathTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(pdfLocation))
            {
                messageLabel.Text = "Chưa có đường dẫn PDF để mở.";
                return;
            }

            if (!File.Exists(pdfLocation))
            {
                messageLabel.Text = "Không tìm thấy file PDF theo đường dẫn đã tra cứu.";
                return;
            }

            var pdfUri = new Uri(pdfLocation).AbsoluteUri;

            try
            {
                var viewerForm = new PdfViewerForm(pdfUri, GetSelectedScreenCount());
                viewerForm.Show(this);
                messageLabel.Text = "Đã mở PDF trong form mới.";
            }
            catch (InvalidOperationException ex)
            {
                messageLabel.Text = "Không thể mở form PDF: " + ex.Message;
            }
        }

        private int GetSelectedScreenCount()
        {
            if (threeScreensRadioButton.Checked)
                return 3;

            return twoScreensRadioButton.Checked ? 2 : 1;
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

                const string targetExecutable = "AppVtec.exe";
                string sourceExe = Directory.Exists(pathsource)
                    ? Path.Combine(pathsource, targetExecutable)
                    : pathsource;
                string localExe = Path.Combine(appDirectory, "AppVtec.exe");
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
    }
}
