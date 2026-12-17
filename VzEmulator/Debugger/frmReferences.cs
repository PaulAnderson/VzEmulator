using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using VzEmulator.Debug;

namespace VzEmulator
{
    //Who branches or calls an address, as a list you can go into.
    //
    //A message box can say the same words, but a message box cannot be clicked, and the point of
    //the list is to walk into a caller, read it, and come back out again. So this stays open while
    //the listing behind it moves, and every jump it causes can be undone from here rather than by
    //remembering where you were.
    //
    //No Designer and no .resx: the controls are laid out here at a fixed size, because a window
    //this small has nothing to gain from a resizable layout and a .resx would have to be kept in
    //step with it by hand.
    public class frmReferences : Form
    {
        const int RowHeight = 18;
        const int ListHeight = RowHeight * 20;
        const int ButtonTop = 12 + ListHeight;

        private frmMemoryView _owner;
        private ListBox _list;
        private Button _btnBack;

        //The address each row stands for, in the order the rows were added. The list holds strings
        //because that is what it can show, so the addresses are kept beside them rather than parsed
        //back out of the text.
        private List<ushort> _addresses = new List<ushort>();

        public frmReferences(frmMemoryView owner)
        {
            _owner = owner;

            Text = "References";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(340, ButtonTop + 38);

            _list = new ListBox();
            _list.Location = new Point(8, 8);
            _list.Size = new Size(324, ListHeight);
            //Double click is how a list is entered, and a button for it would only say the same
            //thing more slowly. Enter does it too, for anyone who would rather not reach for the
            //mouse.
            _list.DoubleClick += new EventHandler(_list_DoubleClick);
            _list.KeyDown += new KeyEventHandler(_list_KeyDown);
            Controls.Add(_list);

            //Going back is offered here rather than in the listing, because this window is the one
            //being used to move around and it is this window that caused the jumps.
            _btnBack = new Button();
            _btnBack.Text = "Back";
            _btnBack.Location = new Point(8, ButtonTop);
            _btnBack.Size = new Size(80, 26);
            _btnBack.Click += new EventHandler(_btnBack_Click);
            Controls.Add(_btnBack);

            var _btnClose = new Button();
            _btnClose.Text = "Close";
            _btnClose.Location = new Point(252, ButtonTop);
            _btnClose.Size = new Size(80, 26);
            _btnClose.Click += new EventHandler(_btnClose_Click);
            Controls.Add(_btnClose);

            _btnBack.Enabled = false;
        }

        //Fill the list with whoever branches or calls the given address, and mark them in the
        //listing so an answer survives this window being closed.
        public void ShowReferences(Z80Disassembler disassembler, ushort address, string name)
        {
            Text = "References to " + name;

            _list.Items.Clear();
            _addresses.Clear();

            var references = disassembler.FindReferences(address);
            if (references.Count == 0)
            {
                _list.Items.Add("Nothing in memory branches or calls " + name);
                _list.Items.Add("A scan misses a target reached by falling through, or by a jump through a register.");
                _btnBack.Enabled = false;
                return;
            }

            foreach (var reference in references)
            {
                _addresses.Add(reference.Address);
                _list.Items.Add(String.Format("{0:X4}  {1}", reference.Address,
                    disassembler.Text(reference)));
            }
            if (_list.Items.Count > 0)
                _list.SelectedIndex = 0;

            _btnBack.Enabled = _owner.CanGoBack;
        }

        private void _list_DoubleClick(object sender, EventArgs e)
        {
            GoToSelected();
        }

        private void _list_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                GoToSelected();
            }
        }

        private void GoToSelected()
        {
            if (_list.SelectedIndex < 0)
                return;

            //The jump is recorded by the listing rather than here, so pressing Back after several of
            //them unwinds them in the order they were made rather than only the last one.
            _owner.GotoAddress(_addresses[_list.SelectedIndex]);
            _btnBack.Enabled = _owner.CanGoBack;
        }

        private void _btnBack_Click(object sender, EventArgs e)
        {
            _owner.GoBack();
            _btnBack.Enabled = _owner.CanGoBack;
        }

        private void _btnClose_Click(object sender, EventArgs e)
        {
            Close();
        }
    }
}