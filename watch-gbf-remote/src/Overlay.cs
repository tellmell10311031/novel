using System;
using System.Drawing;
using System.Windows.Forms;

namespace WatchGbfRemote
{
    /// <summary>画面全体を覆う半透明オーバーレイ。クリックした位置、またはドラッグした範囲を返す。</summary>
    class PickOverlay : Form
    {
        readonly bool rectMode;
        bool dragging;
        Point startScreen;
        Point nowScreen;

        public bool Picked;
        public Point PickedPoint;
        public Rectangle PickedRect;

        public PickOverlay(bool rectMode, string message)
        {
            this.rectMode = rectMode;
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

            Label l = new Label();
            l.Text = message + "\r\n（Esc キーで中止）";
            l.ForeColor = Color.White;
            l.BackColor = Color.Transparent;
            l.Font = new Font("Yu Gothic UI", 16f);
            l.AutoSize = true;
            l.Location = new Point(24, 24);
            Controls.Add(l);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds = SystemInformation.VirtualScreen;
            Activate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Close();
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (!rectMode)
            {
                PickedPoint = Control.MousePosition;
                Picked = true;
                Close();
                return;
            }
            dragging = true;
            startScreen = Control.MousePosition;
            nowScreen = startScreen;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!dragging) return;
            nowScreen = Control.MousePosition;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            Rectangle r = Normalize(startScreen, Control.MousePosition);
            if (r.Width < 20 || r.Height < 20)
            {
                Invalidate(); // 小さすぎる範囲は無効。もう一度ドラッグしてもらう
                return;
            }
            PickedRect = r;
            Picked = true;
            Close();
        }

        static Rectangle Normalize(Point a, Point b)
        {
            return Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!dragging) return;
            Rectangle s = Normalize(startScreen, nowScreen);
            Rectangle r = new Rectangle(s.X - Bounds.X, s.Y - Bounds.Y, s.Width, s.Height);
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(90, 255, 255, 255)))
                e.Graphics.FillRectangle(fill, r);
            using (Pen p = new Pen(Color.White, 2f))
                e.Graphics.DrawRectangle(p, r);
        }
    }
}
