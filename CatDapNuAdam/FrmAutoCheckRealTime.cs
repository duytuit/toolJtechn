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
using Advantech.Adam;
using Advantech.Common;
using System.IO.Ports;
using ModbusRTU;

namespace CatDapNuAdam
{
    public partial class FrmAutoCheckRealTime : Form
    {
        private int m_iDITotal, m_iDOTotal;
        bool isConnectCom = false;
        bool isFormLoaded = false;
        private string activePort = "";
        private DeviceType? activeDevice;
        private string Machine = Environment.MachineName;
        private const int DeviceReconnectInterval = 15 * 60 * 1000;
        Thread thrOrder, thrCheckrealtime;
        bool checkthOrder = false;
        bool checkthCheckrealtime = false;

        AdamCom adamCom;
        private Adam4000Config m_adamConfig;
        Adam4000Type m_Adam4000Type = Adam4000Type.Adam4055;
        bool[] bDI, bDO;
        int i = 0;
        int j = 0;
        int k = 0;
        int n = 0;
        int tt = 0;

        public FrmAutoCheckRealTime()
        {
            InitializeComponent();
            CmbDevice.SelectedItem = Properties.Settings.Default.DeviceType;
            if (CmbDevice.SelectedIndex < 0)
            {
                CmbDevice.SelectedIndex = 0;
            }
            //Control.CheckForIllegalCrossThreadCalls = false;

        }
        public void checkUpdate()
        {
            try
            {
                #region Update chuong trinh moi (Neu co)
                //Ð?c file PathUpdate.txt d? l?y du?ng d?n
                StreamReader strReader = new StreamReader(File.OpenRead(Directory.GetCurrentDirectory() + @"\PathUpdate.txt"));
                string pathsource = strReader.ReadLine();
                strReader.Close();
                string[] getIp = pathsource.Split('\\');
                if (PingToAddress(getIp[2]))
                {
                    string datemodifypathsource = "";
                    string datemodifypathdes = "";
                    //ktra datemodify chuong trinh tren server
                    DateTime modifysource = File.GetLastWriteTime(pathsource);
                    datemodifypathsource = modifysource.ToString();
                    //ktra chuong trinh tai may client
                    //Lay tên chuong trinh hien tai
                    string nameprogram = "";
                    DirectoryInfo diDirectoryInfo = new DirectoryInfo(Directory.GetCurrentDirectory());
                    FileInfo[] fileInfo = diDirectoryInfo.GetFiles("*.exe");
                    //Duyet cac file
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
                    if (modifysource > modifydes)//Neu datemodify khác nhau thì chay chuong trình copy file lên và thoát chuong trình
                    {
                        DialogResult dialogResult = MessageBox.Show("Đã có phiên bản mới, bạn có muốn cập nhật?", "Cập nhật", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                        if (dialogResult == DialogResult.Yes)
                        {
                            System.Diagnostics.Process.Start(Directory.GetCurrentDirectory() + @"\" + "AutoUpdate.exe");//chay chuong trình copy
                            Application.Exit();//thoát chuong trình hien tai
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

        void FormLoad()
        {
            isFormLoaded = true;
            ConnectSelectedDevice();
            timer5.Start();
        }

        private void ConnectSelectedDevice()
        {
            timer1.Stop();
            timer2.Stop();
            timer3.Stop();
            timer4.Stop();
            tt = 0;
            CheckAlamp = 0;
            i = 0;
            j = 0;
            n = 0;
            BtnOrder.BackColor = SystemColors.Control;
            DisconnectDevice();
            Open_com();
            if (GetSelectedDevice() == DeviceType.Adam && adamCom != null && adamCom.IsOpen)
            {
                CheckRealTime();
                timer1.Start();
                timer2.Start();
                m_iDITotal = DigitalInput.GetChannelTotal(m_Adam4000Type);
                m_iDOTotal = DigitalOutput.GetChannelTotal(m_Adam4000Type);
                tt = 1;
            }
            else if (isConnectCom)
            {
                CheckRealTime();
                timer1.Start();
                timer2.Start();
                tt = 1;
            }
            BtnOrder.Enabled = isConnectCom;
        }

        private bool ProbeSelectedDevice()
        {
            if (!isConnectCom)
            {
                return false;
            }

            try
            {
                if (activeDevice == DeviceType.Adam)
                {
                    return adamCom != null && adamCom.IsOpen &&
                        adamCom.DigitalInput(1).GetValues(
                            m_iDITotal, m_iDOTotal, out bDI, out bDO);
                }

                if (activeDevice == DeviceType.NuDam)
                {
                    System.Collections.BitArray inputs =
                        new System.Collections.BitArray(16, false);
                    string result = modbusrtu.Instance().FC01(1, 32, 10, ref inputs);
                    return string.Equals(
                        result, "Read successful", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception ex)
            {
                LogError("Lỗi kiểm tra kết nối " + GetSelectedDevice() + ": " + ex.Message);
            }

            return false;
        }

        private void FrmReadFile_Load(object sender, EventArgs e)
        {
            checkUpdate();
            FormLoad();
            //CheckRealTime();

        }

        public void Open_com()
        {
            isConnectCom = false;
            string[] ports = SerialPort.GetPortNames().OrderBy(port => port).ToArray();
            if (ports.Length == 0)
            {
                LblConnection.Text = "Không tìm thấy cổng COM.";
                return;
            }

            foreach (string portName in ports)
            {
                if (GetSelectedDevice() == DeviceType.Adam)
                {
                    int portNumber;
                    if (!TryGetPortNumber(portName, out portNumber))
                    {
                        continue;
                    }

                    AdamCom candidate = new AdamCom(portNumber);
                    try
                    {
                        candidate.Checksum = false;
                        candidate.OpenComPort();
                        if (!candidate.IsOpen)
                        {
                            candidate.CloseComPort();
                            continue;
                        }

                        candidate.SetComPortState(Baudrate.Baud_9600, Databits.Eight, Advantech.Common.Parity.None, Stopbits.One);
                        candidate.SetComPortTimeout(1000, 1000, 1000, 1000, 1000);
                        Adam4000Config configuration;
                        if (!candidate.Configuration(1).GetModuleConfig(out configuration))
                        {
                            candidate.CloseComPort();
                            continue;
                        }

                        adamCom = candidate;
                        m_adamConfig = configuration;
                        activePort = portName;
                        activeDevice = DeviceType.Adam;
                        isConnectCom = true;
                        SetAdamOutputsOff();
                        break;
                    }
                    catch (Exception ex)
                    {
                        if (candidate.IsOpen)
                        {
                            candidate.CloseComPort();
                        }
                        LogError("Không thể kiểm tra cổng " + portName + ": " + ex.Message);
                    }
                }
                else
                {
                    try
                    {
                        CloseModbusConnection();
                        string openResult = modbusrtu.Instance().Open(portName, 9600, System.IO.Ports.Parity.None);
                        if (!string.Equals(openResult, portName + " opened successfully", StringComparison.OrdinalIgnoreCase))
                        {
                            CloseModbusConnection();
                            continue;
                        }

                        System.Collections.BitArray probeInputs = new System.Collections.BitArray(16, false);
                        string probeResult = modbusrtu.Instance().FC01(1, 32, 10, ref probeInputs);
                        if (!string.Equals(probeResult, "Read successful", StringComparison.OrdinalIgnoreCase))
                        {
                            CloseModbusConnection();
                            continue;
                        }

                        activePort = portName;
                        activeDevice = DeviceType.NuDam;
                        isConnectCom = true;
                        modbusrtu.Instance().FC06(1, 485, 6);
                        for (ushort point = 4; point <= 7; point++)
                        {
                            SendData(point, false);
                        }
                        break;
                    }
                    catch (Exception ex)
                    {
                        CloseModbusConnection();
                        LogError("Không thể kiểm tra cổng " + portName + ": " + ex.Message);
                    }
                }
            }

            LblConnection.Text = isConnectCom
                ? "Đã kết nối " + GetSelectedDevice() + " qua " + activePort
                : "Không tìm thấy thiết bị " + GetSelectedDevice() + " trên các cổng COM.";
        }

        private enum DeviceType
        {
            Adam,
            NuDam
        }

        private string GetTargetTable()
        {
            if (Machine.IndexOf("CA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                Machine.IndexOf("TD", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "[SmartManagement].[dbo].[Control_ProgramCalculatorCut_Visualize_ByDay]";
            }

            if (Machine.IndexOf("D", StringComparison.OrdinalIgnoreCase) >= 0 ||
                Machine.IndexOf("X", StringComparison.OrdinalIgnoreCase) >= 0 ||
                Machine.IndexOf("N", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "[STOCKMANAGEMENT].[dbo].[Control_StampingWire_Visualize_Status]";
            }

            return GetSelectedDevice() == DeviceType.Adam
                ? "[SmartManagement].[dbo].[Control_ProgramCalculatorCut_Visualize_ByDay]"
                : "[STOCKMANAGEMENT].[dbo].[Control_StampingWire_Visualize_Status]";
        }

        private ushort GetOrderOutput()
        {
            if (GetSelectedDevice() == DeviceType.NuDam &&
                Machine.IndexOf("D", StringComparison.OrdinalIgnoreCase) >= 0 &&
                Machine.IndexOf("TD", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return 6;
            }

            return 4;
        }

        private ushort GetTargetSignalOutput()
        {
            if (GetSelectedDevice() == DeviceType.NuDam &&
                Machine.IndexOf("D", StringComparison.OrdinalIgnoreCase) >= 0 &&
                Machine.IndexOf("TD", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return 4;
            }

            return 6;
        }

        private void UpdateOrderStatus(bool active)
        {
            string machineName = Machine.Replace("'", "''");
            string status = active ? "1" : "0";
            ac.RunQuery("UPDATE [SmartManagement].[dbo].[Control_ProgramVisualize_OrderStatus] " +
                        "SET [Status] = '" + status + "' WHERE [Machine] = '" + machineName + "'");
        }

        private DeviceType GetSelectedDevice()
        {
            return CmbDevice.SelectedItem != null &&
                   string.Equals(CmbDevice.SelectedItem.ToString(), "NuDam", StringComparison.OrdinalIgnoreCase)
                ? DeviceType.NuDam
                : DeviceType.Adam;
        }

        private static bool TryGetPortNumber(string portName, out int portNumber)
        {
            portNumber = 0;
            return portName.StartsWith("COM", StringComparison.OrdinalIgnoreCase) &&
                   int.TryParse(portName.Substring(3), out portNumber);
        }

        private void SetAdamOutputsOff()
        {
            for (ushort point = 4; point <= 7; point++)
            {
                if (!adamCom.DigitalOutput(1).SetValue(point, false))
                {
                    LogError("Không thể tắt output Adam " + point + ".");
                }
            }
        }

        private void CloseModbusConnection()
        {
            try
            {
                modbusrtu.Instance().Close();
            }
            catch (Exception ex)
            {
                LogError("Không thể đóng kết nối Modbus: " + ex.Message);
            }
        }

        private void DisconnectDevice()
        {
            if (!activeDevice.HasValue)
            {
                adamCom = null;
                isConnectCom = false;
                activePort = "";
                return;
            }

            if (activeDevice == DeviceType.Adam && adamCom != null && adamCom.IsOpen)
            {
                try
                {
                    SetAdamOutputsOff();
                }
                catch (Exception ex)
                {
                    LogError("Không thể dừng output Adam: " + ex.Message);
                }
                finally
                {
                    try
                    {
                        adamCom.CloseComPort();
                    }
                    catch (Exception ex)
                    {
                        LogError("Không thể đóng kết nối Adam: " + ex.Message);
                    }
                }
            }
            else if (activeDevice == DeviceType.NuDam && isConnectCom)
            {
                try
                {
                    for (ushort point = 4; point <= 7; point++)
                    {
                        string result = modbusrtu.Instance().FC05(1, point, false);
                        if (!string.Equals(result, "Write successful", StringComparison.OrdinalIgnoreCase))
                        {
                            LogError("Không thể tắt output NuDam " + point + ".");
                        }
                    }
                }
                catch (Exception ex)
                {
                    LogError("Không thể dừng output NuDam: " + ex.Message);
                }
                finally
                {
                    CloseModbusConnection();
                }
            }

            if (adamCom != null && adamCom.IsOpen)
            {
                try
                {
                    adamCom.CloseComPort();
                }
                catch (Exception ex)
                {
                    LogError("Không thể đóng kết nối Adam: " + ex.Message);
                }
            }

            adamCom = null;
            isConnectCom = false;
            activePort = "";
            activeDevice = null;
        }

        private void CmbDevice_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!isFormLoaded)
            {
                return;
            }

            Properties.Settings.Default.DeviceType = GetSelectedDevice().ToString();
            Properties.Settings.Default.Save();
            ConnectSelectedDevice();
        }

        private void ProgramCalculatorCut_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            this.Show();
            this.WindowState = FormWindowState.Normal;
        }
        //int countI = 0;
        public void press_button()
        {
            try
            {
                bool inputIsActive;
                if (GetSelectedDevice() == DeviceType.Adam)
                {
                    if (adamCom == null || !adamCom.IsOpen ||
                        !adamCom.DigitalInput(1).GetValues(m_iDITotal, m_iDOTotal, out bDI, out bDO))
                    {
                        return;
                    }
                    inputIsActive = !bDI[0];
                }
                else
                {
                    System.Collections.BitArray inputs = new System.Collections.BitArray(16, false);
                    string result = modbusrtu.Instance().FC01(1, 32, 10, ref inputs);
                    if (!string.Equals(result, "Read successful", StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                    inputIsActive = !inputs[0];
                }

                if (inputIsActive)
                {
                    k = 1;
                    if (n == 1 && i == 0)
                    {
                        SendData(GetOrderOutput(), true);
                        j = 1;
                        i = 1;
                        timer3.Start();
                        timer4.Start();
                        UpdateOrderStatus(true);
                    }
                    else if (j == 0 && i == 1)
                    {
                        i = 0;
                        n = 0;
                        timer3.Stop();
                        timer4.Stop();
                        SendData(GetOrderOutput(), false);
                        SendData(05, false);
                        UpdateOrderStatus(false);
                    }
                }
                else
                {
                    k = 0;
                    j = 0;
                    n = 1;
                }
            }
            catch (Exception ex)
            {
                LogError("Lỗi đọc nút: " + ex.Message);
            }
        }

     
        DataAccess ac = new DataAccess();
        private void CheckRealTime()
        {
            DateTime productionTime = DateTime.Now.AddMinutes(10);
            LblTarget.Text = "Target: --";
            LblActual.Text = "Actual: --";

            try
            {
                if (DateTime.Now.Hour > 5 && DateTime.Now.Hour < 22)
                {
                    string minuteProduction = productionTime.Minute > 29 ? "30" : "00";
                    string formattedTime = productionTime.ToString("HH", System.Globalization.CultureInfo.InvariantCulture) + ":" + minuteProduction;
                    string unpaddedTime = productionTime.Hour.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + minuteProduction;
                    string machineName = Machine.Replace("'", "''");
                    string targetTable = GetTargetTable();
                    DataTable GetDataTarget = ac.RunQuery(
                        "SELECT * FROM " + targetTable +
                        " WHERE [Machine] = '" + machineName +
                        "' AND (MinuteProduction = '" + formattedTime +
                        "' OR MinuteProduction = '" + unpaddedTime + "')");

                    if (GetDataTarget.Rows.Count == 0)
                    {
                        LblRealtime.Text = productionTime.ToString() + " - Không có dữ liệu target";
                        return;
                    }

                    DataRow targetRow = GetDataTarget.Rows[0];
                    double minuteCheck = productionTime.Minute > 29 ? productionTime.Minute - 30 : productionTime.Minute;
                    int target = Int32.Parse(targetRow[5].ToString());
                    if (minuteCheck < Int32.Parse(targetRow[7].ToString()))
                    {
                        double targetMinute = minuteCheck * double.Parse(targetRow[9].ToString());
                        double totalTargetCurrent = double.Parse(targetRow[7].ToString()) * double.Parse(targetRow[9].ToString());
                        target = target - Int32.Parse(totalTargetCurrent.ToString("#0"));
                        target = target + Int32.Parse(targetMinute.ToString("#0"));
                    }

                    int id = Int32.Parse(targetRow[0].ToString());
                    DataTable getDataActual = ac.RunQuery(
                        "SELECT SUM(Actual) AS [Actual] FROM " + targetTable +
                        " WHERE [Machine] = '" + machineName + "' AND id <= '" + id + "'");
                    object actualValue = getDataActual.Rows.Count > 0 ? getDataActual.Rows[0]["Actual"] : DBNull.Value;
                    int actual = actualValue == DBNull.Value ? 0 : Convert.ToInt32(actualValue);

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
                else
                {
                    LblRealtime.Text = productionTime.ToString() + " - Ngoài giờ lấy target";
                }
            }
            catch (Exception ex)
            {
                LblRealtime.Text = productionTime.ToString() + " ERR";
                LogError("Lỗi kiểm tra sản lượng: " + ex.Message);
            }
        }
        private void OverTarget()
        {
            SendData(7, false);
            SendData(GetTargetSignalOutput(), true);
        }

        private void UnderTarget()
        {
            SendData(7, true);
            SendData(GetTargetSignalOutput(), false);
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            if (tt == 1)
            {
                CheckRealTime();
            }
        }
        int CheckAlamp = 0;

        bool istimer3 = true;
        private void timer3_Tick(object sender, EventArgs e)
        {
            if (tt == 1)
            {
                istimer3 = !istimer3;
                if(istimer3)
                {
                    SendData(5, true);
                }
                else
                {
                    SendData(5, false);
                }
            }           
        }

        private void timer4_Tick(object sender, EventArgs e)
        {
            if (tt == 1 && CheckAlamp == 1)
            {
                // Giữ đèn order sáng trong khi trạng thái đang active; không tắt
                // output này sau mỗi chu kỳ vì sẽ làm đèn mất sáng ngay.
                SendData(GetOrderOutput(), true);
            }
        }

        private void timer5_Tick(object sender, EventArgs e)
        {
            if (ProbeSelectedDevice())
            {
                return;
            }

            string deviceName = GetSelectedDevice().ToString();
            LogError(deviceName + " không phản hồi kiểm tra kết nối; đang thử kết nối lại.");
            LblConnection.Text = "Mất kết nối " + deviceName + ", đang thử kết nối lại...";

            try
            {
                ConnectSelectedDevice();
            }
            catch (Exception ex)
            {
                isConnectCom = false;
                BtnOrder.Enabled = false;
                LblConnection.Text = "Không kết nối được " + deviceName + "; sẽ thử lại sau 15 phút.";
                LogError("Lỗi kết nối lại " + deviceName + ": " + ex.Message);
            }

            if (isConnectCom)
            {
                ProgramCalculatorCut.ShowBalloonTip(
                    5000, "Đã kết nối thiết bị",
                    deviceName + " đã kết nối lại qua " + activePort + ".",
                    ToolTipIcon.Info);
            }
            else
            {
                ProgramCalculatorCut.ShowBalloonTip(
                    5000, "Mất kết nối thiết bị",
                    deviceName + " chưa phản hồi. Sẽ thử lại sau 15 phút.",
                    ToolTipIcon.Error);
            }
        }

        private void FrmAutoCheckRealTime_FormClosing(object sender, FormClosingEventArgs e)
        {
            timer1.Stop();
            timer2.Stop();
            timer3.Stop();
            timer4.Stop();
            timer5.Stop();
            DisconnectDevice();
        }
        //void OrderTH()
        //{
        //    if (CheckAlamp == 0)
        //    {
        //        CheckAlamp = 1;
        //        BtnOrder.BackColor = Color.Red;
        //        SendData(4, true);
        //    }
        //    else
        //    {
        //        CheckAlamp = 0;
        //        BtnOrder.BackColor = Color.Green;
        //        SendData(4, false);
        //    }
        //    checkthOrder = false;
        //}
        private void BtnOrder_Click(object sender, EventArgs e)
        {
            if (!checkthOrder)
            {
                checkthOrder = true;
                //thrOrder = new Thread(OrderTH);
                //thrOrder.IsBackground = true;
                //thrOrder.Start();
                if (CheckAlamp == 0)
                {
                    CheckAlamp = 1;
                    BtnOrder.BackColor = Color.Red;
                    SendData(GetOrderOutput(), true);
                    timer3.Start();
                }
                else
                {
                    CheckAlamp = 0;
                    BtnOrder.BackColor = Color.Green;
                    //SendData(4, false);
                    timer3.Stop();
                    SendData(5, false);
                    SendData(GetOrderOutput(), false);

                }
                checkthOrder = false;
            }

        }
        bool istimer2 = true;
        private void timer2_Tick(object sender, EventArgs e)
        {
            if (tt == 1)
            {
                if(istimer2)
                {
                    istimer2 = false;
                    if (isConnectCom)
                    {
                        press_button();
                    }
                    //Open_com();
                    istimer2 = true;
                }

            }
        }
        void SendData(ushort point, bool Value)
        {
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    bool sent;
                    if (GetSelectedDevice() == DeviceType.Adam)
                    {
                        sent = adamCom != null && adamCom.IsOpen &&
                               adamCom.DigitalOutput(1).SetValue(point, Value);
                    }
                    else
                    {
                        string result = modbusrtu.Instance().FC05(1, point, Value);
                        sent = string.Equals(result, "Write successful", StringComparison.OrdinalIgnoreCase);
                    }

                    if (sent)
                    {
                        return;
                    }
                }
                LogError("Ghi output " + point + " thất bại.");
            }
            catch (Exception ex)
            {
                LogError("Lỗi ghi output " + point + ": " + ex.Message);
            }
        }

        private void LogError(string message)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "log.txt");
            File.AppendAllText(path, DateTime.Now + ": " + message + Environment.NewLine);
        }
        //bool isSendataOK(ushort point, bool Value)
        //{
        //    try
        //    {
        //        string isSend = "";
        //        isSend = modbusrtu.Instance().FC05(1, point, Value);
        //        if (isSend == "Write successful")
        //            return true;

        //        else
        //            return false;
        //    }
        //    catch
        //    {
        //        return false;
        //    }
        //}

    }
}
