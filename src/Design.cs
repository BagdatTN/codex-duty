using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Collections.Generic;

namespace Guardian
{
    internal static class Design
    {
        public static Color Paper=Color.FromArgb(245,247,250), Ink=Color.FromArgb(21,34,53), Muted=Color.FromArgb(86,102,124),
          Line=Color.FromArgb(219,226,235), Blue=Color.FromArgb(33,91,210), Tint=Color.FromArgb(230,239,255),
          Green=Color.FromArgb(10,125,86), Mint=Color.FromArgb(224,246,236), Gold=Color.FromArgb(169,89,13), Honey=Color.FromArgb(255,239,215);
        public static float Zoom=1f;
        public static int U(float n) { return (int)Math.Round(n*Zoom); }
        public static Rectangle R(int x,int y,int w,int h) {return new Rectangle(U(x),U(y),U(w),U(h));}
        public static Font FontOf(float size,bool bold=false) { return new Font("Segoe UI",size*Zoom,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel); }
        public static void Text(Graphics g,string value,int x,int y,int w,int h,float size,Color color,bool bold=false,bool right=false)
        {
            using(var f=FontOf(size,bold)) {
                var flags=TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(g,value??"",f,R(x,y,w,h),color,flags|(right?TextFormatFlags.Right:TextFormatFlags.Left));
            }
        }
        public static void Round(Graphics g,Rectangle rect,Color fill,int rad,Color? line=null)
        {
            int d=Math.Max(2,Math.Min(2*rad,rect.Height-1));
            using(var path=new GraphicsPath()) {
                int r=rect.Right-1,b=rect.Bottom-1;
                path.AddArc(rect.X,rect.Y,d,d,180,90); path.AddArc(r-d,rect.Y,d,d,270,90);
                path.AddArc(r-d,b-d,d,d,0,90); path.AddArc(rect.X,b-d,d,d,90,90); path.CloseFigure();
                using(var brush=new SolidBrush(fill)) g.FillPath(brush,path);
                if(line.HasValue) using(var pen=new Pen(line.Value,1)) g.DrawPath(pen,path);
            }
        }
        public static void Rule(Graphics g,int x,int y,int x2) {
            using(var p=new Pen(Line)) g.DrawLine(p,U(x),U(y),U(x2),U(y));
        }
        public static void Dot(Graphics g,int x,int y,int d,Color c) { using(var b=new SolidBrush(c)) g.FillEllipse(b,R(x,y,d,d)); }
        public static void Symbol(Graphics g,int x,int y,bool globe)
        {
            Round(g,R(x,y,36,36),globe?Mint:Tint,U(10));
            var state=g.Save(); g.TranslateTransform(U(x),U(y)); g.ScaleTransform(Zoom,Zoom);
            using(var p=new Pen(globe?Green:Blue,1.7f)) {
                p.StartCap=p.EndCap=LineCap.Round; p.LineJoin=LineJoin.Round;
                if(globe) {
                    g.DrawEllipse(p,8,8,20,20); g.DrawEllipse(p,13.4f,8,9.2f,20);
                    g.DrawLine(p,8.5f,18,27.5f,18);
                } else {
                    g.DrawLines(p,new[]{new Point(14,12),new Point(8,18),new Point(14,24)});
                    g.DrawLines(p,new[]{new Point(22,12),new Point(28,18),new Point(22,24)});
                    g.DrawLine(p,20,10,16,26);
                }
            }
            g.Restore(state);
        }
    }

    internal sealed class ActionButton : Button
    {
        internal bool Primary,Selected,Tab,Small;
        internal int Mark=-1;
        bool hover;
        internal ActionButton(string text,Rectangle rect,Action handler)
        {
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
            Text=text; Bounds=rect; Cursor=Cursors.Hand; FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
            Click+=(o,e)=>handler();
        }
        protected override void OnMouseEnter(EventArgs e) { hover=true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover=false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.Clear(BackColor); g.SmoothingMode=SmoothingMode.AntiAlias;
            if(Mark>=0) {
                Design.Round(g,ClientRectangle,hover||Selected?Design.Tint:Color.White,Design.U(9),Selected?Design.Blue:Design.Line);
                int d=Design.U(32);
                Marks.Draw(g,(Width-d)/2,(Height-d)/2,d,Mark,null);
                if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-3,-3));
                return;
            }
            Color bg=Primary?Design.Blue:Selected?Color.White:Tab?BackColor:Color.White;
            Color fg=Primary?Color.White:Selected?Design.Blue:Tab?Design.Muted:Design.Ink;
            if(Enabled && hover) bg=Primary?Color.FromArgb(20,73,183):Design.Tint;
            if(!Enabled) fg=Color.FromArgb(134,148,165);
            Color? border=Tab && !Selected ? (Color?)null : Primary?bg:Design.Line;
            Design.Round(g,ClientRectangle,bg,Design.U(8),border);
            using(var f=Design.FontOf(Small?12.4f:13.6f,Selected||Primary)) {
                TextRenderer.DrawText(g,Text,f,ClientRectangle,fg,TextFormatFlags.NoPadding|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            }
            if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-5,-5));
        }
    }
    internal sealed class Toggle : CheckBox
    {
        internal Toggle(string name,int x,int y,Action<bool> changed)
        {
            AccessibleName=name; Text=name; Cursor=Cursors.Hand; Bounds=Design.R(x,y,46,27);
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true);
            BackColor=Color.White; CheckedChanged+=(o,e)=>{ Invalidate(); changed(Checked); };
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.Clear(BackColor); g.SmoothingMode=SmoothingMode.AntiAlias;
            var fill=Enabled?(Checked?Design.Blue:Color.FromArgb(164,177,194)):Design.Line;
            Design.Round(g,Design.R(1,1,44,25),fill,Design.U(12));
            Design.Dot(g,Checked?23:4,4,19,Color.White);
            if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,ClientRectangle);
        }
    }
}
