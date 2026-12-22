
namespace CatDapNuAdam
{
    partial class FrmAutoCheckRealTime
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(FrmAutoCheckRealTime));
            this.timer1 = new System.Windows.Forms.Timer(this.components);
            this.ProgramCalculatorCut = new System.Windows.Forms.NotifyIcon(this.components);
            this.LblRealtime = new System.Windows.Forms.Label();
            this.LblTarget = new System.Windows.Forms.Label();
            this.LblActual = new System.Windows.Forms.Label();
            this.BtnOrder = new System.Windows.Forms.Button();
            this.timer2 = new System.Windows.Forms.Timer(this.components);
            this.timer3 = new System.Windows.Forms.Timer(this.components);
            this.timer4 = new System.Windows.Forms.Timer(this.components);
            this.timer5 = new System.Windows.Forms.Timer(this.components);
            this.LblDevice = new System.Windows.Forms.Label();
            this.CmbDevice = new System.Windows.Forms.ComboBox();
            this.LblConnection = new System.Windows.Forms.Label();
            this.SuspendLayout();
            // 
            // timer1
            // 
            this.timer1.Interval = 30000;
            this.timer1.Tick += new System.EventHandler(this.timer1_Tick);
            // 
            // ProgramCalculatorCut
            // 
            this.ProgramCalculatorCut.Icon = ((System.Drawing.Icon)(resources.GetObject("ProgramCalculatorCut.Icon")));
            this.ProgramCalculatorCut.Text = "Auto_RealTime";
            this.ProgramCalculatorCut.Visible = true;
            this.ProgramCalculatorCut.MouseDoubleClick += new System.Windows.Forms.MouseEventHandler(this.ProgramCalculatorCut_MouseDoubleClick);
            // 
            // LblRealtime
            // 
            this.LblRealtime.AutoSize = true;
            this.LblRealtime.Font = new System.Drawing.Font("Microsoft Sans Serif", 20.25F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.LblRealtime.Location = new System.Drawing.Point(6, 16);
            this.LblRealtime.Name = "LblRealtime";
            this.LblRealtime.Size = new System.Drawing.Size(0, 31);
            this.LblRealtime.TabIndex = 80;
            // 
            // LblTarget
            // 
            this.LblTarget.AutoSize = true;
            this.LblTarget.Font = new System.Drawing.Font("Microsoft Sans Serif", 13.8F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.LblTarget.Location = new System.Drawing.Point(8, 62);
            this.LblTarget.Margin = new System.Windows.Forms.Padding(2, 0, 2, 0);
            this.LblTarget.Name = "LblTarget";
            this.LblTarget.Size = new System.Drawing.Size(69, 24);
            this.LblTarget.TabIndex = 81;
            this.LblTarget.Text = "Target:";
            // 
            // LblActual
            // 
            this.LblActual.AutoSize = true;
            this.LblActual.Font = new System.Drawing.Font("Microsoft Sans Serif", 13.8F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.LblActual.Location = new System.Drawing.Point(8, 95);
            this.LblActual.Margin = new System.Windows.Forms.Padding(2, 0, 2, 0);
            this.LblActual.Name = "LblActual";
            this.LblActual.Size = new System.Drawing.Size(67, 24);
            this.LblActual.TabIndex = 81;
            this.LblActual.Text = "Actual:";
            // 
            // BtnOrder
            // 
            this.BtnOrder.Enabled = false;
            this.BtnOrder.Location = new System.Drawing.Point(170, 120);
            this.BtnOrder.Margin = new System.Windows.Forms.Padding(2);
            this.BtnOrder.Name = "BtnOrder";
            this.BtnOrder.Size = new System.Drawing.Size(128, 44);
            this.BtnOrder.TabIndex = 82;
            this.BtnOrder.Text = "Order";
            this.BtnOrder.UseVisualStyleBackColor = true;
            this.BtnOrder.Click += new System.EventHandler(this.BtnOrder_Click);
            // 
            // timer2
            // 
            this.timer2.Interval = 700;
            this.timer2.Tick += new System.EventHandler(this.timer2_Tick);
            // 
            // timer3
            // 
            this.timer3.Tick += new System.EventHandler(this.timer3_Tick);
            // 
            // timer4
            // 
            this.timer4.Interval = 5000;
            this.timer4.Tick += new System.EventHandler(this.timer4_Tick);
            // 
            // timer5
            // 
            this.timer5.Interval = DeviceReconnectInterval;
            this.timer5.Tick += new System.EventHandler(this.timer5_Tick);
            // 
            // LblDevice
            // 
            this.LblDevice.AutoSize = true;
            this.LblDevice.Location = new System.Drawing.Point(8, 136);
            this.LblDevice.Name = "LblDevice";
            this.LblDevice.Size = new System.Drawing.Size(47, 13);
            this.LblDevice.TabIndex = 83;
            this.LblDevice.Text = "Thiết bị:";
            // 
            // CmbDevice
            // 
            this.CmbDevice.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.CmbDevice.FormattingEnabled = true;
            this.CmbDevice.Items.AddRange(new object[] {
            "Adam",
            "NuDam"});
            this.CmbDevice.Location = new System.Drawing.Point(61, 132);
            this.CmbDevice.Name = "CmbDevice";
            this.CmbDevice.Size = new System.Drawing.Size(92, 21);
            this.CmbDevice.TabIndex = 84;
            this.CmbDevice.SelectedIndexChanged += new System.EventHandler(this.CmbDevice_SelectedIndexChanged);
            // 
            // LblConnection
            // 
            this.LblConnection.AutoSize = true;
            this.LblConnection.Location = new System.Drawing.Point(8, 177);
            this.LblConnection.Name = "LblConnection";
            this.LblConnection.Size = new System.Drawing.Size(0, 13);
            this.LblConnection.TabIndex = 85;
            // 
            // FrmAutoCheckRealTime
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = System.Drawing.Color.Cornsilk;
            this.ClientSize = new System.Drawing.Size(441, 202);
            this.Controls.Add(this.LblConnection);
            this.Controls.Add(this.CmbDevice);
            this.Controls.Add(this.LblDevice);
            this.Controls.Add(this.BtnOrder);
            this.Controls.Add(this.LblActual);
            this.Controls.Add(this.LblTarget);
            this.Controls.Add(this.LblRealtime);
            this.Cursor = System.Windows.Forms.Cursors.Hand;
            this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
            this.Name = "FrmAutoCheckRealTime";
            this.Text = "Form1";
            this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.FrmAutoCheckRealTime_FormClosing);
            this.Load += new System.EventHandler(this.FrmReadFile_Load);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.Timer timer1;
        private System.Windows.Forms.NotifyIcon ProgramCalculatorCut;
        private System.Windows.Forms.Label LblRealtime;
        private System.Windows.Forms.Label LblTarget;
        private System.Windows.Forms.Label LblActual;
        private System.Windows.Forms.Button BtnOrder;
        private System.Windows.Forms.Timer timer3;
        private System.Windows.Forms.Timer timer4;
        private System.Windows.Forms.Timer timer5;
        public System.Windows.Forms.Timer timer2;
        private System.Windows.Forms.Label LblDevice;
        private System.Windows.Forms.ComboBox CmbDevice;
        private System.Windows.Forms.Label LblConnection;
    }
}
