using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Ogate
{
    /// <summary>The small always-on-top pill in the corner of the screen.</summary>
    internal sealed class Badge : Form
    {
        private string _text = "Checking…";
        private Color _dot = Color.Gray;
        private Point _dragStart;
        private bool _dragging, _moved;
        public event EventHandler Activated2;
        public event EventHandler Moved;

        public Badge(ContextMenuStrip menu)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(32, 32, 36);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9f, FontStyle.Regular);
            DoubleBuffered = true;
            Opacity = 0.92;
            ContextMenuStrip = menu;
            Cursor = Cursors.Hand;
            ResizeToText();
        }

        // don't steal focus, don't show in Alt+Tab
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80 /*WS_EX_TOOLWINDOW*/ | 0x08000000 /*WS_EX_NOACTIVATE*/;
                return cp;
            }
        }

        public void SetState(string text, Color dot)
        {
            if (text == _text && dot == _dot) return;
            _text = text; _dot = dot;
            ResizeToText();
            Invalidate();
        }

        private void ResizeToText()
        {
            var sz = TextRenderer.MeasureText(_text, Font);
            int h = Math.Max(24, sz.Height + 8);
            var newSize = new Size(sz.Width + h + 10, h);
            if (Size != newSize)
            {
                var wa = Screen.FromPoint(new Point(Left + Width / 2, Top + Height / 2)).WorkingArea;
                bool rightAnchored = Left + Width / 2 > wa.Left + wa.Width / 2;   // on the right half: grow to the left
                int right = Right;
                Size = newSize;
                if (rightAnchored) Left = right - Width;
                // never let it hang off the screen
                Left = Math.Max(wa.Left, Math.Min(Left, wa.Right - Width));
                Top = Math.Max(wa.Top, Math.Min(Top, wa.Bottom - Height));
                using (var p = Rounded(new Rectangle(0, 0, Width, Height), Height / 2)) Region = new Region(p);
            }
        }

        public void PlaceDefault()
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
        }

        public void EnsureOnScreen()
        {
            foreach (var s in Screen.AllScreens)
                if (s.WorkingArea.Contains(new Rectangle(Location, Size))) return;
            PlaceDefault();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int d = Height - 12;
            using (var b = new SolidBrush(_dot)) g.FillEllipse(b, 8, 6, d, d);
            TextRenderer.DrawText(g, _text, Font, new Point(8 + d + 6, (Height - TextRenderer.MeasureText(_text, Font).Height) / 2), ForeColor);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _dragging = true; _moved = false; _dragStart = e.Location; }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging && (Math.Abs(e.X - _dragStart.X) > 3 || Math.Abs(e.Y - _dragStart.Y) > 3 || _moved))
            {
                _moved = true;
                Location = new Point(Left + e.X - _dragStart.X, Top + e.Y - _dragStart.Y);
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _dragging = false;
                if (_moved) Moved?.Invoke(this, EventArgs.Empty);
                else Activated2?.Invoke(this, EventArgs.Empty);
            }
            base.OnMouseUp(e);
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
