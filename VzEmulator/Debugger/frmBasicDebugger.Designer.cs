namespace VzEmulator
{
    partial class frmBasicDebugger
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
            this.pnlToolbar = new System.Windows.Forms.Panel();
            this.btnContinue = new System.Windows.Forms.Button();
            this.btnStep = new System.Windows.Forms.Button();
            this.btnRun = new System.Windows.Forms.Button();
            this.lblStatus = new System.Windows.Forms.Label();
            this.tabMain = new System.Windows.Forms.TabControl();
            this.tabPageProgram = new System.Windows.Forms.TabPage();
            this.lstProgram = new System.Windows.Forms.ListBox();
            this.pnlBreakpoint = new System.Windows.Forms.Panel();
            this.txtLineNo = new System.Windows.Forms.TextBox();
            this.btnAddBreakpoint = new System.Windows.Forms.Button();
            this.btnClearBreakpoints = new System.Windows.Forms.Button();
            this.tabPageVariables = new System.Windows.Forms.TabPage();
            this.lvVariables = new System.Windows.Forms.ListView();
            this.pnlPin = new System.Windows.Forms.Panel();
            this.btnPin = new System.Windows.Forms.Button();
            this.btnUnpin = new System.Windows.Forms.Button();
            this.cmsVariables = new System.Windows.Forms.ContextMenuStrip(this.components);
            this.miPin = new System.Windows.Forms.ToolStripMenuItem();
            this.miUnpin = new System.Windows.Forms.ToolStripMenuItem();
            this.pnlToolbar.SuspendLayout();
            this.tabMain.SuspendLayout();
            this.tabPageProgram.SuspendLayout();
            this.pnlBreakpoint.SuspendLayout();
            this.tabPageVariables.SuspendLayout();
            this.pnlPin.SuspendLayout();
            this.cmsVariables.SuspendLayout();
            this.SuspendLayout();
            //
            // pnlToolbar
            //
            this.pnlToolbar.Controls.Add(this.btnContinue);
            this.pnlToolbar.Controls.Add(this.btnStep);
            this.pnlToolbar.Controls.Add(this.btnRun);
            this.pnlToolbar.Controls.Add(this.lblStatus);
            this.pnlToolbar.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlToolbar.Location = new System.Drawing.Point(0, 0);
            this.pnlToolbar.Name = "pnlToolbar";
            this.pnlToolbar.Size = new System.Drawing.Size(900, 46);
            this.pnlToolbar.TabIndex = 0;
            //
            // btnContinue
            //
            this.btnContinue.Location = new System.Drawing.Point(9, 9);
            this.btnContinue.Name = "btnContinue";
            this.btnContinue.Size = new System.Drawing.Size(90, 28);
            this.btnContinue.TabIndex = 0;
            this.btnContinue.Text = "Continue";
            this.btnContinue.UseVisualStyleBackColor = true;
            this.btnContinue.Click += new System.EventHandler(this.btnContinue_Click);
            //
            // btnStep
            //
            this.btnStep.Location = new System.Drawing.Point(105, 9);
            this.btnStep.Name = "btnStep";
            this.btnStep.Size = new System.Drawing.Size(64, 28);
            this.btnStep.TabIndex = 1;
            this.btnStep.Text = "Step";
            this.btnStep.UseVisualStyleBackColor = true;
            this.btnStep.Click += new System.EventHandler(this.btnStep_Click);
            //
            // btnRun
            //
            this.btnRun.Location = new System.Drawing.Point(175, 9);
            this.btnRun.Name = "btnRun";
            this.btnRun.Size = new System.Drawing.Size(64, 28);
            this.btnRun.TabIndex = 2;
            this.btnRun.Text = "Run";
            this.btnRun.UseVisualStyleBackColor = true;
            this.btnRun.Click += new System.EventHandler(this.btnRun_Click);
            //
            // lblStatus
            //
            this.lblStatus.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.lblStatus.Location = new System.Drawing.Point(249, 14);
            this.lblStatus.Name = "lblStatus";
            this.lblStatus.Size = new System.Drawing.Size(639, 20);
            this.lblStatus.TabIndex = 3;
            this.lblStatus.Text = "…";
            //
            // tabMain
            //
            this.tabMain.Controls.Add(this.tabPageProgram);
            this.tabMain.Controls.Add(this.tabPageVariables);
            this.tabMain.Dock = System.Windows.Forms.DockStyle.Fill;
            this.tabMain.Location = new System.Drawing.Point(0, 46);
            this.tabMain.Name = "tabMain";
            this.tabMain.SelectedIndex = 0;
            this.tabMain.Size = new System.Drawing.Size(900, 574);
            this.tabMain.TabIndex = 1;
            //
            // tabPageProgram
            //
            this.tabPageProgram.Controls.Add(this.lstProgram);
            this.tabPageProgram.Controls.Add(this.pnlBreakpoint);
            this.tabPageProgram.Location = new System.Drawing.Point(4, 29);
            this.tabPageProgram.Name = "tabPageProgram";
            this.tabPageProgram.Padding = new System.Windows.Forms.Padding(3);
            this.tabPageProgram.Size = new System.Drawing.Size(892, 541);
            this.tabPageProgram.TabIndex = 0;
            this.tabPageProgram.Text = "Program";
            this.tabPageProgram.UseVisualStyleBackColor = true;
            //
            // lstProgram
            //
            this.lstProgram.DrawMode = System.Windows.Forms.DrawMode.OwnerDrawFixed;
            this.lstProgram.Font = new System.Drawing.Font("Consolas", 10.125F);
            this.lstProgram.IntegralHeight = false;
            this.lstProgram.ItemHeight = 18;
            this.lstProgram.Dock = System.Windows.Forms.DockStyle.Fill;
            this.lstProgram.Location = new System.Drawing.Point(3, 3);
            this.lstProgram.Name = "lstProgram";
            this.lstProgram.Size = new System.Drawing.Size(886, 490);
            this.lstProgram.TabIndex = 0;
            this.lstProgram.Paint += new System.Windows.Forms.PaintEventHandler(this.lstProgram_Paint);
            this.lstProgram.DrawItem += new System.Windows.Forms.DrawItemEventHandler(this.lstProgram_DrawItem);
            this.lstProgram.MouseDown += new System.Windows.Forms.MouseEventHandler(this.lstProgram_MouseDown);
            //
            // pnlBreakpoint
            //
            this.pnlBreakpoint.Controls.Add(this.txtLineNo);
            this.pnlBreakpoint.Controls.Add(this.btnAddBreakpoint);
            this.pnlBreakpoint.Controls.Add(this.btnClearBreakpoints);
            this.pnlBreakpoint.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.pnlBreakpoint.Location = new System.Drawing.Point(3, 493);
            this.pnlBreakpoint.Name = "pnlBreakpoint";
            this.pnlBreakpoint.Size = new System.Drawing.Size(886, 45);
            this.pnlBreakpoint.TabIndex = 1;
            //
            // txtLineNo
            //
            this.txtLineNo.Location = new System.Drawing.Point(9, 12);
            this.txtLineNo.Name = "txtLineNo";
            this.txtLineNo.Size = new System.Drawing.Size(90, 24);
            this.txtLineNo.TabIndex = 0;
            this.txtLineNo.KeyDown += new System.Windows.Forms.KeyEventHandler(this.txtLineNo_KeyDown);
            //
            // btnAddBreakpoint
            //
            this.btnAddBreakpoint.Location = new System.Drawing.Point(109, 11);
            this.btnAddBreakpoint.Name = "btnAddBreakpoint";
            this.btnAddBreakpoint.Size = new System.Drawing.Size(140, 26);
            this.btnAddBreakpoint.TabIndex = 1;
            this.btnAddBreakpoint.Text = "Add Breakpoint";
            this.btnAddBreakpoint.UseVisualStyleBackColor = true;
            this.btnAddBreakpoint.Click += new System.EventHandler(this.btnAddBreakpoint_Click);
            //
            // btnClearBreakpoints
            //
            this.btnClearBreakpoints.Location = new System.Drawing.Point(257, 11);
            this.btnClearBreakpoints.Name = "btnClearBreakpoints";
            this.btnClearBreakpoints.Size = new System.Drawing.Size(120, 26);
            this.btnClearBreakpoints.TabIndex = 2;
            this.btnClearBreakpoints.Text = "Clear All";
            this.btnClearBreakpoints.UseVisualStyleBackColor = true;
            this.btnClearBreakpoints.Click += new System.EventHandler(this.btnClearBreakpoints_Click);
            //
            // tabPageVariables
            //
            this.tabPageVariables.Controls.Add(this.lvVariables);
            this.tabPageVariables.Controls.Add(this.pnlPin);
            this.tabPageVariables.Location = new System.Drawing.Point(4, 29);
            this.tabPageVariables.Name = "tabPageVariables";
            this.tabPageVariables.Padding = new System.Windows.Forms.Padding(3);
            this.tabPageVariables.Size = new System.Drawing.Size(892, 541);
            this.tabPageVariables.TabIndex = 1;
            this.tabPageVariables.Text = "Variables";
            this.tabPageVariables.UseVisualStyleBackColor = true;
            //
            // lvVariables
            //
            this.lvVariables.ContextMenuStrip = this.cmsVariables;
            this.lvVariables.Font = new System.Drawing.Font("Consolas", 10.125F);
            this.lvVariables.FullRowSelect = true;
            this.lvVariables.GridLines = true;
            this.lvVariables.Dock = System.Windows.Forms.DockStyle.Fill;
            this.lvVariables.Location = new System.Drawing.Point(3, 3);
            this.lvVariables.MultiSelect = false;
            this.lvVariables.Name = "lvVariables";
            this.lvVariables.Size = new System.Drawing.Size(886, 490);
            this.lvVariables.TabIndex = 0;
            this.lvVariables.UseCompatibleStateImageBehavior = false;
            this.lvVariables.View = System.Windows.Forms.View.Details;
            this.lvVariables.SelectedIndexChanged += new System.EventHandler(this.lvVariables_SelectedIndexChanged);
            //
            // pnlPin
            //
            this.pnlPin.Controls.Add(this.btnPin);
            this.pnlPin.Controls.Add(this.btnUnpin);
            this.pnlPin.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.pnlPin.Location = new System.Drawing.Point(3, 493);
            this.pnlPin.Name = "pnlPin";
            this.pnlPin.Size = new System.Drawing.Size(886, 45);
            this.pnlPin.TabIndex = 1;
            //
            // btnPin
            //
            this.btnPin.Location = new System.Drawing.Point(9, 11);
            this.btnPin.Name = "btnPin";
            this.btnPin.Size = new System.Drawing.Size(80, 26);
            this.btnPin.TabIndex = 0;
            this.btnPin.Text = "Pin";
            this.btnPin.UseVisualStyleBackColor = true;
            this.btnPin.Click += new System.EventHandler(this.btnPin_Click);
            //
            // btnUnpin
            //
            this.btnUnpin.Location = new System.Drawing.Point(95, 11);
            this.btnUnpin.Name = "btnUnpin";
            this.btnUnpin.Size = new System.Drawing.Size(80, 26);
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
            // frmBasicDebugger
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(9F, 20F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(900, 620);
            this.Controls.Add(this.tabMain);
            this.Controls.Add(this.pnlToolbar);
            this.MinimumSize = new System.Drawing.Size(640, 400);
            this.Name = "frmBasicDebugger";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "BASIC Debugger";
            this.Load += new System.EventHandler(this.frmBasicDebugger_Load);
            this.pnlToolbar.ResumeLayout(false);
            this.tabMain.ResumeLayout(false);
            this.tabPageProgram.ResumeLayout(false);
            this.pnlBreakpoint.ResumeLayout(false);
            this.pnlBreakpoint.PerformLayout();
            this.tabPageVariables.ResumeLayout(false);
            this.pnlPin.ResumeLayout(false);
            this.cmsVariables.ResumeLayout(false);
            this.ResumeLayout(false);
        }

        #endregion

        private System.Windows.Forms.Panel pnlToolbar;
        private System.Windows.Forms.Button btnContinue;
        private System.Windows.Forms.Button btnStep;
        private System.Windows.Forms.Button btnRun;
        private System.Windows.Forms.Label lblStatus;
        private System.Windows.Forms.TabControl tabMain;
        private System.Windows.Forms.TabPage tabPageProgram;
        private System.Windows.Forms.ListBox lstProgram;
        private System.Windows.Forms.Panel pnlBreakpoint;
        private System.Windows.Forms.TextBox txtLineNo;
        private System.Windows.Forms.Button btnAddBreakpoint;
        private System.Windows.Forms.Button btnClearBreakpoints;
        private System.Windows.Forms.TabPage tabPageVariables;
        private System.Windows.Forms.ListView lvVariables;
        private System.Windows.Forms.Panel pnlPin;
        private System.Windows.Forms.Button btnPin;
        private System.Windows.Forms.Button btnUnpin;
        private System.Windows.Forms.ContextMenuStrip cmsVariables;
        private System.Windows.Forms.ToolStripMenuItem miPin;
        private System.Windows.Forms.ToolStripMenuItem miUnpin;
    }
}