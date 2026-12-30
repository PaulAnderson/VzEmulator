using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using VzEmulator.Debug;

namespace VzEmulator
{
    //The search results window. A code-built form, not a .Designer.cs one, so the whole
    //implementation can be read in one file. It follows the shape of frmReferences: a non-modal
    //child window that shows a list and jumps the owner's listing when a row is clicked.
    //
    //The list shows an address and a few bytes of context either side of the match. The list is
    //capped at MaxListedHits because a 0x00 search on a fresh boot hits tens of thousands of
    //addresses; building that many context strings would visibly stall the UI. The full hit list
    //is kept for navigation.
    public class frmSearchResults : Form
    {
        const int MaxListedHits = 2000;

        ListView _list;
        Button _btnBack;
        Button _btnClose;

        frmMemoryView _owner;

        //The full list of hits, kept for navigation even when the ListView only shows a subset.
        List<int> _allAddresses;
        byte[] _activePattern;

        public frmSearchResults(frmMemoryView owner)
        {
            _owner = owner;

            Text = "Search results";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            Size = new Size(600, 400);
            StartPosition = FormStartPosition.CenterParent;

            _list = new ListView
            {
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = false,
                Font = new Font("Consolas", 9F),
                Dock = DockStyle.Fill
            };

            _list.Columns.Add("Address", 60);
            _list.Columns.Add("Bytes around the match", 400);

            _list.ItemSelectionChanged += List_ItemSelectionChanged;
            _list.DoubleClick += List_DoubleClick;
            _list.KeyDown += List_KeyDown;

            var panelBottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 40
            };

            _btnBack = new Button
            {
                Text = "Back",
                Location = new Point(10, 10),
                Size = new Size(75, 30)
            };
            _btnBack.Click += BtnBack_Click;

            _btnClose = new Button
            {
                Text = "Close",
                Location = new Point(90, 10),
                Size = new Size(75, 30)
            };
            _btnClose.Click += BtnClose_Click;

            panelBottom.Controls.Add(_btnBack);
            panelBottom.Controls.Add(_btnClose);

            Controls.Add(_list);
            Controls.Add(panelBottom);

            _btnBack.Enabled = _owner.CanGoBack;
        }

        public void ShowHits(IList<int> matches, byte[] pattern)
        {
            _allAddresses = new List<int>(matches);
            _activePattern = pattern;

            _list.Items.Clear();

            int count = Math.Min(matches.Count, MaxListedHits);

            //Build the rows for the context. This is the expensive part for huge hit lists, so it
            //is capped.
            for (var i = 0; i < count; i++)
            {
                var address = matches[i];
                var context = MemorySearch.DescribeHit(_owner.EditingMemoryAccessor, address, _activePattern);

                var item = new ListViewItem(address.ToString("X4"));
                item.SubItems.Add(context);
                _list.Items.Add(item);
            }

            //Add the "and N more" footer if we truncated.
            if (matches.Count > MaxListedHits)
            {
                var more = new ListViewItem(string.Format("... and {0:N0} more — use Next / Previous to walk them", matches.Count - count));
                more.Font = new Font(_list.Font, FontStyle.Italic);
                more.ForeColor = Color.Gray;
                _list.Items.Add(more);
            }
            else if (matches.Count == 0)
            {
                var noMatches = new ListViewItem("No matches found.");
                noMatches.Font = new Font(_list.Font, FontStyle.Italic);
                noMatches.ForeColor = Color.Gray;
                _list.Items.Add(noMatches);
            }

            //Update the title.
            if (matches.Count == 0)
                Text = "Search results (0 hits)";
            else
                Text = string.Format("Search results ({0:N0} hits)", matches.Count);

            _btnBack.Enabled = _owner.CanGoBack;
        }

        //Keeps the selection in step with Next/Prev from the main window.
        public void SelectHit(int index)
        {
            if (index < 0 || index >= MaxListedHits)
                return;

            _list.Items[index].Selected = true;
            _list.Items[index].EnsureVisible();
        }

        private void List_ItemSelectionChanged(object sender, ListViewItemSelectionChangedEventArgs e)
        {
            if (e.IsSelected && e.ItemIndex < MaxListedHits)
            {
                //The user clicked a row, so we navigate.
                var address = _allAddresses[e.ItemIndex];
                _owner.GotoAddress(address, true);
            }
        }

        private void List_DoubleClick(object sender, EventArgs e)
        {
            if (_list.SelectedItems.Count > 0)
            {
                var index = _list.SelectedItems[0].Index;
                if (index < MaxListedHits)
                {
                    var address = _allAddresses[index];
                    _owner.GotoAddress(address, true);
                }
            }
        }

        private void List_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && _list.SelectedItems.Count > 0)
            {
                var index = _list.SelectedItems[0].Index;
                if (index < MaxListedHits)
                {
                    var address = _allAddresses[index];
                    _owner.GotoAddress(address, true);
                    e.Handled = true;
                }
            }
            else if (e.KeyCode == Keys.Escape)
            {
                Close();
            }
        }

        private void BtnBack_Click(object sender, EventArgs e)
        {
            if (_owner.CanGoBack)
            {
                _owner.GoBack();
                _btnBack.Enabled = _owner.CanGoBack;
            }
        }

        private void BtnClose_Click(object sender, EventArgs e)
        {
            Close();
        }
    }
}