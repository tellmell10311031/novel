using System;
using System.Drawing;
using System.Windows.Forms;

namespace GbfRemote
{
    /// <summary>画面全体にかぶせる半透明のオーバーレイ。1点のクリック、またはドラッグで範囲を選ぶ。</summary>
    public class OverlayForm : Form
    {
        readonly bool rectMode;
        readonly string message;
        bool dragging;
        Point dragStart;     // フォーム内の座標
        Point dragNow;

        public Point PointResult;         // 画面の絶対座標
        public Rectangle RectResult;      // 画面の絶対座標

        public OverlayForm(bool rectMode, string message)
        {
            this.rectMode = rectMode;
            this.message = message;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = SystemInformation.VirtualScreen;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.Black;
            Opacity = 0.4;
            Cursor = Cursors.Cross;
            KeyPreview = true;
            DoubleBuffered = true;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Bounds = SystemInformation.VirtualScreen;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (rectMode)
            {
                dragging = true;
                dragStart = e.Location;
                dragNow = e.Location;
            }
            else
            {
                PointResult = PointToScreen(e.Location);
                DialogResult = DialogResult.OK;
                Close();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
            {
                dragNow = e.Location;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging || e.Button != MouseButtons.Left) return;
            dragging = false;
            Rectangle r = Normalize(dragStart, e.Location);
            if (r.Width < 20 || r.Height < 20)
            {
                Invalidate();
                return;   // 小さすぎるときはやり直し
            }
            RectResult = new Rectangle(PointToScreen(r.Location), r.Size);
            DialogResult = DialogResult.OK;
            Close();
        }

        static Rectangle Normalize(Point a, Point b)
        {
            int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
            return new Rectangle(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Rectangle primary = Screen.PrimaryScreen.Bounds;
            Point textAt = new Point(primary.Left - Bounds.Left + 24, primary.Top - Bounds.Top + 24);
            using (Font f = new Font("Yu Gothic UI", 18F, FontStyle.Bold))
            {
                e.Graphics.DrawString(message + "\n（Esc でやめる）", f, Brushes.White, textAt);
            }
            if (rectMode && dragging)
            {
                Rectangle r = Normalize(dragStart, dragNow);
                using (Pen p = new Pen(Color.White, 2))
                {
                    e.Graphics.DrawRectangle(p, r);
                }
            }
        }
    }
}
