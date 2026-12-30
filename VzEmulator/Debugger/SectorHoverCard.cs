using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using VzEmulator.Debug;

namespace VzEmulator.Debugger
{
    //A floating card that shows one sector in full: the record framing the medium holds
    //around it - the gaps, the IDAM and its checksum, the data checksum - its 128 data
    //bytes as a hex dump with the chain link bytes marked, and beneath them an
    //interpretation of whatever the sector
    //holds - the directory's records when it is one of the directory's own, the BASIC of a
    //tokenised file read back into words, the Z80 a binary file is made of, the text a data
    //file carries, or the allocation bitmap's whole-disk picture. The same card serves two
    //manners: shown beside the pointer as it rests on a sector, where it is deliberately
    //invisible to the keyboard and never in the way, and pinned by a click, where it takes
    //scrolling, copying and the keyboard's attention until it is dismissed.
    //
    //Everything it shows comes from the scanner, which owns the reading of the medium, and
    //from the ROM-backed detokeniser the watcher hands in - the card holds no disk state of
    //its own beyond a cache of what it last rendered, keyed on the scan's version so a write
    //or a remount refreshes it rather than stranding it on stale bytes.
    public class SectorHoverCard : Form
    {
        //How big the card may grow: wide enough for the hex dump's longest line, tall
        //enough for a healthy listing, and no taller than the watcher itself is useful.
        //Content beyond it is truncated with a marker; the pinned card scrolls what the
        //hover card had to cut.
        private const int WidthCap = 470;
        private const int HeightCap = 560;
        private const int MinWidth = 320;
        private const int TitleStripHeight = 26;
        private const int PaddingSize = 8;
        //How deep the listings go before they say they stopped: a card is a glance, not a
        //listing window, and the pinned card's scroll shows only what was built.
        private const int DisassemblyRowCap = 24;
        private const int BasicLineCap = 18;

        //The chain link bytes' marking: the two bytes that say where the file continues,
        //washed in pale amber so the eye finds them without reading the dump.
        private static readonly Color LinkHighlightColour = Color.FromArgb(255, 255, 235, 150);

        private readonly bool pinned;
        private readonly DiskSectorScanner scanner;
        private readonly VzBasicDetokenizer detokenizer;
        private readonly Func<int, int> sectorOfSlot;
        private readonly Font monoFont;
        //The same face slanted: a RichTextBox has no per-range italic property, so a run set
        //in italics is one with its font swapped, and the run after it is swapped back.
        private readonly Font italicMonoFont;

        private RichTextBox body;
        private Panel titleStrip;
        private Label titleLabel;

        //What was last rendered, and for which sector of which scan: the card rebuilds only
        //when any of the three moves.
        private int cachedTrack = int.MinValue;
        private int cachedSlot;
        private int cachedScanVersion = int.MinValue;
        private List<CardLine> cachedLines;
        private string cachedTitle;

        //One rendered line of the card, with what colour it reads in and, within it, where
        //if anywhere a run of characters is washed in the link highlight or set in italics -
        //the Basic pane sets italics under each line's address of the next line's header.
        private struct CardLine
        {
            public string Text;
            public Color Colour;
            public int HighlightStart;
            public int HighlightLength;
            public int ItalicStart;
            public int ItalicLength;
        }

        public SectorHoverCard(bool pinned, DiskSectorScanner scanner,
            VzBasicDetokenizer detokenizer, Func<int, int> sectorOfSlot)
        {
            this.pinned = pinned;
            this.scanner = scanner;
            this.detokenizer = detokenizer;
            this.sectorOfSlot = sectorOfSlot;
            monoFont = new Font("Consolas", pinned ? 9f : 8.25f);
            italicMonoFont = new Font(monoFont, FontStyle.Italic);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.White;

            body = new RichTextBox
            {
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                Font = monoFont,
                WordWrap = false,
                ScrollBars = pinned ? RichTextBoxScrollBars.Both : RichTextBoxScrollBars.None,
                BackColor = Color.White,
            };
            Controls.Add(body);

            if (pinned)
            {
                //A pinned card has somewhere to put its name and a way out: a title strip
                //carrying what the header line said, and the keyboard's escape - or a click
                //anywhere else - takes it away again.
                titleStrip = new Panel
                {
                    BackColor = Color.FromArgb(214, 214, 220),
                };
                titleLabel = new Label
                {
                    AutoSize = true,
                    BackColor = Color.FromArgb(214, 214, 220),
                    Location = new Point(PaddingSize, 4),
                };
                var closeButton = new Button
                {
                    Text = "Close",
                    Width = 56,
                    Height = 20,
                };
                closeButton.Click += (sender, e) => Close();
                titleStrip.Controls.Add(titleLabel);
                titleStrip.Controls.Add(closeButton);
                Controls.Add(titleStrip);
            }
        }

