using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;
using VzEmulator.Assembler;

namespace VzEmulator
{
    //Type Z80 source, assemble it, and load it straight into memory to run. The
    //engine is whatever the combo says - sjasmplus when it is around, the built-in
    //assembler otherwise - and the source, origin and engine all survive a restart.
    public partial class frmAssembler : Form
    {
        private const string FileFilter =
            "Z80 source (*.asm;*.z80;*.txt)|*.asm;*.z80;*.txt|All files (*.*)|*.*";

        //The last file opened or saved, for the window title. Null means "never saved".
        private string _currentFile;

        private readonly MachinePresenter _presenter;

        public frmAssembler(MachinePresenter presenter)
        {
            _presenter = presenter;
            InitializeComponent();
        }

        private void frmAssembler_Load(object sender, EventArgs e)
        {
            txtSource.Text = EmulatorSettings.AssemblerSource;
            txtOrigin.Text = EmulatorSettings.AssemblerOrigin;

            cboEngine.Items.AddRange(new object[]
            {
                SjasmplusAssembler.EngineName,
                FallbackAssembler.EngineName
            });
            cboEngine.SelectedItem = EmulatorSettings.AssemblerEngine;
            if (cboEngine.SelectedIndex < 0)
                cboEngine.SelectedIndex = 0;

            UpdateEngineStatus();

            //The output pane starts at about a fifth of the window; the splitter is set
            //here rather than in the designer because the designer does not know the
            //form's final size.
            splitContainer.SplitterDistance = Math.Max(80, splitContainer.Height - 140);
        }

        private void frmAssembler_FormClosing(object sender, FormClosingEventArgs e)
        {
            PersistSettings();
        }

        //Source and origin go back to settings so the next window shows the same work
        //in progress. The engine is saved as it is chosen, not only on close, because
        //that is the moment the choice is made.
        private void PersistSettings()
        {
            try
            {
                EmulatorSettings.AssemblerSource = txtSource.Text;
                EmulatorSettings.AssemblerOrigin = txtOrigin.Text;
            }
            catch
            {
                //Persistence is best-effort; losing it must not keep the form closing.
            }
        }

        private void cboEngine_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (cboEngine.SelectedItem != null)
            {
                EmulatorSettings.AssemblerEngine = cboEngine.SelectedItem as string;
            }
            UpdateEngineStatus();
        }

        //A quiet note under the engine combo when the primary engine cannot run, so
        //the user knows the built-in assembler is the one doing the work before it does.
        private void UpdateEngineStatus()
        {
            if (cboEngine.SelectedItem == null) return;
            if (!string.Equals(cboEngine.SelectedItem as string, SjasmplusAssembler.EngineName,
                StringComparison.OrdinalIgnoreCase)) return;

            lblEngineStatus.Text = new SjasmplusAssembler().IsAvailable
                ? ""
                : "(sjasmplus not found - built-in will be used)";
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Enter))
            {
                Assemble(false);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void btnAssemble_Click(object sender, EventArgs e)
        {
            Assemble(false);
        }

        private void btnRun_Click(object sender, EventArgs e)
        {
            Assemble(true);
        }

        private void Assemble(bool andRun)
        {
            ushort origin;
            if (!TryParseOrigin(out origin))
            {
                AppendOutput("error: Enter an origin address, e.g. 0x8000");
                return;
            }

            var warnings = new List<string>();
            if (origin <= 0x67FF)
            {
                warnings.Add("origin 0x" + origin.ToString("X4") + " is in the ROM region; " +
                    "runtime writes there are blocked unless the ROM region is made writable first (Rom Slots).");
            }

            AssemblerResult result;
            try
            {
                result = _presenter.Assemble(txtSource.Text, origin);
            }
            catch (Exception ex)
            {
                //The engine should not throw - it reports errors in the result - but a
                //malformed expression can escape as an exception and the window must
                //survive it.
                result = new AssemblerResult
                {
                    Success = false,
                    Origin = origin,
                    EngineName = cboEngine.SelectedItem as string
                };
                result.Errors.Add(new AssemblerError(AssemblerError.SeverityKind.Error, 0,
                    "Assemble failed: " + ex.Message));
            }

            PersistSettings();
            ShowResult(result, warnings);

            if (andRun)
            {
                if (result.Success)
                {
                    _presenter.LoadAndRun(result.EntryAddress, result.Code);
                    AppendOutput("Running at 0x" + result.EntryAddress.ToString("X4") +
                        " - the machine is now running your code, not the ROM. Reset to return.");
                }
                else
                {
                    AppendOutput("Nothing loaded - assembly failed.");
                }
            }
        }

        //MemUtils.StringToUShort throws on anything it cannot read, and has no
        //non-throwing sibling, so the try/catch is the validation.
        private bool TryParseOrigin(out ushort origin)
        {
            try
            {
                origin = MemUtils.StringToUShort(txtOrigin.Text);
                return true;
            }
            catch
            {
                origin = 0;
                return false;
            }
        }

        private void ShowResult(AssemblerResult result, List<string> extraWarnings)
        {
            var lines = new List<string>();

            foreach (var warning in extraWarnings)
                lines.Add("warning: " + warning);

            //Diagnostics by line, errors and warnings alike, then the summary last.
            var diagnostics = new List<AssemblerError>();
            diagnostics.AddRange(result.Errors);
            diagnostics.AddRange(result.Warnings);
            diagnostics.Sort((a, b) => a.Line.CompareTo(b.Line));
            foreach (var diagnostic in diagnostics)
                lines.Add(diagnostic.Format());

            lines.Add(result.Summary());

            txtOutput.Text = string.Join(Environment.NewLine, lines);
            lblStatus.Text = result.Success ? result.Summary() : result.Summary();
        }

        private void AppendOutput(string line)
        {
            txtOutput.Text = (txtOutput.Text.Length == 0 ? "" : txtOutput.Text + Environment.NewLine) + line;
        }

        private void newToolStripMenuItem_Click(object sender, EventArgs e)
        {
            txtSource.Clear();
            txtOutput.Clear();
            _currentFile = null;
            lblStatus.Text = "";
            UpdateTitle();
        }

        private void openToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new OpenFileDialog { AddExtension = true, DefaultExt = "asm", Filter = FileFilter };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                txtSource.Text = File.ReadAllText(dlg.FileName);
                _currentFile = dlg.FileName;
                txtOutput.Clear();
                lblStatus.Text = "";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not open " + dlg.FileName + Environment.NewLine + ex.Message,
                    "Assembler", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            UpdateTitle();
        }

        private void saveAsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = "asm",
                Filter = FileFilter,
                FileName = _currentFile == null ? "untitled.asm" : Path.GetFileName(_currentFile)
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                File.WriteAllText(dlg.FileName, txtSource.Text);
                _currentFile = dlg.FileName;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not save " + dlg.FileName + Environment.NewLine + ex.Message,
                    "Assembler", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            UpdateTitle();
        }

        private void UpdateTitle()
        {
            Text = _currentFile == null
                ? "Assembler"
                : "Assembler - " + Path.GetFileName(_currentFile);
        }
    }
}