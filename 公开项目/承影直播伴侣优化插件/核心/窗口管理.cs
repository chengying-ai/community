using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Chengying
{
    // 文件名仅用来判断游戏是否在前台。不会对游戏进程发送窗口命令或调整优先级。
    internal sealed class GameSources
    {
        static readonly StringComparer Eq=StringComparer.OrdinalIgnoreCase;
        static readonly HashSet<string> BuiltIn=new HashSet<string>(new[]{
            "narakabladepoint.exe", "deltaforceclient-win64-shipping.exe", "deltaforceclient.exe",
            "tslgame.exe", "cs2.exe", "valorant-win64-shipping.exe", "r5apex.exe", "r5apex_dx12.exe",
            "overwatch.exe", "crossfire.exe", "league of legends.exe", "fortniteclient-win64-shipping.exe",
            "rainbowsix.exe", "marvel-win64-shipping.exe", "marvelrivals_win64_shipping.exe",
            "cod.exe", "cod22-cod.exe", "bf6.exe", "arena_breakout_infinite.exe", "u3game.exe",
            "escapefromtarkov.exe", "dota2.exe", "gta5_enhanced.exe", "gta5.exe", "battlefield.exe",
            "pioneergame-win64-shipping.exe"
        }, Eq);
        static readonly HashSet<string> Excluded=new HashSet<string>(new[]{
            "explorer.exe","applicationframehost.exe","shellexperiencehost.exe","searchhost.exe",
            "taskmgr.exe","steam.exe","steamwebhelper.exe","gamebar.exe","gamebarftserver.exe",
            "wegame.exe","discord.exe","epicgameslauncher.exe","chrome.exe","msedge.exe","firefox.exe",
            "brave.exe","opera.exe","vivaldi.exe","iexplore.exe","obs64.exe","obs32.exe",
            "mediasdk_server.exe","apex live.exe","vlc.exe","mpv.exe","steamdeck.exe","startgame.exe",
            "neacclient.exe","unity.exe","unrealeditor.exe","java.exe","cmd.exe","powershell.exe","pwsh.exe",
            "承影直播伴侣优化插件.exe","承影轻量托盘.exe","直播伴侣 Launcher.exe","直播伴侣.exe"
        }, Eq);
        static readonly HashSet<string> Classes=new HashSet<string>(new[]{
            "UnrealWindow","UnrealWindowClass","UnityWndClass","SDL_app","SDLWindowClass"
        },Eq);
        static readonly string[] Folders={@"\steamapps\common\",@"\xboxgames\",@"\wegameapps\",@"\epic games\",@"\binaries\win64\"};
        internal readonly List<string> Manual=new List<string>();
        readonly HashSet<string> scene=new HashSet<string>(Eq);

        internal static string ValidName(string file)
        {
            if(String.IsNullOrWhiteSpace(file) || !file.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return "";
            string name=MateRuntime.GameName(file);
            if(name.Length<=4 || name.Length>255 || Excluded.Contains(name))return "";
            if(new[]{"launcher.exe","updater.exe","crashhandler.exe","crashreportclient.exe","helper.exe",
                "anticheat.exe","uninstaller.exe"}.Any(s=>name.EndsWith(s,StringComparison.OrdinalIgnoreCase)))return "";
            return name;
        }

        internal bool Add(string file)
        {
            string n=ValidName(file);
            if(n.Length==0 || Manual.Count>=128 || Manual.Contains(n,Eq))return false;
            Manual.Add(n);
            return true;
        }
        internal void Load(string files,string preferred)
        {
            Manual.Clear();
            Add(preferred);
            foreach(var n in (files??"").Split('|'))Add(n);
        }
        internal string Text(){return String.Join("|",Manual);}
        internal static int KnownCount {get{return BuiltIn.Count;}}
        internal void ClearScene(){scene.Clear();}
        static string Str(JsonPart node,string key)
        {
            var val=node==null?null:node[key];return val!=null&&val.Kind=='"'?val.Value:"";
        }
        internal int ReadScene(JsonPart root)
        {
            scene.Clear();
            var sources=root["sourceStore"]??root;
            var all=sources["sceneSource"];
            string id=Str(sources,"currentScene");
            if(all==null||id==""||all[id]==null||all[id]["data"]==null)return 0;
            foreach(var entry in all[id]["data"].Children)
            {
                if(Str(entry,"type")!="game" || (entry["visible"]!=null && entry["visible"].Kind=='f'))continue;
                var payload=entry["payload"];
                if(payload==null||(payload["minigame"]!=null && payload["minigame"].Kind=='t'))continue;
                string exe=ValidName(Str(payload,"exe"));
                if(exe!="")scene.Add(exe);
                var items=payload["windowInfos"];
                if(items!=null && items.Kind=='[')foreach(var win in items.Children)
                {
                    string other=ValidName(Str(win,"executable"));if(other!="")scene.Add(other);
                }
            }
            return scene.Count;
        }

        internal string Detect(string name,bool captured,string path,string windowClass)
        {
            name=ValidName(name);
            if(name=="")return "";
            if(Manual.Contains(name,Eq))return "手动添加";
            if(captured)return "伴侣正在采集";
            if(BuiltIn.Contains(name))return "常见游戏";
            if(scene.Contains(name))return "当前场景";
            if(Classes.Contains(windowClass??"") && !String.IsNullOrEmpty(path) &&
               Eq.Equals(name,ValidName(path)) &&
               (Folders.Any(x=>path.IndexOf(x,StringComparison.OrdinalIgnoreCase)>=0) ||
                name.EndsWith("-Win64-Shipping.exe",StringComparison.OrdinalIgnoreCase)))
                return "游戏窗口和安装目录";
            return "";
        }

        [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassNameW(IntPtr hwnd,StringBuilder text,int max);
        [DllImport("kernel32.dll")]static extern Microsoft.Win32.SafeHandles.SafeFileHandle OpenProcess(uint rights,bool inherit,int pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool QueryFullProcessImageNameW(Microsoft.Win32.SafeHandles.SafeFileHandle p,uint flags,StringBuilder buffer,ref int size);
        [DllImport("kernel32.dll")]static extern bool GetProcessTimes(Microsoft.Win32.SafeHandles.SafeFileHandle p,out long born,out long exit,out long kernel,out long user);

        // 只查询当前窗口，采集日志中的 PID 必须对应当时已经启动的同一程序。
        internal string Identify(int pid,string name,int capturePid,DateTime captureUtc)
        {
            if(ValidName(name)=="")return "";
            string direct=Detect(name,false,null,null);
            if(direct!="")return direct;
            var fg=GetForegroundWindow();
            int current;
            if(fg==IntPtr.Zero || GetWindowThreadProcessId(fg,out current)==0 || current!=pid)return "";
            var cls=new StringBuilder(128);GetClassNameW(fg,cls,cls.Capacity);
            bool checkCapture=pid==capturePid && captureUtc>new DateTime(2000,1,1);
            if(!checkCapture&&!Classes.Contains(cls.ToString()))return "";
            using(var proc=OpenProcess(0x1000,false,pid))
            {
                if(proc.IsInvalid)return "";
                var text=new StringBuilder(2048);
                int size=text.Capacity;
                if(!QueryFullProcessImageNameW(proc,0,text,ref size) || !Eq.Equals(name,ValidName(text.ToString())) ||
                    GetForegroundWindow()!=fg)return "";
                long start,end,kernel,user;
                bool matched=checkCapture && GetProcessTimes(proc,out start,out end,out kernel,out user) &&
                    start<=captureUtc.ToUniversalTime().ToFileTimeUtc();
                return Detect(name,matched,text.ToString(),cls.ToString());
            }
        }
    }

    internal enum WindowRequest { None, HideGame, HideLive, Expand }
    internal sealed class WindowTiming
    {
        internal long GameAt=-1, AwayAt=-1, ExitAt=-1;
        internal bool GameForeground, SkipGame, SkipLive, AssistantHandled, OwnGame, OwnLive;
        internal int Delay;
        internal bool HideAssistant;
        internal void ManualOpen()
        {
            SkipGame=GameForeground;
            SkipLive=AwayAt>=0;
            OwnGame=OwnLive=false;
        }
        internal void ClearOwner(){OwnGame=OwnLive=false;}
        internal void Mark(WindowRequest request)
        {
            if(request==WindowRequest.HideGame)OwnGame=true;
            if(request==WindowRequest.HideLive)OwnLive=true;
            if(request==WindowRequest.Expand)ClearOwner();
        }
        bool Ready(long start,long now,int ms)
        {
            if(start<0)return false;
            long left=ms-(now-start);
            if(left<=0)return true;
            if(Delay==0||left<Delay)Delay=(int)left;
            return false;
        }
        internal WindowRequest Evaluate(long now,bool frontKnown,bool game,bool mateFront,bool liveKnown,bool live,
            bool byGame,bool byLive,bool restore,bool hideAssistant,bool available,bool minimized)
        {
            Delay=0; HideAssistant=false;
            if(!frontKnown)
            {
                // 不把全屏切换时短暂丢失的前台判断成离开游戏。
                GameAt=AwayAt=ExitAt=-1;return WindowRequest.None;
            }
            if(game)
            {
                if(GameAt<0)GameAt=now;
                ExitAt=-1;
            }
            else
            {
                if(GameForeground||((OwnGame||OwnLive)&&ExitAt<0))ExitAt=now;
                GameAt=-1;SkipGame=false;AssistantHandled=false;
            }
            GameForeground=game;
            if(mateFront || !byLive || (liveKnown&&!live)){AwayAt=-1;SkipLive=false;}
            else if(!liveKnown)AwayAt=-1;
            else if(AwayAt<0)AwayAt=now;
            if(game&&hideAssistant&&!AssistantHandled&&Ready(GameAt,now,5000))
            {
                HideAssistant=true;AssistantHandled=true;
            }
            if(!available)return WindowRequest.None;
            bool liveTarget=liveKnown && live && byLive && !mateFront;
            if(minimized)
            {
                if(!OwnLive && !OwnGame)return WindowRequest.None;
                if((OwnLive&&byLive&&!liveKnown) || liveTarget || (game&&byGame))return WindowRequest.None;
                if(OwnGame && byGame && (!restore || !Ready(ExitAt,now,5000)))return WindowRequest.None;
                return WindowRequest.Expand;
            }
            if(byGame && game && !SkipGame && Ready(GameAt,now,2000)) return WindowRequest.HideGame;
            if(liveTarget && !SkipLive && Ready(AwayAt,now,5000))return WindowRequest.HideLive;
            return WindowRequest.None;
        }
    }

    // 仅对当前 Windows 用户的专用快捷方式操作。不开启时从不自动创建。
    internal static class LoginShortcut
    {
        const string Marker="承影直播伴侣优化插件 · 登录后收起到托盘";
        static string Name
        {
            get
            {
                string dir=Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                if(String.IsNullOrEmpty(dir) || !Path.IsPathRooted(dir) || !Directory.Exists(dir))
                    throw new DirectoryNotFoundException("没有找到当前用户的启动文件夹。");
                return Path.Combine(dir,"承影直播伴侣优化插件.lnk");
            }
        }
        static object Invoke(object target,string method,BindingFlags flag,params object[] args)
        {
            return target.GetType().InvokeMember(method,flag,null,target,args);
        }
        static bool Manage(string path,bool create)
        {
            object shell=null,link=null;
            try
            {
                var type=Type.GetTypeFromProgID("WScript.Shell",true);
                shell=Activator.CreateInstance(type);
                link=Invoke(shell,"CreateShortcut",BindingFlags.InvokeMethod,path);
                if(!create)
                {
                    string existing=Convert.ToString(Invoke(link,"TargetPath",BindingFlags.GetProperty));
                    return Convert.ToString(Invoke(link,"Description",BindingFlags.GetProperty))==Marker &&
                        String.Equals(Invoke(link,"Arguments",BindingFlags.GetProperty) as string,"--tray",StringComparison.Ordinal) &&
                        String.Equals(existing,Assembly.GetExecutingAssembly().Location,StringComparison.OrdinalIgnoreCase);
                }
                string exe=Assembly.GetExecutingAssembly().Location;
                Invoke(link,"TargetPath",BindingFlags.SetProperty,exe);
                Invoke(link,"Arguments",BindingFlags.SetProperty,"--tray");
                Invoke(link,"Description",BindingFlags.SetProperty,Marker);
                Invoke(link,"WorkingDirectory",BindingFlags.SetProperty,Path.GetDirectoryName(exe));
                Invoke(link,"Save",BindingFlags.InvokeMethod);
                return true;
            }
            finally
            {
                if(link!=null && Marshal.IsComObject(link))Marshal.FinalReleaseComObject(link);
                if(shell!=null && Marshal.IsComObject(shell))Marshal.FinalReleaseComObject(shell);
            }
        }
        internal static bool State()
        {
            if(!File.Exists(Name))return false;
            if((File.GetAttributes(Name)&FileAttributes.ReparsePoint)!=0 || !Manage(Name,false))
                throw new IOException("启动文件夹内有同名快捷方式，请先核对旧版本。");
            return true;
        }
        internal static void Set(bool enable)
        {
            string target=Name;
            if(State()==enable)return;
            if(!enable){File.Delete(target);return;}
            string dir=Path.GetDirectoryName(target);
            if(!Path.IsPathRooted(target) || !Directory.Exists(dir))throw new DirectoryNotFoundException("没有找到当前用户的启动文件夹。");
            string temp=Path.Combine(dir,"承影临时启动项-"+Guid.NewGuid().ToString("N")+".lnk");
            try
            {
                Manage(temp,true);
                if(!Manage(temp,false))throw new IOException("启动快捷方式未通过核对。");
                File.Move(temp,target);
            }
            finally {if(File.Exists(temp))File.Delete(temp);}
        }
    }
}
