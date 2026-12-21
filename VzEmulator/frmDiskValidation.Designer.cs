namespace VzEmulator
{
    partial class frmDiskValidation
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
            this.lblSummary = new System.Windows.Forms.Label();
            this.listView1 = new System.Windows.Forms.ListView();
            this.panelButtons = new System.Windows.Forms.Panel();
            this.btnRepair = new System.Windows.Forms.Button();
            this.btnMountAnyhow = new System.Windows.Forms.Button();
            this.btnCancel = new System.Windows.Forms.Button();
            this.panelButtons.SuspendLayout();
            this.SuspendLayout();
            //
            // lblSummary
            //
            this.lblSummary.Dock = System.Windows.Forms.DockStyle.Top;
            this.lblSummary.Font = new System.Drawing.Font("Microsoft Sans Serif", 9F);
            this.lblSummary.Name = "lblSummary";
            this.lblSummary.Padding = new System.Windows.Forms.Padding(8, 6, 8, 6);
            this.lblSummary.Size = new System.Drawing.Size(784, 32);
            this.lblSummary.Text = "Validation summary";
            this.lblSummary.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // listView1
            //
            this.listView1.Dock = System.Windows.Forms.DockStyle.Fill;
            this.listView1.FullRowSelect = true;
            this.listView1.HideSelection = false;
            this.listView1.MultiSelect = false;
            this.listView1.Name = "listView1";
            this.listView1.View = System.Windows.Forms.View.Details;
            //
            // panelButtons
            //
            this.panelButtons.Controls.Add(this.btnRepair);
            this.panelButtons.Controls.Add(this.btnMountAnyhow);
            this.panelButtons.Controls.Add(this.btnCancel);
            this.panelButtons.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.panelButtons.Name = "panelButtons";
            this.panelButtons.Size = new System.Drawing.Size(784, 44);
            //
            // btnRepair
            //
            this.btnRepair.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnRepair.Location = new System.Drawing.Point(8, 10);
            this.btnRepair.Name = "btnRepair";
            this.btnRepair.Size = new System.Drawing.Size(130, 26);
            this.btnRepair.TabIndex = 0;
            this.btnRepair.Text = "Recover and mount";
            this.btnRepair.UseVisualStyleBackColor = true;
            this.btnRepair.Click += new System.EventHandler(this.btnRepair_Click);
            //
            // btnMountAnyhow
            //
            this.btnMountAnyhow.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.btnMountAnyhow.Location = new System.Drawing.Point(546, 10);
            this.btnMountAnyhow.Name = "btnMountAnyhow";
            this.btnMountAnyhow.Size = new System.Drawing.Size(110, 26);
            this.btnMountAnyhow.TabIndex = 2;
            this.btnMountAnyhow.Text = "Mount anyway";
            this.btnMountAnyhow.UseVisualStyleBackColor = true;
            this.btnMountAnyhow.Click += new System.EventHandler(this.btnMountAnyhow_Click);
            //
            // btnCancel
            //
            this.btnCancel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.btnCancel.Location = new System.Drawing.Point(666, 10);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(110, 26);
            this.btnCancel.TabIndex = 1;
            this.btnCancel.Text = "Cancel";
            this.btnCancel.UseVisualStyleBackColor = true;
            this.btnCancel.Click += new System.EventHandler(this.btnCancel_Click);
            //
            // frmDiskValidation
            //
            this.AcceptButton = this.btnMountAnyhow;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.CancelButton = this.btnCancel;
            this.ClientSize = new System.Drawing.Size(784, 560);
            this.Controls.Add(this.listView1);
            this.Controls.Add(this.panelButtons);
            this.Controls.Add(this.lblSummary);
            this.MinimumSize = new System.Drawing.Size(640, 360);
            this.Name = "frmDiskValidation";
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Disk Validation";
            this.panelButtons.ResumeLayout(false);
            this.ResumeLayout(false);

        }

        #endregion
        private System.Windows.Forms.Label lblSummary;
        private System.Windows.Forms.ListView listView1;
        private System.Windows.Forms.Panel panelButtons;
        private System.Windows.Forms.Button btnRepair;
        private System.Windows.Forms.Button btnMountAnyhow;
        private System.Windows.Forms.Button btnCancel;
    }
}