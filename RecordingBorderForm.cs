using System;
using System.Drawing;
using System.Windows.Forms;

namespace LiteRec
{
    internal sealed class RecordingBorderForm : Form
    {
        private const int BorderThickness = 3;
        private Color _borderColor = Color.FromArgb(239, 68, 68);

        public RecordingBorderForm(Rectangle captureRect)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.Magenta;
            TransparencyKey = Color.Magenta;
            DoubleBuffered = true;

            Bounds = new Rectangle(
                captureRect.X - BorderThickness,
                captureRect.Y - BorderThickness,
                captureRect.Width + BorderThickness * 2,
                captureRect.Height + BorderThickness * 2);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TRANSPARENT
                            | NativeMethods.WS_EX_LAYERED
                            | NativeMethods.WS_EX_TOOLWINDOW
                            | NativeMethods.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            NativeMethods.ExcludeWindowFromCapture(Handle);
        }

        public void SetPaused(bool paused)
        {
            _borderColor = paused ? Color.FromArgb(245, 158, 11) : Color.FromArgb(239, 68, 68);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(_borderColor, BorderThickness))
            {
                e.Graphics.DrawRectangle(
                    pen,
                    BorderThickness / 2,
                    BorderThickness / 2,
                    Width - BorderThickness,
                    Height - BorderThickness);
            }
        }
    }
}
