using System;
using System.Drawing;
using System.Windows.Forms;

namespace GbfRemote
{
    // 画面全体にかぶせる半透明の板。点を1回クリックする、または範囲をドラッグして指定する。
    public class OverlayForm : Form
    {
        readonly bool pickRect;
        readonly string message;
        bool dragging;
        Point startPt;
        Point curPt;

        public Point ResultPoint;
        public Rectangle ResultRect;

        public OverlayForm(bool rectMode, string text)
        {
            pickRect = rectMode;
            message = text;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.Black;
            Opacity = 0.35;
            Cursor = Cursors.Cross;
            KeyPreview = true;
            DoubleBuffered = true;
            Bounds = SystemInformation.VirtualScreen;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (pickRect)
            {
                dragging = true;
                startPt = Cursor.Position;
                curPt = startPt;
                Invalidate();
            }
            else
            {
                ResultPoint = Cursor.Position;
                DialogResult = DialogResult.OK;
                Close();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                curPt = Cursor.Position;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!dragging || e.Button != MouseButtons.Left) return;
            dragging = false;
            curPt = Cursor.Position;
            ResultRect = MakeRect(startPt, curPt);
            DialogResult = DialogResult.OK;
            Close();
        }

        static Rectangle MakeRect(Point a, Point b)
        {
            int x = Math.Min(a.X, b.X);
            int y = Math.Min(a.Y, b.Y);
            return new Rectangle(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Font f = new Font(SystemFonts.MessageBoxFont.FontFamily, 20f))
            {
                e.Graphics.DrawString(message + "（Esc で取り消し）", f, Brushes.White, 40, 40);
            }
            if (dragging)
            {
                Rectangle r = MakeRect(startPt, curPt);
                // 画面座標 → このフォーム内の座標
                r.Offset(-Bounds.X, -Bounds.Y);
                using (Pen p = new Pen(Color.White, 2f))
                {
                    e.Graphics.DrawRectangle(p, r);
                }
            }
        }
    }
}
