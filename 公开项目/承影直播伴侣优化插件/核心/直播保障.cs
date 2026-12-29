using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Chengying
{
    // 只接受由直播状态模块核实的当前媒体服务。未识别出线程职责时不猜测。
    public sealed class LiveGuard : IDisposable
    {
        internal const string Send="推流优先", Shield="网络波动保护", Audio="声音优先", Picture="画面优先";
        internal static readonly string[] Keys={Send,Shield,Audio,Picture};
        readonly Dictionary<string,string> status=new Dictionary<string,string>();
        public IReadOnlyDictionary<string,string> Status { get { return status; } }
        public string Summary { get; private set; }
        public bool PressureProtection { get; private set; }
        public int AppliedCount { get { return held.Count; } }
        readonly Dictionary<string,IGuardLease> held=new Dictionary<string,IGuardLease>();
        readonly QueuePolicy qos=new QueuePolicy();
        bool disposed;
        public LiveGuard(){ClearStatus("未开启");}
        void ClearStatus(string reason)
        {
            Summary=reason;
            foreach(var key in Keys) status[key]=reason;
            PressureProtection=false;
        }
        static bool On(IDictionary<string,bool> options,string key)
        {
            bool b;return options!=null && options.TryGetValue(key,out b) && b;
        }
        internal static bool CanManage(TrackedProcess p,int pid,long born,DateTime stamp,DateTime now)
        {
            return p!=null && pid>0 && p.Pid==pid && p.Born==born && born>0 && born<=now.ToFileTimeUtc() && !String.IsNullOrEmpty(p.Path) &&
                stamp.Kind==DateTimeKind.Utc && stamp<=now && (now-stamp).TotalSeconds<=45 &&
                stamp>=DateTime.FromFileTimeUtc(born).AddSeconds(-1) &&
                String.Equals(Path.GetFileName(p.Path),"MediaSDK_Server.exe",StringComparison.OrdinalIgnoreCase);
        }
        internal static string Purpose(string name)
        {
            if(String.IsNullOrEmpty(name) || name.Length>96)return null;
            switch(name.ToLowerInvariant())
            {
                case "cdn_sender": case "mediasdk_rtmps_transport": case "rtmpsendthread": case "rtmp send":
                case "streamsendthread": case "rtmp_sender": case "sendrtmppacket": return Send;
                case "ms audio capture": case "wasapiinputsource": case "wasapicapture": case "audio capture":
                case "audioencoder": case "audioencoderthread": case "audio mixer": case "audio render":
                case "audiocapturethread": case "audiooutputthread": case "audiomixthread": return Audio;
                case "ms video capture": case "videoencoder": case "videoencoderthread": case "videorenderthread":
                case "video render": case "video capture": case "videoencodethread": case "videocapturethread":
                case "nvenc encoder": return Picture;
            }
            if(name.StartsWith("msvr-audio-",StringComparison.OrdinalIgnoreCase))return Audio;
            if(name.StartsWith("msvr-video-source-",StringComparison.OrdinalIgnoreCase))return Picture;
            return null;
        }

        internal void Reconcile(IEnumerable<IGuardLease> candidates)
        {
            var desired=new HashSet<string>();
            foreach(var lease in candidates)
            {
                if(!desired.Add(lease.Key)){lease.Dispose();continue;}
                IGuardLease old;
                if(held.TryGetValue(lease.Key,out old))
                {
                    if(old.StillMatches() && old.Target==lease.Target){lease.Dispose();continue;}
                    bool changedExternally=!old.StillMatches();
                    if(!old.Restore()){lease.Dispose();continue;}
                    held.Remove(old.Key);old.Dispose();
                    if(changedExternally){lease.Dispose();continue;}
                }
                if(lease.Take())held.Add(lease.Key,lease);
                else lease.Dispose();
            }
            foreach(var old in held.Values.Where(i=>!desired.Contains(i.Key)).ToList())
            {
                if(!old.Restore())continue;
                held.Remove(old.Key);
                old.Dispose();
            }
        }
        static string CountStatus(int n,bool gpu=false)
        {
            if(n==0)return gpu?"显卡已优先处理直播画面":"未找到可调的任务，保持原样";
            return "已优先处理 "+n+" 个任务"+(gpu?"，显卡也已优先":"");
        }
        internal void Tick(MateRuntime runtime, IDictionary<string,bool> options, LiveStatus live, bool gameForeground)
        {
            if(disposed)return;
            bool send=On(options,Send),shield=send && On(options,Shield),audio=On(options,Audio),video=On(options,Picture);
            if(!send && !audio && !video){Reset();return;}
            string wait="等待开播";
            try
            {
                TrackedProcess media=null;
                var frame=runtime==null?null:runtime.LastFrame;
                string role;
                bool current=runtime!=null && runtime.CanControl && frame!=null && live!=null &&
                    Object.ReferenceEquals(frame.Live,live) && live.IsLive &&
                    frame.Processes.TryGetValue(live.MediaPid,out media) &&
                    CanManage(media,live.MediaPid,live.MediaBorn,live.LastSignalUtc,DateTime.UtcNow) &&
                    runtime.Roles.TryGetValue(media.Pid,out role) && role=="media" && runtime.IsVerified(media);
                if(!current)
                {
                    if(live!=null && live.IsLive)wait="未确认当前推流程序，暂不调整";
                    StopActions();
                    ClearStatus(wait);
                    foreach(var k in Keys)if(!On(options,k))status[k]="未开启";
                    return;
                }
                PressureProtection=shield && live.Congested;
                bool picture=video && !gameForeground && frame.ForegroundKnown;
                var wanted=new HashSet<string>();
                if(send)wanted.Add(Send); if(audio)wanted.Add(Audio); if(picture)wanted.Add(Picture);
                Reconcile(GuardLease.Find(media,wanted,PressureProtection));
                string mark=qos.Set(send?media:null,live.RemoteIp,live.RemotePort);
                int sends=held.Values.Count(t=>t.Group==Send), voices=held.Values.Count(t=>t.Group==Audio);
                int pictures=held.Values.Count(t=>t.Group==Picture && !t.Gpu);
                status[Send]=!send?"未开启":(sends>0?"发送任务已优先。":"")+mark;
                status[Shield]=!send?"请先打开推流优先":!shield?"未开启":
                    PressureProtection?"检测到积压，暂缓清理内存":"已开启，等待网络波动";
                status[Audio]=audio?CountStatus(voices):"未开启";
                status[Picture]=!video?"未开启":gameForeground?"游戏在前台，暂时让给游戏":
                    !frame.ForegroundKnown?"等前台窗口稳定后再调整":CountStatus(pictures,held.Values.Any(t=>t.Gpu));
                Summary=PressureProtection?"网络波动中":held.Count>0?"正在保障直播":"已开播，按需调整";
            }
            catch(Exception)
            {
                StopActions();ClearStatus("暂时无法核实直播任务，已停止调整");
            }
        }
        void StopActions()
        {
            qos.Set(null,null,0);
            Reconcile(Enumerable.Empty<IGuardLease>());
        }
        public void Reset()
        {
            if(disposed)return;
            StopActions();ClearStatus(held.Count==0?"未开启":"正在还原临时调整");
        }
        public void Dispose()
        {
            if(disposed)return;
            Reset();qos.Dispose();
            foreach(var task in held.Values){task.Restore();task.Dispose();}
            held.Clear();disposed=true;
        }
    }

    internal interface IGuardLease : IDisposable
    {
        string Key {get;} string Group {get;} bool Gpu {get;} int Target {get;}
        bool Take(); bool StillMatches(); bool Restore();
    }

    // 句柄始终指向原线程/进程，退出时只恢复依然为本程序设置的值。
    internal sealed class GuardLease : IGuardLease
    {
        readonly SafeFileHandle handle;
        public string Key {get; private set;}
        public string Group {get; private set;}
        public bool Gpu {get; private set;}
        public int Target {get; private set;}
        int initial;
        GuardLease(SafeFileHandle h,string key,string group,bool gpu,int target)
        {handle=h;Key=key;Group=group;Gpu=gpu;Target=target;}
        bool Read(out int value)
        {
            value=Int32.MaxValue;
            if(WaitForSingleObject(handle,0)!=258)return false;
            if(Gpu)return D3DKMTGetProcessSchedulingPriorityClass(handle,out value)==0;
            value=GetThreadPriority(handle);return value!=Int32.MaxValue;
        }
        bool Write(int value)
        {
            return Gpu ? D3DKMTSetProcessSchedulingPriorityClass(handle,value)==0 : SetThreadPriority(handle,value);
        }
        public bool Take()
        {
            // 线程普通→高于普通；短时积压只对发送线程提高两档。GPU 只改普通→高于普通。
            try {return Read(out initial) && initial==(Gpu?2:0) && Write(Target);}
            catch(EntryPointNotFoundException){return false;}
        }
        public bool StillMatches(){int value;return Read(out value) && value==Target;}
        public bool Restore()
        {
            int value;
            if(!Read(out value))return WaitForSingleObject(handle,0)==0;
            return value!=Target || Write(initial);
        }
        public void Dispose(){handle.Dispose();}

        static GuardLease ThreadLease(int id,TrackedProcess p,HashSet<string> wanted,bool boost)
        {
            var h=OpenThread(0x100000|0x0040|0x0020,false,id);
            bool keep=false;
            IntPtr name=IntPtr.Zero;
            try
            {
                long born,end,kernel,user;
                if(h.IsInvalid || GetProcessIdOfThread(h)!=p.Pid ||
                    !GetThreadTimes(h,out born,out end,out kernel,out user) || born<p.Born ||
                    GetThreadDescription(h,out name)!=0 || name==IntPtr.Zero)return null;
                var group=LiveGuard.Purpose(Marshal.PtrToStringUni(name));
                if(group==null || !wanted.Contains(group))return null;
                keep=true;
                return new GuardLease(h,"t:"+id+":"+born,group,false,boost && group==LiveGuard.Send?2:1);
            }
            catch(EntryPointNotFoundException){return null;}
            finally {if(name!=IntPtr.Zero)LocalFree(name);if(!keep)h.Dispose();}
        }
        internal static IEnumerable<IGuardLease> Find(TrackedProcess media,HashSet<string> wanted,bool boost)
        {
            if(wanted.Count==0)yield break;
            // 确认过签名的媒体进程在本轮枚举期间保持打开，防止 PID 重用。
            using(var proc=OpenProcess(0x100000|0x1000,false,media.Pid))
            {
                long born,end,kernel,user;
                if(proc.IsInvalid || !GetProcessTimes(proc,out born,out end,out kernel,out user) ||
                    born!=media.Born || WaitForSingleObject(proc,0)!=258)yield break;
                using(var snap=CreateToolhelp32Snapshot(4,0))
                {
                    var row=new ThreadEntry{Size=(uint)Marshal.SizeOf(typeof(ThreadEntry))};
                    if(snap.IsInvalid || !Thread32First(snap,ref row))yield break;
                    do
                    {
                        if(row.Owner==media.Pid && WaitForSingleObject(proc,0)==258)
                        {
                            var candidate=ThreadLease(row.Id,media,wanted,boost);
                            if(candidate!=null)yield return candidate;
                        }
                    }while(Thread32Next(snap,ref row));
                }
                if(wanted.Contains(LiveGuard.Picture))
                {
                    var h=OpenProcess(0x100000|0x0400|0x0200,false,media.Pid);
                    if(h.IsInvalid || !GetProcessTimes(h,out born,out end,out kernel,out user) || born!=media.Born)
                    {h.Dispose();yield break;}
                    yield return new GuardLease(h,"g:"+media.Pid+":"+born,LiveGuard.Picture,true,3);
                }
            }
        }
        [StructLayout(LayoutKind.Sequential)]struct ThreadEntry {public uint Size,Usage;public int Id,Owner,Base,Delta;public uint Flags;}
        [DllImport("kernel32.dll")]static extern SafeFileHandle OpenThread(uint access,bool inherit,int tid);
        [DllImport("kernel32.dll")]static extern SafeFileHandle OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll")]static extern bool GetProcessTimes(SafeFileHandle h,out long born,out long exit,out long kernel,out long user);
        [DllImport("kernel32.dll")]static extern int GetProcessIdOfThread(SafeFileHandle h);
        [DllImport("kernel32.dll")]static extern bool GetThreadTimes(SafeFileHandle h,out long born,out long exit,out long kernel,out long user);
        [DllImport("kernel32.dll")]static extern int GetThreadDescription(SafeFileHandle h,out IntPtr name);
        [DllImport("kernel32.dll")]static extern IntPtr LocalFree(IntPtr p);
        [DllImport("kernel32.dll")]static extern int GetThreadPriority(SafeFileHandle h);
        [DllImport("kernel32.dll")]static extern bool SetThreadPriority(SafeFileHandle h,int value);
        [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(SafeFileHandle h,uint milliseconds);
        [DllImport("kernel32.dll")]static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint pid);
        [DllImport("kernel32.dll")]static extern bool Thread32First(SafeFileHandle h,ref ThreadEntry row);
        [DllImport("kernel32.dll")]static extern bool Thread32Next(SafeFileHandle h,ref ThreadEntry row);
        [DllImport("gdi32.dll")]static extern int D3DKMTGetProcessSchedulingPriorityClass(SafeFileHandle h,out int value);
        [DllImport("gdi32.dll")]static extern int D3DKMTSetProcessSchedulingPriorityClass(SafeFileHandle h,int value);
    }

    // 仅允许由日志远端、进程树和 TCP 表共同确认的单一 IPv4 上传连接。
    // 不请求提权，不设默认规则，不使用通配符；ActiveStore 不写持久策略。
    internal sealed class QueuePolicy : IDisposable
    {
        internal sealed class Link
        {
            internal int Pid,SourcePort,TargetPort;
            internal string SourceIp,TargetIp,File;
            internal long Born;
            internal string Name;
            internal bool Same(Link y)
            {
                return y!=null && Pid==y.Pid && Born==y.Born && File==y.File && SourceIp==y.SourceIp &&
                    SourcePort==y.SourcePort && TargetIp==y.TargetIp && TargetPort==y.TargetPort;
            }
        }
        internal static bool CleanAddress(string input)
        {
            IPAddress ip;
            if(!IPAddress.TryParse(input,out ip) || ip.AddressFamily!=AddressFamily.InterNetwork ||
                ip.ToString()!=input || IPAddress.IsLoopback(ip))return false;
            byte b=ip.GetAddressBytes()[0];return b>0 && b<224;
        }
        internal static Link Match(TrackedProcess p,string address,int port,List<Link> tcp)
        {
            if(p==null || p.Pid<=0 || p.Born<=0 || String.IsNullOrEmpty(p.Path) ||
                !String.Equals(Path.GetFileName(p.Path),"MediaSDK_Server.exe",StringComparison.OrdinalIgnoreCase) ||
                p.Path.IndexOfAny(new[]{'*','?','[',']'})>=0 || !CleanAddress(address) || port<1 || port>65535)return null;
            var candidates=tcp.Where(c=>c.Pid==p.Pid && c.TargetPort==port && c.TargetIp==address).Take(2).ToArray();
            if(candidates.Length!=1)return null;
            var link=candidates[0];
            if(link.SourcePort<1 || link.SourcePort>65535 || !CleanAddress(link.SourceIp) ||
                tcp.Count(c=>c.SourcePort==link.SourcePort)!=1)return null;
            link.Born=p.Born; link.File=p.Path;
            return link;
        }

        [DllImport("iphlpapi.dll")]
        static extern uint GetExtendedTcpTable(IntPtr table,ref int bytes,bool sort,int family,int tableClass,uint reserved);
        static int Port(int v){return ((v&255)<<8) | ((v>>8)&255);}
        static List<Link> Connections()
        {
            int n=0;
            var result=new List<Link>();
            if(GetExtendedTcpTable(IntPtr.Zero,ref n,false,2,5,0)!=122 || n<4 || n>4*1024*1024)return result;
            int capacity=n;
            var ptr=Marshal.AllocHGlobal(n);
            try
            {
                if(GetExtendedTcpTable(ptr,ref n,false,2,5,0)!=0)return result;
                int count=Marshal.ReadInt32(ptr);
                if(count<0 || count>(capacity-4)/24)return result;
                for(int i=0;i<count;i++)
                {
                    var row=IntPtr.Add(ptr,4+i*24);
                    var link=new Link{SourcePort=Port(Marshal.ReadInt32(row,8))};
                    // 非已建立连接仅用于同一源端口占用判断。
                    if(Marshal.ReadInt32(row)==5)
                    {
                        link.Pid=Marshal.ReadInt32(row,20);
                        link.SourceIp=new IPAddress((uint)Marshal.ReadInt32(row,4)).ToString();
                        link.TargetIp=new IPAddress((uint)Marshal.ReadInt32(row,12)).ToString();
                        link.TargetPort=Port(Marshal.ReadInt32(row,16));
                    }
                    result.Add(link);
                }
                return result;
            }
            finally{Marshal.FreeHGlobal(ptr);}
        }

        // 脚本不拼接任何外部输入。进入子进程后再次核对程序路径、启动时间和活跃连接。
        // 不记录网络地址、推流参数、脚本输出或日志正文。
        internal const string PolicyCommand=@"
$ErrorActionPreference='Stop'
$n=$env:CY_QOS_NAME
if($n -notmatch '^CYLive_[a-f0-9]{32}$'){exit 2}
Import-Module ($PSHOME+'\Modules\NetQos\NetQos.psd1')
function ReadMark { @(Get-NetQosPolicy -PolicyStore ActiveStore | Where-Object {$_.Name -ceq $n}) }
if($env:CY_QOS_MODE -eq 'remove'){
 $mark=ReadMark
 if($mark -and $mark.DSCPAction -eq 34 -and $mark.AppPathNameMatchCondition -eq $env:CY_QOS_FILE){
  Remove-NetQosPolicy -Name $n -PolicyStore ActiveStore -Confirm:$false
 }
 if(ReadMark){exit 3}
 exit 0
}
if($env:CY_QOS_MODE -ne 'add' -or (ReadMark)){exit 4}
$media=Get-Process -Id ([int]$env:CY_QOS_PID)
if($media.Path -ne $env:CY_QOS_FILE -or $media.StartTime.ToUniversalTime().ToFileTimeUtc() -ne [long]$env:CY_QOS_BORN){exit 5}
Import-Module ($PSHOME+'\Modules\NetTCPIP\NetTCPIP.psd1')
$src=[uint16]$env:CY_QOS_SRC
$dst=[uint16]$env:CY_QOS_DST
$c=@(Get-NetTCPConnection -LocalPort $src)
if($c.Count -ne 1 -or $c[0].State -ne 'Established' -or $c[0].OwningProcess -ne $media.Id -or $c[0].RemoteAddress -ne $env:CY_QOS_REMOTE -or $c[0].RemotePort -ne $dst -or $c[0].LocalAddress -ne $env:CY_QOS_LOCAL -or $media.HasExited){exit 6}
$source=$env:CY_QOS_LOCAL+'/32'
$destination=$env:CY_QOS_REMOTE+'/32'
$owned=$false
try{
 New-NetQosPolicy -Name $n -PolicyStore ActiveStore -AppPathNameMatchCondition $media.Path -IPProtocolMatchCondition TCP -IPSrcPrefixMatchCondition $source -IPSrcPortMatchCondition $src -IPDstPrefixMatchCondition $destination -IPDstPortMatchCondition $dst -DSCPAction 34 | Out-Null
 $owned=$true
 $q=ReadMark
 if($media.HasExited -or !$q -or $q.DSCPAction -ne 34 -or $q.AppPathNameMatchCondition -ne $media.Path -or $q.IPSrcPrefixMatchCondition -ne $source -or $q.IPDstPrefixMatchCondition -ne $destination -or $q.IPSrcPortStartMatchCondition -ne $src -or $q.IPSrcPortEndMatchCondition -ne $src -or $q.IPDstPortStartMatchCondition -ne $dst -or $q.IPDstPortEndMatchCondition -ne $dst){throw '未确认'}
}catch{
 if($owned){Remove-NetQosPolicy -Name $n -PolicyStore ActiveStore -Confirm:$false}
 exit 7
}
exit 0
";
        static bool Invoke(Link link,bool add)
        {
            var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoLogo -NonInteractive -NoProfile -Command \""+PolicyCommand+"\"")
            {
                WorkingDirectory=Environment.SystemDirectory,
                CreateNoWindow=true,UseShellExecute=false,
                RedirectStandardOutput=true,RedirectStandardError=true
            };
            var env=start.EnvironmentVariables;
            env["CY_QOS_MODE"]=add?"add":"remove";
            env["CY_QOS_NAME"]=link.Name;
            env["CY_QOS_PID"]=link.Pid.ToString(CultureInfo.InvariantCulture);
            env["CY_QOS_BORN"]=link.Born.ToString(CultureInfo.InvariantCulture);
            env["CY_QOS_FILE"]=link.File;
            env["CY_QOS_LOCAL"]=link.SourceIp;
            env["CY_QOS_REMOTE"]=link.TargetIp;
            env["CY_QOS_SRC"]=link.SourcePort.ToString(CultureInfo.InvariantCulture);
            env["CY_QOS_DST"]=link.TargetPort.ToString(CultureInfo.InvariantCulture);
            try
            {
                using(var p=Process.Start(start))
                {
                    p.BeginErrorReadLine();p.BeginOutputReadLine();
                    if(!p.WaitForExit(12000))
                    {
                        try{p.Kill();p.WaitForExit(2000);}catch(InvalidOperationException){}
                        return false;
                    }
                    return p.ExitCode==0;
                }
            }
            catch(Exception){return false;}
        }
        readonly object gate=new object();
        Link desired,installed;
        Task work;
        bool closed, failed, uncertain;
        DateTime retry;
        internal string Set(TrackedProcess p,string address,int port)
        {
            Link next=null;
            string reason="尚未确认独占的推流连接，未标记网络";
            if(p!=null && !String.IsNullOrEmpty(address) && port>0)
            {
                using(var identity=WindowsIdentity.GetCurrent())
                {
                    if(!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                        reason="未获管理员权限，不改网络设置";
                    else next=Match(p,address,port,Connections());
                }
            }
            lock(gate)
            {
                if(closed)return "已停用";
                desired=next;
                if(work!=null && !work.IsCompleted)return "正在更新本次推流标记";
                if(!uncertain && installed!=null && installed.Same(next))return "已给本次推流加上网络优先标记";
                if(installed==null && next==null)return reason;
                if(failed && DateTime.UtcNow<retry)return installed==null?"网络标记未生效":"网络标记尚未清除，正在重试";
                work=Task.Run((Action)Reconcile);
                return "正在更新本次推流标记";
            }
        }
        void Reconcile()
        {
            while(true)
            {
                Link current;bool remove;
                lock(gate)
                {
                    if(!uncertain && installed!=null && installed.Same(desired))return;
                    remove=installed!=null;
                    current=installed??desired;
                    if(current==null)return;
                    if(!remove)current.Name="CYLive_"+Guid.NewGuid().ToString("N");
                }
                bool ok=Invoke(current,!remove);
                bool cleanup=!ok && !remove && !Invoke(current,false);
                lock(gate)
                {
                    if(!ok)
                    {
                        if(cleanup || remove){installed=current;uncertain=true;}
                        failed=true;retry=DateTime.UtcNow.AddSeconds(30);return;
                    }
                    failed=false;uncertain=false;installed=remove?null:current;
                }
            }
        }
        public void Dispose()
        {
            Task outstanding;
            lock(gate){closed=true;desired=null;outstanding=work;}
            if(outstanding!=null)outstanding.GetAwaiter().GetResult();
            Reconcile();
        }
    }
}
