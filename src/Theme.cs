using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Guardian
{
    internal enum Appearance { System, Light, Dark }

    internal static class Theme
    {
        internal static bool Dark;
        internal static readonly string[] Names={"Как в Windows","Светлая","Тёмная"};
        internal static Color Paper, Ink, Title, Muted, Quiet, Line, Edge, Hover, Pressed, Field,
            Accent, Good, Positive, Warning, Primary, OnPrimary, PrimaryHover, SwitchOff, Disabled;
        static Theme() { Apply(false); }
        static Color Rgb(int n) { return Color.FromArgb((n>>16)&255,(n>>8)&255,n&255); }
        static Color Pair(int light,int dark) { return Rgb(Dark?dark:light); }
        internal static void Apply(bool dark)
        {
            Dark=dark;
            Paper=Pair(0xffffff,0x181818);
            Ink=Pair(0x1a1c1f,0xdfdfdf);
            Title=Pair(0x141414,0xf2f2f2);
            Muted=Pair(0x646566,0xa4a4a4);
            Quiet=Pair(0x727375,0x929292);
            Line=Pair(0xe9e9e9,0x2b2b2b);
            Edge=Pair(0xdcdcdc,0x414141);
            Hover=Pair(0xf3f3f3,0x2b2b2b);
            Pressed=Pair(0xe9e9e9,0x383838);
            Field=Pair(0xf5f5f5,0x232323);
            Accent=Pair(0x0878e8,0x58aaff);
            Good=Pair(0x00995a,0x37c88a);
            Positive=Pair(0x067049,0x63d5a4);
            Warning=Pair(0xa45a09,0xf1b760);
            Primary=Pair(0x171717,0xf0f0f0);
            OnPrimary=Pair(0xffffff,0x171717);
            PrimaryHover=Pair(0x353535,0xdadada);
            SwitchOff=Pair(0xc3c4c5,0x525252);
            Disabled=Pair(0x979797,0x828282);
        }
        internal static bool Resolve(Appearance choice)
        {
            if(choice!=Appearance.System) return choice==Appearance.Dark;
            try {
                return Object.Equals(Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme",1),0);
            } catch(UnauthorizedAccessException) { return false; }
              catch(System.IO.IOException) { return false; }
              catch(System.Security.SecurityException) { return false; }
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
        [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd,string subApp,string subId);
        internal static void Window(IntPtr handle)
        {
            int dark=Dark?1:0, round=2, edge=ColorTranslator.ToWin32(Edge);
            DwmSetWindowAttribute(handle,20,ref dark,4);
            DwmSetWindowAttribute(handle,33,ref round,4);
            DwmSetWindowAttribute(handle,34,ref edge,4);
        }
        internal static void Scrollbar(Control control)
        {
            if(control.IsHandleCreated) SetWindowTheme(control.Handle,Dark?"DarkMode_Explorer":"Explorer",null);
        }
        internal static void Menu(ContextMenuStrip menu)
        {
            menu.Renderer=new MenuRenderer();
            menu.ShowImageMargin=false;
            menu.ShowCheckMargin=false;
            menu.BackColor=Paper;
            menu.ForeColor=Ink;
            menu.Padding=new Padding(Design.U(4));
            foreach(ToolStripItem item in menu.Items) {
                if(item is ToolStripSeparator) continue;
                item.Padding=new Padding(Design.U(6),Design.U(5),Design.U(6),Design.U(5));
                var branch=item as ToolStripMenuItem;
                if(branch==null || !branch.HasDropDownItems) continue;
                var drop=branch.DropDown as ToolStripDropDownMenu;
                if(drop!=null) {
                    drop.ShowImageMargin=false;
                    drop.Renderer=menu.Renderer;
                    drop.BackColor=Paper;
                    foreach(ToolStripItem child in drop.Items)
                        child.Padding=item.Padding;
                }
            }
        }
        sealed class MenuRenderer : ToolStripProfessionalRenderer
        {
            internal MenuRenderer() { RoundedEdges=false; }
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Paper); }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                using(var p=new Pen(Edge)) e.Graphics.DrawRectangle(p,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
            }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if(!e.Item.Selected || !e.Item.Enabled) return;
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                Design.Round(e.Graphics,new Rectangle(1,0,e.Item.Width-2,e.Item.Height),Hover,Design.U(6));
            }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor=e.Item.Enabled?Ink:Disabled;
                base.OnRenderItemText(e);
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                using(var p=new Pen(Line)) e.Graphics.DrawLine(p,Design.U(6),e.Item.Height/2,e.Item.Width-Design.U(6),e.Item.Height/2);
            }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor=Muted;
                base.OnRenderArrow(e);
            }
        }
    }
}
