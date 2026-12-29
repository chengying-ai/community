using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Reflection;
[assembly: AssemblyTitle("承影直播伴侣优化插件")]
[assembly: AssemblyProduct("承影直播伴侣优化插件")]
[assembly: AssemblyCompany("承影社区")]
[assembly: AssemblyVersion("0.1.0.0")]

namespace Chengying
{
    internal static class AppEntry
    {
        [STAThread]
        public static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, @"Local\Chengying.LiveMate.Desktop", out first))
            {
                if (!first) { MessageBox.Show("插件已在运行，请从系统托盘打开。", ControlDesk.NameText); return; }
                var app = new Application();
                try { app.Run(new ControlDesk(false)); }
                catch (Exception e) { MessageBox.Show(e.Message, ControlDesk.NameText); }
            }
        }
    }

    internal sealed partial class ControlDesk : Window
    {
        public const string NameText = "承影直播伴侣优化插件";
        const string Original = "参考原作《Apex Live 直播优化助手 V2》\n原作者署名按抖音原演示发布账号标注为 @练刀房的球球神。\n承影社区参考了原作者的优化思路，独立开发本项目。";
        const string Video = "https://www.douyin.com/video/7723895120344403219";
        readonly bool testing;
        readonly Dashboard panel;
        readonly StackPanel body = new StackPanel();
        readonly ScrollViewer scroll = new ScrollViewer();
        readonly TextBlock feedback;
        readonly DispatcherTimer clock = new DispatcherTimer();
        readonly System.Diagnostics.Stopwatch elapsed = new System.Diagnostics.Stopwatch();
        readonly List<Button> tabs = new List<Button>();
        readonly string[] pages = {"运行优化","伴侣设置","场景检查","素材工坊","还原"};
        readonly Brush ink = B("#15171A"), muted = B("#575E67"), surface = B("#F7F6F2"), rule = B("#DDDBD4");
        MateRuntime runtime;
        RuntimeSnapshot last;
        bool active, automatic, lower=true, restore = true, working, shortcut;
        string game = "", launcher = "", lastBackup = "", toolDir = "";
        int current;
        Forms.NotifyIcon tray;
        System.Drawing.Icon trayIcon;
        HwndSource source;
        const int HotKeyId=0x4349;
        [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr h,int id,uint flags,uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);

        internal ControlDesk(bool test)
        {
            testing=test;
            Title=NameText;
            Width=Math.Min(1280,SystemParameters.WorkArea.Width * .94);
            Height=Math.Min(800,SystemParameters.WorkArea.Height * .93);
            MinWidth=Math.Min(990,SystemParameters.WorkArea.Width);
            MinHeight=Math.Min(600,SystemParameters.WorkArea.Height);
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            FontFamily=new FontFamily("Microsoft YaHei UI,Microsoft YaHei,Segoe UI");
            FontSize=15;
            Foreground=ink;
            Background=surface;
            UseLayoutRounding=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            var grid=new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(42, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(58, GridUnitType.Star) });
            panel=new Dashboard(()=>Safe(Toggle),()=>Safe(()=>Navigate(5)));
            grid.Children.Add(panel);
            var main=new DockPanel { Margin=new Thickness(36,13,36,10) };
            Grid.SetColumn(main,1);
            grid.Children.Add(main);
            var nav=new Grid();
            for(int i=0;i<pages.Length;i++)
            {
                var index=i;
                var tab=Btn(pages[i],()=>Navigate(index));
                tab.FontSize=15; tab.Height=53; tab.Padding=new Thickness(2,0,2,0);
                tab.Margin=new Thickness(0,0,8,0);
                nav.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(i==4?.74:1,GridUnitType.Star) });
                Grid.SetColumn(tab,i);
                nav.Children.Add(tab); tabs.Add(tab);
            }
            var strip=new Border { Child=nav, BorderBrush=rule, BorderThickness=new Thickness(0,0,0,1) };
            DockPanel.SetDock(strip,Dock.Top); main.Children.Add(strip);
            feedback=Label("",13,false,muted);
            feedback.MaxHeight=65; feedback.TextTrimming=TextTrimming.CharacterEllipsis;
            feedback.Margin=new Thickness(3,6,0,2);
            DockPanel.SetDock(feedback,Dock.Bottom);main.Children.Add(feedback);
            scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
            scroll.Content=body;
            body.Margin=new Thickness(2,0,7,4);
            main.Children.Add(scroll);
            Content=grid;
            if(!test)
            {
                LoadPrefs();
                Connect(launcher);
                clock.Interval=TimeSpan.FromSeconds(2);
                clock.Tick+=(s,e)=>{if(IsVisible || active)Sample();};
                Loaded+=(s,e)=>{ InitTray(); Sample(); clock.Start(); };
                StateChanged+=(s,e)=>{ if (WindowState==WindowState.Minimized && tray!=null) Hide(); };
                Closing+=(s,e)=>{ if(working) {e.Cancel=true; Info("正在生成文件，请等待处理完成。");} };
            }
            Closed+=(s,e)=>Shutdown();
            Navigate(0);
        }

        void InitTray()
        {
            var h = new WindowInteropHelper(this).Handle;
            source=HwndSource.FromHwnd(h);
            source.AddHook(Message);
            try
            {
                trayIcon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
                tray=new Forms.NotifyIcon { Icon=trayIcon,Text=NameText,Visible=true };
                var menu=new Forms.ContextMenuStrip();
                menu.Items.Add("打开控制台",null,(s,e)=>OpenDesk());
                menu.Items.Add("收起 / 展开伴侣",null,(s,e)=>Safe(WindowCommand));
                menu.Items.Add("退出并还原临时调整",null,(s,e)=>Close());
                tray.ContextMenuStrip=menu;
                tray.DoubleClick+=(s,e)=>OpenDesk();
            }
            catch { if (tray!=null) tray.Dispose(); tray=null; Info("托盘不可用，最小化后可从任务栏打开。"); }
            SetShortcut(true);
        }

        void OpenDesk() { Show(); WindowState=WindowState.Normal; Activate(); Sample(); }
        void SetShortcut(bool on)
        {
            if (source==null) return;
            if(shortcut) { UnregisterHotKey(source.Handle,HotKeyId); shortcut=false; }
            if(on) shortcut=RegisterHotKey(source.Handle,HotKeyId,0x4006,0x79);
            if (on && !shortcut) Info("Ctrl + Shift + F10 已被占用，可使用窗口按钮。");
        }
        IntPtr Message(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)
        {
            if(msg==0x0312 && w.ToInt32()==HotKeyId){ handled=true; Safe(WindowCommand); }
            return IntPtr.Zero;
        }
        void Shutdown()
        {
            clock.Stop();
            if(source!=null) { SetShortcut(false); source.RemoveHook(Message); }
            if(tray!=null) {tray.Visible=false; if(tray.ContextMenuStrip!=null) tray.ContextMenuStrip.Dispose(); tray.Dispose();}
            if(trayIcon!=null)trayIcon.Dispose();
            if(runtime!=null) runtime.Dispose();
        }

        static readonly string PrefFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),NameText,"本机偏好.json");
        void LoadPrefs()
        {
            try
            {
                if(File.Exists(PrefFile) && new FileInfo(PrefFile).Length<65536)
                {
                    var p=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(PrefFile));
                    p.TryGetValue("启动器",out launcher); p.TryGetValue("游戏",out game); p.TryGetValue("工具目录",out toolDir);
                    if(!String.IsNullOrEmpty(toolDir) && Directory.Exists(toolDir)) MediaWorkshop.SetToolDirectory(toolDir);
                }
            }
            catch {Info("未能读取偏好，可重新选择伴侣和工具。");}
            if(!File.Exists(launcher))
            {
                const string key=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\51d76d93-5c99-52d8-8eaf-e2973435dc9b";
                foreach(var hive in new[]{Registry.LocalMachine,Registry.CurrentUser})
                {
                    try{
                        using(var sub=hive.OpenSubKey(key))
                        {
                            if(sub==null)continue;
                            string root=sub.GetValue("InstallLocation") as string;
                            if(String.IsNullOrEmpty(root))continue;
                            string path=Path.Combine(root,"直播伴侣 Launcher.exe");
                            if(File.Exists(path)){launcher=path;break;}
                        }
                    } catch(SystemException) { }
                }
            }
        }
        void SavePrefs()
        {
            if(testing)return;
            Directory.CreateDirectory(Path.GetDirectoryName(PrefFile));
            File.WriteAllText(PrefFile,new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(
                new Dictionary<string,string>{{"启动器",launcher},{"游戏",game},{"工具目录",toolDir}}));
        }
        void Connect(string path)
        {
            if(String.IsNullOrWhiteSpace(path)) return;
            try
            {
                var next=new MateRuntime(path);
                if(runtime!=null)runtime.Dispose();
                runtime=next; launcher=next.LauncherPath; last=null; active=false; elapsed.Reset();
                plan=null;
            }
            catch(Exception e) { Info(e.Message); }
        }
        void Sync()
        {
            if(runtime==null)return;
            runtime.GameExe=game; runtime.AutoMinimize=active && automatic;
            runtime.LowerHelpers=active && lower; runtime.RestoreOnExit=restore;
        }
        void Sample()
        {
            try { if(runtime!=null) { Sync(); last=runtime.Tick(); } }
            catch(Exception ex){ last=null; Info("采样失败。"+ex.Message); }
            Refresh();
        }
        void Toggle()
        {
            if(!active)
            {
                if(runtime==null){Navigate(5);Info("请先选择直播伴侣启动器。");return;}
                if(!runtime.CanControl){Info("此版本仅支持监测。");return;}
                if(!automatic && !lower){Navigate(0);Info("请打开至少一项运行优化。");return;}
                if(automatic && String.IsNullOrEmpty(game)){Navigate(0);ChooseGame();if(String.IsNullOrEmpty(game))return;}
            }
            active=!active;
            if(active)elapsed.Restart();else elapsed.Reset();
            Sample();
            Info(active?"已开启所选运行策略。伴侣未启动时将等待连接。":"已停止运行策略。手动收起的窗口可单独展开。");
        }
        void ChooseGame()
        {
            string p=Pick("选择游戏主程序，仅记录文件名，不会启动游戏","应用程序|*.exe");
            if(p==null)return;
            string g=MateRuntime.GameName(p);
            if(g=="")throw new InvalidOperationException("请选择游戏程序。");
            game=g; SavePrefs(); Navigate(0); Sample();
        }
        void WindowCommand()
        {
            if(runtime==null){Navigate(5);Info("请先连接直播伴侣。");return;}
            Info(runtime.ToggleWindow());
        }
        void Refresh()
        {
            var s=last;
            bool running=s!=null && s.Running;
            if(!testing && !IsVisible && IsLoaded)return;
            panel.Update(active,elapsed.Elapsed,runtime==null?"":runtime.Version,running,running?s.CpuPercent:null,
                running?s.Gpu3DPercent:null,running?s.GpuEncodePercent:null,running?(double?)s.PrivateMb:null);
            if (current!=0 || windowText==null) return;
            windowText.Text=runtime==null?"请在连接设置中选择启动器":s==null?"等待首次采样":s.Status+
                (s.LoweredCount==0?"":"，已调整 "+s.LoweredCount+" 个辅助进程");
            fold.Content=running && s.Minimized?"展开伴侣":"收起伴侣";
            fold.IsEnabled=running && runtime.CanControl && s.HasWindow;
        }
    }
}
