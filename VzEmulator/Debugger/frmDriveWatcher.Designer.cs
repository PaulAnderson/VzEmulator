namespace VzEmulator.Debugger
{
    partial class frmDriveWatcher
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
            this.topPanel = new System.Windows.Forms.Panel();
            this.imageCaptionLabel = new System.Windows.Forms.Label();
            this.imageNameLabel = new System.Windows.Forms.Label();
            this.driveCaptionLabel = new System.Windows.Forms.Label();
            this.driveLabel = new System.Windows.Forms.Label();
            this.trackCaptionLabel = new System.Windows.Forms.Label();
            this.headTrackLabel = new System.Windows.Forms.Label();
            this.spinLabel = new System.Windows.Forms.Label();
            this.rightPanel = new System.Windows.Forms.Panel();
            this.tracksCaptionLabel = new System.Windows.Forms.Label();
            this.trackStrip = new VzEmulator.Debugger.TrackStrip();
            this.lastCommandLabel = new System.Windows.Forms.Label();
            this.legendBlank = new System.Windows.Forms.Panel();
            this.legendBlankLabel = new System.Windows.Forms.Label();
            this.legendFormatted = new System.Windows.Forms.Panel();
            this.legendFormattedLabel = new System.Windows.Forms.Label();
            this.legendWritten = new System.Windows.Forms.Panel();
            this.legendWrittenLabel = new System.Windows.Forms.Label();
            this.legendDamaged = new System.Windows.Forms.Panel();
            this.legendDamagedLabel = new System.Windows.Forms.Label();
            this.bottomPanel = new System.Windows.Forms.Panel();
            this.logListBox = new System.Windows.Forms.ListBox();
            this.pauseCheckBox = new System.Windows.Forms.CheckBox();
            this.clearLogButton = new System.Windows.Forms.Button();
            this.wheelPanel = new VzEmulator.Debugger.SectorWheel();
            this.topPanel.SuspendLayout();
            this.rightPanel.SuspendLayout();
            this.bottomPanel.SuspendLayout();
            this.SuspendLayout();
            //
            // wheelPanel
            //
            this.wheelPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this.wheelPanel.Location = new System.Drawing.Point(0, 34);
            this.wheelPanel.Name = "wheelPanel";
            this.wheelPanel.Size = new System.Drawing.Size(744, 542);
            this.wheelPanel.TabIndex = 0;
            //
            // rightPanel
            //
            this.rightPanel.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.rightPanel.Controls.Add(this.tracksCaptionLabel);
            this.rightPanel.Controls.Add(this.trackStrip);
            this.rightPanel.Controls.Add(this.lastCommandLabel);
            this.rightPanel.Controls.Add(this.legendBlank);
            this.rightPanel.Controls.Add(this.legendBlankLabel);
            this.rightPanel.Controls.Add(this.legendFormatted);
            this.rightPanel.Controls.Add(this.legendFormattedLabel);
            this.rightPanel.Controls.Add(this.legendWritten);
            this.rightPanel.Controls.Add(this.legendWrittenLabel);
            this.rightPanel.Controls.Add(this.legendDamaged);
            this.rightPanel.Controls.Add(this.legendDamagedLabel);
            this.rightPanel.Dock = System.Windows.Forms.DockStyle.Right;
            this.rightPanel.Location = new System.Drawing.Point(744, 34);
            this.rightPanel.Name = "rightPanel";
            this.rightPanel.Size = new System.Drawing.Size(246, 542);
            this.rightPanel.TabIndex = 1;
            //
            // tracksCaptionLabel
            //
            this.tracksCaptionLabel.AutoSize = true;
            this.tracksCaptionLabel.Location = new System.Drawing.Point(9, 8);
            this.tracksCaptionLabel.Name = "tracksCaptionLabel";
            this.tracksCaptionLabel.Size = new System.Drawing.Size(45, 20);
            this.tracksCaptionLabel.TabIndex = 0;
            this.tracksCaptionLabel.Text = "Tracks";
            //
            // trackStrip
            //
            this.trackStrip.Location = new System.Drawing.Point(9, 32);
            this.trackStrip.Name = "trackStrip";
            this.trackStrip.Size = new System.Drawing.Size(228, 46);
            this.trackStrip.TabIndex = 1;
            //
            // legendBlank
            //
            this.legendBlank.BackColor = System.Drawing.Color.FromArgb(240, 240, 240);
            this.legendBlank.Location = new System.Drawing.Point(9, 452);
            this.legendBlank.Name = "legendBlank";
            this.legendBlank.Size = new System.Drawing.Size(14, 14);
            this.legendBlank.TabIndex = 2;
            //
            // legendBlankLabel
            //
            this.legendBlankLabel.AutoSize = true;
            this.legendBlankLabel.Location = new System.Drawing.Point(29, 452);
            this.legendBlankLabel.Name = "legendBlankLabel";
            this.legendBlankLabel.Size = new System.Drawing.Size(48, 20);
            this.legendBlankLabel.TabIndex = 3;
            this.legendBlankLabel.Text = "Blank";
            //
            // legendFormatted
            //
            this.legendFormatted.BackColor = System.Drawing.Color.FromArgb(173, 208, 240);
            this.legendFormatted.Location = new System.Drawing.Point(89, 452);
            this.legendFormatted.Name = "legendFormatted";
            this.legendFormatted.Size = new System.Drawing.Size(14, 14);
            this.legendFormatted.TabIndex = 4;
            //
            // legendFormattedLabel
            //
            this.legendFormattedLabel.AutoSize = true;
            this.legendFormattedLabel.Location = new System.Drawing.Point(109, 452);
            this.legendFormattedLabel.Name = "legendFormattedLabel";
            this.legendFormattedLabel.Size = new System.Drawing.Size(79, 20);
            this.legendFormattedLabel.TabIndex = 5;
            this.legendFormattedLabel.Text = "Formatted";
            //
            // legendWritten
            //
            this.legendWritten.BackColor = System.Drawing.Color.FromArgb(120, 190, 120);
            this.legendWritten.Location = new System.Drawing.Point(9, 476);
            this.legendWritten.Name = "legendWritten";
            this.legendWritten.Size = new System.Drawing.Size(14, 14);
            this.legendWritten.TabIndex = 6;
            //
            // legendWrittenLabel
            //
            this.legendWrittenLabel.AutoSize = true;
            this.legendWrittenLabel.Location = new System.Drawing.Point(29, 476);
            this.legendWrittenLabel.Name = "legendWrittenLabel";
            this.legendWrittenLabel.Size = new System.Drawing.Size(64, 20);
            this.legendWrittenLabel.TabIndex = 7;
            this.legendWrittenLabel.Text = "Written";
            //
            // legendDamaged
            //
            this.legendDamaged.BackColor = System.Drawing.Color.FromArgb(224, 100, 100);
            this.legendDamaged.Location = new System.Drawing.Point(89, 476);
            this.legendDamaged.Name = "legendDamaged";
            this.legendDamaged.Size = new System.Drawing.Size(14, 14);
            this.legendDamaged.TabIndex = 8;
            //
            // legendDamagedLabel
            //
            this.legendDamagedLabel.AutoSize = true;
            this.legendDamagedLabel.Location = new System.Drawing.Point(109, 476);
            this.legendDamagedLabel.Name = "legendDamagedLabel";
            this.legendDamagedLabel.Size = new System.Drawing.Size(73, 20);
            this.legendDamagedLabel.TabIndex = 9;
            this.legendDamagedLabel.Text = "Damaged";
            //
            // lastCommandLabel
            //
            this.lastCommandLabel.Location = new System.Drawing.Point(9, 500);
            this.lastCommandLabel.Name = "lastCommandLabel";
            this.lastCommandLabel.Size = new System.Drawing.Size(228, 36);
            this.lastCommandLabel.TabIndex = 10;
            this.lastCommandLabel.Text = "(no command yet)";
            this.lastCommandLabel.TextAlign = System.Drawing.ContentAlignment.TopLeft;
            //
            // topPanel
            //
            this.topPanel.Controls.Add(this.imageCaptionLabel);
            this.topPanel.Controls.Add(this.imageNameLabel);
            this.topPanel.Controls.Add(this.driveCaptionLabel);
            this.topPanel.Controls.Add(this.driveLabel);
            this.topPanel.Controls.Add(this.trackCaptionLabel);
            this.topPanel.Controls.Add(this.headTrackLabel);
            this.topPanel.Controls.Add(this.spinLabel);
            this.topPanel.Dock = System.Windows.Forms.DockStyle.Top;
            this.topPanel.Location = new System.Drawing.Point(0, 0);
            this.topPanel.Name = "topPanel";
            this.topPanel.Size = new System.Drawing.Size(990, 34);
            this.topPanel.TabIndex = 2;
            //
            // imageCaptionLabel
            //
            this.imageCaptionLabel.AutoSize = true;
            this.imageCaptionLabel.Location = new System.Drawing.Point(9, 8);
            this.imageCaptionLabel.Name = "imageCaptionLabel";
            this.imageCaptionLabel.Size = new System.Drawing.Size(51, 20);
            this.imageCaptionLabel.TabIndex = 0;
            this.imageCaptionLabel.Text = "Image:";
            //
            // imageNameLabel
            //
            this.imageNameLabel.AutoSize = true;
            this.imageNameLabel.Location = new System.Drawing.Point(66, 8);
            this.imageNameLabel.Name = "imageNameLabel";
            this.imageNameLabel.Size = new System.Drawing.Size(60, 20);
            this.imageNameLabel.TabIndex = 1;
            this.imageNameLabel.Text = "(none)";
            //
            // driveCaptionLabel
            //
            this.driveCaptionLabel.AutoSize = true;
            this.driveCaptionLabel.Location = new System.Drawing.Point(340, 8);
            this.driveCaptionLabel.Name = "driveCaptionLabel";
            this.driveCaptionLabel.Size = new System.Drawing.Size(46, 20);
            this.driveCaptionLabel.TabIndex = 2;
            this.driveCaptionLabel.Text = "Drive:";
            //
            // driveLabel
            //
            this.driveLabel.AutoSize = true;
            this.driveLabel.Location = new System.Drawing.Point(392, 8);
            this.driveLabel.Name = "driveLabel";
            this.driveLabel.Size = new System.Drawing.Size(25, 20);
            this.driveLabel.TabIndex = 3;
            this.driveLabel.Text = "-";
            //
            // trackCaptionLabel
            //
            this.trackCaptionLabel.AutoSize = true;
            this.trackCaptionLabel.Location = new System.Drawing.Point(470, 8);
            this.trackCaptionLabel.Name = "trackCaptionLabel";
            this.trackCaptionLabel.Size = new System.Drawing.Size(51, 20);
            this.trackCaptionLabel.TabIndex = 4;
            this.trackCaptionLabel.Text = "Track:";
            //
            // headTrackLabel
            //
            this.headTrackLabel.AutoSize = true;
            this.headTrackLabel.Location = new System.Drawing.Point(527, 8);
            this.headTrackLabel.Name = "headTrackLabel";
            this.headTrackLabel.Size = new System.Drawing.Size(18, 20);
            this.headTrackLabel.TabIndex = 5;
            this.headTrackLabel.Text = "0";
            //
            // spinLabel
            //
            this.spinLabel.AutoSize = true;
            this.spinLabel.ForeColor = System.Drawing.Color.DimGray;
            this.spinLabel.Location = new System.Drawing.Point(620, 8);
            this.spinLabel.Name = "spinLabel";
            this.spinLabel.Size = new System.Drawing.Size(39, 20);
            this.spinLabel.TabIndex = 6;
            this.spinLabel.Text = "Idle";
            //
            // bottomPanel
            //
            this.bottomPanel.Controls.Add(this.logListBox);
            this.bottomPanel.Controls.Add(this.pauseCheckBox);
            this.bottomPanel.Controls.Add(this.clearLogButton);
            this.bottomPanel.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.bottomPanel.Location = new System.Drawing.Point(0, 576);
            this.bottomPanel.Name = "bottomPanel";
            this.bottomPanel.Size = new System.Drawing.Size(990, 150);
            this.bottomPanel.TabIndex = 3;
            //
            // logListBox
            //
            this.logListBox.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.logListBox.Font = new System.Drawing.Font("Consolas", 9F);
            this.logListBox.FormattingEnabled = true;
            this.logListBox.ItemHeight = 15;
            this.logListBox.Location = new System.Drawing.Point(9, 8);
            this.logListBox.Name = "logListBox";
            this.logListBox.Size = new System.Drawing.Size(820, 136);
            this.logListBox.TabIndex = 0;
            //
            // pauseCheckBox
            //
            this.pauseCheckBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.pauseCheckBox.AutoSize = true;
            this.pauseCheckBox.Location = new System.Drawing.Point(852, 11);
            this.pauseCheckBox.Name = "pauseCheckBox";
            this.pauseCheckBox.Size = new System.Drawing.Size(69, 24);
            this.pauseCheckBox.TabIndex = 1;
            this.pauseCheckBox.Text = "Pause";
            this.pauseCheckBox.UseVisualStyleBackColor = true;
            this.pauseCheckBox.CheckedChanged += new System.EventHandler(this.pauseCheckBox_CheckedChanged);
            //
            // clearLogButton
            //
            this.clearLogButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.clearLogButton.Location = new System.Drawing.Point(852, 41);
            this.clearLogButton.Name = "clearLogButton";
            this.clearLogButton.Size = new System.Drawing.Size(129, 28);
            this.clearLogButton.TabIndex = 2;
            this.clearLogButton.Text = "Clear";
            this.clearLogButton.UseVisualStyleBackColor = true;
            this.clearLogButton.Click += new System.EventHandler(this.clearLogButton_Click);
            //
            // frmDriveWatcher
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(9F, 20F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(990, 726);
            this.Controls.Add(this.wheelPanel);
            this.Controls.Add(this.rightPanel);
            this.Controls.Add(this.bottomPanel);
            this.Controls.Add(this.topPanel);
            this.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.MinimumSize = new System.Drawing.Size(640, 400);
            this.Name = "frmDriveWatcher";
            this.Text = "Disk Drive";
            this.topPanel.ResumeLayout(false);
            this.topPanel.PerformLayout();
            this.rightPanel.ResumeLayout(false);
            this.rightPanel.PerformLayout();
            this.bottomPanel.ResumeLayout(false);
            this.bottomPanel.PerformLayout();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Panel topPanel;
        private System.Windows.Forms.Label imageCaptionLabel;
        private System.Windows.Forms.Label imageNameLabel;
        private System.Windows.Forms.Label driveCaptionLabel;
        private System.Windows.Forms.Label driveLabel;
        private System.Windows.Forms.Label trackCaptionLabel;
        private System.Windows.Forms.Label headTrackLabel;
        private System.Windows.Forms.Label spinLabel;
        private System.Windows.Forms.Panel rightPanel;
        private System.Windows.Forms.Label tracksCaptionLabel;
        private VzEmulator.Debugger.TrackStrip trackStrip;
        private System.Windows.Forms.Label lastCommandLabel;
        private System.Windows.Forms.Panel legendBlank;
        private System.Windows.Forms.Label legendBlankLabel;
        private System.Windows.Forms.Panel legendFormatted;
        private System.Windows.Forms.Label legendFormattedLabel;
        private System.Windows.Forms.Panel legendWritten;
        private System.Windows.Forms.Label legendWrittenLabel;
        private System.Windows.Forms.Panel legendDamaged;
        private System.Windows.Forms.Label legendDamagedLabel;
        private System.Windows.Forms.Panel bottomPanel;
        private System.Windows.Forms.ListBox logListBox;
        private System.Windows.Forms.CheckBox pauseCheckBox;
        private System.Windows.Forms.Button clearLogButton;
        private VzEmulator.Debugger.SectorWheel wheelPanel;
    }
}