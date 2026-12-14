using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Ogate
{
    internal static class Icons
    {
        /// <summary>A round "gate" icon in the given colour, drawn at runtime (no resource files needed).</summary>
        public static Icon Make(Color c)
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (var b = new SolidBrush(c)) g.FillEllipse(b, 2, 2, 28, 28);
                    using (var p = new Pen(Color.White, 3f))
                    {
                        g.DrawLine(p, 11, 9, 11, 23);
                        g.DrawLine(p, 21, 9, 21, 23);
                        g.DrawLine(p, 11, 16, 21, 16);
                    }
                }
                IntPtr h = bmp.GetHicon();
                var icon = (Icon)Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return icon;
            }
        }
    }
}
