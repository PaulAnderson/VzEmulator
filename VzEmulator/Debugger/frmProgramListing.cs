using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VzEmulator.Debugger
{
    //The whole-program Basic listing: the file the drive watcher's file legend names,
    //followed from its directory record along its chain links into one image of the
    //file's bytes, and detokenised whole - not the sector at a time the sector card
    //does. Both views read through the same BasicListing.Render, so a line reads the
    //same in either, and the same CardTextView renders it.
    //
    //The window belongs to the watcher, which creates it once and hands it files as
    //they are double-clicked; it rebuilds when it is activated again onto a scan the
    //medium has moved on from, so a write while it was away comes back as fresh lines.
    public class frmProgramListing : Form
    {
        private readonly DiskSectorScanner scanner;
        private readonly VzBasicDetokenizer detokenizer;

        private CardTextView body;

        //The file last shown and the scan version it was read at: when either moves -
        //another file double-clicked, or the medium written while the window was
        //away - the listing rebuilds on the next activation.
        private DiskFile displayedFile;
        private int displayedScanVersion = int.MinValue;

        public frmProgramListing(DiskSectorScanner scanner, VzBasicDetokenizer detokenizer)
        {
            this.scanner = scanner;
            this.detokenizer = detokenizer;

            Text = "Program Listing";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(660, 540);
            MinimumSize = new Size(420, 260);

            body = new CardTextView(9f)
            {
                Dock = DockStyle.Fill,
                ScrollBars = RichTextBoxScrollBars.Both,
            };
            Controls.Add(body);
        }

        //Show one file's whole listing: the header says which file, what it is, where
        //it loads and how many sectors it holds, a red note under it when any of its
        //sectors do not verify, and beneath those the lines of the program itself.
        public void ShowFile(DiskFile file)
        {
            displayedFile = file;
            displayedScanVersion = scanner.ScanVersion;
            Text = file.Name + " - Program Listing";
            var lines = new List<CardLine>();
            lines.Add(new CardLine
            {
                Text = file.Name + " (" + file.TypeName + ") | $" + file.StartAddress.ToString("X4")
                    + " | " + file.SectorCount + (file.SectorCount == 1 ? " sector" : " sectors"),
            });
            lines.Add(new CardLine { Text = "" });
            int damaged = scanner.DamagedSectorsOf(file.Name);
            if (damaged > 0)
                lines.Add(new CardLine
                {
                    Text = "(" + damaged + (damaged == 1 ? " sector of this file" : " sectors of this file")
                        + " does not verify - these bytes cannot be trusted)",
                    Colour = DiskVisuals.DamagedColour,
                });
            if (file.FileType != 'T')
            {
                lines.Add(CardLine.Note("(" + file.TypeName + " file - no BASIC listing)"));
                body.SetLines(lines);
                return;
            }
            byte[] image;
            int baseAddress;
            if (!scanner.TryBuildFileChainImage(file, out image, out baseAddress))
            {
                lines.Add(CardLine.Note("(the file's chain is broken or loops - no whole-program listing)"));
                body.SetLines(lines);
                return;
            }
            lines.AddRange(BasicListing.Render(detokenizer, image, image.Length, false, false,
                0, "this file", "... (listing truncated)"));
            body.SetLines(lines);
        }

        //Re-read when the window is looked at again onto a scan the medium has moved on
        //from, so a write that landed while it was away is not stranded on stale bytes.
        protected override void OnActivated(System.EventArgs e)
        {
            base.OnActivated(e);
            if (displayedFile != null && scanner.ScanVersion != displayedScanVersion)
                ShowFile(displayedFile);
        }
    }
}