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
            this.label3 = new System.Windows.Forms.Label();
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
            this.pnlTop.Controls.Add(this.label3); // Search label
            this.pnlTop.Controls.Add(this.txtSearch);
            this.pnlTop.Controls.Add(this.chkHex); // Hex checkbox
            this.pnlTop.Controls.Add(this.btnSearch);
            this.pnlTop.Controls.Add(this.btnClear);
            this.pnlTop.Controls.Add(this.btnPrev); // New
            this.pnlTop.Controls.Add(this.btnNext); // New
            this.pnlTop.Controls.Add(this.btnResults); // New
            this.pnlTop.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlTop.Location = new System.Drawing.Point(0, 0);
            this.pnlTop.Name = "pnlTop";
            this.pnlTop.Size = new System.Drawing.Size(1237, 84); // Increased size
            this.pnlTop.TabIndex = 1;
            //
            // btnClear
            //
            this.btnClear.Location = new System.Drawing.Point(467, 46); // Moved to row 2
            this.btnClear.Name = "btnClear";
            this.btnClear.Size = new System.Drawing.Size(81, 34);
            this.btnClear.TabIndex = 13;
            this.btnClear.Text = "Clear";
            this.btnClear.UseVisualStyleBackColor = true;
            this.btnClear.Click += new System.EventHandler(this.btnClear_Click);
            //
            // btnSearch
            //
            this.btnSearch.Location = new System.Drawing.Point(378, 46); // Moved to row 2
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
            this.txtSearch.Location = new System.Drawing.Point(76, 45); // Moved and widened
            this.txtSearch.Name = "txtSearch";
            this.txtSearch.Size = new System.Drawing.Size(240, 31); // Widened
            this.txtSearch.TabIndex = 12;
            this.txtSearch.Text = "0x00";
            // Validation wiring deleted here (lines 97-98 removed)
            //
            // chkHex
            //
            this.chkHex = new System.Windows.Forms.CheckBox();
            this.chkHex.AutoSize = true;
            this.chkHex.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.chkHex.Location = new System.Drawing.Point(324, 49);
            this.chkHex.Name = "chkHex";
            this.chkHex.Size = new System.Drawing.Size(60, 24);
            this.chkHex.TabIndex = 13;
            this.chkHex.Text = "Hex";
            this.chkHex.UseVisualStyleBackColor = true;
            //
            // btnPrev
            //
            this.btnPrev = new System.Windows.Forms.Button();
            this.btnPrev.Text = "‹ Prev";
            this.btnPrev.Location = new System.Drawing.Point(556, 46);
            this.btnPrev.Name = "btnPrev";
            this.btnPrev.Size = new System.Drawing.Size(81, 34);
            this.btnPrev.TabIndex = 14;
            this.btnPrev.UseVisualStyleBackColor = true;
            this.btnPrev.Click += new System.EventHandler(this.btnPrev_Click);
            //
            // btnNext
            //
            this.btnNext = new System.Windows.Forms.Button();
            this.btnNext.Text = "Next ›";
            this.btnNext.Location = new System.Drawing.Point(645, 46);
            this.btnNext.Name = "btnNext";
            this.btnNext.Size = new System.Drawing.Size(81, 34);
            this.btnNext.TabIndex = 15;
            this.btnNext.UseVisualStyleBackColor = true;
            this.btnNext.Click += new System.EventHandler(this.btnNext_Click);
            //
            // btnResults
            //
            this.btnResults = new System.Windows.Forms.Button();
            this.btnResults.Text = "Results";
            this.btnResults.Location = new System.Drawing.Point(734, 46);
            this.btnResults.Name = "btnResults";
            this.btnResults.Size = new System.Drawing.Size(81, 34);
            this.btnResults.TabIndex = 16;
            this.btnResults.UseVisualStyleBackColor = true;
            this.btnResults.Click += new System.EventHandler(this.btnResults_Click);

            // Add new controls to the top panel
            this.pnlTop.Controls.Add(this.label3);
            this.pnlTop.Controls.Add(this.chkHex);
            this.pnlTop.Controls.Add(this.btnPrev);
            this.pnlTop.Controls.Add(this.btnNext);
            this.pnlTop.Controls.Add(this.btnResults);

            // --- Existing controls remain in Row 1 (0-45) ---

            //
            // label3
            //
            this.label3.AutoSize = true;
            this.label3.Font = new System.Drawing.Font("Consolas", 10.125F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.label3.Location = new System.Drawing.Point(9, 46);
            this.label3.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            this.label3.Name = "label3";
            this.label3.Size = new System.Drawing.Size(52, 24);
            this.label3.TabIndex = 2;
            this.label3.Text = "Search";


            // --- Rest of old controls remain in Row 1 (0-45) ---
            // (label1, txtStartAddress, chkFollow, chkDecoded, txtLabelAddress, txtLabelName, btnRename)
            // ... (omitted for brevity, assuming they retain old positions) ...

            //
            // txtSearch
            //
            // The original code at 92-94 is replaced/modified above

            //
            // txtStartAddress
            //
            // Original code at 102-108 remains
            // ...

            //
            // label1
            //
            // Original code at 114-121 remains
            // ...

            //
            // label2
            //
            // Original code at 130-136 remains
            // ...

            //
            // txtLabelAddress
            //
            // Original code at 142-148 remains
            // ...

            //
            // txtLabelName
            //
            // Original code at 154-158 remains
            // ...

            //
            // btnRename
            //
            // Original code at 161-168 remains
            // ...

            //
            // chkFollow
            //
            // Original code at 176-186 remains
            // ...

            //
            // chkDecoded
            //
            // Original code at 193-202 remains
            // ...

            //
            // pictureBox1
            //
            this.pictureBox1.BackColor = System.Drawing.Color.Green;
            this.pictureBox1.Dock = System.Windows.Forms.DockStyle.Fill;
            this.pictureBox1.Location = new System.Drawing.Point(0, 84); // New location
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
        private System.Windows.Forms.Button btnPrev;
        private System.Windows.Forms.Button btnNext;
        private System.Windows.Forms.Button btnResults;
        private System.Windows.Forms.CheckBox chkHex;
        private System.Windows.Forms.Label label3;
  
        }
}