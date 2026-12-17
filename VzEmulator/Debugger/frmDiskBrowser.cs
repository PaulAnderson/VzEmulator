using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Xml.Linq;
using VzEmulator.Peripherals;

namespace VzEmulator.Debugger
{
    //The disk browser: a host-side window that lists the VZ DOS directory tree of a
    //disk image (file or drive-mounted), previews files (de-tokenised BASIC for T, text
    //for D, hex for B), extracts them to host files, and lets the user add and remove
    //programs at will.
    //
    //The left pane is a tree: root → subdirectories → files. The right pane shows details
    //of the selected folder (name, type, start/end addresses, sector count) and a preview
    //of the selected file's contents. Buttons along the bottom drive the actions:
    //Extract, Add File, New Subdirectory, Remove, and Save As.
    //
    //Two modes:
    //1. Drive mode edits the medium a drive has mounted (changes commit immediately, the Save button runs the presenter's save path).
    //2. File mode edits a stand-alone image (the SaveAs button writes it back out),
    public class frmDiskBrowser : Form
    {
        private readonly DiskDirectoryEditor editor;
        private readonly MachinePresenter presenter;
        private readonly VzBasicDetokenizer detokenizer;

        private TreeView directoryTree;
        private ListView detailsList;
        private TextBox previewPane;
        private Button extractButton;
        private Button addFileButton;
        private Button newSubdirButton;
        private Button removeButton;
        private Button saveButton;
        private StatusStrip statusBar;
        private ToolStripStatusLabel statusLabel;

        private DiskFile selectedFile;
        private DiskFile selectedDirectory;

        public frmDiskBrowser(DiskDirectoryEditor editor, MachinePresenter presenter)
        {
            if (editor == null) throw new ArgumentNullException(nameof(editor));
            this.editor = editor;
            this.presenter = presenter;

            //Build the de-tokeniser from the ROM image, once. Null if the ROM is unusable -
            //the preview pane then falls back to raw bytes.
            detokenizer = VzBasicDetokenizer.BuildFromRomImage(presenter?.Roms?.BuildImage(true));

            Text = "Disk Browser";
            Width = 1000;
            Height = 700;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;

            BuildUi();
            RefreshTree();

            if (editor.IsDriveMode)
                Text += " - Drive Mode";
            if (!string.IsNullOrEmpty(editor.ImageName))
                Text += " [" + Path.GetFileName(editor.ImageName) + "]";
        }

        private void BuildUi()
        {
            var splitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterDistance = 300
            };
            Controls.Add(splitContainer);

            //Left: the directory tree
            directoryTree = new TreeView
            {
                Dock = DockStyle.Fill,
                ShowLines = true,
                ShowPlusMinus = true,
                ShowRootLines = true
            };
            directoryTree.AfterSelect += DirectoryTree_AfterSelect;
            directoryTree.DoubleClick += DirectoryTree_DoubleClick;
            splitContainer.Panel1.Controls.Add(directoryTree);

