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
[assembly: AssemblyVersion("0.2.1.0")]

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
                if (!first) { MessageBox.Show("已有控制台或轻量托盘正在运行。请双击托盘图标返回控制台，切换版本前请先退出旧版。", ControlDesk.NameText); return; }
                RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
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
        readonly string[] pages = {"首页","伴侣设置","场景检查","素材工坊","还原","连接设置","日志诊断","主程序优化","内存管理","直播保障","采集与素材","直播画质","伴侣功能","伴侣进程","游戏识别","直播详情","AI 状态","推流状态","窗口与游戏","使用说明","后台进程","回收记录"};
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
            Width=Math.Min(1220,SystemParameters.WorkArea.Width * .94);
            Height=Math.Min(855,SystemParameters.WorkArea.Height * .93);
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
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(36, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(64, GridUnitType.Star) });
            panel=new Dashboard(()=>Safe(Toggle),()=>Safe(()=>OpenChild(5)));
            grid.Children.Add(panel);
            CreateMenu();
            var main=new DockPanel { Margin=new Thickness(29,12,26,9) };
            Grid.SetColumn(main,1);
            grid.Children.Add(main);
            var strip=new Border { Child=Header(), BorderBrush=rule, BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(0,0,0,9) };
            DockPanel.SetDock(strip,Dock.Top); main.Children.Add(strip);
            DockPanel.SetDock(pageTools,Dock.Top); main.Children.Add(pageTools);
            PreviewKeyDown+=BackKey;
            feedback=Label("",13,false,muted);
            feedback.MaxHeight=65; feedback.TextTrimming=TextTrimming.CharacterEllipsis;
            feedback.Margin=new Thickness(3,6,0,2);
            DockPanel.SetDock(feedback,Dock.Bottom);main.Children.Add(feedback);
            DockPanel.SetDock(waitBar,Dock.Bottom);main.Children.Add(waitBar);
            DockPanel.SetDock(configActions,Dock.Bottom);main.Children.Add(configActions);
            scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
            scroll.Content=body;
            body.Margin=new Thickness(2,0,7,4);
            main.Children.Add(scroll);
            Content=grid;
            ReadOptions(null);
            if(!test)
            {
                LoadPrefs();
                Connect(launcher);
                active=Enabled("已开启优化") && !OnlyAi && runtime!=null && runtime.CanControl && runtime.Build==MateConfig.Supported;
                if(active)elapsed.Start();
                clock.Interval=TimeSpan.FromSeconds(2);
                clock.Tick+=(s,e)=>{if(IsVisible || active)Sample();if(!choosingClose && pending.Count>0)Safe(()=>CheckWaiting(DateTime.UtcNow,MateBusy()));};
                Loaded+=(s,e)=>{
                    InitTray();Safe(ResumeWaiting);Sample();clock.Start();
                    if(tray!=null && Environment.GetCommandLineArgs().Skip(1).Contains("--tray"))WindowState=WindowState.Minimized;
                };
            }
            StateChanged+=(s,e)=>{ if (WindowState==WindowState.Minimized && TrayReady) Hide(); };
            if(!test)Closing+=RequestClose;
            var firstNotice=feedback.Text;
            Navigate(0);
            if(!String.IsNullOrEmpty(firstNotice))Info(firstNotice);
            Closed+=(s,e)=>Shutdown();
        }

        void InitTray()
        {
            var h = new WindowInteropHelper(this).Handle;
            source=HwndSource.FromHwnd(h);
            source.AddHook(Message);
            try
            {
                trayIcon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
                if(trayIcon==null)throw new InvalidOperationException();
                tray=new Forms.NotifyIcon { Icon=trayIcon,Text=NameText,Visible=true };
                var menu=new Forms.ContextMenuStrip();
                menu.Items.Add("打开控制台",null,(s,e)=>OpenDesk());
                menu.Items.Add("收起 / 展开伴侣",null,(s,e)=>Safe(WindowCommand));
                menu.Items.Add("退出并还原临时调整",null,(s,e)=>ExitFromTray());
                tray.ContextMenuStrip=menu;
                tray.DoubleClick+=(s,e)=>OpenDesk();
            }
            catch { if (tray!=null) tray.Dispose(); tray=null; Info("托盘不可用，最小化后可从任务栏打开。"); }
            SetShortcut(!Enabled("关闭快捷键"));
            if(shortcut && current==0 && feedback.Text.StartsWith("设置好后"))Info("Ctrl + Shift + F10　收起或展开伴侣　　 Ctrl + Enter　应用本页更改");
        }

        void OpenDesk()
        {
            if(choosingClose)return;
            Show(); WindowState=WindowState.Normal; Activate(); Sample();
        }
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
            StopChanges();
            scheduler.Dispose();guard.Dispose();
            ResetCapture();ResetScene();
            if(runtime!=null)runtime.Dispose();
            if(source!=null && !source.IsDisposed) { SetShortcut(false); source.RemoveHook(Message); }
            if(tray!=null) {tray.Visible=false; if(tray.ContextMenuStrip!=null) tray.ContextMenuStrip.Dispose(); tray.Dispose();}
            if(trayIcon!=null)trayIcon.Dispose();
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
                    ReadOptions(p);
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
        void SavePrefs(){SaveAll();}
        void Connect(string path)
        {
            if(String.IsNullOrWhiteSpace(path)) return;
            try
            {
                var next=new MateRuntime(path);
                StopChanges();
                if(runtime!=null)runtime.Dispose();
                runtime=next; launcher=next.LauncherPath; last=null; active=false; elapsed.Reset();
                ResetConfig();ResetQuality();ResetFeatures();ResetCapture();
                if(IsLoaded)options["已开启优化"]=false;
            }
            catch(Exception e) { Info(e.Message); }
        }
        void Sync()
        {
            if(runtime==null)return;
            runtime.GameExe=game;runtime.AutoMinimize=false;runtime.LowerHelpers=false;
            runtime.RestoreOnExit=Choice(ShowAfterGame);
        }
        void StopChanges()
        {
            WindowStop();MemoryStop();scheduler.Reset();guard.Reset();
        }
        void Sample()
        {
            if(testing){Refresh();return;}
            try
            {
                if(runtime!=null){Sync();last=runtime.Tick(IsVisible && WindowState!=WindowState.Minimized);}
                WindowTick();
                if(active && !OnlyAi && runtime!=null && last!=null && last.Running && runtime.Build==MateConfig.Supported)
                {
                    var live=last.Live;
                    scheduler.Tick(runtime,options,live!=null && live.PreviewKnown && live.PreviewClosed);
                    guard.Tick(runtime,options,live,last.GameForeground);
                }
                else { scheduler.Reset();guard.Reset(); }
                MemoryTick();
            }
            catch(Exception ex){last=null;StopChanges();Info("暂时读不到伴侣状态。"+ex.Message);}
            Refresh();
        }
        void Toggle()
        {
            if(OnlyAi){SetAiOnly(false);return;}
            if(!active && !testing && !options.Any(x=>x.Value && (Master.Concat(Helpers).Any(row=>row[0]==x.Key)||LiveGuard.Keys.Contains(x.Key)||x.Key==HideAtLive||x.Key==HideInGame||x.Key==HideDesk||x.Key==MemoryPolicy.Dynamic||x.Key.StartsWith("内存优先"))))
            { QuickOptimize();return; }
            if(!active && runtime==null && !testing){OpenChild(5);Info("请先选择直播伴侣启动器。");return;}
            if(!active && runtime!=null && (!runtime.CanControl || runtime.Build!=MateConfig.Supported)){Info("当前版本只能查看运行情况。");return;}
            active=!active;
            if(active)elapsed.Restart();else{elapsed.Reset();StopChanges();}
            options["已开启优化"]=active;
            SaveOptions();
            if(current==4)Navigate(4);
            Sample();
            if(last==null && !testing)return;
            Info(active?"已开启。设置会在满足条件时生效。":"已暂停。已保存的伴侣设置不会改变。");
        }
        void WindowCommand()
        {
            if(runtime==null){if(!IsVisible)OpenDesk();OpenChild(5);Info("请先连接直播伴侣。");return;}
            string status=runtime.ToggleWindow();
            Info(status);
            if(!IsVisible && tray!=null && !status.StartsWith("已请求"))
                tray.ShowBalloonTip(2500,NameText,status,Forms.ToolTipIcon.Info);
        }
        void Refresh()
        {
            var s=last;
            bool running=s!=null && s.Running;
            if(!testing && !IsVisible && IsLoaded)return;
            string detail=OnlyAi?"仅管理 AI":null;
            if(active && running && scheduler.AppliedCount==0 && guard.AppliedCount==0 && !s.GameForeground)
                detail="等待任务";
            panel.Update(active,elapsed.Elapsed,runtime==null?"":runtime.Version,running,running?s.CpuPercent:null,
                running?s.Gpu3DPercent:null,running?s.GpuEncodePercent:null,running?(double?)s.PrivateMb:null,detail);
            RefreshTools();
        }
    }
}
