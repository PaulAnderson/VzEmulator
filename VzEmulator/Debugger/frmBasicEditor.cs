using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace VzEmulator
{
    //A two-way BASIC editor: plain text in, tokenised program out. Type or paste or
    //open a .txt, Tokenise & Load drops it into memory where the ROM's own RUN picks
    //it up; Refresh from memory pulls the program back as text after it has been
    //changed on the machine; Save As writes .txt or a .vz the ordinary Open .vz path
    //loads. The text survives a restart the way the assembler's does.
    public partial class frmBasicEditor : Form
    {
        private const string FileFilter =
            "BASIC program (*.txt;*.vz)|*.txt;*.vz|All files (*.*)|*.*";

        //The last file opened or saved, for the window title. Null means "never saved".
        private string _currentFile;

        //Whether the text has changed since it was last loaded or refreshed - the
        //Refresh button asks before replacing text the user has edited.
        private bool _dirty;

        //True while text is being set programmatically, so the TextChanged handler
        //does not mistake our own update for the user's edit.
        private bool _suppressDirty;

        private readonly MachinePresenter _presenter;

        public frmBasicEditor(MachinePresenter presenter)
        {
            _presenter = presenter;
            InitializeComponent();
        }

        private void frmBasicEditor_Load(object sender, EventArgs e)
        {
            SetText(EmulatorSettings.BasicEditorSource);
        }

        private void frmBasicEditor_FormClosing(object sender, FormClosingEventArgs e)
        {
            PersistSettings();
        }

        //The text goes back to settings so the next window shows the same work in
        //progress. Best-effort: losing it must not keep the form closing.
        private void PersistSettings()
        {
            try
            {
                EmulatorSettings.BasicEditorSource = txtSource.Text;
            }
            catch
            {
            }
        }

        //The editor's text, replaced without marking the window dirty.
        private void SetText(string text)
        {
            _suppressDirty = true;
            try
            {
                txtSource.Text = text ?? "";
            }
            finally
            {
                _suppressDirty = false;
            }
            _dirty = false;
        }

        private void txtSource_TextChanged(object sender, EventArgs e)
        {
            if (!_suppressDirty)
                _dirty = true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Enter))
            {
                TokeniseAndLoad(false);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void btnTokeniseLoad_Click(object sender, EventArgs e)
        {
            TokeniseAndLoad(false);
        }

        private void btnRun_Click(object sender, EventArgs e)
        {
            TokeniseAndLoad(true);
        }

        //Tokenise the editor's text and load it into memory, or run straight after.
        private void TokeniseAndLoad(bool andRun)
        {
            byte[] payload;
            if (!TryTokenise(out payload))
                return;
            if (payload.Length == 0)
            {
                lblStatus.Text = "Nothing to load - no usable lines";
                return;
            }

            var start = _presenter.BasicProgramStart;
            _presenter.LoadBasicProgram(payload, start);
            _dirty = false;
            lblStatus.Text = string.Format("Loaded {0} bytes of BASIC at 0x{1:X4}",
                payload.Length, start);

            if (andRun)
                _presenter.RunBasic();
        }

        //The editor's text as a payload, or false with the reason in the status line.
        private bool TryTokenise(out byte[] payload)
        {
            payload = new byte[0];

            var tokenizer = VzBasicTokenizer.BuildFromRomImage(_presenter.Roms.BuildImage(true));
            if (tokenizer == null)
            {
                lblStatus.Text = "Cannot tokenise - the ROM's keyword table could not be read";
                return false;
            }

            List<string> errors;
            //The payload's line pointers are absolute, so they chain from the address
            //Tokenise & Load will place the payload at. Whitespace pasted or typed
            //before a line's number - a tab, a run of spaces - is trimmed off here so
            //the number is found; nothing inside a line is touched.
            var textLines = new List<string>(txtSource.Lines.Length);
            foreach (var rawLine in txtSource.Lines)
                textLines.Add(rawLine.TrimStart());
            payload = tokenizer.TokenizeLines(textLines, _presenter.BasicProgramStart, out errors);
            if (errors.Count > 0)
            {
                lblStatus.Text = errors[0] + (errors.Count > 1
                    ? string.Format(" (and {0} more line{1})", errors.Count - 1, errors.Count > 2 ? "s" : "")
                    : "");
                return false;
            }
            return true;
        }

        private void btnRefresh_Click(object sender, EventArgs e)
        {
            if (_dirty && MessageBox.Show(this,
                "The editor has changes that are not loaded into memory.\r\n\r\n" +
                "Replace them with the program currently in memory?",
                "BASIC Editor", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var text = _presenter.ReadBasicProgramText();
            if (text == null)
            {
                lblStatus.Text = "No BASIC program in memory";
                return;
            }
            SetText(text);
            lblStatus.Text = "Refreshed from memory";
        }

        private void newToolStripMenuItem_Click(object sender, EventArgs e)
        {
            SetText("");
            _currentFile = null;
            lblStatus.Text = "";
            UpdateTitle();
        }

        private void openToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new OpenFileDialog { AddExtension = true, DefaultExt = "txt", Filter = FileFilter };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                if (Path.GetExtension(dlg.FileName).Equals(".vz", StringComparison.OrdinalIgnoreCase))
                    LoadVzFile(dlg.FileName);
                else
                {
                    SetText(File.ReadAllText(dlg.FileName).ToUpperInvariant());
                    lblStatus.Text = "Opened " + Path.GetFileName(dlg.FileName);
                }
                _currentFile = dlg.FileName;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not open " + dlg.FileName + Environment.NewLine + ex.Message,
                    "BASIC Editor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            UpdateTitle();
        }

        //A .vz file's payload back into the editor as text: the header's type has to be
        //BASIC, and the payload is walked the way the memory refresh walks it.
        private void LoadVzFile(string fileName)
        {
            byte fileType;
            ushort startAddress;
            byte[] payload;
            _presenter.ReadVzFile(fileName, out fileType, out startAddress, out payload);

            if (fileType != VzConstants.FileTypeBasic)
            {
                MessageBox.Show(this,
                    string.Format("{0} is a machine code file, not a BASIC program.", Path.GetFileName(fileName)),
                    "BASIC Editor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var detokenizer = VzBasicDetokenizer.BuildFromRomImage(_presenter.Roms.BuildImage(true));
            if (detokenizer == null)
                throw new Exception("The ROM's keyword table could not be read.");

            bool lastLineUnterminated;
            var lines = detokenizer.ParseLines(payload, payload.Length, false, out lastLineUnterminated);
            var text = new StringBuilder();
            foreach (var line in lines)
            {
                if (text.Length > 0)
                    text.Append(Environment.NewLine);
                text.Append(line.LineNumber).Append(' ').Append(line.Body);
            }
            SetText(text.ToString());
            lblStatus.Text = string.Format("Opened {0} bytes of BASIC from 0x{1:X4}",
                payload.Length, startAddress);
        }

        private void saveAsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = "txt",
                Filter = FileFilter,
                FileName = _currentFile == null ? "untitled.txt" : Path.GetFileName(_currentFile)
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                if (Path.GetExtension(dlg.FileName).Equals(".vz", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] payload;
                    if (!TryTokenise(out payload))
                        return;
                    if (payload.Length == 0)
                    {
                        lblStatus.Text = "Nothing to save - no usable lines";
                        return;
                    }
                    _presenter.SaveBasicProgramToVz(dlg.FileName, payload, _presenter.BasicProgramStart);
                    lblStatus.Text = "Saved " + payload.Length + " bytes of tokenised BASIC to " +
                        Path.GetFileName(dlg.FileName);
                }
                else
                {
                    File.WriteAllText(dlg.FileName, txtSource.Text);
                    lblStatus.Text = "Saved " + Path.GetFileName(dlg.FileName);
                }
                _currentFile = dlg.FileName;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not save " + dlg.FileName + Environment.NewLine + ex.Message,
                    "BASIC Editor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            UpdateTitle();
        }

        private void UpdateTitle()
        {
            Text = _currentFile == null
                ? "BASIC Editor"
                : "BASIC Editor - " + Path.GetFileName(_currentFile);
        }
    }
}