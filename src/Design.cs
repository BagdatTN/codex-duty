using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Guardian
{
    internal static class Design
    {
        internal static float Zoom=1f;
        internal static int U(float n) { return (int)Math.Round(n*Zoom); }
        internal static Rectangle R(int x,int y,int w,int h)
        {
            return Rectangle.FromLTRB(U(x),U(y),U(x+w),U(y+h));
        }
        internal static Font FontOf(float size,bool strong=false)
        {
            return new Font(strong?"Segoe UI Semibold":"Segoe UI",size*Zoom,FontStyle.Regular,GraphicsUnit.Pixel);
        }
        internal const TextFormatFlags Single=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|
            TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter;
        internal static void Text(Graphics g,string value,int x,int y,int w,int h,float size,Color color,bool strong=false,bool right=false)
        {
            using(var f=FontOf(size,strong))
                TextRenderer.DrawText(g,value??"",f,R(x,y,w,h),color,Single|(right?TextFormatFlags.Right:TextFormatFlags.Left));
        }
        internal static int WidthOf(Graphics g,string text,Font font)
        {
            return TextRenderer.MeasureText(g,text,font,new Size(10000,1000),Single).Width;
        }
        internal static void Round(Graphics g,Rectangle rect,Color fill,int radius,Color? line=null)
        {
            int d=Math.Max(2,Math.Min(radius*2,Math.Min(rect.Width-1,rect.Height-1)));
            using(var path=new GraphicsPath()) {
                int r=rect.Right-1,b=rect.Bottom-1;
                path.AddArc(rect.X,rect.Y,d,d,180,90); path.AddArc(r-d,rect.Y,d,d,270,90);
                path.AddArc(r-d,b-d,d,d,0,90); path.AddArc(rect.X,b-d,d,d,90,90); path.CloseFigure();
                using(var brush=new SolidBrush(fill)) g.FillPath(brush,path);
                if(line.HasValue) using(var pen=new Pen(line.Value,1)) g.DrawPath(pen,path);
            }
        }
        internal static void Rule(Graphics g,int x,int y,int x2)
        {
            var old=g.SmoothingMode;
            g.SmoothingMode=SmoothingMode.None;
            using(var b=new SolidBrush(Theme.Line)) g.FillRectangle(b,U(x),U(y),U(x2)-U(x),1);
            g.SmoothingMode=old;
        }
        internal static void Dot(Graphics g,int x,int y,int d,Color c)
        {
            using(var b=new SolidBrush(c)) g.FillEllipse(b,R(x,y,d,d));
        }
        internal static void Icon(Graphics g,Glyph icon,int x,int y,int d,Color c)
        {
            Glyphs.Draw(g,icon,U(x),U(y),U(d),c);
        }
        internal static void Focus(Graphics g,Rectangle rect)
        {
            var bounds=Rectangle.Inflate(rect,-2,-2);
            Round(g,bounds,Color.Transparent,U(7),Theme.Accent);
        }
    }

    internal enum ButtonKind { Outline, Primary, Tab, Flat, Choice, Icon, Mark, Picker }

    internal sealed class ActionButton : Button
    {
        internal bool Selected,Small;
        internal ButtonKind Kind;
        internal Glyph Symbol;
        internal int Mark=-1;
        bool hover,pressed;
        internal ActionButton(string text,Rectangle rect,Action handler)
        {
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
            Text=text; Bounds=rect; Cursor=Cursors.Hand; FlatStyle=FlatStyle.Flat;
            FlatAppearance.BorderSize=0; UseVisualStyleBackColor=false;
            Click+=(o,e)=>handler();
        }
        protected override void OnMouseEnter(EventArgs e) { hover=true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover=pressed=false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed=e.Button==MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed=false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            bool hot=Enabled && hover,tab=Kind==ButtonKind.Tab,solid=Kind==ButtonKind.Primary;
            bool picker=Kind==ButtonKind.Picker,choice=Kind==ButtonKind.Choice;
            var canvas=choice?Theme.Field:Theme.Paper;
            g.Clear(canvas); g.SmoothingMode=SmoothingMode.AntiAlias;
            Color bg=canvas,fg=Theme.Ink;
            Color? outline=null;
            int radius=Design.U(8);
            Rectangle area=ClientRectangle;
            if(tab) {
                fg=Selected?Theme.Title:hot?Theme.Title:Theme.Muted;
                if(Selected) {
                    g.SmoothingMode=SmoothingMode.None;
                    using(var active=new SolidBrush(Theme.Title)) g.FillRectangle(active,Design.U(6),Height-Design.U(2),Width-Design.U(12),Design.U(2));
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                } else if(hot) {
                    Design.Round(g,Rectangle.Inflate(area,-2,-Design.U(5)),Theme.Hover,Design.U(7));
                }
            } else {
                if(solid) {
                    bg=!Enabled?Theme.Hover:hot?Theme.PrimaryHover:Theme.Primary;
                    fg=Theme.OnPrimary;
                    radius=Height/2;
                } else if(Kind==ButtonKind.Icon) {
                    fg=hot?Theme.Title:Theme.Muted;
                    if(hot && Symbol==Glyph.Close){ bg=Color.FromArgb(200,52,55); fg=Color.White; }
                    else if(hot) bg=Theme.Hover;
                    radius=Design.U(8);
                } else if(choice) {
                    bg=Selected?(Theme.Dark?Color.FromArgb(60,60,60):Color.White):hot?Theme.Hover:canvas;
                    fg=Selected?Theme.Title:Theme.Muted;
                    radius=Design.U(6);
                } else if(Kind==ButtonKind.Mark) {
                    bg=Selected?Theme.Hover:hot?Theme.Field:canvas;
                    if(Selected) outline=Theme.Ink;
                    radius=Design.U(9);
                } else {
                    bg=hot?Theme.Hover:canvas;
                    if(Kind!=ButtonKind.Flat) outline=Theme.Edge;
                    radius=picker?Design.U(8):Height/2;
                }
                if(pressed && hot) bg=solid?Theme.PrimaryHover:Theme.Pressed;
                if(bg!=canvas || outline.HasValue) Design.Round(g,area,bg,radius,outline);
            }
            if(!Enabled) fg=Theme.Disabled;
            if(Kind==ButtonKind.Mark) {
                int d=Design.U(27);
                Marks.Draw(g,(Width-d)/2,(Height-d)/2,d,Mark,null);
            } else if(Kind==ButtonKind.Icon) {
                int px=Design.U(Symbol==Glyph.Close || Symbol==Glyph.Minimize?16:18);
                Glyphs.Draw(g,Symbol,(Width-px)/2f,(Height-px)/2f,px,fg);
            } else {
                float size=choice?12.2f:Small?13f:tab?14f:13.6f;
                using(var font=Design.FontOf(size,tab?Selected:solid || (choice && Selected))) {
                    var symbol=Symbol;
                    int icon=symbol==Glyph.None?0:Design.U(choice?15:Small?15:16);
                    int gap=icon==0?0:Design.U(choice?5:7);
                    int inset=Design.U(picker?11:4);
                    int label=Math.Min(Design.WidthOf(g,Text,font)+1,Width-2*inset-icon-gap);
                    int left=picker?inset:(Width-label-gap-icon)/2;
                    if(icon>0) Glyphs.Draw(g,symbol,picker?Width-inset-icon:left,(Height-icon)/2f,icon,fg);
                    TextRenderer.DrawText(g,Text,font,new Rectangle(left+(picker?0:icon+gap),0,Math.Max(1,label),Height),fg,Design.Single);
                }
            }
            if(Focused && ShowFocusCues) Design.Focus(g,area);
        }
    }

    internal sealed class Toggle : CheckBox
    {
        internal Toggle(string name,int x,int y,Action<bool> changed)
        {
            AccessibleName=name; Text=name; Cursor=Cursors.Hand; Bounds=Design.R(x,y,41,26);
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
            CheckedChanged+=(o,e)=>{ Invalidate(); changed(Checked); };
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.Clear(Theme.Paper); g.SmoothingMode=SmoothingMode.AntiAlias;
            var fill=!Enabled?Theme.Hover:Checked?Color.FromArgb(2,133,255):Theme.SwitchOff;
            Design.Round(g,Design.R(2,2,37,22),fill,Design.U(11));
            Design.Dot(g,Checked?19:5,5,16,Enabled?Color.White:Theme.Disabled);
            if(Focused && ShowFocusCues) Design.Focus(g,ClientRectangle);
        }
    }
}
