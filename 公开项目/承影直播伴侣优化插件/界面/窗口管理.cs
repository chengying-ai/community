using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        const string HideAtLive="直播时自动收起伴侣", HideInGame="进入游戏时收起伴侣",
            ShowAfterGame="切出游戏时展开伴侣", HideDesk="游戏时收起助手", LoginStart="开机启动";
        readonly GameSources gameSources=new GameSources();
        readonly Stopwatch windowClock=Stopwatch.StartNew();
        readonly DispatcherTimer windowPulse=new DispatcherTimer();
        WindowTiming windowTiming=new WindowTiming();
        MateWindow autoWindow;
        Dictionary<string,bool> windowDraft;
        TextBlock gameLine,windowLine;
        string knownGame="",priorGame="",foundBy="",gameScan="";
        long priorUntil;
        bool pulseConfigured, windowsRunning;

        bool Choice(string key)
        {
            bool value;
            return options.TryGetValue(key,out value)?value:key==ShowAfterGame;
        }

        void LoadGames(string names)
        {
            gameSources.Load(names,game);
            game=gameSources.Manual.FirstOrDefault()??"";
            automatic=Choice(HideInGame);restore=Choice(ShowAfterGame);
        }
        string GameListText(){return gameSources.Text();}

        string GameSummary()
        {
            if(knownGame!="")return "当前游戏　"+knownGame;
            long ms=priorUntil-windowClock.ElapsedMilliseconds;
            if(ms>0)return "已切出游戏，"+((ms+999)/1000)+" 秒内暂停清理内存";
            return "尚未进入游戏";
        }
        void GameStatus()
        {
            if(current==14 && gameLine!=null)
                gameLine.Text=GameSummary()+(knownGame!=""?"（"+foundBy+"）":priorGame==""?"":"\n上次识别　"+priorGame);
            if(current==18 && windowLine!=null)
                windowLine.Text=OnlyAi?"当前只管理 AI，窗口设置暂不生效。":!active?"优化已暂停。开启后才会自动收起窗口。":GameSummary();
        }

        void SetDeadline(int ms)
        {
            windowPulse.Stop();
            if(testing || !active || ms<=0)return;
            if(!pulseConfigured)
            {
                pulseConfigured=true;
                windowPulse.Tick+=(s,e)=>{windowPulse.Stop();if(active && runtime!=null)Sample();};
            }
            windowPulse.Interval=TimeSpan.FromMilliseconds(Math.Max(40,ms));
            windowPulse.Start();
        }

        void WindowStop()
        {
            windowPulse.Stop();
            if(autoWindow!=null && runtime!=null && runtime.WindowOwned)
                runtime.TryAutoShow(autoWindow,false);
            autoWindow=null;
            windowsRunning=false;
            windowTiming=new WindowTiming();
        }

        void WindowTick()
        {
            if(testing)return;
            var frame=runtime==null?null:runtime.LastFrame;
            if(last==null || frame==null){ WindowStop(); return; }
            long now=windowClock.ElapsedMilliseconds;
            var live=last.Live;
            if(frame.ForegroundKnown)
            {
                string source=gameSources.Identify(frame.ForegroundPid,frame.ForegroundExe,
                    live==null?0:live.CapturedGamePid,live==null?DateTime.MinValue:live.CapturedGameUtc);
                string candidate=source.Length>0?frame.ForegroundExe:"";
                if(!String.Equals(knownGame,candidate,StringComparison.OrdinalIgnoreCase) && knownGame!="")
                {
                    priorGame=knownGame;
                    priorUntil=now+10000;
                }
                knownGame=candidate;
                foundBy=source;
            }
            frame.Game=last.GameForeground=knownGame!="";
            GameStatus();
            if(!active || OnlyAi || !runtime.CanControl || runtime.Build!=MateConfig.Supported)
            {
                if(windowsRunning)WindowStop();
                return;
            }
            windowsRunning=true;
            var win=frame.Window;
            if(autoWindow!=null)
            {
                if(win!=null && !win.Matches(autoWindow) || !runtime.WindowOwned && !last.Running)
                {
                    autoWindow=null;windowTiming.ClearOwner();
                }
                else if(win!=null && (!win.Iconic || !runtime.WindowOwned))
                {
                    // 用户已经手动展开窗口，直到下次进入游戏前不再抢回。
                    windowTiming.ManualOpen();autoWindow=null;
                }
            }
            bool appIsFront=frame.ForegroundKnown && frame.Processes.ContainsKey(frame.ForegroundPid);
            var request=windowTiming.Evaluate(now,frame.ForegroundKnown,last.GameForeground,appIsFront,
                live!=null&&live.BroadcastKnown,live!=null&&live.IsLive,
                Choice(HideInGame),Choice(HideAtLive),Choice(ShowAfterGame),Choice(HideDesk),
                win!=null,win!=null&&win.Iconic);
            if(request!=WindowRequest.None && win!=null)
            {
                bool hide=request!=WindowRequest.Expand;
                if(runtime.TryAutoShow(win,hide))
                {
                    windowTiming.Mark(request);
                    autoWindow=hide?win:null;
                    last.Status=hide?"已请求收起直播伴侣。":"已请求展开直播伴侣。";
                }
                else
                {
                    if(hide)windowTiming.ManualOpen();
                    last.Status="暂时无法调整伴侣窗口，请检查它是否仍在运行。";
                }
            }
            if(windowTiming.HideAssistant && !choosingClose && TrayReady && IsVisible && !working && !CaptureBusy && !IsActive &&
                !OwnedWindows.Cast<Window>().Any(w=>w.IsVisible))
                WindowState=WindowState.Minimized;
            SetDeadline(windowTiming.Delay);
        }

        void ApplyWindowChoices(bool startupAvailable,bool startupWasOn)
        {
            var old=new Dictionary<string,bool>(options);
            bool startupChanged=startupAvailable && startupWasOn!=windowDraft[LoginStart];
            if(startupChanged && !testing)LoginShortcut.Set(windowDraft[LoginStart]);
            try
            {
                foreach(var pair in windowDraft)
                    if(pair.Key!=LoginStart || startupAvailable)options[pair.Key]=pair.Value;
                SaveOptions();
            }
            catch
            {
                options.Clear();foreach(var pair in old)options[pair.Key]=pair.Value;
                if(startupChanged && !testing)LoginShortcut.Set(startupWasOn);
                throw;
            }
            automatic=Choice(HideInGame);restore=Choice(ShowAfterGame);
            windowDraft=null;Navigate(18);
            if(!testing)Sample();
            Info(active?"窗口设置已应用。":"窗口设置已保存。开启优化后自动收起才会生效。");
        }

        void WindowPage()
        {
            Heading("窗口与游戏","决定什么时候收起直播伴侣、什么时候再展开。");
            bool startupAvailable=true, startupWasOn=false;
            string startupText="登录 Windows 后，插件直接进系统托盘。";
            try { startupWasOn=testing?Choice(LoginStart):LoginShortcut.State(); }
            catch(Exception ex){startupAvailable=false;startupText="无法核对启动项。"+ex.Message;}
            if(windowDraft==null)
            {
                windowDraft=new Dictionary<string,bool>();
                foreach(var key in new[]{HideAtLive,HideInGame,ShowAfterGame,HideDesk})windowDraft[key]=Choice(key);
                windowDraft[LoginStart]=startupWasOn;
            }
            windowLine=Label("",14,false,muted);
            body.Children.Add(windowLine);
            GameStatus();
            Row("直播时自动收起伴侣","开播后切到别的窗口，等 5 秒收起伴侣，直播继续。",Switch(HideAtLive,windowDraft[HideAtLive],b=>windowDraft[HideAtLive]=b));
            Row("进入游戏时收起伴侣","进入游戏 2 秒后收起，没开播也能用。",Switch(HideInGame,windowDraft[HideInGame],b=>windowDraft[HideInGame]=b));
            Row("切出游戏时展开伴侣","切出 5 秒后展开。你自己收起的窗口不会被打开。",Switch(ShowAfterGame,windowDraft[ShowAfterGame],b=>windowDraft[ShowAfterGame]=b));
            Row("游戏时收起插件","进入游戏 5 秒后，插件缩到系统托盘。双击图标可打开。",Switch(HideDesk,windowDraft[HideDesk],b=>windowDraft[HideDesk]=b));
            var boot=Switch(LoginStart,windowDraft[LoginStart],b=>windowDraft[LoginStart]=b);
            boot.IsEnabled=startupAvailable;
            Row(LoginStart,startupText,boot);
            Actions(Btn("应用",()=>ApplyWindowChoices(startupAvailable,startupWasOn),true),
                Btn("游戏识别",()=>OpenChild(14)),Btn("撤销未保存的更改",()=>{windowDraft=null;Navigate(18);}));
            Help("如果同时开启直播和游戏收起，切出游戏后仍符合直播收起条件时，伴侣会保持收起。");
        }

        void ReadGameScene()
        {
            gameSources.ClearScene();
            if(testing)return;
            try
            {
                string path=MateFolder(@"WBStore\sourceStore.json");
                if(String.IsNullOrEmpty(path)){gameScan="未找到伴侣场景，仍可识别常见游戏和手动添加的游戏。";return;}
                var file=new ConfigSource(path);
                int count=gameSources.ReadScene(file.Root);
                gameScan=count>0?"当前场景中有 "+count+" 个游戏程序。":"当前场景没有可识别的游戏。";
            }
            catch(Exception){gameScan="暂时读不到伴侣场景，手动添加的游戏仍可识别。";}
        }
        void EditGames(string selectedFile,bool removeGame)
        {
            if(String.IsNullOrEmpty(selectedFile))return;
            string original=gameSources.Text(), before=game;
            if(removeGame)gameSources.Manual.Remove(selectedFile);
            else if(!gameSources.Add(selectedFile)){Info("请选择游戏主程序。启动器、辅助程序和重复项目不能添加，最多可添加 128 个。");return;}
            game=removeGame?(gameSources.Manual.FirstOrDefault()??""):GameSources.ValidName(selectedFile);
            try { SavePrefs(); }
            catch { game=before;gameSources.Load(original,before);throw; }
            Navigate(14);
            if(!testing)Sample();
            Info(removeGame?"已从手动名单移除。常见游戏仍会自动识别。":"已添加 "+game+"。进入游戏后自动识别。");
        }

        void GamePage()
        {
            Heading("游戏识别","常见游戏不用添加。没识别到时，选择真正运行游戏的程序，不要选启动器。");
            gameLine=Label("",15,true);
            body.Children.Add(gameLine);
            GameStatus();
            Actions(Btn("添加游戏",()=>EditGames(Pick("选择游戏主程序","游戏主程序|*.exe"),false),true),
                Btn("重新识别",()=>{ReadGameScene();Navigate(14);if(!testing)Sample();}));
            if(gameScan=="")ReadGameScene();
            if(gameScan!="")Help(gameScan);
            Help("可以自动识别 "+GameSources.KnownCount+" 个常见游戏程序，也会检查伴侣采集记录、当前场景、游戏窗口和安装目录。切换场景后可点「重新识别」。");
            if(gameSources.Manual.Count==0)Row("尚未手动添加游戏","只保存文件名，不启动游戏。",null,0,true);
            foreach(var file in gameSources.Manual)
            {
                string name=file;
                Row(name,"手动添加",Btn("移除",()=>EditGames(name,true)),0);
            }
        }
    }
}