        //The hover card is a shadow of the pointer: it must never take the focus from the
        //ring view, nor appear in the taskbar, nor sit in the way of the mouse - which is
        //what these two window styles together arrange. A pinned card is an ordinary
        //window: it takes the focus, scrolls and copies, and closes when it loses it.
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                if (!pinned)
                    cp.ExStyle |= 0x08000000 | 0x00000080;   // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return cp;
            }
        }

        //Shown beside the pointer as it rests on a sector: content built if the sector or
        //the scan moved on, sized to it, placed clear of the pointer, and floated up.
        //Shown again on every change of resting place; never steals the activation.
        public void ShowHover(int track, int slot, Point screenLocation)
        {
            if (NeedsRebuild(track, slot))
            {
                Rebuild(track, slot);
                SizeToContent();
                RenderBody();
            }
            Place(screenLocation);
            if (!Visible)
                Show();
        }

        //Pinned by a click: same content, now scrollable and the card's to keep. It takes
        //the activation with it, so the watcher's pointer loses the ring until the card
        //goes away.
        public void Pin(int track, int slot, Point screenLocation)
        {
            if (NeedsRebuild(track, slot))
            {
                Rebuild(track, slot);
                SizeToContent();
                RenderBody();
            }
            Place(screenLocation);
            Show();
            body.Focus();
        }

        //True when what is cached was rendered for another sector, or for this one before
        //the scan last changed under it.
        private bool NeedsRebuild(int track, int slot)
        {
            return track != cachedTrack || slot != cachedSlot || scanner.ScanVersion != cachedScanVersion;
        }

        private void Rebuild(int track, int slot)
        {
            cachedTrack = track;
            cachedSlot = slot;
            cachedScanVersion = scanner.ScanVersion;
            cachedLines = BuildLines(track, slot, out cachedTitle);
            if (pinned && titleLabel != null)
                titleLabel.Text = cachedTitle;
        }

        //The card grown to its content, or cut to the cap with a marker where the cutting
        //began. Width follows the longest line up to the cap; height follows the line count
        //up to the cap, cutting lines - and saying so - when it will not fit.
        private void SizeToContent()
        {
            int lineHeight = monoFont.Height;
            int widest = 0;
            foreach (var line in cachedLines)
                widest = Math.Max(widest, TextRenderer.MeasureText(line.Text, monoFont).Width);
            int width = Math.Min(WidthCap, Math.Max(MinWidth, widest + PaddingSize * 2));

            int titleHeight = pinned ? TitleStripHeight : 0;
            int capacity = Math.Max(1, (HeightCap - titleHeight - PaddingSize * 2) / lineHeight);
            var lines = cachedLines;
            if (lines.Count > capacity)
            {
                lines = lines.GetRange(0, capacity - 1);
                lines.Add(new CardLine { Text = "... (truncated)", Colour = Color.Gray });
                cachedLines = lines;
            }

            ClientSize = new Size(width, lines.Count * lineHeight + titleHeight + PaddingSize * 2);
            ApplySize();
        }

        private void ApplySize()
        {
            body.Bounds = new Rectangle(0, pinned ? TitleStripHeight : 0,
                ClientSize.Width, ClientSize.Height - (pinned ? TitleStripHeight : 0));
            if (titleStrip != null)
            {
                titleStrip.Bounds = new Rectangle(0, 0, ClientSize.Width, TitleStripHeight);
                var closeButton = titleStrip.Controls[1];
                closeButton.Location = new Point(ClientSize.Width - closeButton.Width - 4,
                    (TitleStripHeight - closeButton.Height) / 2);
            }
        }

        //The cached lines into the body, one RichTextBox paragraph each, with each line's
        //own colour laid over its text and the marked runs - the link bytes washed in the
        //highlight, a Basic line's next-line address in italics - set over that. The caret
        //is put back at the end before every append, so a mark's collapsed selection can
        //never strand the next line's insertion point mid-text.
        private void RenderBody()
        {
            body.Clear();
            foreach (var line in cachedLines)
            {
                if (body.TextLength > 0)
                {
                    body.Select(body.TextLength, 0);
                    body.AppendText("\r\n");
                }
                int start = body.TextLength;
                body.Select(body.TextLength, 0);
                body.AppendText(line.Text);
                if (line.Colour != Color.Empty && line.Text.Length > 0)
                {
                    body.Select(start, line.Text.Length);
                    body.SelectionColor = line.Colour;
                }
                if (line.HighlightLength > 0)
                {
                    body.Select(start + line.HighlightStart, line.HighlightLength);
                    body.SelectionColor = LinkHighlightColour;
                }
                if (line.ItalicLength > 0)
                {
                    body.Select(start + line.ItalicStart, line.ItalicLength);
                    body.SelectionFont = italicMonoFont;
                }
                //Plain again for the next line: the caret's formatting carries forward into
                //what is appended after it, so a coloured note or an italic run must not be
                //left standing there to bleed into the lines below.
                body.Select(body.TextLength, 0);
                body.SelectionColor = body.ForeColor;
                body.SelectionFont = monoFont;
            }
            body.Select(0, 0);
        }

        //Beside the pointer and never under it: twenty pixels clear to the lower right,
        //turned to the left when the right-hand edge is in the way, and held inside the
        //screen's working area all the same.
        private void Place(Point screenLocation)
        {
            //Qualified: the project has a VzEmulator.Screen namespace that would otherwise
            //win the name.
            var area = System.Windows.Forms.Screen.FromPoint(screenLocation).WorkingArea;
            int x = screenLocation.X + 20;
            int y = screenLocation.Y + 20;
            if (x + Width > area.Right)
                x = screenLocation.X - Width - 8;
            if (y + Height > area.Bottom)
                y = area.Bottom - Height;
            x = Math.Max(area.Left, Math.Min(x, area.Right - Width));
            y = Math.Max(area.Top, Math.Min(y, area.Bottom - Height));
            Location = new Point(x, y);
        }

        //Escape puts a pinned card away; a click elsewhere does it through OnDeactivate.
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (pinned && e.KeyCode == Keys.Escape)
            {
                Close();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        //Click-away dismisses: whatever takes the activation from a pinned card - the ring
        //view, another window, the taskbar - means the card has done its work.
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (pinned && !IsDisposed && Visible)
                Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                monoFont.Dispose();
                italicMonoFont.Dispose();
            }
            base.Dispose(disposing);
        }

        //The whole card as lines: a header naming what the sector is, the hex dump, and the
        //interpretation of whatever holds it.
        private List<CardLine> BuildLines(int track, int slot, out string title)
        {
            var lines = new List<CardLine>();
            var state = scanner.StateOf(track, slot);
            SectorLinkInfo link;
            bool claimed = scanner.TryGetSectorLink(track, slot, out link);
            var data = scanner.SectorDataOf(track, slot);   //the sector's 128 data bytes

            var sector = sectorOfSlot(slot);
            var header = new StringBuilder("T" + track + " S" + sector);
            if (claimed)
            {
                header.Append(" | ").Append(link.Name)
                    .Append(" (").Append(TypeNameOf(link.FileType)).Append(")")
                    .Append(" | $").Append(link.LoadAddress.ToString("X4"));
                header.Append(link.NextTrack == 0 && link.NextSector == 0
                    ? " | end of file"
                    : " | next T" + link.NextTrack + " S" + link.NextSector);
            }
            else if (track == 0 && state != SectorFillState.Blank && IsDirectorySector(sector))
            {
                header.Append(" | ").Append(DirectoryFileCount(data) > 0 ? "Directory" : "Empty Directory sector");
            }
            else if (track == 0 && state != SectorFillState.Blank && IsAllocationSector(sector))
            {
                header.Append(" | Allocation table");
            }
            else
            {
                header.Append(" | ").Append(DescriptionOf(state));
            }
            if (state == SectorFillState.Damaged)
                header.Append(" | damaged");
            title = header.ToString();
            lines.Add(new CardLine { Text = title });
            lines.Add(new CardLine { Text = "" });

            if (state != SectorFillState.Blank)
            {
                AddSectorRecordPane(lines, track, slot);
                lines.Add(Note("Data:"));
            }

            AddHexDump(lines, data);

            if (state == SectorFillState.Blank)
            {
                lines.Add(Note("(blank - never formatted)"));
                return lines;
            }
            if (state == SectorFillState.Damaged)
            {
                lines.Add(new CardLine { Text = "(the sector does not verify - these bytes cannot be trusted)", Colour = DiskVisuals.DamagedColour });
                //On past the warning: what is there is still worth a look, damaged or not.
            }
            if (state == SectorFillState.Formatted)
            {
                lines.Add(Note("(formatted - all zeroes)"));
                return lines;
            }

            //Track 0's own map, by sector number rather than slot index: under the
            //stock interleave slot 13 holds sector 15, so dispatching on the slot
            //sent the bitmap's card - and the directory's - down the wrong pane.
            if (track == 0 && !claimed)
            {
                if (IsDirectorySector(sector))
                {
                    //An empty directory sector's bytes are already above; the title
                    //says what they are and there is nothing else to add.
                    TryAddDirectoryPane(lines, data);
                    return lines;
                }
                if (IsAllocationSector(sector))
                {
                    AddAllocationPane(lines);
                    return lines;
                }
            }

            if (claimed)
                AddFilePane(lines, track, slot, link, data);
            else
                AddDisassemblyPane(lines, track, slot, null, data, "no file claims this data - sector-local, base $0000");
            return lines;
        }

        //The slot's physical record framing as the medium holds it: the gaps and header
        //bytes around the data, and whether either checksum - the IDAM's or the data's -
        //still adds up. A line is red when the thing it names does not verify, so a damaged
        //record says which part of it failed rather than only that the sector is.
        private void AddSectorRecordPane(List<CardLine> lines, int track, int slot)
        {
            SectorRecordInfo record;
            if (!scanner.TryGetSectorRecord(track, slot, out record))
            {
                //Header bytes that were never there: the track this slot sits on was not
                //formatted, whatever else the medium holds.
                lines.Add(Note("(no sector header on this track)"));
                return;
            }
            lines.Add(Note("Sector Record:"));
            lines.Add(new CardLine { Text = "  gap1     " + HexOf(record.Gap1) });
            lines.Add(RecordVerdictLine(record, track));
            lines.Add(new CardLine { Text = "  gap2     " + HexOf(record.Gap2) });

            var checksum = new StringBuilder("  checksum " + record.StoredDataChecksum.ToString("X4"));
            bool checksumOk = record.DataChecksumValid;
            if (!checksumOk)
                checksum.Append(" BAD - sum of data is " + record.ComputedDataChecksum.ToString("X4"));
            else
                checksum.Append(" ok");
            lines.Add(new CardLine
            {
                Text = checksum.ToString(),
                Colour = checksumOk ? Color.Empty : DiskVisuals.DamagedColour,
            });
        }

        //The IDAM's own line: its bytes, then whether the header it declares is this
        //slot's and whether its checksum byte still says (track + sector) & 0xFF.
        private static CardLine RecordVerdictLine(SectorRecordInfo record, int track)
        {
            var text = new StringBuilder("  idam     " + HexOf(record.Idam) + "   ");
            if (!record.IdamTrackValid)
                text.Append("track BAD - the slot sits on T" + track);
            else if (!record.IdamChecksumValid)
                text.Append("checksum BAD - want " + ((record.IdamTrack + record.IdamSector) & 0xFF).ToString("X2"));
            else
                text.Append("header ok");   //the IDAM's own verdict; "checksum ok" belongs to the data's line below
            bool ok = record.IdamTrackValid && record.IdamChecksumValid;
            return new CardLine { Text = text.ToString(), Colour = ok ? Color.Empty : DiskVisuals.DamagedColour };
        }

        private static string HexOf(byte[] bytes)
        {
            var hex = new StringBuilder();
            foreach (var b in bytes)
            {
                if (hex.Length > 0)
                    hex.Append(' ');
                hex.Append(b.ToString("X2"));
            }
            return hex.ToString();
        }

        //The sector's bytes as eight rows of sixteen: an offset, the hex, and the bytes as
        //text where they are text at all. The two link bytes - the track and sector the
        //file continues at - are washed in the highlight wherever that row holds them.
        private void AddHexDump(List<CardLine> lines, byte[] data)
        {
            for (int row = 0; row * 16 < data.Length; row++)
            {
                int at = row * 16;
                int count = Math.Min(16, data.Length - at);
                var hex = new StringBuilder();
                var ascii = new StringBuilder();
                for (int i = 0; i < count; i++)
                {
                    hex.Append(data[at + i].ToString("X2"));
                    if (i < count - 1)
                        hex.Append(" ");
                    byte b = data[at + i];
                    ascii.Append(b >= 0x20 && b <= 0x7E ? (char)b : '.');
                }
                var label = at.ToString("X2") + ": ";
                var line = new CardLine
                {
                    Text = label + hex + "  |" + ascii + "|",
                    HighlightStart = -1,
                    HighlightLength = 0,
                };
                if (at <= 126 && at + count > 126)
                {
                    int linkBytes = Math.Min(2, at + count - 126);
                    line.HighlightStart = label.Length + (126 - at) * 3;
                    line.HighlightLength = linkBytes * 3;
                }
                lines.Add(line);
            }
        }

        //'T', 'B', 'D' and 'S' by their record's first byte; anything else reads as an
        //unknown file type rather than a crash.
        private static string TypeNameOf(char fileType)
        {
            switch (fileType)
            {
                case 'T': return "Basic";
                case 'B': return "Binary";
                case 'D': return "Data";
                case 'S': return "Subdirectory";
                default: return "file";
            }
        }

        //Track 0's own map in the format's terms: the fifteen directory sectors and
        //sector 15 the allocation bitmap. These speak sector numbers - the card's
        //dispatch must not read a slot index as a sector, or under an interleaved
        //medium the bitmap and the directory get the wrong reading.
        private const int BitmapSector = 15;

        internal static bool IsDirectorySector(int sector)
        {
            return sector >= 0 && sector < BitmapSector;
        }

        internal static bool IsAllocationSector(int sector)
        {
            return sector == BitmapSector;
        }

        //How many of a directory sector's eight 16-byte records name a file: the
        //letters the directory holds (Text, Binary, Data, Subdirectory), read to the
        //first record that is not one, the same stop AddDirectoryRows honours.
        internal static int DirectoryFileCount(byte[] data)
        {
            int found = 0;
            for (int at = 0; at + 16 <= data.Length; at += 16)
            {
                if (!IsFileRecordType(data[at]))
                    break;
                found++;
            }
            return found;
        }

        //Whether a record's type byte names a file at all: a letter, and not one of
        //the codes at or above 0x80 that say the sector is not the directory's.
        private static bool IsFileRecordType(byte type)
        {
            return type < 0x80 && type >= 'A' && type <= 'Z';
        }

        //What a sector holds when no file claims it, in the header's own words.
        private static string DescriptionOf(SectorFillState state)
        {
            switch (state)
            {
                case SectorFillState.Blank: return "blank";
                case SectorFillState.Formatted: return "formatted, all zeroes";
                case SectorFillState.Damaged: return "does not verify";
                default: return "no file claims this data";
            }
        }

        private static CardLine Note(string text)
        {
            return new CardLine { Text = text, Colour = Color.DimGray, HighlightStart = -1, HighlightLength = 0 };
        }

        //The interpretation of a sector a file claims: the file's kind picks the reading -
        //BASIC in words, binary as Z80, data as text, a subdirectory as the directory
        //listing it is - and the chain's own state says how much of it can be trusted.
        private void AddFilePane(List<CardLine> lines, int track, int slot, SectorLinkInfo link, byte[] data)
        {
            switch (link.FileType)
            {
                case 'T':
                    AddBasicPane(lines, link, data);
                    break;
                case 'D':
                    AddTextPane(lines, data);
                    break;
                case 'S':
                    AddSubdirectoryPane(lines, data);
                    break;
                default:
                    //Binary, and anything whose type byte is neither of the two: a
                    //disassembly is the honest reading of bytes that are not text.
                    AddDisassemblyPane(lines, track, slot, link, data, null);
                    break;
            }
        }

        //A BASIC sector in the words the machine would have made of it, one line of the
        //card per line of the file, laid out as the file lays its lines out in memory: the
        //address of the next line's header in italics as hex (the machine never shows it,
        //but seeing it says how the lines link), then the line's number in decimal, then
        //its body in words. The listing runs only as far as the file's bytes in this sector
        //go - the unused space after the last line is not a line - and says so when the
        //last line carries on into the next sector. From the middle of a chain the fragment
        //before the first whole line is not a line at all, so the detokeniser skips to the
        //first break and the card says so.
        private void AddBasicPane(List<CardLine> lines, SectorLinkInfo link, byte[] data)
        {
            if (detokenizer == null)
            {
                lines.Add(Note("(no keyword table - raw bytes above)"));
                return;
            }
            if (link.ChainIndex > 0)
                lines.Add(Note("... (middle of chain, resynced at the first line break)"));
            bool lastLineUnterminated;
            var parsed = detokenizer.ParseLines(data, 126, link.ChainIndex > 0, out lastLineUnterminated);
            if (parsed.Count == 0)
            {
                lines.Add(Note("(no whole BASIC line in this sector)"));
                return;
            }
            int shown = 0;
            for (; shown < parsed.Count && shown < BasicLineCap; shown++)
            {
                var address = "$" + parsed[shown].NextAddress.ToString("X4");
                var text = new StringBuilder(address);
                text.Append(" ").Append(parsed[shown].LineNumber)
                    .Append(" ").Append(parsed[shown].Body);
                lines.Add(new CardLine
                {
                    Text = text.ToString(),
                    ItalicStart = 0,
                    ItalicLength = address.Length,
                    HighlightStart = -1,
                    HighlightLength = 0,
                });
            }
            if (shown < parsed.Count)
                lines.Add(Note("... (listing truncated - pin the card to scroll)"));
            else if (lastLineUnterminated)
                lines.Add(link.NextTrack == 0 && link.NextSector == 0
                    ? Note("... (the last line has no closing zero - the file is truncated)")
                    : Note("... (the last line continues in the next sector)"));
        }

        //A data file as the text it carries: printable bytes verbatim, everything else -
        //controls and the graphics range alike - as a dot.
        private void AddTextPane(List<CardLine> lines, byte[] data)
        {
            const int wrap = 62;
            var text = new StringBuilder();
            for (int i = 0; i < 126; i++)
            {
                byte b = data[i];
                text.Append(b >= 0x20 && b <= 0x7E ? (char)b : '.');
            }
            for (int at = 0; at < text.Length; at += wrap)
            {
                int len = Math.Min(wrap, text.Length - at);
                lines.Add(new CardLine { Text = text.ToString(at, len), HighlightStart = -1, HighlightLength = 0 });
            }
        }

        //The sector read as Z80. A claimed sector is read at the address its file loads
        //at, through the file's whole chain image so a listing that runs past this sector's
        //bytes still finds the ones after it; a sector no file claims has no address of
        //its own and reads from zero, saying so.
        private void AddDisassemblyPane(List<CardLine> lines, int track, int slot,
            SectorLinkInfo link, byte[] data, string note)
        {
            byte[] image;
            int baseAddress;
            int from = 0;
            int length = 126;
            var accessor = new ChainImageAccessor(data, 0);
            if (link != null)
            {
                if (scanner.TryBuildChainImage(track, slot, out image, out baseAddress))
                {
                    int offset = link.ChainIndex * 126;
                    if (offset < image.Length)
                    {
                        accessor = new ChainImageAccessor(image, baseAddress);
                        from = link.LoadAddress;
                        length = Math.Min(length, image.Length - offset);
                        lines.Add(Note("(from " + link.Name + "'s load address)"));
                    }
                    else
                    {
                        lines.Add(Note("(chain rebuilt, but not to this sector)"));
                        from = link.LoadAddress;
                    }
                }
                else
                {
                    lines.Add(Note("(chain broken - this sector only, at $)" + link.LoadAddress.ToString("X4")));
                    from = link.LoadAddress;
                }
            }
            else if (note != null)
            {
                lines.Add(Note("(" + note + ")"));
            }
            var disassembler = new Z80Disassembler(accessor);
            int end = Math.Min(0xFFFF, from + length - 1);
            var rows = disassembler.Disassemble((ushort)from, (ushort)end, DisassemblyRowCap);
            foreach (var row in rows)
                lines.Add(new CardLine { Text = disassembler.Text(row), HighlightStart = -1, HighlightLength = 0 });
            if (disassembler.StoppedEarly)
                lines.Add(Note("... (listing truncated)"));
        }

        //Track 0 sector 14's neighbour: the allocation bitmap as the whole disk at a
        //glance - how much of it is handed out, and where, one row per track in two
        //columns.
        private void AddAllocationPane(List<CardLine> lines)
        {
            int allocated = 0;
            int total = 0;
            for (int track = 0; track < scanner.TrackCount; track++)
            {
                for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
                {
                    total++;
                    if (scanner.IsAllocated(track, slot))
                        allocated++;
                }
            }
            lines.Add(new CardLine
            {
                Text = string.Format("{0} tracks: {1} allocated / {2} free", scanner.TrackCount, allocated, total - allocated),
                HighlightStart = -1, HighlightLength = 0,
            });
            lines.Add(new CardLine { Text = "", HighlightStart = -1, HighlightLength = 0 });
            int half = (scanner.TrackCount + 1) / 2;
            for (int row = 0; row < half; row++)
            {
                var text = new StringBuilder(GridRowOf(row));
                if (row + half < scanner.TrackCount)
                    text.Append("  ").Append(GridRowOf(row + half));
                lines.Add(new CardLine { Text = text.ToString(), HighlightStart = -1, HighlightLength = 0 });
            }
        }

        //One track's row of the bitmap: its number, then a mark per slot - '#' handed out,
        //'.' free.
        private string GridRowOf(int track)
        {
            var row = new StringBuilder("T" + track.ToString("00") + " ");
            for (int slot = 0; slot < scanner.SectorsPerTrack; slot++)
                row.Append(scanner.IsAllocated(track, slot) ? '#' : '.');
            return row.ToString();
        }

        //A sector of the directory: its eight 16-byte records as a table - type, name,
        //where the file starts and ends in memory and on the disk, and its size. False when
        //the sector holds no file records at all, which says it is not the directory and
        //the caller should read it as any other sector.
        private bool TryAddDirectoryPane(List<CardLine> lines, byte[] data)
        {
            var rows = new List<CardLine>();
            int found = AddDirectoryRows(rows, data);
            if (found == 0)
                return false;
            lines.Add(Note("Directory Records:"));
            lines.AddRange(rows);
            AddLoopAlerts(lines);
            return true;
        }

        //A subdirectory's sector as the directory listing it is: the same table the root
        //directory's sectors draw, read from this sector's own records. A subdirectory's
        //sectors are all directory sectors - the chain simply carries on into the next one -
        //so there is no wrong turn to warn of and no resync to speak of: the records are
        //fixed-size and each sector's stand on their own.
        private void AddSubdirectoryPane(List<CardLine> lines, byte[] data)
        {
            var rows = new List<CardLine>();
            int found = AddDirectoryRows(rows, data);
            if (found == 0)
            {
                lines.Add(Note("(no directory records in this sector)"));
                return;
            }
            lines.Add(Note("directory records:"));
            lines.AddRange(rows);
            AddLoopAlerts(lines);
        }

        //A directory sector's eight 16-byte records as table rows: the file type, its name,
        //where it starts and ends in memory and on the disk, and its size. How many rows
        //hold a file - zero says the sector holds no directory records at all. The type
        //reads as the letter the record's own byte holds when that byte is a letter, with
        //the colon the record keeps after it; a code that is neither a letter, the skip,
        //nor the end reads as the number it is.
        private int AddDirectoryRows(List<CardLine> rows, byte[] data)
        {
            const int recordLength = 16;
            int found = 0;
            for (int record = 0; record < 8; record++)
            {
                int at = record * recordLength;
                byte type = data[at];
                if (type >= 0x80)
                    break;    // not a directory record: the sector is not the directory's
                string name = DiskSectorScanner.ReadDosName(data, at + 2);
                if (IsFileRecordType(type))
                {
                    found++;
                    int startTrack = data[at + 10];
                    int startSector = data[at + 11];
                    int startAddress = data[at + 12] | (data[at + 13] << 8);
                    int endAddress = data[at + 14] | (data[at + 15] << 8);
                    rows.Add(new CardLine
                    {
                        Text = string.Format("{0}:    {1,-10} T{2,2} S{3,2}  ${4:X4}-${5:X4}  ({6} bytes)",
                            (char)type, name, startTrack, startSector, startAddress, endAddress,
                            endAddress - startAddress + 1),
                        HighlightStart = -1, HighlightLength = 0,
                    });
                }
                else if (type == 0x01)
                {
                    rows.Add(Note("(skip record)"));
                }
                else if (type == 0x00)
                {
                    //Zero is the directory's end and everything after it, unused: the
                    //first of them ends the table, the rest are slack.
                    rows.Add(found > 0 ? Note("(unused)") : Note("(end of directory)"));
                    if (found == 0)
                        break;
                }
                else
                {
                    //A code that is none of the three: shown for what it is rather than
                    //folded into the slack.
                    rows.Add(new CardLine { Text = "[" + type + "]", HighlightStart = -1, HighlightLength = 0 });
                }
            }
            return found;
        }

        //The scan's circular-reference warnings: a subdirectory whose records point back
        //into a directory it is itself inside. They are the scanner's finding about the
        //whole file system rather than about this sector, so they ride along on every
        //directory pane as a red line each.
        private void AddLoopAlerts(List<CardLine> lines)
        {
            foreach (var loop in scanner.DirectoryLoops)
            {
                lines.Add(new CardLine
                {
                    Text = "(directory loop: " + loop + ")",
                    Colour = DiskVisuals.DamagedColour,
                    HighlightStart = -1, HighlightLength = 0,
                });
            }
        }

        //A window onto a file's concatenated chain image, so the disassembler sees the
        //file as the memory it loads into rather than as sectors strung end to end. Reads
        //only: a card interprets, it never writes.
        internal class ChainImageAccessor : IMemoryAccessor
        {
            private readonly byte[] image;
            private readonly int baseAddress;

            public ChainImageAccessor(byte[] image, int baseAddress)
            {
                this.image = image;
                this.baseAddress = baseAddress;
            }

            //Size is the top of the mapped address space, not the image's length: the
            //image sits at baseAddress, so the space runs from baseAddress to
            //baseAddress + image.Length. Callers that stop where Size says the
            //address space ends (the disassembler, for one) must not stop before
            //the image has begun.
            public int Size { get { return baseAddress + image.Length; } }

            public byte this[int address]
            {
                get { return image[address - baseAddress]; }
                set { }
            }

            public byte[] GetContents(int startAddress, int length)
            {
                var slice = new byte[length];
                Array.Copy(image, startAddress - baseAddress, slice, 0, length);
                return slice;
            }

            public void SetContents(int startAddress, byte[] contents, int startIndex = 0, int? length = null)
            {
                //A viewer card never writes.
            }
        }
    }
}