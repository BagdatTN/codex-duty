using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
namespace Guardian
{
    internal static class Preview
    {
        static Engine Sample(bool withVpn,bool withBackup)
        {
            if(!withVpn) Wire.Configure("","");
            else if(withBackup) Wire.Configure("Дом","Работа");
            else Wire.Configure("Дом","");
            var engine=new Engine(true);
            engine.App=new ChatStatus {Pid=4242,Admin=true,Packaged=true,Started=DateTime.Now.AddHours(-3)};
            engine.ChatAt=DateTime.Today.AddHours(12).AddMinutes(30);
            engine.Log.Add("ChatGPT работает · Права администратора");
            if(Wire.Enabled) {
                engine.Vpn=new WireStatus {
                    Known=true,Connected=true,Locked=true,SafeConfig=true,Link=true,ServiceUp=true,
                    Internet=true,OpenAi=true,Profile=Wire.First,Source="Preview",ChatCode=200,WebCode=200
                };
                engine.VpnAt=engine.ChatAt;
                engine.Log.Add("VPN · "+Wire.Label(Wire.First)+" · Kill Switch включён · ChatGPT доступен");
            }
            return engine;
        }

        static void Render(bool withVpn,bool withBackup,string suffix)
        {
            var engine=Sample(withVpn,withBackup);
            using(var form=new Dashboard(engine)) {
                form.StartPosition=FormStartPosition.Manual;
                form.Location=new Point(-23000,-23000);
                form.Show(); Application.DoEvents();
                if(form.Text!=Brand.Title || Application.ProductName!=Brand.Title)
                    throw new Exception("Unexpected application title");
                for(int page=0;page<3;page++) {
                    form.SelectPage(page); form.Refresh(); Application.DoEvents();
                    using(var image=new Bitmap(form.Width,form.Height)) {
                        form.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));
                        string name=page==0?"0":page==2?"2":"1";
                        image.Save("dist\\preview"+suffix+"-"+name+".png",ImageFormat.Png);
                    }
                }
                engine.ChooseMark(0); form.RefreshState(); engine.ChooseMark(3); form.RefreshState();
                if(engine.Options.Mark!=3) throw new Exception("Robot selection failed");
                engine.App=new ChatStatus(); engine.Store=new StoreState{Ended=DateTime.UtcNow.AddSeconds(-12)};
                form.SelectPage(0); form.Refresh(); Application.DoEvents();
                using(var image=new Bitmap(form.Width,form.Height)) {
                    form.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));
                    image.Save("dist\\preview"+suffix+"-3.png",ImageFormat.Png);
                }
                Console.WriteLine("DPI scale="+Design.Zoom+" form="+form.Size+" vpn="+withVpn+" backup="+withBackup);
                form.Close(); Application.DoEvents();
                if(form.Visible || form.IsDisposed) throw new Exception("Close-to-tray check failed");
            }
        }

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Marks.WriteIco("dist\\CodexDuty.ico",3);
            using(var avatar=new Bitmap(96,96)) {
                using(var g=Graphics.FromImage(avatar)) Marks.Draw(g,0,0,96,3,null);
                avatar.Save("dist\\robot.png",ImageFormat.Png);
            }
            for(int n=0;n<Marks.Names.Length;n++)
                foreach(int pixels in new[]{16,20,24,32,48}) using(var icon=Marks.IconFor(n,pixels,Color.MediumSeaGreen))
                    if(icon.Width!=pixels || icon.Height!=pixels) throw new Exception("Incorrect tray icon size");

            Render(false,false,"");
            Render(true,true,"-vpn");
            Render(true,false,"-single-vpn");
        }
    }
}
