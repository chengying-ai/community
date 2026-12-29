using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        readonly LiveGuard guard=new LiveGuard();
        readonly TaskSchedulerEngine scheduler=new TaskSchedulerEngine();
        TextBlock overview,homeGame,homeAi,homeVideo,homeMaster,performanceStatus,processLabels;
        Button launch,windowButton,runDefault;
        readonly Dictionary<string,TextBlock> switches=new Dictionary<string,TextBlock>();
        static readonly string[][] Master={
            new[]{"降低后台任务优先级","先响应开播、切场景等操作，缓存和统计可以稍等。"},
            new[]{"主界面节能","收起伴侣、确认预览关了以后，让界面少用处理器。展开后恢复。"},
            new[]{"让游戏优先使用显卡","收起伴侣并关掉预览后，让游戏先用显卡。不会限制游戏帧率。"},
            new[]{"降低辅助服务优先级","降低直播、连麦和互动里的后台任务优先级，不动声音和推流。"},
            new[]{"优先回收主程序内存","内存紧张时，优先回收伴侣主界面暂时用不到的部分。玩游戏或开播时不主动清理。"}
        };
        static readonly string[][] Helpers={
            new[]{"降低辅助窗口优先级","先照顾主窗口，预览和弹窗可以晚一点响应。"},
            new[]{"降低礼物和玩法优先级","游戏忙时，礼物动画和互动可能慢一点，仍然能收礼。"},
            new[]{"限制硬件检测占用","让检测电脑配置的任务少抢处理器，硬件数据可能晚一点更新。"},
            new[]{"降低 AI 任务优先级","让游戏和直播先用处理器，不关闭识别功能。"},
            new[]{"后台节能","降低预览、礼物和玩法在后台的耗电，打开时可能慢一点。"}
        };
        void CreateMenu()
        {
            var menu=new UniformGrid{Columns=2,Rows=5,Margin=new Thickness(17,5,17,16)};
            foreach(int page in new[]{0,7,20,8,18,9,10,11,12,4})
            {
                int i=page;
                string title=i==4?"备份与还原":pages[i];
                var b=Btn(title,()=>Root(i));
                b.Tag=i;b.MinHeight=36;b.Height=39;b.FontSize=15;
                b.Padding=new Thickness(3,0,3,0);b.Margin=new Thickness(3,2,3,2);
                menu.Children.Add(b);tabs.Add(b);
            }
            Grid.SetRow(menu,3);panel.Children.Add(menu);
        }
        DockPanel Header()
        {
            var top=new DockPanel {LastChildFill=false};
            foreach(int page in new[]{1,3})
            {
                int pageId=page;
                var button=Btn(pages[page],()=>Root(pageId));
                button.Tag=page;button.Margin=new Thickness(0,0,5,0);
                button.Padding=new Thickness(11,4,11,4);
                DockPanel.SetDock(button,Dock.Left);
                top.Children.Add(button);tabs.Add(button);
            }
            var help=Btn("帮助",()=>OpenChild(19));
            launch=Btn("启动伴侣",LaunchMate,true);
            foreach(var b in new[]{help,launch})
            {
                DockPanel.SetDock(b,Dock.Right);b.Margin=new Thickness(5,0,0,0);top.Children.Add(b);
            }
            return top;
        }
        Button Section(int id) {return tabs.First(t=>(int)t.Tag==id);}
        void UpdateMenu()
        {
            foreach(var t in tabs)
            {
                int id=(int)t.Tag;
                bool dark=id!=1 && id!=3;
                bool on=current==id || (!tabs.Any(c=>(int)c.Tag==current) && history.Any() && history.Last().Item1==id);
                t.Background=dark?(on?B("#F2BE4A"):B("#1B1E23")):(on?ink:Brushes.White);
                t.Foreground=dark?(on?ink:B("#F4F2ED")):(on?Brushes.White:ink);
                t.BorderBrush=dark?(on?B("#F2BE4A"):B("#30343A")):rule;
                t.FontWeight=on?FontWeights.Bold:FontWeights.Normal;
            }
        }
        void SetAiOnly(bool value)
        {
            if(OnlyAi==value)return;
            if(value && !testing && !Confirm("只管理伴侣 AI？其他运行优化会暂停，已经写入伴侣的设置保持不变。"))
            {Navigate(current);return;}
            if(value){options["切回时启用"]=active;active=false;StopChanges();elapsed.Reset();}
            else if(Enabled("切回时启用") && runtime!=null && runtime.CanControl){active=true;elapsed.Restart();}
            options["仅管理 AI"]=value;
            options["已开启优化"]=active;SaveOptions();
            Navigate(current);Sample();
        }
        void QuickOptimize()
        {
            if(OnlyAi){Info("请先在连接设置中切回完整模式。");return;}
            if(runtime==null && !testing){OpenChild(5);Info("请先选好直播伴侣启动器。");return;}
            if(!testing && (!runtime.CanControl || runtime.Build!=MateConfig.Supported)){Info("这个版本目前只能查看，未做更改。");return;}
            if(!testing && !Confirm("启用主程序和后台节能，游戏时收起伴侣，切出后自动展开。内存紧张时只按已选范围清理。\n\n不会改画质、直播保障、开机启动、场景或伴侣功能。"))return;
            foreach(var item in Master.Concat(Helpers))options[item[0]]=true;
            options[MemoryPolicy.Dynamic]=true;
            options[HideInGame]=options[ShowAfterGame]=true;
            automatic=restore=lower=true;
            windowDraft=null;
            if(!active){active=true;elapsed.Restart();}
            options["已开启优化"]=true;
            SaveOptions();Navigate(0);Sample();
            Info("已开启。进入游戏或收起伴侣后，符合条件的项目会自动生效。");
        }
        TextBlock OverviewItem(string title,int page)
        {
            var text=Label("",14,false,muted);
            var wrap=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            wrap.Children.Add(Label(title,16,true));
            text.Margin=new Thickness(0,6,6,0);wrap.Children.Add(text);
            var line=new DockPanel{Margin=new Thickness(3,11,3,11)};
            var button=Btn((page==7?"调整":page==14?"管理游戏":page==16?"查看状态":"查看详情")+"  ›",()=>OpenChild(page));button.MinWidth=102;
            System.Windows.Automation.AutomationProperties.SetName(button,"查看"+title);
            DockPanel.SetDock(button,Dock.Right);line.Children.Add(button);line.Children.Add(wrap);
            body.Children.Add(new Border{BorderBrush=rule,BorderThickness=new Thickness(0,0,0,1),Child=line});
            return text;
        }
        void RunPage()
        {
            Heading("直播助手","一键优化会调整后台任务和游戏时的窗口，不改直播画质、声音或推流设置。");
            var summary=new DockPanel();
            runDefault=Btn("一键优化",QuickOptimize,true);
            DockPanel.SetDock(runDefault,Dock.Right);
            summary.Children.Add(runDefault);
            overview=Label("",17,true);overview.Margin=new Thickness(0,0,13,0);
            summary.Children.Add(overview);
            body.Children.Add(new Border{Background=B("#ECEAE5"),CornerRadius=new CornerRadius(12),
                Padding=new Thickness(19,15,18,15),Child=summary});
            homeMaster=OverviewItem("主程序优化",7);homeGame=OverviewItem("游戏识别",14);
            homeAi=OverviewItem("伴侣 AI",16);homeVideo=OverviewItem("直播详情",15);
            windowButton=Btn("收起伴侣",WindowCommand);
            Actions(windowButton,Btn("伴侣进程",()=>OpenChild(13)),Btn("切换轻量托盘",LightTray),Btn("更多设置",()=>OpenChild(5)));
            Info("设置好后，最小化窗口就能在托盘里继续运行。");
        }
        void PerformancePage(bool background)
        {
            switches.Clear();
            Heading(background?"后台进程":"主程序优化",background?"电脑忙时，先让游戏和直播运行。礼物和弹窗可能晚一点显示。":"想让游戏更流畅，可以先试「主界面节能」和「让游戏优先使用显卡」。");
            performanceStatus=Label("",14,false,muted);
            performanceStatus.Margin=new Thickness(0,0,0,8);body.Children.Add(performanceStatus);
            foreach(var item in background?Helpers:Master)
            {
                string key=item[0];
                var box=Switch(key,Enabled(key),value=>{
                    options[key]=value;
                    lower=Enabled(TaskSchedulerEngine.Hardware);SaveOptions();
                    if(!testing)Sample();else Refresh();
                    Info(active?"选择已保存。":"选择已保存，开启优化后生效。");
                });
                var right=new StackPanel{HorizontalAlignment=HorizontalAlignment.Right};
                var state=Label("",12,false,muted);state.TextAlignment=TextAlignment.Right;state.MaxWidth=126;
                box.HorizontalAlignment=HorizontalAlignment.Right;
                right.Children.Add(box);right.Children.Add(state);switches[key]=state;
                Row(key,item[1],right);
            }
            Actions(Btn("伴侣进程",()=>OpenChild(13)),background?Btn("AI 状态",()=>OpenChild(16)):Btn("内存管理",()=>OpenChild(8)));
            Info("这里的开关自动保存。暂停或退出后会撤销临时调整。");
        }
        string StatusFor(string key)
        {
            if(!Enabled(key))return "";
            if(!active)return "已选，暂未启用";
            if(last==null || !last.Running)return "等待伴侣";
            if(runtime==null || runtime.Build!=MateConfig.Supported)return "当前版本只读";
            if(key==MemoryPolicy.Main)return memoryPolicy.Status;
            string status;
            return scheduler.Status.TryGetValue(key,out status)?status:"等待确认";
        }
        void ProcessPage()
        {
            Heading("伴侣进程","只统计当前直播伴侣及其子进程。这里显示的是各进程申请的私有内存。");
            processLabels=Label("",15);
            processLabels.LineHeight=30;
            body.Children.Add(processLabels);
            Actions(Btn("刷新",Sample),Btn("查看 AI 状态",()=>OpenChild(16)));
        }
        static string RoleText(string value)
        {
            switch(value)
            {
                case "main":return "主程序";case "mainUi":return "主界面";case "ai":return "AI 识别";
                case "hardware":return "硬件检测";case "preview":return "预览";case "popup":return "弹窗";
                case "game":return "互动游戏";case "revenue":return "礼物";case "link":return "连麦";
                case "live":return "直播服务";case "media":return "音视频服务";default:return "其他任务";
            }
        }
        void RefreshTools()
        {
            var s=last;
            bool running=s!=null && s.Running;
            launch.Content=running?"伴侣已打开":"启动伴侣";launch.IsEnabled=!running && !LaunchPending();
            if(current==0)
            {
                overview.Text=OnlyAi?"只管理伴侣 AI":runtime==null?"请先连接直播伴侣":!active?"优化已暂停":!running?"已开启，等待伴侣启动":s.Live!=null && s.Live.IsLive?"正在直播":"伴侣已连接";
                runDefault.IsEnabled=!OnlyAi;
                homeMaster.Text=Master.Count(x=>Enabled(x[0]))+" / 5 项已选　"+(!active?"暂停中":!running?"等待伴侣启动":scheduler.AppliedCount>0?"已调整 "+scheduler.AppliedCount+" 个任务":"等待可调整的任务");
                homeGame.Text=GameSummary();homeAi.Text=AiSummary();
                string video=QualitySummary();
                homeVideo.Text=(running && s.Live!=null?s.Live.BroadcastText+"　":"")+video;
                windowButton.Content=running && s.Minimized?"展开伴侣":"收起伴侣";
                windowButton.IsEnabled=running && runtime!=null && runtime.CanControl && s.HasWindow;
            }
            if(current==7 || current==20)
            {
                performanceStatus.Text=OnlyAi?"仅管理伴侣 AI，其他优化已暂停。":!active?"优化已暂停。点击左侧圆形按钮开启。":!running?"已开启，等待直播伴侣启动。":"已开启　"+s.Status;
                foreach(var pair in switches)
                {
                    string status=StatusFor(pair.Key);
                    pair.Value.Text=status;pair.Value.Visibility=String.IsNullOrEmpty(status)?Visibility.Collapsed:Visibility.Visible;
                }
            }
            if(current==13)
            {
                var frame=runtime==null?null:runtime.LastFrame;
                if(frame==null || !running)processLabels.Text="伴侣还没打开。启动后，这里会列出它正在运行的任务。";
                else
                {
                    var roles=runtime.Roles;
                    processLabels.Text="正在运行 "+frame.Processes.Count+" 个进程\n"+String.Join("\n",frame.Processes.Values.OrderByDescending(p=>p.PrivateBytes).Select(p=>{
                        string role;roles.TryGetValue(p.Pid,out role);
                        return RoleText(role)+"　"+Path.GetFileName(p.Path)+"　"+p.Pid+"　"+(p.PrivateBytes<0?"—":(p.PrivateBytes/1048576d).ToString("0.0")+" MB");}));
                }
            }
            if(current==9)UpdateGuardPage();
            if(current==8||current==21)RefreshMemory();
            if(current==16)RefreshAi();
            if(current==15||current==17)RefreshLive(s);
        }
        void Usage()
        {
            Heading("使用说明","想先试效果，点首页的「一键优化」。想自己选，直接点左边的栏目。");
            Row("什么时候生效","主程序、后台和内存开关自动保存。窗口、直播保障和直播设置要点「应用」。");
            Row("改画面前先看声音","隐藏的视频、摄像头可能还在播放声音。清理素材前，先确认这些声音还要不要保留。");
            Row("伴侣还开着怎么办","确认等待保存后，从系统托盘退出直播伴侣。插件会等约 12 秒再核对文件，内容有变化就停止。");
            Row("怎样撤销","暂停会恢复临时调整。改过画质、素材或伴侣功能，去「备份与还原」选对应记录。");
            Row("快捷键","Ctrl + Shift + F10 收起或展开伴侣。Ctrl + Enter 应用当前页。Esc 或 Alt + 左方向键返回。");
            Row("什么时候用轻量托盘","只需要收起伴侣和降低硬件检测占用时使用。要用直播保障和全部优化，请保留完整模式。");
            Actions(Btn("连接设置",()=>OpenChild(5)),Btn("检查日志",()=>OpenChild(6)),Btn("还原设置",()=>OpenChild(4)));
        }
    }
}
