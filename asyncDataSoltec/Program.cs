using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace asyncDataSoltec
{
    static class Program
    {
        // Mutex to allow only one instance of the application
        static Mutex mutex = new Mutex(true, "GetDataDap");
        static string Machine = System.Environment.MachineName;
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            // Bắt sự kiện ngoại lệ không kiểm soát trong UI Thread
            Application.ThreadException += new System.Threading.ThreadExceptionEventHandler(Application_ThreadException);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException, true);
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
            if (!mutex.WaitOne(TimeSpan.Zero, true))
            {
                MessageBox.Show("Chương trình đang chạy!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Form1());
            // Release the mutex
            mutex.ReleaseMutex();
        }
        private static void Application_ThreadException(object sender, System.Threading.ThreadExceptionEventArgs e)
        {
            Exception ex = e.Exception;
            WriteStartupLog(ex);

            try
            {
                DataAccess ac = new DataAccess();
                DateTime now = DateTime.Now;
                string InsertData = string.Format("INSERT INTO  [STOCKMANAGEMENT].[dbo].[Log_Exception_Winform] ([app],[machine],[exception],[created_at]) VALUES ('{0}','{1}','{2}','{3}');", "GetDataDap", Machine, ex.StackTrace, now);
                ac.RunQuery(InsertData);
            }
            catch (Exception databaseException)
            {
                WriteStartupLog(databaseException);
            }
        }

        private static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            WriteStartupLog(e.ExceptionObject as Exception);
        }

        private static void WriteStartupLog(Exception ex)
        {
            if (ex == null)
                return;

            try
            {
                string directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "asyncDataSoltec");
                Directory.CreateDirectory(directory);
                string logPath = Path.Combine(directory, "startup.log");
                File.AppendAllText(
                    logPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine +
                    ex + Environment.NewLine +
                    "--------------------------------------------------" + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch
            {
            }
        }

    }
   
}
