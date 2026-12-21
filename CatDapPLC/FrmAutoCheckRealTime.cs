using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Data.SqlClient;
using Advantech.Adam;
using Advantech.Common;
using System.IO.Ports;
using ModbusRTU;
using System.Diagnostics;
using System.Management;
using System.Text.RegularExpressions;

namespace CatDapPLC
{
    public partial class FrmAutoCheckRealTime : Form
    {
        private int m_iDITotal, m_iDOTotal;
        bool isConnectCom = false;
        bool checkthOrder = false;
        bool hasDataError = false;
        bool hasStatusUpdateError = false;

        bool[] bDI, bDO;
        int i = 0;
        int j = 0;
        int k = 0;
        int n = 0;
        int tt = 0;
        int CA = 0;
        string Machine = System.Environment.MachineName;

        static string ICom = "";
        static int IPort = 9600;

        static ushort LGreen = 2048;
        static ushort LYellow = 2049;

        static ushort LOff  = 2054;
        private const byte PlcSlaveAddress = 1;
        private const ushort PlcStatusAddress = 2050;
        private const ushort PlcStatusLength = 10;
        private ProductionSource selectedProductionSource;
        private bool hideFormOnShown = true;
        private const int PlcReconnectInterval = 15 * 60 * 1000;

        private sealed class ProductionSource
        {
            public readonly string Database;
            public readonly string Table;

            public ProductionSource(string database, string table)
            {
                Database = database;
                Table = table;
            }
        }

        private static readonly ProductionSource StampingWireSource =
            new ProductionSource("STOCKMANAGEMENT", "Control_StampingWire_Visualize_Status");
        private static readonly ProductionSource CutSource =
            new ProductionSource("SmartManagement", "Control_ProgramCalculatorCut_Visualize_ByDay");

