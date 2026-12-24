using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace LiteRec
{
    internal enum SelectionAction
    {
        None = 0,
        RecordVideo = 1,
        SaveScreenshot = 2,
        CopyScreenshot = 3
    }

    internal sealed class SelectionOverlayForm : Form
    {
        private enum Mode
        {
            Hovering,
            DraggingNew,
            Adjusting,
            MovingBox,
            ResizingBox
        }

        private enum ResizeHandle
        {
            None, N, S, E, W, NW, NE, SW, SE
        }

        private readonly Rectangle _virtualScreen;
        private readonly Bitmap _screenSnapshot;
        private readonly List<NativeMethods.WindowSnapInfo> _windows;
        private readonly SelectionAction _defaultAction;

        private Mode _mode = Mode.Hovering;
        private Rectangle _selectedLocal = Rectangle.Empty; // relative to _virtualScreen.Location
        private NativeMethods.WindowSnapInfo? _hoveredWindow;

        private Point _dragStart;
        private Rectangle _dragOrigRect;
        private ResizeHandle _activeHandle = ResizeHandle.None;

        // Floating action buttons (in local coordinates)
        private Rectangle _btnSaveShotRect;
        private Rectangle _btnCopyShotRect;
        private Rectangle _btnRecordRect;
        private Rectangle _btnResetRect;
        private Rectangle _btnCancelRect;
        private int _hoveredBtn = -1; // 0=saveShot, 1=copyShot, 2=record, 3=reset, 4=cancel

        public Rectangle SelectedScreenRect { get; private set; }
        public SelectionAction ChosenAction { get; private set; }
        public Bitmap CapturedBitmap { get; private set; }

        public SelectionOverlayForm(IntPtr ignoreHwnd, SelectionAction defaultAction)
        {
            _defaultAction = defaultAction;
            _virtualScreen = SystemInformation.VirtualScreen;
            _windows = NativeMethods.EnumerateVisibleWindows(ignoreHwnd, _virtualScreen);
            _screenSnapshot = CaptureVirtualScreen(_virtualScreen);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = _virtualScreen;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            KeyPreview = true;
            Cursor = Cursors.Cross;
        }

        private static Bitmap CaptureVirtualScreen(Rectangle vs)
        {
            var bmp = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(vs.X, vs.Y, 0, 0, vs.Size, CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
            else if (e.KeyCode == Keys.Enter && _selectedLocal.Width >= 4 && _selectedLocal.Height >= 4)
            {
                ConfirmAction(_defaultAction);
            }
            else if (e.Control && e.KeyCode == Keys.C && _selectedLocal.Width >= 4 && _selectedLocal.Height >= 4)
            {
                ConfirmAction(SelectionAction.CopyScreenshot);
            }
            else if (e.Control && e.KeyCode == Keys.S && _selectedLocal.Width >= 4 && _selectedLocal.Height >= 4)
            {
                ConfirmAction(SelectionAction.SaveScreenshot);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                if (_mode == Mode.Adjusting)
                {
                    _mode = Mode.Hovering;
                    _selectedLocal = Rectangle.Empty;
                    Invalidate();
                }
                else
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
                return;
            }

            if (e.Button != MouseButtons.Left) return;

            if (_mode == Mode.Adjusting)
            {
                if (_btnSaveShotRect.Contains(e.Location))
                {
                    ConfirmAction(SelectionAction.SaveScreenshot);
                    return;
                }
                if (_btnCopyShotRect.Contains(e.Location))
                {
                    ConfirmAction(SelectionAction.CopyScreenshot);
                    return;
                }
                if (_btnRecordRect.Contains(e.Location))
                {
                    ConfirmAction(SelectionAction.RecordVideo);
                    return;
                }
                if (_btnResetRect.Contains(e.Location))
                {
                    _mode = Mode.Hovering;
                    _selectedLocal = Rectangle.Empty;
                    Invalidate();
                    return;
                }
                if (_btnCancelRect.Contains(e.Location))
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                    return;
                }

                ResizeHandle h = HitTestHandle(e.Location);
                if (h != ResizeHandle.None)
                {
                    _mode = Mode.ResizingBox;
                    _activeHandle = h;
                    _dragStart = e.Location;
                    _dragOrigRect = _selectedLocal;
                    return;
                }

                if (_selectedLocal.Contains(e.Location))
                {
                    _mode = Mode.MovingBox;
                    _dragStart = e.Location;
                    _dragOrigRect = _selectedLocal;
                    return;
                }

                // Clicked outside -> start new drag
                _mode = Mode.DraggingNew;
                _dragStart = e.Location;
                _selectedLocal = new Rectangle(e.X, e.Y, 0, 0);
                Invalidate();
                return;
            }

            if (_mode == Mode.Hovering)
            {
                _mode = Mode.DraggingNew;
                _dragStart = e.Location;
                _selectedLocal = new Rectangle(e.X, e.Y, 0, 0);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_mode == Mode.Hovering)
            {
                Point screenPt = new Point(e.X + _virtualScreen.X, e.Y + _virtualScreen.Y);
                NativeMethods.WindowSnapInfo? found = null;
                foreach (var w in _windows)
                {
                    if (w.Bounds.Contains(screenPt))
                    {
                        found = w;
                        break;
                    }
                }
                _hoveredWindow = found;
                Cursor = Cursors.Cross;
                Invalidate();
            }
            else if (_mode == Mode.DraggingNew)
            {
                int x1 = Math.Min(_dragStart.X, e.X);
                int y1 = Math.Min(_dragStart.Y, e.Y);
                int x2 = Math.Max(_dragStart.X, e.X);
                int y2 = Math.Max(_dragStart.Y, e.Y);
                _selectedLocal = Rectangle.FromLTRB(x1, y1, x2, y2);
                Invalidate();
            }
            else if (_mode == Mode.MovingBox)
            {
                int dx = e.X - _dragStart.X;
                int dy = e.Y - _dragStart.Y;
                int nx = Math.Max(0, Math.Min(_virtualScreen.Width - _dragOrigRect.Width, _dragOrigRect.X + dx));
                int ny = Math.Max(0, Math.Min(_virtualScreen.Height - _dragOrigRect.Height, _dragOrigRect.Y + dy));
                _selectedLocal = new Rectangle(nx, ny, _dragOrigRect.Width, _dragOrigRect.Height);
                Invalidate();
            }
            else if (_mode == Mode.ResizingBox)
            {
                _selectedLocal = ApplyResize(_dragOrigRect, _activeHandle, e.X - _dragStart.X, e.Y - _dragStart.Y);
                Invalidate();
            }
            else if (_mode == Mode.Adjusting)
            {
                int prevHover = _hoveredBtn;
                if (_btnSaveShotRect.Contains(e.Location)) _hoveredBtn = 0;
                else if (_btnCopyShotRect.Contains(e.Location)) _hoveredBtn = 1;
                else if (_btnRecordRect.Contains(e.Location)) _hoveredBtn = 2;
                else if (_btnResetRect.Contains(e.Location)) _hoveredBtn = 3;
                else if (_btnCancelRect.Contains(e.Location)) _hoveredBtn = 4;
                else _hoveredBtn = -1;

                if (_hoveredBtn >= 0)
                {
                    Cursor = Cursors.Hand;
                }
                else
                {
                    ResizeHandle h = HitTestHandle(e.Location);
                    if (h != ResizeHandle.None) Cursor = CursorForHandle(h);
                    else if (_selectedLocal.Contains(e.Location)) Cursor = Cursors.SizeAll;
                    else Cursor = Cursors.Cross;
                }

                if (prevHover != _hoveredBtn) Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;

            if (_mode == Mode.DraggingNew)
            {
                // Click without significant drag -> snap to hovered window!
                if (_selectedLocal.Width < 12 && _selectedLocal.Height < 12 && _hoveredWindow.HasValue)
                {
                    Rectangle wb = _hoveredWindow.Value.Bounds;
                    _selectedLocal = new Rectangle(
                        wb.X - _virtualScreen.X,
                        wb.Y - _virtualScreen.Y,
                        wb.Width,
                        wb.Height);
                }

                if (_selectedLocal.Width >= 8 && _selectedLocal.Height >= 8)
                {
                    _mode = Mode.Adjusting;
                    UpdateActionBarLayout();
                }
                else
                {
                    _mode = Mode.Hovering;
                    _selectedLocal = Rectangle.Empty;
                }
                Invalidate();
            }
            else if (_mode == Mode.MovingBox || _mode == Mode.ResizingBox)
            {
                _mode = Mode.Adjusting;
                UpdateActionBarLayout();
                Invalidate();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (_mode == Mode.Adjusting && _selectedLocal.Contains(e.Location))
            {
                ConfirmAction(_defaultAction);
            }
        }

        private void ConfirmAction(SelectionAction action)
        {
            int sx = _selectedLocal.X + _virtualScreen.X;
            int sy = _selectedLocal.Y + _virtualScreen.Y;

            if (action == SelectionAction.RecordVideo)
            {
                int sw = (_selectedLocal.Width / 2) * 2;
                int sh = (_selectedLocal.Height / 2) * 2;
                SelectedScreenRect = new Rectangle(sx, sy, Math.Max(16, sw), Math.Max(16, sh));
            }
            else
            {
                // Pixel-exact crop from lossless pre-overlay snapshot (preserves exact video frame & colors)
                Rectangle crop = Rectangle.Intersect(_selectedLocal, new Rectangle(0, 0, _screenSnapshot.Width, _screenSnapshot.Height));
                if (crop.Width < 1 || crop.Height < 1) return;
                SelectedScreenRect = new Rectangle(sx, sy, crop.Width, crop.Height);
                CapturedBitmap = _screenSnapshot.Clone(crop, PixelFormat.Format32bppArgb);
            }

            ChosenAction = action;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void UpdateActionBarLayout()
        {
            const int barW = 368;
            const int barH = 34;
            int bx = _selectedLocal.Right - barW;
            if (bx < 8) bx = _selectedLocal.Left;
            if (bx + barW > _virtualScreen.Width - 8) bx = _virtualScreen.Width - barW - 8;
            if (bx < 8) bx = 8;

            int by = _selectedLocal.Bottom + 10;
            if (by + barH > _virtualScreen.Height - 8)
            {
                by = _selectedLocal.Top - barH - 10;
                if (by < 8) by = _selectedLocal.Bottom - barH - 10;
            }

            _btnSaveShotRect = new Rectangle(bx, by, 84, barH);
            _btnCopyShotRect = new Rectangle(bx + 90, by, 60, barH);
            _btnRecordRect = new Rectangle(bx + 156, by, 86, barH);
            _btnResetRect = new Rectangle(bx + 248, by, 56, barH);
            _btnCancelRect = new Rectangle(bx + 310, by, 58, barH);
        }

        private Rectangle ApplyResize(Rectangle orig, ResizeHandle h, int dx, int dy)
        {
            int l = orig.Left, t = orig.Top, r = orig.Right, b = orig.Bottom;
            if (h == ResizeHandle.W || h == ResizeHandle.NW || h == ResizeHandle.SW) l = Math.Min(r - 16, Math.Max(0, l + dx));
            if (h == ResizeHandle.E || h == ResizeHandle.NE || h == ResizeHandle.SE) r = Math.Max(l + 16, Math.Min(_virtualScreen.Width, r + dx));
            if (h == ResizeHandle.N || h == ResizeHandle.NW || h == ResizeHandle.NE) t = Math.Min(b - 16, Math.Max(0, t + dy));
            if (h == ResizeHandle.S || h == ResizeHandle.SW || h == ResizeHandle.SE) b = Math.Max(t + 16, Math.Min(_virtualScreen.Height, b + dy));
            return Rectangle.FromLTRB(l, t, r, b);
        }

        private ResizeHandle HitTestHandle(Point p)
        {
            const int pad = 7;
            Rectangle r = _selectedLocal;
            if (r.IsEmpty) return ResizeHandle.None;

            bool nearL = Math.Abs(p.X - r.Left) <= pad;
            bool nearR = Math.Abs(p.X - r.Right) <= pad;
            bool nearT = Math.Abs(p.Y - r.Top) <= pad;
            bool nearB = Math.Abs(p.Y - r.Bottom) <= pad;

            if (nearL && nearT) return ResizeHandle.NW;
            if (nearR && nearT) return ResizeHandle.NE;
            if (nearL && nearB) return ResizeHandle.SW;
            if (nearR && nearB) return ResizeHandle.SE;
            if (nearT && p.X >= r.Left && p.X <= r.Right) return ResizeHandle.N;
            if (nearB && p.X >= r.Left && p.X <= r.Right) return ResizeHandle.S;
            if (nearL && p.Y >= r.Top && p.Y <= r.Bottom) return ResizeHandle.W;
            if (nearR && p.Y >= r.Top && p.Y <= r.Bottom) return ResizeHandle.E;
            return ResizeHandle.None;
        }

        private static Cursor CursorForHandle(ResizeHandle h)
        {
            switch (h)
            {
                case ResizeHandle.N:
                case ResizeHandle.S: return Cursors.SizeNS;
                case ResizeHandle.E:
                case ResizeHandle.W: return Cursors.SizeWE;
                case ResizeHandle.NW:
                case ResizeHandle.SE: return Cursors.SizeNWSE;
                case ResizeHandle.NE:
                case ResizeHandle.SW: return Cursors.SizeNESW;
                default: return Cursors.Cross;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // 1. Draw frozen screen snapshot
            g.DrawImageUnscaled(_screenSnapshot, 0, 0);

            // 2. Determine active highlight rect
            Rectangle activeRect = _selectedLocal;
            string badgeTitle = null;
            if (_mode == Mode.Hovering && _hoveredWindow.HasValue)
            {
                Rectangle wb = _hoveredWindow.Value.Bounds;
                activeRect = new Rectangle(wb.X - _virtualScreen.X, wb.Y - _virtualScreen.Y, wb.Width, wb.Height);
                badgeTitle = _hoveredWindow.Value.Title;
            }

            // 3. Draw dark translucent mask outside activeRect
            using (var dimBrush = new SolidBrush(Color.FromArgb(128, 0, 0, 0)))
            {
                if (activeRect.Width > 0 && activeRect.Height > 0)
                {
                    using (var region = new Region(new Rectangle(0, 0, Width, Height)))
                    {
                        region.Exclude(activeRect);
                        g.FillRegion(dimBrush, region);
                    }
                }
                else
                {
                    g.FillRectangle(dimBrush, 0, 0, Width, Height);
                }
            }

            // 4. Draw border & handles
            if (activeRect.Width > 0 && activeRect.Height > 0)
            {
                Color accent = _mode == Mode.Hovering
                    ? Color.FromArgb(0, 200, 255)
                    : (_defaultAction == SelectionAction.SaveScreenshot ? Color.FromArgb(14, 165, 233) : Color.FromArgb(34, 197, 94));
                using (var pen = new Pen(accent, 2f))
                {
                    g.DrawRectangle(pen, activeRect.X, activeRect.Y, activeRect.Width - 1, activeRect.Height - 1);
                }

                if (_mode == Mode.Adjusting || _mode == Mode.MovingBox || _mode == Mode.ResizingBox)
                {
                    DrawResizeHandles(g, activeRect, accent);
                }

                string infoText = string.Format("{0} × {1}", activeRect.Width, activeRect.Height);
                if (!string.IsNullOrEmpty(badgeTitle))
                {
                    if (badgeTitle.Length > 28) badgeTitle = badgeTitle.Substring(0, 28) + "...";
                    infoText += "  |  " + badgeTitle + "（单击选中窗口）";
                }
                DrawInfoPill(g, infoText, activeRect.X, activeRect.Y - 30 < 6 ? activeRect.Y + 8 : activeRect.Y - 30);
            }

            // 5. Hint banner at top-center while hovering
            if (_mode == Mode.Hovering)
            {
                DrawInfoPill(g, "拖拽框选任意区域  |  单击吸附高亮窗口  |  选完可截屏或录屏  |  Esc / 右键取消", (Width - 520) / 2, 18);
            }

            // 6. Floating action buttons when adjusting
            if (_mode == Mode.Adjusting)
            {
                UpdateActionBarLayout();
                Color shotCol = _defaultAction == SelectionAction.SaveScreenshot ? Color.FromArgb(2, 132, 199) : Color.FromArgb(37, 99, 235);
                Color recCol = _defaultAction == SelectionAction.RecordVideo ? Color.FromArgb(220, 38, 38) : Color.FromArgb(185, 28, 28);
                DrawActionButton(g, _btnSaveShotRect, "保存截屏", shotCol, _hoveredBtn == 0);
                DrawActionButton(g, _btnCopyShotRect, "复制", Color.FromArgb(16, 185, 129), _hoveredBtn == 1);
                DrawActionButton(g, _btnRecordRect, "● 录屏", recCol, _hoveredBtn == 2);
                DrawActionButton(g, _btnResetRect, "重选", Color.FromArgb(55, 65, 81), _hoveredBtn == 3);
                DrawActionButton(g, _btnCancelRect, "取消", Color.FromArgb(55, 65, 81), _hoveredBtn == 4);
            }
        }

        private static void DrawResizeHandles(Graphics g, Rectangle r, Color accent)
        {
            const int s = 8;
            Point[] pts = new Point[]
            {
                new Point(r.Left, r.Top),
                new Point(r.Left + r.Width / 2, r.Top),
                new Point(r.Right, r.Top),
                new Point(r.Right, r.Top + r.Height / 2),
                new Point(r.Right, r.Bottom),
                new Point(r.Left + r.Width / 2, r.Bottom),
                new Point(r.Left, r.Bottom),
                new Point(r.Left, r.Top + r.Height / 2)
            };
            using (var fill = new SolidBrush(Color.White))
            using (var pen = new Pen(accent, 1.5f))
            {
                foreach (var pt in pts)
                {
                    var hr = new Rectangle(pt.X - s / 2, pt.Y - s / 2, s, s);
                    g.FillRectangle(fill, hr);
                    g.DrawRectangle(pen, hr);
                }
            }
        }

        private static void DrawInfoPill(Graphics g, string text, int x, int y)
        {
            using (var font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular))
            {
                SizeF sz = g.MeasureString(text, font);
                var rect = new Rectangle(Math.Max(8, x), Math.Max(8, y), (int)sz.Width + 18, (int)sz.Height + 8);
                using (var bg = new SolidBrush(Color.FromArgb(215, 17, 24, 39)))
                using (var fg = new SolidBrush(Color.White))
                {
                    FillRoundedRect(g, bg, rect, 6);
                    g.DrawString(text, font, fg, rect.X + 9, rect.Y + 4);
                }
            }
        }

        private static void DrawActionButton(Graphics g, Rectangle rect, string text, Color baseColor, bool hovered)
        {
            Color fillCol = hovered ? ControlPaint.Light(baseColor, 0.15f) : baseColor;
            using (var bg = new SolidBrush(fillCol))
            using (var fg = new SolidBrush(Color.White))
            using (var font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                FillRoundedRect(g, bg, rect, 6);
                g.DrawString(text, font, fg, rect, sf);
            }
        }

        private static void FillRoundedRect(Graphics g, Brush brush, Rectangle r, int radius)
        {
            using (var path = new GraphicsPath())
            {
                int d = radius * 2;
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _screenSnapshot != null)
            {
                _screenSnapshot.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
