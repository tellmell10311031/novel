using System;
using System.Drawing;
using System.Windows.Forms;

namespace GbfRemote
{
    // 画面全体にかぶせる半透明の窓。1点のクリック、またはドラッグで範囲を指定する。
    public class OverlayForm : Form
    {
        private readonly bool rectMode;
        private readonly string message;
        private bool dragging;
        private Point dragStart;
        private Point dragNow;

        public Point ResultPoint;
        public Rectangle ResultRect;

        public OverlayForm(bool rectMode, string message)
        {
            this.rectMode = rectMode;
            this.message = message;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(32, 32, 32);
            Opacity = 0.45;
            Cursor = Cursors.Cross;
            DoubleBuffered = true;
            KeyPreview = true;
            Bounds = SystemInformation.VirtualScreen;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                DialogResult = DialogResult.Cancel;
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (rectMode)
            {
                dragging = true;
                dragStart = e.Location;
                dragNow = e.Location;
            }
            else
            {
                ResultPoint = PointToScreen(e.Location);
                DialogResult = DialogResult.OK;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                dragNow = e.Location;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!dragging || e.Button != MouseButtons.Left) return;
            dragging = false;
            Rectangle r = DragRect();
            if (r.Width < 20 || r.Height < 20)
            {
                Invalidate();
                return;
            }
            ResultRect = new Rectangle(PointToScreen(r.Location), r.Size);
            DialogResult = DialogResult.OK;
        }

        private Rectangle DragRect()
        {
            int x = Math.Min(dragStart.X, dragNow.X);
            int y = Math.Min(dragStart.Y, dragNow.Y);
            return new Rectangle(x, y, Math.Abs(dragStart.X - dragNow.X), Math.Abs(dragStart.Y - dragNow.Y));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Rectangle primary = Screen.PrimaryScreen.Bounds;
            Rectangle vs = SystemInformation.VirtualScreen;
            int tx = primary.X - vs.X + 40;
            int ty = primary.Y - vs.Y + 40;
            using (Font f = new Font("Yu Gothic UI", 20f, FontStyle.Bold))
            {
                e.Graphics.DrawString(message + "\n（Esc キーか右クリックでキャンセル）", f, Brushes.White, tx, ty);
            }
            if (dragging)
            {
                Rectangle r = DragRect();
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(70, 255, 255, 255)))
                using (Pen pen = new Pen(Color.White, 2f))
                {
                    e.Graphics.FillRectangle(fill, r);
                    e.Graphics.DrawRectangle(pen, r);
                }
            }
        }
    }
}
