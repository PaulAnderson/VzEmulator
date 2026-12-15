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
            this.colourCaptionLabel = new System.Windows.Forms.Label();
            this.colourModeComboBox = new System.Windows.Forms.ComboBox();
            this.alignCaptionLabel = new System.Windows.Forms.Label();
            this.alignModeComboBox = new System.Windows.Forms.ComboBox();
            this.recordedRpmLabel = new System.Windows.Forms.Label();
            this.rightPanel = new System.Windows.Forms.Panel();
            this.tracksCaptionLabel = new System.Windows.Forms.Label();
            this.trackStrip = new VzEmulator.Debugger.TrackStrip();
            this.filesCaptionLabel = new System.Windows.Forms.Label();
            this.fileLegendListBox = new System.Windows.Forms.ListBox();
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
            this.refreshOnWriteCheckBox = new System.Windows.Forms.CheckBox();
            this.spinCheckBox = new System.Windows.Forms.CheckBox();
            this.clearLogButton = new System.Windows.Forms.Button();
            this.ringView = new VzEmulator.Debugger.TrackRingsView();
            this.topPanel.SuspendLayout();
            this.rightPanel.SuspendLayout();
            this.bottomPanel.SuspendLayout();
            this.SuspendLayout();
            //
            // ringView
            //
            this.ringView.Dock = System.Windows.Forms.DockStyle.Fill;
            this.ringView.Location = new System.Drawing.Point(0, 64);
            this.ringView.Name = "ringView";
            this.ringView.Size = new System.Drawing.Size(744, 512);
            this.ringView.TabIndex = 0;
            //
            // rightPanel
            //
            this.rightPanel.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.rightPanel.Controls.Add(this.tracksCaptionLabel);
            this.rightPanel.Controls.Add(this.trackStrip);
            this.rightPanel.Controls.Add(this.filesCaptionLabel);
            this.rightPanel.Controls.Add(this.fileLegendListBox);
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
            this.rightPanel.Location = new System.Drawing.Point(744, 64);
            this.rightPanel.Name = "rightPanel";
            this.rightPanel.Size = new System.Drawing.Size(246, 512);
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
            // filesCaptionLabel
            //
            this.filesCaptionLabel.AutoSize = true;
            this.filesCaptionLabel.Location = new System.Drawing.Point(9, 84);
            this.filesCaptionLabel.Name = "filesCaptionLabel";
            this.filesCaptionLabel.Size = new System.Drawing.Size(34, 20);
            this.filesCaptionLabel.TabIndex = 2;
            this.filesCaptionLabel.Text = "Files";
            //
            // fileLegendListBox
            //
            this.fileLegendListBox.Font = new System.Drawing.Font("Consolas", 8F);
            this.fileLegendListBox.HorizontalScrollbar = true;
            this.fileLegendListBox.ItemHeight = 13;
            this.fileLegendListBox.Location = new System.Drawing.Point(9, 108);
            this.fileLegendListBox.Name = "fileLegendListBox";
            this.fileLegendListBox.Size = new System.Drawing.Size(228, 329);
            this.fileLegendListBox.TabIndex = 3;
            this.fileLegendListBox.Visible = false;
            //
            // legendBlank
            //
            this.legendBlank.BackColor = System.Drawing.Color.FromArgb(240, 240, 240);
            this.legendBlank.Location = new System.Drawing.Point(9, 452);
            this.legendBlank.Name = "legendBlank";
            this.legendBlank.Size = new System.Drawing.Size(14, 14);
            this.legendBlank.TabIndex = 4;
            //
            // legendBlankLabel
            //
            this.legendBlankLabel.AutoSize = true;
            this.legendBlankLabel.Location = new System.Drawing.Point(29, 452);
            this.legendBlankLabel.Name = "legendBlankLabel";
            this.legendBlankLabel.Size = new System.Drawing.Size(48, 20);
            this.legendBlankLabel.TabIndex = 5;
            this.legendBlankLabel.Text = "Blank";
            //
            // legendFormatted
            //
            this.legendFormatted.BackColor = System.Drawing.Color.FromArgb(173, 208, 240);
            this.legendFormatted.Location = new System.Drawing.Point(89, 452);
            this.legendFormatted.Name = "legendFormatted";
            this.legendFormatted.Size = new System.Drawing.Size(14, 14);
            this.legendFormatted.TabIndex = 6;
            //
            // legendFormattedLabel
            //
            this.legendFormattedLabel.AutoSize = true;
            this.legendFormattedLabel.Location = new System.Drawing.Point(109, 452);
            this.legendFormattedLabel.Name = "legendFormattedLabel";
            this.legendFormattedLabel.Size = new System.Drawing.Size(79, 20);
            this.legendFormattedLabel.TabIndex = 7;
            this.legendFormattedLabel.Text = "Formatted";
            //
            // legendWritten
            //
            this.legendWritten.BackColor = System.Drawing.Color.FromArgb(120, 190, 120);
            this.legendWritten.Location = new System.Drawing.Point(9, 476);
            this.legendWritten.Name = "legendWritten";
            this.legendWritten.Size = new System.Drawing.Size(14, 14);
            this.legendWritten.TabIndex = 8;
            //
            // legendWrittenLabel
            //
            this.legendWrittenLabel.AutoSize = true;
            this.legendWrittenLabel.Location = new System.Drawing.Point(29, 476);
            this.legendWrittenLabel.Name = "legendWrittenLabel";
            this.legendWrittenLabel.Size = new System.Drawing.Size(64, 20);
            this.legendWrittenLabel.TabIndex = 9;
            this.legendWrittenLabel.Text = "Written";
            //
            // legendDamaged
            //
            this.legendDamaged.BackColor = System.Drawing.Color.FromArgb(224, 100, 100);
            this.legendDamaged.Location = new System.Drawing.Point(89, 476);
            this.legendDamaged.Name = "legendDamaged";
            this.legendDamaged.Size = new System.Drawing.Size(14, 14);
            this.legendDamaged.TabIndex = 10;
            //
            // legendDamagedLabel
            //
            this.legendDamagedLabel.AutoSize = true;
            this.legendDamagedLabel.Location = new System.Drawing.Point(109, 476);
            this.legendDamagedLabel.Name = "legendDamagedLabel";
            this.legendDamagedLabel.Size = new System.Drawing.Size(73, 20);
            this.legendDamagedLabel.TabIndex = 11;
            this.legendDamagedLabel.Text = "Damaged";
            //
            // lastCommandLabel
            //
            this.lastCommandLabel.Location = new System.Drawing.Point(9, 500);
            this.lastCommandLabel.Name = "lastCommandLabel";
            this.lastCommandLabel.Size = new System.Drawing.Size(228, 36);
            this.lastCommandLabel.TabIndex = 12;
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
            this.topPanel.Controls.Add(this.colourCaptionLabel);
            this.topPanel.Controls.Add(this.colourModeComboBox);
            this.topPanel.Controls.Add(this.alignCaptionLabel);
            this.topPanel.Controls.Add(this.alignModeComboBox);
            this.topPanel.Controls.Add(this.recordedRpmLabel);
            this.topPanel.Dock = System.Windows.Forms.DockStyle.Top;
            this.topPanel.Location = new System.Drawing.Point(0, 0);
            this.topPanel.Name = "topPanel";
            this.topPanel.Size = new System.Drawing.Size(990, 64);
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
            // colourCaptionLabel
            //
            this.colourCaptionLabel.AutoSize = true;
            this.colourCaptionLabel.Location = new System.Drawing.Point(9, 38);
            this.colourCaptionLabel.Name = "colourCaptionLabel";
            this.colourCaptionLabel.Size = new System.Drawing.Size(50, 20);
            this.colourCaptionLabel.TabIndex = 7;
            this.colourCaptionLabel.Text = "Colour:";
            //
            // colourModeComboBox
            //
            this.colourModeComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.colourModeComboBox.FormattingEnabled = true;
            this.colourModeComboBox.Items.AddRange(new object[] {
            "Fill state",
            "Data density",
            "Files",
            "Files + data",
            "Activity glow",
            "Heat map"});
            this.colourModeComboBox.Location = new System.Drawing.Point(65, 34);
            this.colourModeComboBox.Name = "colourModeComboBox";
            this.colourModeComboBox.Size = new System.Drawing.Size(160, 28);
            this.colourModeComboBox.TabIndex = 8;
            this.colourModeComboBox.SelectedIndexChanged += new System.EventHandler(this.colourModeComboBox_SelectedIndexChanged);
            //
            // alignCaptionLabel
            //
            this.alignCaptionLabel.AutoSize = true;
            this.alignCaptionLabel.Location = new System.Drawing.Point(246, 38);
            this.alignCaptionLabel.Name = "alignCaptionLabel";
            this.alignCaptionLabel.Size = new System.Drawing.Size(63, 20);
            this.alignCaptionLabel.TabIndex = 9;
            this.alignCaptionLabel.Text = "Sectors:";
            //
            // alignModeComboBox
            //
            this.alignModeComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.alignModeComboBox.FormattingEnabled = true;
            this.alignModeComboBox.Items.AddRange(new object[] {
            "Aligned",
            "Pseudo-aligned",
            "Original positions",
            "Physical skew"});
            this.alignModeComboBox.Location = new System.Drawing.Point(315, 34);
            this.alignModeComboBox.Name = "alignModeComboBox";
            this.alignModeComboBox.Size = new System.Drawing.Size(170, 28);
            this.alignModeComboBox.TabIndex = 10;
            this.alignModeComboBox.SelectedIndexChanged += new System.EventHandler(this.alignModeComboBox_SelectedIndexChanged);
            //
            // recordedRpmLabel
            //
            this.recordedRpmLabel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.recordedRpmLabel.AutoSize = true;
            this.recordedRpmLabel.Location = new System.Drawing.Point(878, 38);
            this.recordedRpmLabel.Name = "recordedRpmLabel";
            this.recordedRpmLabel.Size = new System.Drawing.Size(0, 20);
            this.recordedRpmLabel.TabIndex = 11;
            //
            // bottomPanel
            //
            this.bottomPanel.Controls.Add(this.logListBox);
            this.bottomPanel.Controls.Add(this.pauseCheckBox);
            this.bottomPanel.Controls.Add(this.refreshOnWriteCheckBox);
            this.bottomPanel.Controls.Add(this.spinCheckBox);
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
            // refreshOnWriteCheckBox
            //
            this.refreshOnWriteCheckBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.refreshOnWriteCheckBox.AutoSize = true;
            this.refreshOnWriteCheckBox.Checked = true;
            this.refreshOnWriteCheckBox.CheckState = System.Windows.Forms.CheckState.Checked;
            this.refreshOnWriteCheckBox.Location = new System.Drawing.Point(852, 75);
            this.refreshOnWriteCheckBox.Name = "refreshOnWriteCheckBox";
            this.refreshOnWriteCheckBox.Size = new System.Drawing.Size(115, 24);
            this.refreshOnWriteCheckBox.TabIndex = 3;
            this.refreshOnWriteCheckBox.Text = "Refresh on write";
            this.refreshOnWriteCheckBox.UseVisualStyleBackColor = true;
            //
            // spinCheckBox
            //
            this.spinCheckBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.spinCheckBox.AutoSize = true;
            this.spinCheckBox.Checked = true;
            this.spinCheckBox.CheckState = System.Windows.Forms.CheckState.Checked;
            this.spinCheckBox.Location = new System.Drawing.Point(852, 105);
            this.spinCheckBox.Name = "spinCheckBox";
            this.spinCheckBox.Size = new System.Drawing.Size(100, 24);
            this.spinCheckBox.TabIndex = 4;
            this.spinCheckBox.Text = "Disk spins";
            this.spinCheckBox.UseVisualStyleBackColor = true;
            this.spinCheckBox.CheckedChanged += new System.EventHandler(this.spinCheckBox_CheckedChanged);
            //
            // frmDriveWatcher
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(9F, 20F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(990, 726);
            this.Controls.Add(this.ringView);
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
        private System.Windows.Forms.Label colourCaptionLabel;
        private System.Windows.Forms.ComboBox colourModeComboBox;
        private System.Windows.Forms.Label alignCaptionLabel;
        private System.Windows.Forms.ComboBox alignModeComboBox;
        private System.Windows.Forms.Label recordedRpmLabel;
        private System.Windows.Forms.Panel rightPanel;
        private System.Windows.Forms.Label tracksCaptionLabel;
        private VzEmulator.Debugger.TrackStrip trackStrip;
        private System.Windows.Forms.Label filesCaptionLabel;
        private System.Windows.Forms.ListBox fileLegendListBox;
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
        private System.Windows.Forms.CheckBox refreshOnWriteCheckBox;
        private System.Windows.Forms.CheckBox spinCheckBox;
        private System.Windows.Forms.Button clearLogButton;
        private VzEmulator.Debugger.TrackRingsView ringView;
    }
}