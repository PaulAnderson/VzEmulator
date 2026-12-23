namespace VzEmulator
{
    partial class frmBasic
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
            this.menuStrip1 = new System.Windows.Forms.MenuStrip();
            this.fileToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.newToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.openToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.saveAsToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.pnlToolbar = new System.Windows.Forms.Panel();
            this.btnTokeniseLoad = new System.Windows.Forms.Button();
            this.btnTokeniseAndRun = new System.Windows.Forms.Button();
            this.btnRefresh = new System.Windows.Forms.Button();
            this.btnPause = new System.Windows.Forms.Button();
            this.btnContinue = new System.Windows.Forms.Button();
            this.btnStep = new System.Windows.Forms.Button();
            this.btnGo = new System.Windows.Forms.Button();
            this.pnlBreakpoint = new System.Windows.Forms.Panel();
            this.txtLineNo = new System.Windows.Forms.TextBox();
            this.btnAddBreakpoint = new System.Windows.Forms.Button();
            this.btnClearBreakpoints = new System.Windows.Forms.Button();
            this.chkFollow = new System.Windows.Forms.CheckBox();
            this.pnlStatus = new System.Windows.Forms.Panel();
            this.lblStatus = new System.Windows.Forms.Label();
            this.lblPosition = new System.Windows.Forms.Label();
            this.splitMain = new System.Windows.Forms.SplitContainer();
            this.pnlEditor = new System.Windows.Forms.Panel();
            this.gutter = new VzEmulator.Debug.BasicLineGutter();
            this.txtSource = new VzEmulator.Debug.BasicSourceTextBox();
            this.pnlPin = new System.Windows.Forms.Panel();
            this.btnPin = new System.Windows.Forms.Button();
            this.btnUnpin = new System.Windows.Forms.Button();
            this.lvVariables = new System.Windows.Forms.ListView();
            this.cmsVariables = new System.Windows.Forms.ContextMenuStrip(this.components);
            this.miPin = new System.Windows.Forms.ToolStripMenuItem();
            this.miUnpin = new System.Windows.Forms.ToolStripMenuItem();
            this.menuStrip1.SuspendLayout();
            this.pnlToolbar.SuspendLayout();
            this.pnlBreakpoint.SuspendLayout();
            this.pnlStatus.SuspendLayout();
            this.splitMain.Panel1.SuspendLayout();
            this.splitMain.Panel2.SuspendLayout();
            this.splitMain.SuspendLayout();
            this.pnlEditor.SuspendLayout();
            this.pnlPin.SuspendLayout();
            this.cmsVariables.SuspendLayout();
            this.SuspendLayout();
            //
            // menuStrip1
            //
            this.menuStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.fileToolStripMenuItem});
            this.menuStrip1.Location = new System.Drawing.Point(0, 0);
            this.menuStrip1.Name = "menuStrip1";
            this.menuStrip1.Size = new System.Drawing.Size(1180, 24);
            this.menuStrip1.TabIndex = 0;
            this.menuStrip1.Text = "menuStrip1";
            //
            // fileToolStripMenuItem
            //
            this.fileToolStripMenuItem.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.newToolStripMenuItem,
            this.openToolStripMenuItem,
            this.saveAsToolStripMenuItem});
            this.fileToolStripMenuItem.Name = "fileToolStripMenuItem";
            this.fileToolStripMenuItem.Size = new System.Drawing.Size(37, 20);
            this.fileToolStripMenuItem.Text = "File";
            //
            // newToolStripMenuItem
            //
            this.newToolStripMenuItem.Name = "newToolStripMenuItem";
            this.newToolStripMenuItem.Size = new System.Drawing.Size(112, 22);
            this.newToolStripMenuItem.Text = "New";
            this.newToolStripMenuItem.Click += new System.EventHandler(this.newToolStripMenuItem_Click);
            //
            // openToolStripMenuItem
            //
            this.openToolStripMenuItem.Name = "openToolStripMenuItem";
            this.openToolStripMenuItem.Size = new System.Drawing.Size(112, 22);
            this.openToolStripMenuItem.Text = "Open...";
            this.openToolStripMenuItem.Click += new System.EventHandler(this.openToolStripMenuItem_Click);
            //
            // saveAsToolStripMenuItem
            //
            this.saveAsToolStripMenuItem.Name = "saveAsToolStripMenuItem";
            this.saveAsToolStripMenuItem.Size = new System.Drawing.Size(112, 22);
            this.saveAsToolStripMenuItem.Text = "Save As...";
            this.saveAsToolStripMenuItem.Click += new System.EventHandler(this.saveAsToolStripMenuItem_Click);
            //
            // pnlToolbar
            //
            this.pnlToolbar.Controls.Add(this.btnTokeniseLoad);
            this.pnlToolbar.Controls.Add(this.btnTokeniseAndRun);
            this.pnlToolbar.Controls.Add(this.btnRefresh);
            this.pnlToolbar.Controls.Add(this.btnPause);
            this.pnlToolbar.Controls.Add(this.btnContinue);
            this.pnlToolbar.Controls.Add(this.btnStep);
            this.pnlToolbar.Controls.Add(this.btnGo);
            this.pnlToolbar.Controls.Add(this.pnlBreakpoint);
            this.pnlToolbar.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlToolbar.Location = new System.Drawing.Point(0, 24);
            this.pnlToolbar.Name = "pnlToolbar";
            this.pnlToolbar.Size = new System.Drawing.Size(1180, 70);
            this.pnlToolbar.TabIndex = 1;
            //
            // btnTokeniseLoad
            //
            this.btnTokeniseLoad.Location = new System.Drawing.Point(9, 5);
            this.btnTokeniseLoad.Name = "btnTokeniseLoad";
            this.btnTokeniseLoad.Size = new System.Drawing.Size(130, 28);
            this.btnTokeniseLoad.TabIndex = 0;
            this.btnTokeniseLoad.Text = "Tokenise & Load";
            this.btnTokeniseLoad.UseVisualStyleBackColor = true;
            this.btnTokeniseLoad.Click += new System.EventHandler(this.btnTokeniseLoad_Click);
            //
            // btnTokeniseAndRun
            //
            this.btnTokeniseAndRun.Location = new System.Drawing.Point(145, 5);
            this.btnTokeniseAndRun.Name = "btnTokeniseAndRun";
            this.btnTokeniseAndRun.Size = new System.Drawing.Size(116, 28);
            this.btnTokeniseAndRun.TabIndex = 1;
            this.btnTokeniseAndRun.Text = "Tokenise & Run";
            this.btnTokeniseAndRun.UseVisualStyleBackColor = true;
            this.btnTokeniseAndRun.Click += new System.EventHandler(this.btnTokeniseAndRun_Click);
            //
            // btnRefresh
            //
            this.btnRefresh.Location = new System.Drawing.Point(267, 5);
            this.btnRefresh.Name = "btnRefresh";
            this.btnRefresh.Size = new System.Drawing.Size(160, 28);
            this.btnRefresh.TabIndex = 2;
            this.btnRefresh.Text = "Refresh from memory";
            this.btnRefresh.UseVisualStyleBackColor = true;
            this.btnRefresh.Click += new System.EventHandler(this.btnRefresh_Click);
            //
            // btnPause
            //
            //An instant breakpoint: it heads the transport group because it is the control
            //that puts the machine into the state the rest of the group resumes from.
            this.btnPause.Location = new System.Drawing.Point(451, 5);
            this.btnPause.Name = "btnPause";
            this.btnPause.Size = new System.Drawing.Size(64, 28);
            this.btnPause.TabIndex = 3;
            this.btnPause.Text = "Pause";
            this.btnPause.UseVisualStyleBackColor = true;
            this.btnPause.Click += new System.EventHandler(this.btnPause_Click);
            //
            // btnContinue
            //
            this.btnContinue.Location = new System.Drawing.Point(521, 5);
            this.btnContinue.Name = "btnContinue";
            this.btnContinue.Size = new System.Drawing.Size(90, 28);
            this.btnContinue.TabIndex = 4;
            this.btnContinue.Text = "Continue";
            this.btnContinue.UseVisualStyleBackColor = true;
            this.btnContinue.Click += new System.EventHandler(this.btnContinue_Click);
            //
            // btnStep
            //
            this.btnStep.Location = new System.Drawing.Point(617, 5);
            this.btnStep.Name = "btnStep";
            this.btnStep.Size = new System.Drawing.Size(64, 28);
            this.btnStep.TabIndex = 5;
            this.btnStep.Text = "Step";
            this.btnStep.UseVisualStyleBackColor = true;
            this.btnStep.Click += new System.EventHandler(this.btnStep_Click);
            //
            // btnGo
            //
            this.btnGo.Location = new System.Drawing.Point(687, 5);
            this.btnGo.Name = "btnGo";
            this.btnGo.Size = new System.Drawing.Size(64, 28);
            this.btnGo.TabIndex = 6;
            this.btnGo.Text = "Go";
            this.btnGo.UseVisualStyleBackColor = true;
            this.btnGo.Click += new System.EventHandler(this.btnGo_Click);
            //
            // pnlBreakpoint
            //
            //The line-number box and its buttons stay here rather than moving into the gutter:
            //the gutter can only toggle a number a row actually carries, and arming one on a
            //line the text does not contain is the only way to reach it.
            this.pnlBreakpoint.Controls.Add(this.txtLineNo);
            this.pnlBreakpoint.Controls.Add(this.btnAddBreakpoint);
            this.pnlBreakpoint.Controls.Add(this.btnClearBreakpoints);
            this.pnlBreakpoint.Controls.Add(this.chkFollow);
            this.pnlBreakpoint.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.pnlBreakpoint.Location = new System.Drawing.Point(0, 34);
            this.pnlBreakpoint.Name = "pnlBreakpoint";
            this.pnlBreakpoint.Size = new System.Drawing.Size(1180, 36);
            this.pnlBreakpoint.TabIndex = 7;
            //
            // txtLineNo
            //
            this.txtLineNo.Location = new System.Drawing.Point(9, 6);
            this.txtLineNo.Name = "txtLineNo";
            this.txtLineNo.Size = new System.Drawing.Size(80, 24);
            this.txtLineNo.TabIndex = 0;
            this.txtLineNo.KeyDown += new System.Windows.Forms.KeyEventHandler(this.txtLineNo_KeyDown);
            //
            // btnAddBreakpoint
            //
            this.btnAddBreakpoint.Location = new System.Drawing.Point(95, 5);
            this.btnAddBreakpoint.Name = "btnAddBreakpoint";
            this.btnAddBreakpoint.Size = new System.Drawing.Size(126, 26);
            this.btnAddBreakpoint.TabIndex = 1;
            this.btnAddBreakpoint.Text = "Add Breakpoint";
            this.btnAddBreakpoint.UseVisualStyleBackColor = true;
            this.btnAddBreakpoint.Click += new System.EventHandler(this.btnAddBreakpoint_Click);
            //
            // btnClearBreakpoints
            //
            this.btnClearBreakpoints.Location = new System.Drawing.Point(227, 5);
            this.btnClearBreakpoints.Name = "btnClearBreakpoints";
            this.btnClearBreakpoints.Size = new System.Drawing.Size(110, 26);
            this.btnClearBreakpoints.TabIndex = 2;
            this.btnClearBreakpoints.Text = "Clear All";
            this.btnClearBreakpoints.UseVisualStyleBackColor = true;
            this.btnClearBreakpoints.Click += new System.EventHandler(this.btnClearBreakpoints_Click);
            //
            // chkFollow
            //
            //Ticking this makes the view track the machine's current line. Scrolling or typing
            //unticks it - the same "don't fight the user" rule frmMemoryView's Follow follows.
            this.chkFollow.AutoSize = true;
            this.chkFollow.Location = new System.Drawing.Point(365, 9);
            this.chkFollow.Name = "chkFollow";
            this.chkFollow.Size = new System.Drawing.Size(68, 19);
            this.chkFollow.TabIndex = 3;
            this.chkFollow.Text = "Follow";
            this.chkFollow.UseVisualStyleBackColor = true;
            this.chkFollow.CheckedChanged += new System.EventHandler(this.chkFollow_CheckedChanged);
            //
            // pnlStatus
            //
            //Added to the form after splitMain on purpose: later-added controls dock first, so
            //this claims the bottom strip before splitMain fills the rest.
            this.pnlStatus.Controls.Add(this.lblStatus);
            this.pnlStatus.Controls.Add(this.lblPosition);
            this.pnlStatus.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.pnlStatus.Location = new System.Drawing.Point(0, 698);
            this.pnlStatus.Name = "pnlStatus";
            this.pnlStatus.Size = new System.Drawing.Size(1180, 22);
            this.pnlStatus.TabIndex = 3;
            //
            // lblStatus
            //
            this.lblStatus.Dock = System.Windows.Forms.DockStyle.Fill;
            this.lblStatus.Location = new System.Drawing.Point(0, 0);
            this.lblStatus.Name = "lblStatus";
            this.lblStatus.Size = new System.Drawing.Size(1000, 22);
            this.lblStatus.TabIndex = 0;
            this.lblStatus.Text = "…";
            //
            // lblPosition
            //
            this.lblPosition.Dock = System.Windows.Forms.DockStyle.Right;
            this.lblPosition.Location = new System.Drawing.Point(1000, 0);
            this.lblPosition.Name = "lblPosition";
            this.lblPosition.Size = new System.Drawing.Size(180, 22);
            this.lblPosition.TabIndex = 1;
            this.lblPosition.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            //
            // splitMain
            //
            //The program on the left, the variable watch on the right - both visible at once,
            //which is the whole point of merging the two windows. Panel2 is the fixed one so
            //the watch keeps its width when the window is resized.
            this.splitMain.Dock = System.Windows.Forms.DockStyle.Fill;
            this.splitMain.FixedPanel = System.Windows.Forms.FixedPanel.Panel2;
            this.splitMain.Location = new System.Drawing.Point(0, 94);
            this.splitMain.Name = "splitMain";
            this.splitMain.Orientation = System.Windows.Forms.Orientation.Vertical;
            //
            // splitMain.Panel1
            //
            this.splitMain.Panel1.Controls.Add(this.pnlEditor);
            //
            // splitMain.Panel2
            //
            this.splitMain.Panel2.Controls.Add(this.lvVariables);
            this.splitMain.Panel2.Controls.Add(this.pnlPin);
            this.splitMain.Size = new System.Drawing.Size(1180, 604);
            //Panel2MinSize and the distance itself are set in code, not here: the distance is
            //only valid for the width it was measured at, and the SplitContainer throws
            //rather than clamping it. frmBasic clamps it against the live width.
            this.splitMain.TabIndex = 2;
            //
            // pnlEditor
            //
            this.pnlEditor.Controls.Add(this.txtSource);
            this.pnlEditor.Controls.Add(this.gutter);
            this.pnlEditor.Dock = System.Windows.Forms.DockStyle.Fill;
            this.pnlEditor.Location = new System.Drawing.Point(0, 0);
            this.pnlEditor.Name = "pnlEditor";
            this.pnlEditor.Size = new System.Drawing.Size(856, 604);
            this.pnlEditor.TabIndex = 0;
            //
            // txtSource
            //
            //WordWrap = false is load-bearing: the gutter numbers rows, and a wrapped line
            //would put two gutter slots on one row. Row index == line index only holds
            //without wrapping.
            this.txtSource.AcceptsReturn = true;
            this.txtSource.AcceptsTab = true;
            this.txtSource.BackColor = System.Drawing.SystemColors.Window;
            this.txtSource.Dock = System.Windows.Forms.DockStyle.Fill;
            this.txtSource.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.txtSource.Location = new System.Drawing.Point(72, 0);
            this.txtSource.Multiline = true;
            this.txtSource.Name = "txtSource";
            this.txtSource.ScrollBars = System.Windows.Forms.ScrollBars.Both;
            this.txtSource.Size = new System.Drawing.Size(784, 604);
            this.txtSource.TabIndex = 1;
            this.txtSource.WordWrap = false;
            this.txtSource.TextChanged += new System.EventHandler(this.txtSource_TextChanged);
            //
            // gutter
            //
            this.gutter.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.gutter.Dock = System.Windows.Forms.DockStyle.Left;
            this.gutter.Location = new System.Drawing.Point(0, 0);
            this.gutter.Name = "gutter";
            this.gutter.Size = new System.Drawing.Size(92, 604);
            this.gutter.TabIndex = 0;
            //
            // lvVariables
            //
            this.lvVariables.ContextMenuStrip = this.cmsVariables;
            this.lvVariables.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.lvVariables.FullRowSelect = true;
            this.lvVariables.GridLines = true;
            this.lvVariables.Dock = System.Windows.Forms.DockStyle.Fill;
            this.lvVariables.Location = new System.Drawing.Point(0, 0);
            this.lvVariables.MultiSelect = false;
            this.lvVariables.Name = "lvVariables";
            this.lvVariables.Size = new System.Drawing.Size(316, 559);
            this.lvVariables.TabIndex = 1;
            this.lvVariables.UseCompatibleStateImageBehavior = false;
            this.lvVariables.View = System.Windows.Forms.View.Details;
            this.lvVariables.SelectedIndexChanged += new System.EventHandler(this.lvVariables_SelectedIndexChanged);
            //
            // pnlPin
            //
            this.pnlPin.Controls.Add(this.btnPin);
            this.pnlPin.Controls.Add(this.btnUnpin);
            this.pnlPin.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.pnlPin.Location = new System.Drawing.Point(0, 559);
            this.pnlPin.Name = "pnlPin";
            this.pnlPin.Size = new System.Drawing.Size(316, 45);
            this.pnlPin.TabIndex = 0;
            //
            // btnPin
            //
            this.btnPin.Location = new System.Drawing.Point(9, 11);
            this.btnPin.Name = "btnPin";
            this.btnPin.Size = new System.Drawing.Size(70, 26);
            this.btnPin.TabIndex = 0;
            this.btnPin.Text = "Pin";
            this.btnPin.UseVisualStyleBackColor = true;
            this.btnPin.Click += new System.EventHandler(this.btnPin_Click);
            //
            // btnUnpin
            //
            this.btnUnpin.Location = new System.Drawing.Point(85, 11);
            this.btnUnpin.Name = "btnUnpin";
            this.btnUnpin.Size = new System.Drawing.Size(70, 26);
            this.btnUnpin.TabIndex = 1;
            this.btnUnpin.Text = "Unpin";
            this.btnUnpin.UseVisualStyleBackColor = true;
            this.btnUnpin.Click += new System.EventHandler(this.btnUnpin_Click);
            //
            // cmsVariables
            //
            this.cmsVariables.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.miPin,
            this.miUnpin});
            this.cmsVariables.Name = "cmsVariables";
            this.cmsVariables.Size = new System.Drawing.Size(121, 72);
            //
            // miPin
            //
            this.miPin.Name = "miPin";
            this.miPin.Size = new System.Drawing.Size(120, 24);
            this.miPin.Text = "Pin";
            this.miPin.Click += new System.EventHandler(this.miPin_Click);
            //
            // miUnpin
            //
            this.miUnpin.Name = "miUnpin";
            this.miUnpin.Size = new System.Drawing.Size(120, 24);
            this.miUnpin.Text = "Unpin";
            this.miUnpin.Click += new System.EventHandler(this.miUnpin_Click);
            //
            // frmBasic
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(9F, 20F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(1180, 720);
            this.Controls.Add(this.splitMain);
            this.Controls.Add(this.pnlStatus);
            this.Controls.Add(this.pnlToolbar);
            this.Controls.Add(this.menuStrip1);
            this.MainMenuStrip = this.menuStrip1;
            this.MinimumSize = new System.Drawing.Size(820, 500);
            this.Name = "frmBasic";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "BASIC";
            this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.frmBasic_FormClosing);
            this.Load += new System.EventHandler(this.frmBasic_Load);
            this.menuStrip1.ResumeLayout(false);
            this.menuStrip1.PerformLayout();
            this.pnlToolbar.ResumeLayout(false);
            this.pnlToolbar.PerformLayout();
            this.pnlBreakpoint.ResumeLayout(false);
            this.pnlBreakpoint.PerformLayout();
            this.pnlStatus.ResumeLayout(false);
            this.splitMain.Panel1.ResumeLayout(false);
            this.splitMain.Panel2.ResumeLayout(false);
            this.splitMain.ResumeLayout(false);
            this.pnlEditor.ResumeLayout(false);
            this.pnlEditor.PerformLayout();
            this.pnlPin.ResumeLayout(false);
            this.cmsVariables.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.MenuStrip menuStrip1;
        private System.Windows.Forms.ToolStripMenuItem fileToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem newToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem openToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem saveAsToolStripMenuItem;
        private System.Windows.Forms.Panel pnlToolbar;
        private System.Windows.Forms.Button btnTokeniseLoad;
        private System.Windows.Forms.Button btnTokeniseAndRun;
        private System.Windows.Forms.Button btnRefresh;
        private System.Windows.Forms.Button btnPause;
        private System.Windows.Forms.Button btnContinue;
        private System.Windows.Forms.Button btnStep;
        private System.Windows.Forms.Button btnGo;
        private System.Windows.Forms.Panel pnlBreakpoint;
        private System.Windows.Forms.TextBox txtLineNo;
        private System.Windows.Forms.Button btnAddBreakpoint;
        private System.Windows.Forms.Button btnClearBreakpoints;
        private System.Windows.Forms.CheckBox chkFollow;
        private System.Windows.Forms.Panel pnlStatus;
        private System.Windows.Forms.Label lblStatus;
        private System.Windows.Forms.Label lblPosition;
        private System.Windows.Forms.SplitContainer splitMain;
        private System.Windows.Forms.Panel pnlEditor;
        private VzEmulator.Debug.BasicSourceTextBox txtSource;
        private VzEmulator.Debug.BasicLineGutter gutter;
        private System.Windows.Forms.Panel pnlPin;
        private System.Windows.Forms.Button btnPin;
        private System.Windows.Forms.Button btnUnpin;
        private System.Windows.Forms.ListView lvVariables;
        private System.Windows.Forms.ContextMenuStrip cmsVariables;
        private System.Windows.Forms.ToolStripMenuItem miPin;
        private System.Windows.Forms.ToolStripMenuItem miUnpin;
    }
}