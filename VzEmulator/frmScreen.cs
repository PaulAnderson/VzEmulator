using System;
using System.Drawing;
using System.Windows.Forms;

namespace VzEmulator
{
    //A detachable home for the emulator's video surface. It owns nothing of its own:
    //frmMain simply re-parents the same pictureBox1 (and the stats overlay) into this
    //window, so the render pipeline, its Paint handler and the display toggles all
    //carry over untouched. The window's job is only keyboard, fullscreen and shutdown.
    public partial class frmScreen : Form
    {
        private readonly frmMain _owner;
        private readonly MachinePresenter _presenter;

        //The geometry to come back to when leaving fullscreen, and the smallest the
        //window is allowed to be when docked-sized: the VZ screen (256x192) at 1:1 plus
        //the renderer's 16-pixel margin on every side.
        private bool _isFullscreen;
        private Rectangle _savedBounds;
        private FormBorderStyle _savedBorderStyle;
        private static readonly Size MinimumScreenSize = new Size(256 + 32, 192 + 32);

        public frmScreen(frmMain owner, MachinePresenter presenter)
        {
            _owner = owner;
            _presenter = presenter;
            InitializeComponent();

            Icon = owner.Icon;
            Text = "VZ Screen";

            //No persistence: every detach opens at whole-number scale 3, centred on the
            //primary monitor's work area. 256*3 + 32 x 192*3 + 32 is the client area
            //the renderer wants for scale 3 (16-pixel margin per side).
            //Fully qualified: the project has its own VzEmulator.Screen namespace,
            //which would otherwise win over System.Windows.Forms.Screen here.
            var workArea = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            //Setting ClientSize lets WinForms work the borders into the window size.
            ClientSize = new Size(256 * 3 + 32, 192 * 3 + 32);
            MinimumSize = MinimumScreenSize;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(
                workArea.Left + (workArea.Width - Width) / 2,
                workArea.Top + (workArea.Height - Height) / 2);
        }

        //Whether the window currently covers a whole monitor instead of floating.
        public bool IsFullscreen => _isFullscreen;

        //Flip fullscreen on or off. The screen chosen is the one the window's centre is
        //over, which stays deterministic even when the window straddles two monitors.
        public void ToggleFullscreen()
        {
            if (_isFullscreen)
            {
                ExitFullscreen();
                return;
            }

            var centre = new Point(Left + Width / 2, Top + Height / 2);
            var screen = System.Windows.Forms.Screen.FromPoint(centre);

            _savedBounds = Bounds;
            _savedBorderStyle = FormBorderStyle;
            _isFullscreen = true;
            fullscreenScreenMenuItem.Text = "Exit fullscreen";

            //A stale minimum or maximum clamps borderless bounds, so they are cleared
            //for the ride. TopMost keeps the window over other apps on that monitor.
            FormBorderStyle = FormBorderStyle.None;
            MinimumSize = Size.Empty;
            MaximumSize = Size.Empty;
            TopMost = true;
            Bounds = screen.Bounds;

            //The way out is not self-evident on a borderless window: put a hint on
            //screen for a few seconds naming both the shortcut and the right-click menu.
            ShowFullscreenHint();
        }

        private void ExitFullscreen()
        {
            _isFullscreen = false;
            fullscreenScreenMenuItem.Text = "Fullscreen";
            fullscreenHintTimer.Stop();
            fullscreenHintLabel.Visible = false;
            FormBorderStyle = _savedBorderStyle;
            TopMost = false;
            //A maximized window ignores Bounds, so the state goes back first.
            WindowState = FormWindowState.Normal;
            MinimumSize = MinimumScreenSize;
            Bounds = _savedBounds;
        }

        //Bottom-centre, clear of the stats overlay parked top-right, and brought to
        //the front of whatever the re-parented controls' z-order happens to be.
        private void ShowFullscreenHint()
        {
            fullscreenHintLabel.Location = new Point(
                Math.Max(0, (ClientSize.Width - fullscreenHintLabel.Width) / 2),
                Math.Max(0, ClientSize.Height - fullscreenHintLabel.Height - 24));
            fullscreenHintLabel.Visible = true;
            fullscreenHintLabel.BringToFront();
            fullscreenHintTimer.Start();
        }

        private void fullscreenHintTimer_Tick(object sender, EventArgs e)
        {
            fullscreenHintTimer.Stop();
            fullscreenHintLabel.Visible = false;
        }

        //Keyboard forwarding mirrors frmMain's exactly. Only the active window receives
        //WM_KEYDOWN, so the two windows can never both type into the machine.
        private void frmScreen_KeyDown(object sender, KeyEventArgs e)
        {
            //Alt+Enter is intercepted before the machine sees anything - Esc and the F
            //keys are VZ keys and must not be reserved.
            if (e.Alt && e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                ToggleFullscreen();
                return;
            }

            e.Handled = true;
            _presenter.KeyDown(e.KeyValue, e.KeyData);
        }

        private void frmScreen_KeyUp(object sender, KeyEventArgs e)
        {
            //The XOR of KeyCode and KeyData is a long-standing quirk in frmMain's
            //forwarding (frmMain_KeyUp); it is mirrored here verbatim rather than
            //fixed, because the machine's key-up handling is tuned to what it sends.
            _presenter.KeyUp(e.KeyCode ^ e.KeyData);
            e.Handled = true;
        }

        private void screenContextMenu_ItemClicked(object sender, ToolStripItemClickedEventArgs e)
        {
            if (e.ClickedItem == fullscreenScreenMenuItem)
            {
                ToggleFullscreen();
            }
            else if (e.ClickedItem == dockScreenMenuItem)
            {
                _owner.DockDetachedScreen();
            }
        }

        //The X button means "put me back", so the closing sequence is handed to frmMain,
        //which moves the video surface home before this window goes.
        private void frmScreen_FormClosing(object sender, FormClosingEventArgs e)
        {
            _owner.OnScreenFormClosing();
        }
    }
}