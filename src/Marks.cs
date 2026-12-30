using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Guardian
{
    internal static class Marks
    {
        internal static readonly string[] Names = { "Пульс", "Орбита", "Код", "Робот" };

        private static GraphicsPath Round(float x, float y, float w, float h, float r)
        {
            GraphicsPath p = new GraphicsPath();
            float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        internal static void Draw(Graphics g, int x, int y, int size, int variant, Color? status)
        {
            if (size <= 0) return;
            GraphicsState state = g.Save();
            try
            {
                g.TranslateTransform(x, y);
                g.ScaleTransform(size / 100f, size / 100f);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                int v = ((variant % 4) + 4) % 4;
                Color[] backgrounds = { Color.FromArgb(75, 65, 224), Color.FromArgb(10, 69, 81), Color.FromArgb(26, 53, 139), Color.FromArgb(22, 78, 220) };
                using (GraphicsPath tile = Round(3, 3, 94, 94, 24))
                using (LinearGradientBrush fill = new LinearGradientBrush(new RectangleF(3, 3, 94, 94), ControlLight(backgrounds[v]), backgrounds[v], 55f))
                    g.FillPath(fill, tile);
                using (Pen white = new Pen(Color.White, 8))
                {
                    white.StartCap = LineCap.Round;
                    white.EndCap = LineCap.Round;
                    white.LineJoin = LineJoin.Round;
                    if (v == 0)
                        g.DrawLines(white, new PointF[] { new PointF(16, 53), new PointF(32, 53), new PointF(40, 36), new PointF(51, 68), new PointF(61, 46), new PointF(68, 53), new PointF(83, 53) });
                    else if (v == 1)
                    {
                        using (Pen orbit = new Pen(Color.FromArgb(117, 239, 219), 6))
                        {
                            g.TranslateTransform(50, 50);
                            g.RotateTransform(-35);
                            g.DrawEllipse(orbit, -35, -17, 70, 34);
                            g.RotateTransform(35);
                            g.TranslateTransform(-50, -50);
                        }
                        using (SolidBrush core = new SolidBrush(Color.White)) g.FillEllipse(core, 40, 40, 20, 20);
                        using (SolidBrush satellite = new SolidBrush(Color.FromArgb(255, 210, 94))) g.FillEllipse(satellite, 67, 24, 14, 14);
                    }
                    else if (v == 2)
                    {
                        g.DrawLines(white, new PointF[] { new PointF(36, 30), new PointF(20, 50), new PointF(36, 70) });
                        g.DrawLines(white, new PointF[] { new PointF(64, 30), new PointF(80, 50), new PointF(64, 70) });
                        using (Pen slash = new Pen(Color.FromArgb(112, 226, 255), 7))
                        { slash.StartCap = LineCap.Round; slash.EndCap = LineCap.Round; g.DrawLine(slash, 56, 27, 44, 73); }
                    }
                    else
                    {
                        using (Pen antenna = new Pen(Color.FromArgb(202, 235, 255), 6))
                        { antenna.StartCap = LineCap.Round; antenna.EndCap = LineCap.Round; g.DrawLine(antenna, 50, 19, 50, 29); }
                        using (SolidBrush light = new SolidBrush(Color.FromArgb(225, 246, 255)))
                        {
                            g.FillEllipse(light, 44, 12, 12, 12);
                            using (GraphicsPath head = Round(17, 28, 66, 50, 15)) g.FillPath(light, head);
                        }
                        using (SolidBrush ears = new SolidBrush(Color.FromArgb(134, 213, 255))) {
                            using (GraphicsPath a=Round(9,42,7,21,3)) g.FillPath(ears,a);
                            using (GraphicsPath b=Round(84,42,7,21,3)) g.FillPath(ears,b);
                        }
                        using (SolidBrush ink = new SolidBrush(Color.FromArgb(19, 62, 161)))
                        { g.FillEllipse(ink, 29, 40, 12, 14); g.FillEllipse(ink, 59, 40, 12, 14); }
                        using (Pen smile = new Pen(Color.FromArgb(19, 62, 161), 5.2f))
                        { smile.StartCap = LineCap.Round; smile.EndCap = LineCap.Round; g.DrawArc(smile, 38, 52, 24, 14, 15, 150); }
                    }
                }
                if (status.HasValue)
                {
                    using (SolidBrush border = new SolidBrush(Color.White)) g.FillEllipse(border, 68, 68, 29, 29);
                    using (SolidBrush dot = new SolidBrush(status.Value)) g.FillEllipse(dot, 73, 73, 19, 19);
                }
            }
            finally { g.Restore(state); }
        }

        private static Color ControlLight(Color c)
        {
            return Color.FromArgb(Math.Min(255, c.R + 28), Math.Min(255, c.G + 24), Math.Min(255, c.B + 17));
        }

        private static byte[] Png(int variant, int size, Color? status)
        {
            using (Bitmap bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bitmap))
            using (MemoryStream stream = new MemoryStream())
            {
                g.Clear(Color.Transparent);
                Draw(g, 0, 0, size, variant, status);
                bitmap.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }

        private static byte[] MakeIco(int variant, int[] sizes, Color? status)
        {
            byte[][] images = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++) images[i] = Png(variant, sizes[i], status);
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write((short)0); writer.Write((short)1); writer.Write((short)sizes.Length);
                int offset = 6 + sizes.Length * 16;
                for (int i = 0; i < sizes.Length; i++)
                {
                    writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                    writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                    writer.Write((byte)0); writer.Write((byte)0);
                    writer.Write((short)1); writer.Write((short)32);
                    writer.Write(images[i].Length); writer.Write(offset);
                    offset += images[i].Length;
                }
                for (int i = 0; i < images.Length; i++) writer.Write(images[i]);
                writer.Flush();
                return stream.ToArray();
            }
        }

        internal static Icon IconFor(int variant, int size, Color? status)
        {
            if (size < 1 || size > 256) throw new ArgumentOutOfRangeException("size");
            using (MemoryStream stream = new MemoryStream(MakeIco(variant, new int[] { size }, status)))
            using (Icon icon = new Icon(stream)) return (Icon)icon.Clone();
        }

        internal static void WriteIco(string path, int variant)
        {
            File.WriteAllBytes(path, MakeIco(variant, new int[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 }, null));
        }
    }
}
