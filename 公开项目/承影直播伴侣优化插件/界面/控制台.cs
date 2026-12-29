using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Linq;
using System.Collections.Generic;
namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        internal void Navigate(int page)
        {
            bool keep=page==current && ((page==2 && report!=null && lastSceneOffset==sceneOffset) || page==3 || page==10);
            if(page==2)lastSceneOffset=sceneOffset;
            double y=keep?scroll.VerticalOffset:0;
            current=page;
            UpdateMenu();
            body.Children.Clear(); configActions.Children.Clear(); UpdateTools();
            Info("");
            switch(page)
            {
                case 0: RunPage();break;
                case 1: ConfigPage();break;
                case 2: ScenePage();break;
                case 3: MediaPage();break;
                case 4: RestorePage();break;
                case 5: SetupPage(); break;
                case 6: LogsPage();break;
                case 7: PerformancePage(false);break;
                case 8: MemoryPage();break;
                case 9: GuardPage();break;
                case 10: CapturePage();break;
                case 11: QualityPage();break;
                case 12: FeaturePage();break;
                case 13: ProcessPage();break;
                case 14: GamePage();break;
                case 15: LivePage();break;
                case 16: AiPage();break;
                case 17: StreamPage();break;
                case 18: WindowPage();break;
                case 19: Usage();break;
                case 20: PerformancePage(true);break;
                case 21: MemoryRecordsPage();break;
                default: throw new ArgumentOutOfRangeException("page");
            }
            scroll.ScrollToVerticalOffset(y);
            if(!testing && Enabled("界面动效") && SystemParameters.ClientAreaAnimation && !keep)
                body.BeginAnimation(OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(0.78,1,TimeSpan.FromMilliseconds(120)){FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop});
            Refresh();
        }
        void SetupPage()
        {
            Heading("连接设置","没找到直播伴侣时，手动选择你平时用来启动它的程序。");
            CloseSetting();
            Row("直播伴侣",runtime==null?"未连接，请选择安装目录下的启动器。":launcher,
                Btn("选择程序",()=>{
                    if(pending.Count>0||CaptureBusy){Info("有设置还没保存，请先处理。");return;}
                    string p=Pick("选择直播伴侣启动器","直播伴侣启动器|直播伴侣 Launcher.exe|应用程序|*.exe");
                    if(p==null)return;
                    var previous=runtime;
                    Connect(p);
                    if(previous==runtime)return;
                    SavePrefs();Navigate(5);Sample();Info("已更新连接，运行策略需重新开启。");
                }),4,true);
            Row("收起或展开伴侣","Ctrl + Shift + F10，仅在插件运行时有效。",
                Switch("启用快捷键",shortcut,b=>{SetShortcut(b);options["关闭快捷键"]=!b;SaveOptions();Navigate(5);if(b&&!shortcut)Info("组合键已被其他程序占用。");}));
            Row("推流诊断","从选定的媒体服务日志中查看异常记录。",Btn("打开诊断",()=>OpenChild(6)),6);
            Row("仅管理伴侣 AI","只管本机识别，暂停其余运行优化。",Switch("仅管理 AI",OnlyAi,SetAiOnly));
            Row("界面动效","切换页面时平滑过渡。",Switch("界面动效",Enabled("界面动效"),v=>{options["界面动效"]=v;SaveOptions();}));
            Actions(Btn("备份与还原",()=>OpenChild(4)),Btn("从文件检查设置",()=>OpenChild(1)),Btn("使用说明",()=>OpenChild(19)));
            Help("承影直播伴侣优化插件  0.2.1  ·  预览版\n"+Original);
            Actions(Btn("查看原视频",()=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Video){UseShellExecute=true})));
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

        }
    }
}
