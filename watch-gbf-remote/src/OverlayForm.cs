using System;
using System.Drawing;
using System.Windows.Forms;

namespace GbfRemote
{
    public enum OverlayMode { Point, Area }

    // 画面全体にかぶせる半透明の板。1 点のクリック、またはドラッグで範囲を選ぶ。
    public sealed class OverlayForm : Form
    {
        readonly OverlayMode mode;
        readonly string prompt;
        Point dragStart;
        Point dragNow;
        bool dragging;
        string hint = "";

        // 画面の絶対座標。Point モードでは幅・高さは 0。
        public Rectangle Result = Rectangle.Empty;

        public OverlayForm(OverlayMode mode, string prompt)
        {
            this.mode = mode;
            this.prompt = prompt;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = SystemInformation.VirtualScreen;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.Black;
            Opacity = 0.4;
            Cursor = Cursors.Cross;
            DoubleBuffered = true;
            KeyPreview = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) { DialogResult = DialogResult.Cancel; Close(); return; }
            if (mode == OverlayMode.Point)
            {
                Point p = PointToScreen(e.Location);
                Result = new Rectangle(p.X, p.Y, 0, 0);
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            dragging = true;
            dragStart = e.Location;
            dragNow = e.Location;
            hint = "";
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) { dragNow = e.Location; Invalidate(); }
            base.OnMouseMove(e);
        }

        Rectangle DragRect()
        {
            int x = Math.Min(dragStart.X, dragNow.X), y = Math.Min(dragStart.Y, dragNow.Y);
            return new Rectangle(x, y, Math.Abs(dragNow.X - dragStart.X), Math.Abs(dragNow.Y - dragStart.Y));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (mode == OverlayMode.Area && dragging)
            {
                dragging = false;
                Rectangle r = DragRect();
                if (r.Width < 50 || r.Height < 50)
                {
                    hint = "範囲が小さすぎます。もう一度ドラッグしてください。";
                    Invalidate();
                    return;
                }
                Result = RectangleToScreen(r);
                DialogResult = DialogResult.OK;
                Close();
            }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Point origin = PointToClient(Screen.PrimaryScreen.Bounds.Location);
            using (Font f = new Font(SystemFonts.MessageBoxFont.FontFamily, 16f, FontStyle.Bold))
            {
                g.DrawString(prompt + "（Esc で中止）", f, Brushes.White, origin.X + 24, origin.Y + 24);
                if (hint.Length > 0) g.DrawString(hint, f, Brushes.White, origin.X + 24, origin.Y + 60);
            }
            if (dragging)
            {
                Rectangle r = DragRect();
                using (Pen p = new Pen(Color.White, 2f)) g.DrawRectangle(p, r);
            }
            base.OnPaint(e);
        }
    }
}
