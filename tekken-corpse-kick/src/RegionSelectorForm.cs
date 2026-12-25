using System;
using System.Drawing;
using System.Windows.Forms;

namespace TekkenCorpseKick
{
    /// <summary>
    /// 画面全体を覆う半透明のオーバーレイ。マウスドラッグで読み取り範囲を囲む。
    /// 結果は Selected（画面上のピクセル座標）に入る。Esc でキャンセル。
    /// </summary>
    public class RegionSelectorForm : Form
    {
        public Rectangle Selected = Rectangle.Empty;

        bool dragging;
        Point startPt;
        Rectangle rect = Rectangle.Empty;

        public RegionSelectorForm()
        {
            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.Manual;
            this.Bounds = Screen.PrimaryScreen.Bounds;
            this.TopMost = true;
            this.ShowInTaskbar = false;
            this.BackColor = Color.Black;
            this.Opacity = 0.45;
            this.Cursor = Cursors.Cross;
            this.DoubleBuffered = true;
            this.KeyPreview = true;
        }

        static Rectangle MakeRect(Point a, Point b)
        {
            int x = Math.Min(a.X, b.X);
            int y = Math.Min(a.Y, b.Y);
            return new Rectangle(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            startPt = e.Location;
            rect = new Rectangle(e.Location, Size.Empty);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            rect = MakeRect(startPt, e.Location);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging || e.Button != MouseButtons.Left) return;
            dragging = false;
            rect = MakeRect(startPt, e.Location);
            if (rect.Width >= 4 && rect.Height >= 4)
            {
                Selected = new Rectangle(rect.X + this.Bounds.X, rect.Y + this.Bounds.Y, rect.Width, rect.Height);
                this.DialogResult = DialogResult.OK;
                this.Close();
            }
            else
            {
                // 小さすぎる場合はやり直し
                rect = Rectangle.Empty;
                Invalidate();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                this.DialogResult = DialogResult.Cancel;
                this.Close();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Font f = new Font(SystemFonts.MessageBoxFont.FontFamily, 20f, FontStyle.Bold))
            {
                e.Graphics.DrawString("相手のIDが表示されている部分をマウスでドラッグして囲んでください（Esc でキャンセル）", f, Brushes.White, 20f, 20f);
            }
            if (!rect.IsEmpty)
            {
                using (Brush fill = new SolidBrush(Color.FromArgb(120, 255, 255, 255)))
                {
                    e.Graphics.FillRectangle(fill, rect);
                }
                using (Pen pen = new Pen(Color.Red, 3f))
                {
                    e.Graphics.DrawRectangle(pen, rect);
                }
            }
        }
    }
}
