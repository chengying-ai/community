using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Chengying
{
    // 仅使用该构建本身识别的启动参数，不修改客户端、模型文件或已在运行的进程。
    internal static class MateRecognition
    {
        internal const string Preference="限制伴侣 AI";
        internal const string Argument="disableMateAi";

        internal static bool Available(string build)
        {
            return String.Equals(build, MateConfig.Supported, StringComparison.Ordinal);
        }

        internal static ProcessStartInfo Prepare(string launcherPath,string build,bool limited)
        {
            if (String.IsNullOrWhiteSpace(launcherPath) || !Path.IsPathRooted(launcherPath) ||
                !String.Equals(Path.GetFileName(launcherPath),"直播伴侣 Launcher.exe",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请先在连接设置中选择直播伴侣启动器。");
            if(limited && !Available(build))
                throw new InvalidOperationException("这个版本还不能确认支持限制 AI。请先关闭限制，或选择已适配的直播伴侣。");
            var path=Path.GetFullPath(launcherPath);
            return new ProcessStartInfo(path) {
                UseShellExecute=false,
                WorkingDirectory=Path.GetDirectoryName(path),
                Arguments=limited?Argument:String.Empty
            };
        }

        static bool AlreadyRunning()
        {
            foreach (string name in new[]{"直播伴侣","直播伴侣 Launcher"})
            {
                var list=Process.GetProcessesByName(name);
                try
                {
                    if(list.Length!=0)return true;
                }
                finally { foreach(var p in list)p.Dispose(); }
            }
            return false;
        }

        internal static void Start(MateRuntime runtime,bool limit)
        {
            if(runtime==null)throw new InvalidOperationException("未找到直播伴侣。请先选择启动器。");
            if(AlreadyRunning())throw new InvalidOperationException("伴侣已经打开。要换启动方式，先从系统托盘退出伴侣，再从这里启动。");
            // 用户选择启动器后，伴侣可能已经升级。启动前再次核对签名和当前版本。
            using(var check=new MateRuntime(runtime.LauncherPath))
            {
                if(!String.Equals(check.Build,runtime.Build,StringComparison.Ordinal))
                    throw new InvalidOperationException("伴侣刚更新过，请重新选择启动器。");
                var start=Prepare(check.LauncherPath,check.Build,limit);
                using(var process=Process.Start(start))
                {
                    if(process==null)throw new IOException("未能启动伴侣，请重新选择启动器。");
                }
            }
        }

        internal sealed class Reading
        {
            public string Summary,Instruction,Video,Voice,Workers;
        }

        // 日志仅作最近一次活动的证据。无信号、参数已传入、没有独立进程都不等于功能已关闭。
        internal static Reading Describe(bool installed, bool supported, bool running, bool limited,
            bool? requested,IReadOnlyDictionary<int,string> roles,DateTime video,DateTime gift,DateTime now)
        {
            var r=new Reading();
            if(!installed || !running)
            {
                r.Summary=!installed?"未连接":limited?"下次启动时限制":"伴侣未启动";
                r.Instruction=!installed?"先选好直播伴侣启动器。":limited && !supported?
                    "此版本未适配限制 AI，请先关闭限制。":limited?
                    "从这里启动伴侣，开播后再看下方的识别记录。":"从这里启动伴侣，沿用伴侣自己的设置。";
                r.Video=r.Voice=r.Workers="等待伴侣";
                return r;
            }
            var recentVideo=Recent(video,now);
            var recentGift=Recent(gift,now);
            int count=roles==null?0:roles.Values.Count(x=>x=="ai");
            r.Video=recentVideo?"近期有画面识别":"暂未确认";
            r.Voice=recentGift?"近期有识别记录":"暂未确认";
            r.Workers=roles==null?"无法确认":count==0?"未发现独立程序":"已确认 "+count+" 个";
            if(recentVideo || recentGift || count>0)
            {
                r.Summary=recentVideo||recentGift?"发现识别活动":"发现 AI 程序";
                r.Instruction=limited?"仍能看到本机 AI 活动或程序。若刚开启限制，请退出伴侣后从这里重新启动。":
                    "下方只显示这台电脑上可确认的识别活动。";
            }
            else if(limited && requested==true)
            {
                r.Summary="已带限制参数启动";
                r.Instruction="伴侣已收到限制请求。还不能确定所有识别都已停止。";
            }
            else if(!limited && requested==true)
            {
                r.Summary="重启后恢复";
                r.Instruction="本次启动仍带有限制。要恢复默认设置，请退出伴侣后从这里重开。";
            }
            else if(limited && requested==false)
            {
                r.Summary="本次未带限制";
                r.Instruction="这次启动没有带上限制。请先退出伴侣再从这里启动。如果仍未生效，可能是启动器没有转交请求。";
            }
            else
            {
                r.Summary=limited?"限制待确认":"暂无识别记录";
                r.Instruction=limited?"还无法确认伴侣是否收到请求。开播后可再次查看。":"还没有可确认的识别记录。";
            }
            return r;
        }

        static bool Recent(DateTime stamp,DateTime now)
        {
            return stamp!=DateTime.MinValue && stamp<=now && now-stamp<=TimeSpan.FromSeconds(60);
        }
    }

    // 仅在 AI 状态页使用。送礼识别是主进程的业务事件，媒体服务不一定有相同记录。
    // 不收集识别文字或礼物内容，匹配的计数只代表日志尾段内的推理次数。
    internal sealed class GiftReadings
    {
        static readonly Regex Marker=new Regex(
            @"^\[(?<time>20[0-9]{2}-[0-9]{2}-[0-9]{2}T\d\d:\d\d:\d\d\.\d{3})(?:\.\d{1,8})?\][ \t]+\[INFO\][ \t]+<main>[ \t]+\[giftIntent\] llm output(?:[ \t]|\r?$)",
            RegexOptions.Multiline|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150));
        int pid;
        long born;
        DateTime next;
        public int Count {get;private set;}
        public DateTime LastUtc {get;private set;}

        internal void Poll(MateRuntime runtime,bool visible,DateTime now)
        {
            var frame=runtime==null?null:runtime.LastFrame;
            var owner=frame==null||frame.Window==null?null:frame.Window.Process;
            if(owner==null||!MateRecognition.Available(runtime.Build)||owner.Born!=born||owner.Pid!=pid)
            {
                LastUtc=DateTime.MinValue;
                Count=0;
                next=DateTime.MinValue;
                if(owner==null || !MateRecognition.Available(runtime.Build))return;
                pid=owner.Pid;born=owner.Born;
            }
            if(!visible||now<next)return;
            next=now.AddSeconds(12);
            try
            {
                Count=0;LastUtc=DateTime.MinValue;
                if(!runtime.IsVerified(owner))return;
                string directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"webcast_mate","biz-logs");
                Read(directory,DateTime.FromFileTimeUtc(owner.Born),now);
            }
            catch(IOException){}
            catch(UnauthorizedAccessException){}
            catch(System.Security.SecurityException){}
            catch(ArgumentException){}
            catch(RegexMatchTimeoutException){Count=0;LastUtc=DateTime.MinValue;}
        }

        internal void Read(string directory,DateTime start,DateTime now)
        {
            LastUtc=DateTime.MinValue;Count=0;
            if(!Directory.Exists(directory)||(File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)return;
            string only=null;
            foreach(var file in Directory.EnumerateFiles(directory,"20*.log"))
            {
                DateTime stamp;
                if(!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file),"yyyy-MM-dd-HH-mm-ss",
                    CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal|DateTimeStyles.AdjustToUniversal,out stamp)||
                    stamp<start.AddSeconds(-1)||stamp>start.AddMinutes(2)||stamp>now)continue;
                if(only!=null)return;
                only=file;
            }
            if(only==null||(File.GetAttributes(only)&FileAttributes.ReparsePoint)!=0)return;
            using(var input=new FileStream(only,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            {
                long length=input.Length;
                long offset=Math.Max(length-196608,0);
                input.Position=offset;
                var buffer=new byte[(int)(length-offset)];
                int read=input.Read(buffer,0,buffer.Length);
                int first=offset==0?0:Array.IndexOf(buffer,(byte)10,0,read)+1;
                if(offset!=0&&first==0)return;
                var text=Encoding.UTF8.GetString(buffer,first,read-first).TrimStart('\uFEFF');
                foreach(Match match in Marker.Matches(text))
                {
                    DateTime stamp;
                    if(!DateTime.TryParseExact(match.Groups["time"].Value,"yyyy-MM-dd'T'HH:mm:ss.fff",
                        CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal|DateTimeStyles.AdjustToUniversal,out stamp)||
                        stamp<start||stamp>now)continue;
                    Count++;
                    if(stamp>LastUtc)LastUtc=stamp;
                }
            }
        }
    }
}