        private static void WriteDiagnosticLog(string message)
        {
            try
            {
                string logPath = Path.Combine(Application.StartupPath, "AutoCheckRealTime.txt");
                File.AppendAllText(logPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " | " + message +
                    Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Logging must not prevent the PLC monitor from starting.
            }
        }

        private bool TrySelectProductionSource()
        {
            bool useTdCut = Machine.IndexOf("TD", StringComparison.OrdinalIgnoreCase) >= 0;
            bool useStampingWire = Machine.IndexOf("N", StringComparison.OrdinalIgnoreCase) >= 0 ||
                (!useTdCut && Machine.IndexOf("D", StringComparison.OrdinalIgnoreCase) >= 0) ||
                Machine.IndexOf("X", StringComparison.OrdinalIgnoreCase) >= 0;
            bool useCaCut = Machine.IndexOf("CA", StringComparison.OrdinalIgnoreCase) >= 0;
            int matchedProfiles = (useStampingWire ? 1 : 0) + (useTdCut ? 1 : 0) + (useCaCut ? 1 : 0);

            string executablePath = Application.ExecutablePath;
            string executableModified = File.Exists(executablePath)
                ? File.GetLastWriteTime(executablePath).ToString("yyyy-MM-dd HH:mm:ss")
                : "not found";
            WriteDiagnosticLog(
                "Profile check | Machine='" + Machine + "' | TD=" + useTdCut +
                " | StampingWire=" + useStampingWire + " | CA=" + useCaCut +
                " | MatchedProfiles=" + matchedProfiles + " | Exe='" + executablePath +
                "' | ExeModified='" + executableModified + "'");

            if (matchedProfiles != 1)
            {
                WriteDiagnosticLog("Profile rejected | Expected exactly one profile; startup stopped.");
                MessageBox.Show(
                    "Không thể chọn chương trình PLC theo tên máy: " + Machine +
                    Environment.NewLine + "Tên máy cần chứa duy nhất một nhóm: N/D/X, TD hoặc CA." +
                    Environment.NewLine + Environment.NewLine + "Chi tiết nhận diện:" +
                    Environment.NewLine + "- Nhóm TD: " + useTdCut +
                    Environment.NewLine + "- Nhóm N/D/X: " + useStampingWire +
                    Environment.NewLine + "- Nhóm CA: " + useCaCut +
                    Environment.NewLine + "- Tổng số nhóm khớp: " + matchedProfiles +
                    Environment.NewLine + "- File đang chạy: " + executablePath +
                    Environment.NewLine + "- File build lúc: " + executableModified +
                    Environment.NewLine + "- Log: " + Path.Combine(Application.StartupPath, "AutoCheckRealTime.txt"),
                    "Không xác định được chương trình", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Application.Exit();
                return false;
            }

            if (useStampingWire)
            {
                selectedProductionSource = StampingWireSource;
                hideFormOnShown = true;
            }
            else if (useTdCut)
            {
                selectedProductionSource = CutSource;
                hideFormOnShown = false;
            }
            else
            {
                selectedProductionSource = CutSource;
                hideFormOnShown = true;
            }

            Text = "FrmAutoCheckRealTime - " + Machine;
            WriteDiagnosticLog(
                "Profile selected | Database='" + selectedProductionSource.Database +
                "' | Table='" + selectedProductionSource.Table +
                "' | HideOnShown=" + hideFormOnShown);
            return true;
        }

        public FrmAutoCheckRealTime()
        {
            InitializeComponent();

        }
        #region Check Update ---------
        public void checkUpdate()
        {
            try
            {
                #region Update chuong trinh moi (Neu co)

                StreamReader strReader = new StreamReader(File.OpenRead(Directory.GetCurrentDirectory() + @"\PathUpdate.txt"));
                string pathsource = strReader.ReadLine();
                strReader.Close();
                string[] getIp = pathsource.Split('\\');
                if (PingToAddress(getIp[2]))
                {
                    string datemodifypathsource = "";
                    string datemodifypathdes = "";

                    DateTime modifysource = File.GetLastWriteTime(pathsource);
                    datemodifypathsource = modifysource.ToString();

                    string nameprogram = "";
                    DirectoryInfo diDirectoryInfo = new DirectoryInfo(Directory.GetCurrentDirectory());
                    FileInfo[] fileInfo = diDirectoryInfo.GetFiles("*.exe");

                    for (int i = 0; i < fileInfo.Length; i++)
                    {
                        if (fileInfo[i].Name.ToString() != "AutoUpdate.exe")
                        {
                            nameprogram = fileInfo[i].Name.ToString();
                            break;
                        }
                    }
                    DateTime modifydes = File.GetLastWriteTime(Directory.GetCurrentDirectory() + @"\" + nameprogram);
                    datemodifypathdes = modifydes.ToString();
                    if (modifysource > modifydes)
                    {
                        DialogResult dialogResult = MessageBox.Show("Đã có phiên bản mới, bạn có muốn cập nhật?", "Cập nhật", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                        if (dialogResult == DialogResult.Yes)
                        {

                            System.Diagnostics.Process.Start(Directory.GetCurrentDirectory() + @"\" + "AutoUpdate.exe");

                        }
                    }
                }
                #endregion
            }
            catch
            {

            }
        }

        public static bool PingToAddress(string IP)
        {
            try
            {
                System.Net.NetworkInformation.Ping PingSender = new System.Net.NetworkInformation.Ping();
                int TimeOut = 120;
                string PingData = "aaaa";
                byte[] Buffer = System.Text.Encoding.ASCII.GetBytes(PingData);
                PingReply PingReply = PingSender.Send(IP, TimeOut, Buffer);
                if (PingReply.Status == IPStatus.Success)
                {
                    return true;
                }
                else
                {
                    return false;
                }
            }
            catch { return false; }
        }

        #endregion Check Update -------

        void FormLoad()
        {
            if (!TrySelectProductionSource())
            {
                return;
            }

            timer3.Start();
            tt = 1;
            string connectionError;
            if (TryOpenCom(out connectionError))
            {
                CheckRealTime();
                if (!hasDataError)
                {
                    timer1.Start();
                }
            }
            else
            {
                ReportPlcConnectionFailure();
            }
        }

        private void FrmReadFile_Load(object sender, EventArgs e)
        {

            checkUpdate();
            FormLoad();
        }

        private bool TryOpenCom(out string connectionError)
        {
            connectionError = null;
            isConnectCom = false;
            modbusrtu.Instance().Close();

            string[] ports;
            try
            {
                ports = GetUsbSerialPorts();
            }
            catch (Exception ex)
            {
                connectionError = "Không thể xác định các cổng USB-Serial: " + ex.Message;
                WriteDiagnosticLog(connectionError);
                return false;
            }

            List<string> failures = new List<string>();

            foreach (string portName in ports)
            {
                try
                {
                    string openResult = modbusrtu.Instance().Open(portName, IPort, System.IO.Ports.Parity.Even);
                    if (openResult != portName + " opened successfully")
                    {
                        failures.Add(portName + ": " + openResult);
                        continue;
                    }

                    System.Collections.BitArray status = new System.Collections.BitArray(16, false);
                    string readResult = modbusrtu.Instance().FC01(
                        PlcSlaveAddress, PlcStatusAddress, PlcStatusLength, ref status);
                    if (readResult == "Read successful")
                    {
                        ICom = portName;
                        isConnectCom = true;
                        break;
                    }

                    failures.Add(portName + ": PLC không phản hồi đúng vùng Modbus đang cấu hình.");
                }
                catch (Exception ex)
                {
                    failures.Add(portName + ": " + ex.Message);
                }
                finally
                {
                    if (!isConnectCom)
                    {
                        modbusrtu.Instance().Close();
                    }
                }
            }

            if (!isConnectCom)
            {
                string details = ports.Length == 0
                    ? "Windows không tìm thấy cổng COM thuộc thiết bị USB-Serial."
                    : string.Join(Environment.NewLine, failures);
                connectionError = "Không tìm thấy PLC tương thích trên các cổng USB-Serial. " +
                    "Đang dò với 9600 baud, Even, slave 1, đọc coil 2050. " + details;
                WriteDiagnosticLog(connectionError);
                return false;
            }

            if (!isSendataOK(LGreen, true))
            {
                isConnectCom = false;
                modbusrtu.Instance().Close();
                connectionError = "Đã nhận PLC tại " + ICom +
                    " nhưng không ghi được coil báo đèn 2048.";
                WriteDiagnosticLog(connectionError);
                return false;
            }

            WriteDiagnosticLog("PLC connected | Port='" + ICom + "'");
            return true;
        }

        private void ReportPlcConnectionFailure()
        {
            ProgramCalculatorCut.ShowBalloonTip(
                5000, "Lỗi kết nối PLC",
                "PLC không phản hồi. Sẽ thử kết nối lại sau 15 phút.",
                ToolTipIcon.Error);
        }

        private void MarkPlcDisconnected(string message)
        {
            if (!isConnectCom)
            {
                return;
            }

            isConnectCom = false;
            timer1.Stop();
            modbusrtu.Instance().Close();
            WriteDiagnosticLog("PLC disconnected | " + message);
            ReportPlcConnectionFailure();
        }

        private static string[] GetUsbSerialPorts()
        {
            HashSet<string> usbPorts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID FROM Win32_PnPEntity " +
                "WHERE PNPDeviceID LIKE 'USB%' OR PNPDeviceID LIKE 'FTDIBUS%'"))
            using (ManagementObjectCollection devices = searcher.Get())
            {
                foreach (ManagementObject device in devices)
                {
                    string name = device["Name"] as string;
                    string pnpDeviceId = device["PNPDeviceID"] as string;
                    bool isUsbDevice = !string.IsNullOrEmpty(pnpDeviceId) &&
                        (pnpDeviceId.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) ||
                         pnpDeviceId.StartsWith(@"FTDIBUS\", StringComparison.OrdinalIgnoreCase));

                    if (isUsbDevice && !string.IsNullOrWhiteSpace(name))
                    {
                        Match match = Regex.Match(name, @"\bCOM\d+\b", RegexOptions.IgnoreCase);
                        if (match.Success)
                        {
                            usbPorts.Add(match.Value);
                        }
                    }
                }
            }

            return SerialPort.GetPortNames()
                .Where(port => usbPorts.Contains(port))
                .OrderBy(port => port)
                .ToArray();
        }

        private void ProgramCalculatorCut_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            this.Show();
            this.WindowState = FormWindowState.Normal;
        }

        DataAccess ac = new DataAccess();

        private void CheckRealTime()
        {
            try
            {
                if (DateTime.Now.Hour > 5 & DateTime.Now.Hour < 22)
                {
                    DateTime productionTime = DateTime.Now.AddMinutes(10);
                    string minuteProduction = productionTime.Hour + ":" +
                        (productionTime.Minute > 29 ? "30" : "00");
                    string selectedTargetQuery = "SELECT TOP (1) * FROM [" + selectedProductionSource.Database +
                        "].[dbo].[" + selectedProductionSource.Table +
                        "] WHERE [Machine] = @Machine AND [MinuteProduction] = @MinuteProduction";
                    DataTable targetData = ac.RunQuery(
                        selectedTargetQuery,
                        new SqlParameter("@Machine", Machine),
                        new SqlParameter("@MinuteProduction", minuteProduction));
                    if (targetData.Rows.Count == 0)
                    {
                        LblRealtime.Text = productionTime.ToString();
                        return;
                    }

                    double minuteCheck = productionTime.Minute > 29
                        ? productionTime.Minute - 30
                        : productionTime.Minute;
                    int target = Convert.ToInt32(targetData.Rows[0][5]);
                    int currentCycleMinute = Convert.ToInt32(targetData.Rows[0][7]);
                    double unitsPerMinute = Convert.ToDouble(targetData.Rows[0][9]);
                    if (minuteCheck < currentCycleMinute)
                    {
                        double totalTargetCurrent = currentCycleMinute * unitsPerMinute;
                        double targetMinute = minuteCheck * unitsPerMinute;
                        target = target - Convert.ToInt32(totalTargetCurrent.ToString("#0")) +
                            Convert.ToInt32(targetMinute.ToString("#0"));
                    }

                    int id = Convert.ToInt32(targetData.Rows[0][0]);
                    string actualQuery = "SELECT SUM([Actual]) AS [Actual] FROM [" + selectedProductionSource.Database +
                        "].[dbo].[" + selectedProductionSource.Table +
                        "] WHERE [Machine] = @Machine AND [id] <= @ID";
                    DataTable actualData = ac.RunQuery(
                        actualQuery,
                        new SqlParameter("@Machine", Machine),
                        new SqlParameter("@ID", id));
                    int actual = actualData.Rows[0][0] == DBNull.Value
                        ? 0
                        : Convert.ToInt32(actualData.Rows[0][0]);

                    LblTarget.Text = "Target: " + target;
                    LblActual.Text = "Actual: " + actual;
                    if (target > actual)
                    {
                        UnderTarget();
                    }
                    else
                    {
                        OverTarget();
                    }
                    LblRealtime.Text = productionTime.ToString();
                }
            }
            catch (Exception ex)
            {
                hasDataError = true;
                timer1.Stop();
                MessageBox.Show(
                    "Không thể đọc dữ liệu sản xuất hoặc cập nhật trạng thái PLC." +
                    Environment.NewLine + ex.Message,
                    "Lỗi xử lý dữ liệu", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        private void OverTarget()
        {
            SendData(LYellow, false);
            SendData(LGreen, true);
        }

        private void UnderTarget()
        {
            SendData(LYellow, true);
            SendData(LGreen, false);
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            if (tt == 1)
            {
                CheckRealTime();
            }
        }

        private void FrmAutoCheckRealTime_FormClosing(object sender, FormClosingEventArgs e)
        {
            timer1.Stop();
            timer2.Stop();
            timer3.Stop();
            if (isConnectCom)
            {
                SendData(LGreen, false);
                SendData(LYellow, false);
            }
            modbusrtu.Instance().Close();
        }

        private void BtnOrder_Click(object sender, EventArgs e)
        {

        }

        void ReadData()
        {
            if (!isConnectCom)
            {
                return;
            }

            System.Collections.BitArray ar = new System.Collections.BitArray(16, false);
            string readResult;
            try
            {
                readResult = modbusrtu.Instance().FC01(
                    PlcSlaveAddress, PlcStatusAddress, PlcStatusLength, ref ar);
            }
            catch (Exception ex)
            {
                MarkPlcDisconnected(ex.Message);
                return;
            }

            if (readResult != "Read successful")
            {
                MarkPlcDisconnected("PLC không phản hồi lệnh đọc Modbus: " + readResult);
                return;
            }

            try
            {
                string status = ar[0] || ar[1] ? "1" : "0";
                string updateDataStatus =
                    "UPDATE [SmartManagement].[dbo].[Control_ProgramVisualize_OrderStatus] " +
                    "SET [Status] = @Status WHERE [Machine] = @Machine";
                ac.RunQuery(updateDataStatus,
                    new SqlParameter("@Status", status),
                    new SqlParameter("@Machine", Machine));

                if (hasStatusUpdateError)
                {
                    WriteDiagnosticLog("PLC status database update recovered.");
                    hasStatusUpdateError = false;
                }
            }
            catch (Exception ex)
            {
                if (!hasStatusUpdateError)
                {
                    WriteDiagnosticLog("PLC status database update failed: " + ex.Message);
                    hasStatusUpdateError = true;
                }
            }
        }

        private void FrmAutoCheckRealTime_Shown(object sender, EventArgs e)
        {
            if (hideFormOnShown)
            {
                this.Hide();
            }
        }

        private void timer2_Tick(object sender, EventArgs e)
        {
            ReadData();
        }

        private void timer3_Tick(object sender, EventArgs e)
        {
            if (isConnectCom)
            {
                return;
            }

            WriteDiagnosticLog("PLC reconnect attempt started.");
            string connectionError;
            if (!TryOpenCom(out connectionError))
            {
                ReportPlcConnectionFailure();
                return;
            }

            hasDataError = false;
            CheckRealTime();
            if (!hasDataError)
            {
                timer1.Start();
            }

            WriteDiagnosticLog("PLC reconnect succeeded | Port='" + ICom + "'");
            ProgramCalculatorCut.ShowBalloonTip(
                5000, "Đã kết nối PLC",
                "PLC đã kết nối lại qua " + ICom + ".",
                ToolTipIcon.Info);
        }

        void SendData(ushort point, bool Value)
        {
            try
            {
                string isSend = "";
                for (int i = 0; i < 3; i++)
                {
                    isSend = modbusrtu.Instance().FC05(1, point, Value);
                    if (isSend == "Write successful")
                    {
                        return;
                    }
                }
                if (isSend != "Write successful")
                {
                }
            }
            catch
            {
            }
        }
        bool isSendataOK(ushort point, bool Value)
        {
            try
            {
                string isSend = "";
                isSend = modbusrtu.Instance().FC05(1, point, Value);
                if (isSend == "Write successful")
                    return true;

                else
                    return false;
            }
            catch
            {
                return false;
            }
        }

    }
}
