namespace VzEmulator
{
    partial class frmScreen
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
            this.screenContextMenu = new System.Windows.Forms.ContextMenuStrip(this.components);
            this.fullscreenScreenMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.dockScreenMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.fullscreenHintLabel = new System.Windows.Forms.Label();
            this.fullscreenHintTimer = new System.Windows.Forms.Timer(this.components);
            this.screenContextMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.fullscreenScreenMenuItem,
            this.dockScreenMenuItem});
            this.screenContextMenu.Name = "screenContextMenu";
            this.screenContextMenu.Size = new System.Drawing.Size(170, 48);
            this.screenContextMenu.ItemClicked += new System.Windows.Forms.ToolStripItemClickedEventHandler(this.screenContextMenu_ItemClicked);
            //
            // fullscreenScreenMenuItem
            //
            this.fullscreenScreenMenuItem.Name = "fullscreenScreenMenuItem";
            this.fullscreenScreenMenuItem.Size = new System.Drawing.Size(169, 22);
            this.fullscreenScreenMenuItem.Text = "Fullscreen";
            //
            // dockScreenMenuItem
            //
            this.dockScreenMenuItem.Name = "dockScreenMenuItem";
            this.dockScreenMenuItem.Size = new System.Drawing.Size(169, 22);
            this.dockScreenMenuItem.Text = "Dock screen";
            //
            // fullscreenHintLabel
            //
            this.fullscreenHintLabel.AutoSize = true;
            this.fullscreenHintLabel.BackColor = System.Drawing.Color.FromArgb(40, 40, 40);
            this.fullscreenHintLabel.ForeColor = System.Drawing.Color.White;
            this.fullscreenHintLabel.Name = "fullscreenHintLabel";
            this.fullscreenHintLabel.Padding = new System.Windows.Forms.Padding(12, 6, 12, 6);
            this.fullscreenHintLabel.Text = "Fullscreen - press Alt+Enter to exit, right-click for the menu";
            this.fullscreenHintLabel.Visible = false;
            //
            // fullscreenHintTimer
            //
            this.fullscreenHintTimer.Interval = 5000;
            this.fullscreenHintTimer.Tick += new System.EventHandler(this.fullscreenHintTimer_Tick);
            //
            // frmScreen
            //
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            this.BackColor = System.Drawing.Color.Black;
            this.ClientSize = new System.Drawing.Size(800, 608);
            this.ContextMenuStrip = this.screenContextMenu;
            this.KeyPreview = true;
            this.Name = "frmScreen";
            this.Text = "VZ Screen";
            //The hint rides at the bottom of the window; the video and stats overlay
            //are re-parented in at runtime and stay clear of that corner.
            this.Controls.Add(this.fullscreenHintLabel);
            this.KeyDown += new System.Windows.Forms.KeyEventHandler(this.frmScreen_KeyDown);
            this.KeyUp += new System.Windows.Forms.KeyEventHandler(this.frmScreen_KeyUp);
            this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.frmScreen_FormClosing);
            this.ResumeLayout(false);
        }

        #endregion

        private System.Windows.Forms.ContextMenuStrip screenContextMenu;
        private System.Windows.Forms.ToolStripMenuItem fullscreenScreenMenuItem;
        private System.Windows.Forms.ToolStripMenuItem dockScreenMenuItem;
        private System.Windows.Forms.Label fullscreenHintLabel;
        private System.Windows.Forms.Timer fullscreenHintTimer;
    }
}