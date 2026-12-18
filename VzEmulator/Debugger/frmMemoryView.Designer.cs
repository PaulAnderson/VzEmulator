namespace VzEmulator
{
    partial class frmMemoryView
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
            this.pnlTop = new System.Windows.Forms.Panel();
            this.btnClear = new System.Windows.Forms.Button();
            this.btnSearch = new System.Windows.Forms.Button();
            this.txtSearch = new System.Windows.Forms.TextBox();
            this.txtStartAddress = new System.Windows.Forms.TextBox();
            this.label1 = new System.Windows.Forms.Label();
            this.label2 = new System.Windows.Forms.Label();
            this.txtLabelAddress = new System.Windows.Forms.TextBox();
            this.txtLabelName = new System.Windows.Forms.TextBox();
            this.btnRename = new System.Windows.Forms.Button();
            this.chkFollow = new System.Windows.Forms.CheckBox();
            this.chkDecoded = new System.Windows.Forms.CheckBox();
            this.pictureBox1 = new System.Windows.Forms.PictureBox();
            this.pnlTop.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.pictureBox1)).BeginInit();
            this.SuspendLayout();
            // 
            // pnlTop
            // 
            this.pnlTop.BackColor = System.Drawing.Color.Green;
            this.pnlTop.Controls.Add(this.btnClear);
            this.pnlTop.Controls.Add(this.btnSearch);
            this.pnlTop.Controls.Add(this.txtSearch);
            this.pnlTop.Controls.Add(this.txtStartAddress);
            this.pnlTop.Controls.Add(this.label1);
            this.pnlTop.Controls.Add(this.label2);
            this.pnlTop.Controls.Add(this.txtLabelAddress);
            this.pnlTop.Controls.Add(this.txtLabelName);
            this.pnlTop.Controls.Add(this.btnRename);
            this.pnlTop.Controls.Add(this.chkFollow);
            this.pnlTop.Controls.Add(this.chkDecoded);
            this.pnlTop.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlTop.Location = new System.Drawing.Point(0, 0);
            this.pnlTop.Name = "pnlTop";
            this.pnlTop.Size = new System.Drawing.Size(1237, 46);
            this.pnlTop.TabIndex = 1;
            // 
            // btnClear
            // 
            this.btnClear.Location = new System.Drawing.Point(741, 9);
            this.btnClear.Name = "btnClear";
            this.btnClear.Size = new System.Drawing.Size(81, 34);
            this.btnClear.TabIndex = 13;
            this.btnClear.Text = "Clear";
            this.btnClear.UseVisualStyleBackColor = true;
            this.btnClear.Click += new System.EventHandler(this.btnClear_Click);
            // 
            // btnSearch
            // 
            this.btnSearch.Location = new System.Drawing.Point(654, 9);
            this.btnSearch.Name = "btnSearch";
            this.btnSearch.Size = new System.Drawing.Size(81, 34);
            this.btnSearch.TabIndex = 13;
            this.btnSearch.Text = "Search";
            this.btnSearch.UseVisualStyleBackColor = true;
            this.btnSearch.Click += new System.EventHandler(this.btnSearch_Click);
            // 
            // txtSearch
            // 
            this.txtSearch.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(128)))), ((int)(((byte)(255)))), ((int)(((byte)(128)))));
            this.txtSearch.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.txtSearch.Location = new System.Drawing.Point(558, 8);
            this.txtSearch.Name = "txtSearch";
            this.txtSearch.Size = new System.Drawing.Size(88, 31);
            this.txtSearch.TabIndex = 12;
            this.txtSearch.Text = "0x00";
            this.txtSearch.Leave += new System.EventHandler(this.txtStartAddress_Leave);
            this.txtSearch.Validating += new System.ComponentModel.CancelEventHandler(this.txtStartAddress_Validating);
            // 
            // txtStartAddress
            // 
            this.txtStartAddress.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(128)))), ((int)(((byte)(255)))), ((int)(((byte)(128)))));
            this.txtStartAddress.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.txtStartAddress.Location = new System.Drawing.Point(183, 8);
            this.txtStartAddress.Name = "txtStartAddress";
            this.txtStartAddress.Size = new System.Drawing.Size(88, 31);
            this.txtStartAddress.TabIndex = 12;
            this.txtStartAddress.Text = "0x7800";
            this.txtStartAddress.Leave += new System.EventHandler(this.txtStartAddress_Leave);
            this.txtStartAddress.Validating += new System.ComponentModel.CancelEventHandler(this.txtStartAddress_Validating);
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.label1.Location = new System.Drawing.Point(9, 9);
            this.label1.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(178, 24);
            this.label1.TabIndex = 2;
            this.label1.Text = "Start Location";
            //
            //The label controls are for the code view, which is the only mode that has addresses to
            //name. They are made visible by the code view's constructor rather than here, so the
            //byte view's bar looks exactly as it did.
            //
            //label2
            //
            this.label2.AutoSize = true;
            this.label2.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.label2.Location = new System.Drawing.Point(840, 9);
            this.label2.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(52, 24);
            this.label2.TabIndex = 2;
            this.label2.Text = "Label";
            this.label2.Visible = false;
            //
            //txtLabelAddress
            //
            this.txtLabelAddress.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(128)))), ((int)(((byte)(255)))), ((int)(((byte)(128)))));
            this.txtLabelAddress.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.txtLabelAddress.Location = new System.Drawing.Point(920, 8);
            this.txtLabelAddress.Name = "txtLabelAddress";
            this.txtLabelAddress.Size = new System.Drawing.Size(88, 31);
            this.txtLabelAddress.TabIndex = 12;
            this.txtLabelAddress.Text = "0X0000";
            this.txtLabelAddress.Validating += new System.ComponentModel.CancelEventHandler(this.txtStartAddress_Validating);
            //
            //txtLabelName
            //
            this.txtLabelName.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(128)))), ((int)(((byte)(255)))), ((int)(((byte)(128)))));
            this.txtLabelName.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.txtLabelName.Location = new System.Drawing.Point(1016, 8);
            this.txtLabelName.Name = "txtLabelName";
            this.txtLabelName.Size = new System.Drawing.Size(120, 31);
            this.txtLabelName.TabIndex = 12;
            //
            //btnRename
            //
            this.btnRename.Location = new System.Drawing.Point(1144, 9);
            this.btnRename.Name = "btnRename";
            this.btnRename.Size = new System.Drawing.Size(81, 34);
            this.btnRename.TabIndex = 13;
            this.btnRename.Text = "Rename";
            this.btnRename.UseVisualStyleBackColor = true;
            this.btnRename.Visible = false;
            this.btnRename.Click += new System.EventHandler(this.btnRename_Click);
            //
            //chkFollow
            //
            //Belongs to the code view, which is the only mode that is handed a machine to follow,
            //so like the label controls it starts hidden and the code view shows it. Un-ticking it
            //is also how the view says it has stopped following because the user scrolled.
            //
            this.chkFollow.AutoSize = true;
            this.chkFollow.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.chkFollow.Location = new System.Drawing.Point(300, 12);
            this.chkFollow.Name = "chkFollow";
            this.chkFollow.Size = new System.Drawing.Size(196, 24);
            this.chkFollow.TabIndex = 14;
            this.chkFollow.Text = "Follow the machine";
            this.chkFollow.UseVisualStyleBackColor = true;
            this.chkFollow.Visible = false;
            this.chkFollow.CheckedChanged += new System.EventHandler(this.chkFollow_CheckedChanged);
            //
            //chkDecoded
            //
            //Belongs to the byte view, which is the only mode it changes, so like the code view's
            //controls it starts hidden and the byte view's constructor shows it. The box and the
            //Ctrl+D shortcut both go through the form's SetDecodedMode.
            //
            this.chkDecoded.AutoSize = true;
            this.chkDecoded.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.chkDecoded.Location = new System.Drawing.Point(290, 12);
            this.chkDecoded.Name = "chkDecoded";
            this.chkDecoded.Size = new System.Drawing.Size(196, 24);
            this.chkDecoded.TabIndex = 15;
            this.chkDecoded.Text = "Decoded  (Ctrl+D)";
            this.chkDecoded.UseVisualStyleBackColor = true;
            this.chkDecoded.Visible = false;
            this.chkDecoded.CheckedChanged += new System.EventHandler(this.chkDecoded_CheckedChanged);
            //
            // pictureBox1
            //
            this.pictureBox1.BackColor = System.Drawing.Color.Green;
            this.pictureBox1.Dock = System.Windows.Forms.DockStyle.Fill;
            this.pictureBox1.Location = new System.Drawing.Point(0, 46);
            this.pictureBox1.Name = "pictureBox1";
            this.pictureBox1.Size = new System.Drawing.Size(1237, 714);
            this.pictureBox1.TabIndex = 0;
            this.pictureBox1.TabStop = false;
            this.pictureBox1.Click += new System.EventHandler(this.pictureBox1_Click);
            // 
            // frmMemoryView
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(9F, 20F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(1237, 760);
            this.Controls.Add(this.pictureBox1);
            this.Controls.Add(this.pnlTop);
            this.KeyPreview = true;
            this.Name = "frmMemoryView";
            this.Text = "Memory View";
            this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.frmMemoryView_FormClosing);
            this.Load += new System.EventHandler(this.frmMemoryView_Load);
            this.ResizeEnd += new System.EventHandler(this.frmMemoryView_ResizeEnd);
            this.KeyDown += new System.Windows.Forms.KeyEventHandler(this.frmMemoryView_KeyDown);
            this.pnlTop.ResumeLayout(false);
            this.pnlTop.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.pictureBox1)).EndInit();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.PictureBox pictureBox1;
        private System.Windows.Forms.Panel pnlTop;
        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.TextBox txtStartAddress;
        private System.Windows.Forms.Button btnClear;
        private System.Windows.Forms.Button btnSearch;
        private System.Windows.Forms.TextBox txtSearch;
        private System.Windows.Forms.Label label2;
        private System.Windows.Forms.TextBox txtLabelAddress;
        private System.Windows.Forms.TextBox txtLabelName;
        private System.Windows.Forms.Button btnRename;
        private System.Windows.Forms.CheckBox chkFollow;
        private System.Windows.Forms.CheckBox chkDecoded;
    }
}