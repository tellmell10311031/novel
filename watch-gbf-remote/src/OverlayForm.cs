using System;
using System.Drawing;
using System.Windows.Forms;

namespace GbfRemote
{
    // 画面全体にかぶせる半透明の板。点を1つ、または四角形をドラッグで選ぶ。Esc で取り消し。
    public class OverlayForm : Form
    {
        readonly bool pickRect;
        readonly string message;
        bool dragging;
        Point startScreen;
        Point nowScreen;

        public bool Picked;
        public Point PickedPoint;
        public Rectangle PickedRect;

        public OverlayForm(bool rect, string text)
        {
            pickRect = rect;
            message = text;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.Black;
            Opacity = 0.35;
            Cursor = Cursors.Cross;
            DoubleBuffered = true;
            KeyPreview = true;
            Bounds = SystemInformation.VirtualScreen;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Close();
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            startScreen = Control.MousePosition;
            nowScreen = startScreen;
            if (pickRect)
            {
                dragging = true;
            }
            else
            {
                PickedPoint = startScreen;
                Picked = true;
                Close();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                nowScreen = Control.MousePosition;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            nowScreen = Control.MousePosition;
            Rectangle r = MakeRect(startScreen, nowScreen);
            if (r.Width >= 20 && r.Height >= 20)
            {
                PickedRect = r;
                Picked = true;
                Close();
            }
            else
            {
                Invalidate();
            }
        }

        static Rectangle MakeRect(Point a, Point b)
        {
            int x = Math.Min(a.X, b.X);
            int y = Math.Min(a.Y, b.Y);
            return new Rectangle(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (Font f = new Font("Meiryo UI", 16f))
            {
                e.Graphics.DrawString(message + "（Esc で取り消し）", f, Brushes.White, 40, 40);
            }
            if (dragging)
            {
                Rectangle r = MakeRect(startScreen, nowScreen);
                r.Offset(-Left, -Top);
                using (Pen p = new Pen(Color.White, 2f))
                {
                    e.Graphics.DrawRectangle(p, r);
                }
            }
        }
    }
}
