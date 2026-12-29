using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        internal void Navigate(int page)
        {
            current=page;
            foreach(var t in tabs)
            {
                bool on=tabs.IndexOf(t)==current;
                t.Background=Brushes.Transparent; t.BorderThickness=new Thickness(0,0,0,on?3:0); t.BorderBrush=ink;
                t.Foreground=on?ink:muted; t.FontWeight=on?FontWeights.Bold:FontWeights.Normal;
            }
            body.Children.Clear(); scroll.ScrollToTop();
            Info(working?"正在生成素材副本，请稍候。":"");
            switch(page)
            {
                case 0: RunPage();break;
                case 1: ConfigPage();break;
                case 2: ScenePage();break;
                case 3: MediaPage();break;
                case 4: RestorePage();break;
                case 5: SetupPage(); break;
                case 6: LogsPage();break;
            }
            Refresh();
        }
        void RunPage()
        {
            Heading("游戏优先","让后台任务少打扰游戏，保留直播画质和声音。");
            Row("目标游戏",String.IsNullOrEmpty(game)?"选择游戏主程序，按前台进程名识别。":game,Btn(String.IsNullOrEmpty(game)?"选择游戏":"更换游戏",ChooseGame),0,true);
            Row("进入游戏时收起伴侣","游戏切到前台后，自动最小化伴侣窗口。",
                Switch("自动收起",automatic,b=>{
                    if(b && String.IsNullOrEmpty(game))ChooseGame();
                    automatic=b && !String.IsNullOrEmpty(game);Changed();
                }),1);
            var toggle=Switch("切出恢复",restore,b=>{restore=b;Sync();});
            toggle.IsEnabled=automatic;
            Row("切出游戏时恢复窗口","仅恢复由插件自动收起的窗口。",toggle,2);
            Row("降低辅助进程优先级","仅调整已识别的检测和统计任务。",Switch("辅助调度",lower,b=>{lower=b;Changed();}),3);
            var box=new DockPanel();
            fold=Btn("收起伴侣",WindowCommand,true);
            DockPanel.SetDock(fold,Dock.Right);box.Children.Add(fold);
            var text=new StackPanel();
            text.Children.Add(Label("伴侣窗口",16,true));
            windowText=Label("",14,false,muted);windowText.Margin=new Thickness(0,6,10,0);text.Children.Add(windowText);
            box.Children.Add(text);box.Margin=new Thickness(4,25,0,8);body.Children.Add(box);
            Actions(Btn("推流诊断",()=>Navigate(6)),Btn("辅助内存回收",()=>{
                if(runtime==null){Info("请先连接直播伴侣。");return;}
                if(Confirm("尝试收缩检测和统计进程的工作集。再次使用时可能需要重新加载。请先收起伴侣，并退出游戏。"))Info(runtime.TrimHelpers());
            }));
            if(!active)Info("点左侧「开启优化」应用已选策略。Ctrl + Shift + F10 可收起或展开伴侣。");
        }
        void Changed()
        {
            if(active && !lower && !automatic){active=false;elapsed.Reset();}
            Navigate(0); Sample();
        }
        void SetupPage()
        {
            Heading("连接设置","通过已安装的直播伴侣启动器核对版本和发行者。");
            Row("直播伴侣",runtime==null?"未连接，请选择「直播伴侣 Launcher.exe」。":launcher,
                Btn("选择程序",()=>{
                    string p=Pick("选择直播伴侣启动器","直播伴侣启动器|直播伴侣 Launcher.exe|应用程序|*.exe");
                    if(p==null)return;
                    var previous=runtime;
                    Connect(p);
                    if(previous==runtime)return;
                    SavePrefs();Navigate(5);Sample();Info("已更新连接，运行策略需重新开启。");
                }),4,true);
            Row("收起或展开伴侣","Ctrl + Shift + F10，仅在插件运行时有效。",
                Switch("启用快捷键",shortcut,b=>{SetShortcut(b);Navigate(5);if(b&&!shortcut)Info("组合键已被其他程序占用。");}));
            Row("推流诊断","从选定的媒体服务日志中查看异常记录。",Btn("打开诊断",()=>Navigate(6)),6);
            Help("最小化时插件进入系统托盘，双击图标可打开。关闭插件时尝试还原临时调度和由插件收起的窗口。");
            Help("承影直播伴侣优化插件  0.1.0  ·  预览版\n"+Original);
            Actions(Btn("查看原视频",()=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Video){UseShellExecute=true})),Btn("返回控制台",()=>Navigate(0)));
        }
        string diagnostics="";
        void LogsPage()
        {
            Heading("推流诊断","选取本地 MediaSDK 明文日志，检查文件末尾最多 2 MiB 的记录。");
            Row("媒体服务日志","检查预览请求、网络积压、发送失败、重连计划及编码异常。",Btn("选择日志",()=>{
                var file=Pick("选择媒体服务日志","媒体服务日志|*.log;*.txt;*.log.*|所有文件|*.*");
                if(file==null)return;diagnostics=StreamDiagnostics.Analyze(file);Navigate(6);
            },true),6,true);
            Help(String.IsNullOrEmpty(diagnostics)?"尚未读取日志。只显示汇总，不上传文件或展示推流地址。":diagnostics);
            Help("历史记录可能覆盖多场直播，不能单独证明当前推流状态。");
            Actions(Btn("返回运行优化",()=>Navigate(0)));
        }
    }
}