            //Right: details + preview
            var rightPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = SystemColors.Control
            };
            rightPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            rightPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 200));
            rightPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            rightPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            splitContainer.Panel2.Controls.Add(rightPanel);

            //Details list
            detailsList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                MultiSelect = false
            };
            detailsList.Columns.Add("Name", 100);
            detailsList.Columns.Add("Type", 50);
            detailsList.Columns.Add("Start", 50);
            detailsList.Columns.Add("Sector", 50);
            detailsList.Columns.Add("Addr", 80);
            detailsList.Columns.Add("Sectors", 60);
            detailsList.SelectedIndexChanged += DetailsList_SelectedIndexChanged;
            rightPanel.Controls.Add(detailsList, 0, 0);

            //Preview pane
            previewPane = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                Font = new Font("Courier New", 9)
            };
            rightPanel.Controls.Add(previewPane, 0, 1);

            //Buttons
            var buttonPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(5)
            };
            rightPanel.Controls.Add(buttonPanel, 0, 2);

            extractButton = new Button { Text = "Extract...", Width = 80 };
            extractButton.Click += ExtractButton_Click;
            buttonPanel.Controls.Add(extractButton);

            addFileButton = new Button { Text = "Add File...", Width = 80 };
            addFileButton.Click += AddFileButton_Click;
            buttonPanel.Controls.Add(addFileButton);

            newSubdirButton = new Button { Text = "New Subdir...", Width = 90 };
            newSubdirButton.Click += NewSubdirButton_Click;
            buttonPanel.Controls.Add(newSubdirButton);

            removeButton = new Button { Text = "Remove", Width = 70 };
            removeButton.Click += RemoveButton_Click;
            removeButton.Enabled = false;
            buttonPanel.Controls.Add(removeButton);

            saveButton = new Button { Text = "Save As...", Width = 70 };
            saveButton.Click += SaveButton_Click;
            buttonPanel.Controls.Add(saveButton);

            //Status bar
            statusBar = new StatusStrip();
            statusLabel = new ToolStripStatusLabel("Ready");
            statusBar.Items.Add(statusLabel);
            Controls.Add(statusBar);
        }

        private void RefreshTree()
        {
            directoryTree.BeginUpdate();
            directoryTree.Nodes.Clear();

            //Build the tree
            var rootNode = directoryTree.Nodes.Add("[Root]");
            rootNode.Tag = null; // null = root directory

            //Add files to root
            foreach (var file in editor.Files)
            {
                if (!string.IsNullOrEmpty(file.ParentDirectory) || file.FileType == 'S') continue; //subdirectories handled below
                var node = rootNode.Nodes.Add($"{file.Name} [{file.FileType}]");
                node.Tag = file;
                node.ForeColor = FileTypeColor(file.FileType);
            }

            //Add subdirectories recursively
            AddSubdirNodes(rootNode, "");

            rootNode.Expand();
            directoryTree.EndUpdate();
        }

        //The full path of a directory entry, matching the scanner's ParentDirectory
        //convention: a name for a root-level entry, "PARENT\NAME" otherwise.
        private static string DirectoryPath(DiskFile dir)
        {
            return string.IsNullOrEmpty(dir.ParentDirectory) ? dir.Name : dir.ParentDirectory + "\\" + dir.Name;
        }

        //Adds the subdirectories sitting in the directory at dirPath ("" = root), each with
        //the files directly inside it, then recurses. Every comparison uses full paths -
        //an entry's ParentDirectory is the path it sits at, not its own name.
        private void AddSubdirNodes(TreeNode parentNode, string dirPath)
        {
            var subdirsHere = editor.Files
                .Where(f => f.FileType == 'S' && f.ParentDirectory == dirPath)
                .ToList();

            foreach (var subdir in subdirsHere)
            {
                var node = parentNode.Nodes.Add($"{subdir.Name} [S]");
                node.Tag = subdir;
                node.ForeColor = Color.Blue;

                //Add the files that sit directly in this subdirectory
                string subdirPath = DirectoryPath(subdir);
                foreach (var file in editor.Files
                    .Where(f => f.FileType != 'S' && f.ParentDirectory == subdirPath))
                {
                    var fileNode = node.Nodes.Add($"{file.Name} [{file.FileType}]");
                    fileNode.Tag = file;
                    fileNode.ForeColor = FileTypeColor(file.FileType);
                }

                node.Expand();
                AddSubdirNodes(node, subdirPath);
            }
        }

        private Color FileTypeColor(char fileType)
        {
            switch (fileType)
            {
                case 'T': return Color.Green;
                case 'B': return Color.Purple;
                case 'D': return Color.DarkOrange;
                default: return Color.Black;
            }
        }

        private void DirectoryTree_AfterSelect(object sender, TreeViewEventArgs e)
        {
            selectedFile = e.Node?.Tag as DiskFile;
            selectedDirectory = selectedFile?.FileType == 'S' ? selectedFile : null;

            RefreshDetails();
            RefreshPreview();
            UpdateButtons();
        }

        private void DirectoryTree_DoubleClick(object sender, EventArgs e)
        {
            if (selectedFile != null && selectedFile.FileType != 'S')
                ExtractFile();
        }

        private void DetailsList_SelectedIndexChanged(object sender, EventArgs e)
        {
            //Details list mirrors the tree selection, no separate action needed
        }

        private void RefreshDetails()
        {
            detailsList.Items.Clear();

            if (selectedFile == null)
            {
                //Show root directory summary
                var rootItem = new ListViewItem(new string[] {
                    "[Root]",
                    "",
                    "0",
                    "0",
                    "0x0000",
                    editor.Files.Count(f => string.IsNullOrEmpty(f.ParentDirectory)).ToString()
                });
                detailsList.Items.Add(rootItem);
            }
            else
            {
                var item = new ListViewItem(new string[] {
                    selectedFile.Name,
                    selectedFile.FileType.ToString(),
                    selectedFile.StartTrack.ToString(),
                    selectedFile.StartSector.ToString(),
                    $"0x{selectedFile.StartAddress:X4}",
                    selectedFile.SectorCount.ToString()
                });
                detailsList.Items.Add(item);
            }
        }

        private void RefreshPreview()
        {
            previewPane.Clear();

            if (selectedFile == null || selectedFile.FileType == 'S')
                return;

            try
            {
                byte[] data = editor.ReadFileData(selectedFile);

                switch (selectedFile.FileType)
                {
                    case 'T':
                        //BASIC: de-tokenise if we have the ROM, otherwise show raw
                        if (detokenizer != null)
                        {
                            var lines = detokenizer.ParseLines(data, data.Length, false, out bool unterminated);
                            if (lines.Count > 0)
                            {
                                var sb = new StringBuilder();
                                foreach (var line in lines)
                                    sb.AppendLine($"{line.LineNumber,5} {line.Body}");
                                if (unterminated)
                                    sb.AppendLine("\n[Note: last line continues into next sector]");
                                previewPane.Text = sb.ToString();
                            }
                            else
                            {
                                //De-tokeniser returned nothing - show raw bytes as fallback
                                var diagnostic = new StringBuilder();
                                diagnostic.AppendLine($"[De-tokeniser found no BASIC lines]");
                                diagnostic.AppendLine($"[File: {selectedFile.Name}, type: {selectedFile.FileType}]");
                                diagnostic.AppendLine($"[Start addr: 0x{selectedFile.StartAddress:X4}, End addr: 0x{(selectedFile.EndAddress & 0xFFFF):X4}]");
                                diagnostic.AppendLine($"[Data length: {data.Length} bytes]");
                                if (data.Length > 0)
                                {
                                    diagnostic.AppendLine($"[First 32 bytes: {BitConverter.ToString(data.Take(Math.Min(32, data.Length)).ToArray())}]");

                                    // Try to show what's in the first few bytes
                                    if (data.Length >= 4)
                                    {
                                        int nextAddr = (data[0] | (data[1] << 8));
                                        int lineNum = (data[2] | (data[3] << 8));
                                        diagnostic.AppendLine($"[Parsed as line: nextAddr=0x{nextAddr:X4}, lineNum={lineNum}]");
                                        if (lineNum > 63999)
                                        {
                                            diagnostic.AppendLine($"[Line number {lineNum} out of range (1-63999) - this is likely why parsing failed]");
                                        }
                                    }
                                }
                                diagnostic.AppendLine();
                                diagnostic.Append(BytesToText(data));
                                previewPane.Text = diagnostic.ToString();
                            }
                        }
                        else
                        {
                            previewPane.Text = "[No de-tokeniser available - showing raw bytes]\n\n" + BytesToText(data);
                        }
                        break;

                    case 'D':
                        //Data file: show as text
                        previewPane.Text = BytesToText(data);
                        break;

                    case 'B':
                        //Binary: show as hex dump
                        previewPane.Text = HexDump(data);
                        break;
                }
            }
            catch (Exception ex)
            {
                previewPane.Text = $"Error reading file: {ex.Message}";
            }
        }

        private string BytesToText(byte[] data)
        {
            var sb = new StringBuilder();
            foreach (byte b in data)
            {
                if (b >= 32 && b < 127)
                    sb.Append((char)b);
                else if (b == '\n' || b == '\r')
                    sb.Append(b);
                else
                    sb.Append('.');
            }
            return sb.ToString();
        }

        private string HexDump(byte[] data)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < data.Length; i += 16)
            {
                sb.Append($"{i:X4}: ");
                for (int j = 0; j < 16 && i + j < data.Length; j++)
                {
                    sb.Append($"{data[i + j]:X2} ");
                }
                sb.Append(' ');
                for (int j = 0; j < 16 && i + j < data.Length; j++)
                {
                    byte b = data[i + j];
                    sb.Append(b >= 32 && b < 127 ? (char)b : '.');
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        private void UpdateButtons()
        {
            removeButton.Enabled = selectedFile != null && selectedFile.FileType != 'S';
            //Add File and New Subdir are always available when a directory is selected
            addFileButton.Enabled = true;
            newSubdirButton.Enabled = true;
        }

        private void ExtractButton_Click(object sender, EventArgs e)
        {
            if (selectedFile == null || selectedFile.FileType == 'S')
            {
                MessageBox.Show("Select a file to extract.", "Extract", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            ExtractFile();
        }

        private void ExtractFile()
        {
            var dialog = new FolderBrowserDialog
            {
                Description = "Select a folder to extract to",
                ShowNewFolderButton = true
            };

            if (dialog.ShowDialog() != DialogResult.OK)
                return;

            try
            {
                byte[] data = editor.ReadFileData(selectedFile);
                string extension = selectedFile.FileType == 'D' ? ".txt" : ".vz";
                string fileName = Path.Combine(dialog.SelectedPath, selectedFile.Name + extension);

                if (selectedFile.FileType == 'D')
                {
                    File.WriteAllBytes(fileName, data);
                }
                else
                {
                    //Build a .vz file: header + data
                    var vzData = VzExtractor.BuildVzFile(selectedFile.Name,
                        selectedFile.FileType == 'T' ? (byte)0xF0 : (byte)0xF1,
                        selectedFile.StartAddress, data);
                    File.WriteAllBytes(fileName, vzData);
                }

                statusLabel.Text = $"Extracted {selectedFile.Name} to {fileName}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to extract file:\n{ex.Message}", "Extract Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void AddFileButton_Click(object sender, EventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "VZ files (*.vz)|*.vz|Text files (*.txt)|*.txt|All files (*.*)|*.*",
                Title = "Select a file to add"
            };

            if (dialog.ShowDialog() != DialogResult.OK)
                return;

            try
            {
                var added = editor.AddFile(dialog.FileName, selectedDirectory);
                RefreshTree();
                statusLabel.Text = $"Added {added.Name} to disk";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to add file:\n{ex.Message}", "Add Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void NewSubdirButton_Click(object sender, EventArgs e)
        {
            var inputDialog = new InputDialog("New Subdirectory", "Enter the subdirectory name (up to 8 characters):");
            if (inputDialog.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(inputDialog.InputValue))
                return;

            try
            {
                var subdir = editor.CreateSubdirectory(inputDialog.InputValue.Trim(), selectedDirectory);
                RefreshTree();
                statusLabel.Text = $"Created subdirectory {subdir.Name}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to create subdirectory:\n{ex.Message}", "Create Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RemoveButton_Click(object sender, EventArgs e)
        {
            if (selectedFile == null || selectedFile.FileType == 'S')
            {
                MessageBox.Show("Select a file to remove.", "Remove", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var result = MessageBox.Show($"Remove '{selectedFile.Name}' from the disk?",
                "Confirm Removal", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
                return;

            try
            {
                editor.RemoveFile(selectedFile);
                RefreshTree();
                selectedFile = null;
                RefreshDetails();
                RefreshPreview();
                UpdateButtons();
                statusLabel.Text = "File removed";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to remove file:\n{ex.Message}", "Remove Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SaveButton_Click(object sender, EventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Filter = "Disk images (*.dsk)|*.dsk|All files (*.*)|*.*",
                Title = editor.IsDriveMode ? "Save disk image copy" : "Save disk image",
                FileName = editor.ImageName ?? "disk.dsk"
            };

            if (dialog.ShowDialog() != DialogResult.OK)
                return;

            try
            {
                editor.SaveAs(dialog.FileName);
                statusLabel.Text = $"Saved to {dialog.FileName}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to save:\n{ex.Message}", "Save Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    //Simple input dialog for text entry
    internal class InputDialog : Form
    {
        private TextBox inputTextBox;

        public string InputValue => inputTextBox.Text;

        public InputDialog(string title, string prompt)
        {
            Text = title;
            Width = 400;
            Height = 150;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;

            var label = new Label { Text = prompt, Location = new Point(10, 10), AutoSize = true };
            inputTextBox = new TextBox { Location = new Point(10, 35), Width = 370 };
            var okButton = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(220, 70), Width = 75 };
            var cancelButton = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(305, 70), Width = 75 };

            Controls.Add(label);
            Controls.Add(inputTextBox);
            Controls.Add(okButton);
            Controls.Add(cancelButton);

            AcceptButton = okButton;
            CancelButton = cancelButton;
        }
    }
}