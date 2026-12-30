using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Guardian
{
    internal enum Glyph { None, Terminal, Globe, Screen, History, Settings, Activity, Sun, Moon,
        Minimize, Close, Pause, Resume, Refresh, Switch, Chevron, Copy, Check, Battery, Clock, Alert }

    internal static class Glyphs
    {
        static void Path(Pen pen,Graphics g,params float[] coords)
        {
            var v=new PointF[coords.Length/2];
            for(int i=0;i<v.Length;i++) v[i]=new PointF(coords[2*i],coords[2*i+1]);
            g.DrawLines(pen,v);
        }
        static void Box(Graphics g,Pen p,float x,float y,float w,float h,float r)
        {
            using(var path=new GraphicsPath()) {
                path.AddArc(x,y,r*2,r*2,180,90);
                path.AddArc(x+w-2*r,y,r*2,r*2,270,90);
                path.AddArc(x+w-2*r,y+h-2*r,r*2,r*2,0,90);
                path.AddArc(x,y+h-2*r,r*2,r*2,90,90); path.CloseFigure();
                g.DrawPath(p,path);
            }
        }
        internal static void Draw(Graphics g,Glyph icon,float x,float y,float size,Color c)
        {
            if(icon==Glyph.None) return;
            var old=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TranslateTransform(x,y);
            g.ScaleTransform(size/24f,size/24f);
            using(var p=new Pen(c,1.7f)) {
                p.LineJoin=LineJoin.Round;
                p.StartCap=p.EndCap=LineCap.Round;
                switch(icon) {
                case Glyph.Terminal:
                    Box(g,p,2.2f,3.5f,19.6f,17,4);
                    Path(p,g,6.5f,9,9.7f,12,6.5f,15); g.DrawLine(p,12,15,17,15); break;
                case Glyph.Globe:
                    g.DrawEllipse(p,2.3f,2.3f,19.4f,19.4f);
                    g.DrawEllipse(p,7.5f,2.3f,9,19.4f); g.DrawLine(p,2.5f,12,21.5f,12); break;
                case Glyph.Screen:
                    Box(g,p,2.1f,3.3f,19.8f,13.6f,2.6f);
                    g.DrawLine(p,12,17,12,20.5f);g.DrawLine(p,8.4f,20.5f,15.6f,20.5f); break;
                case Glyph.History:
                    g.DrawArc(p,3,3,18,18,-157,291);
                    Path(p,g,2.4f,4.5f,2.4f,9,6.9f,9); Path(p,g,12,7,12,12,15.4f,14.2f); break;
                case Glyph.Settings:
                    g.DrawLine(p,3,7,6,7);g.DrawLine(p,12,7,21,7);g.DrawEllipse(p,6,4,6,6);
                    g.DrawLine(p,3,17,12,17);g.DrawLine(p,18,17,21,17);g.DrawEllipse(p,12,14,6,6);break;
                case Glyph.Activity: Path(p,g,2,12,6,12,9.4f,4.4f,14,19.4f,17.5f,12,22,12);break;
                case Glyph.Sun:
                    g.DrawEllipse(p,7.6f,7.6f,8.8f,8.8f);
                    for(int a=0;a<8;a++) {
                        float dx=(float)Math.Cos(a*Math.PI/4),dy=(float)Math.Sin(a*Math.PI/4);
                        g.DrawLine(p,12+dx*7.7f,12+dy*7.7f,12+dx*10,12+dy*10);
                    } break;
                case Glyph.Moon:
                    using(var crescent=new GraphicsPath()) {
                        crescent.AddBezier(10,2.8f,4,4.1f,1,10.3f,4.2f,16.3f);
                        crescent.AddBezier(4.2f,16.3f,8.5f,23.7f,19,21.8f,21.2f,14);
                        crescent.AddBezier(21.2f,14,14.2f,16.4f,7.6f,9.7f,10,2.8f);
                        g.DrawPath(p,crescent);
                    } break;
                case Glyph.Minimize: g.DrawLine(p,5,12,19,12);break;
                case Glyph.Close: g.DrawLine(p,5.5f,5.5f,18.5f,18.5f);g.DrawLine(p,5.5f,18.5f,18.5f,5.5f);break;
                case Glyph.Pause: p.Width=2.5f;g.DrawLine(p,8,5,8,19);g.DrawLine(p,16,5,16,19);break;
                case Glyph.Resume: Path(p,g,6,4,19,12,6,20,6,4);break;
                case Glyph.Refresh:
                    g.DrawArc(p,3.2f,3.2f,17.6f,17.6f,-165,139);
                    Path(p,g,20.5f,3.5f,20.5f,8.5f,15.5f,8.5f);
                    g.DrawArc(p,3.2f,3.2f,17.6f,17.6f,15,139);
                    Path(p,g,3.5f,20.5f,3.5f,15.5f,8.5f,15.5f);break;
                case Glyph.Switch:
                    g.DrawLine(p,3,7,20.5f,7); Path(p,g,16.5f,3,20.5f,7,16.5f,11);
                    g.DrawLine(p,21,17,3.5f,17); Path(p,g,7.5f,13,3.5f,17,7.5f,21); break;
                case Glyph.Chevron: Path(p,g,6,9,12,15,18,9);break;
                case Glyph.Copy:
                    Box(g,p,8,8,12.5f,13.5f,2.5f);Path(p,g,4,16,3,15,3,5,5,3,14,3,15,4);break;
                case Glyph.Check: Path(p,g,4,12,9,17,20,6);break;
                case Glyph.Battery:
                    Box(g,p,1.5f,6.5f,18,11,2.5f);g.DrawLine(p,22,10.4f,22,13.6f);
                    Path(p,g,11.3f,8.7f,8.7f,12.4f,12.4f,12.4f,10.1f,15.5f);break;
                case Glyph.Clock:
                    g.DrawEllipse(p,2.7f,2.7f,18.6f,18.6f);Path(p,g,12,6.8f,12,12,15.5f,14.1f);break;
                case Glyph.Alert:
                    g.DrawEllipse(p,2.7f,2.7f,18.6f,18.6f);g.DrawLine(p,12,6.7f,12,12.4f);
                    g.DrawLine(p,12,16.5f,12,16.7f);break;
                }
            }
            g.Restore(old);
        }
    }
}
