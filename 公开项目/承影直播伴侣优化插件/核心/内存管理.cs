using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Chengying
{
    // 由一次完整的伴侣采样生成。只使用已核实安装、签名和角色的进程。
    internal sealed class MemoryFrame
    {
        public readonly MateFrame Frame;
        public readonly IReadOnlyDictionary<int,string> Roles;
        public readonly Func<TrackedProcess,bool> Trusted;
        public readonly bool Supported, PreviewOff, Offline, Congested;
        public MemoryFrame(MateFrame frame, IReadOnlyDictionary<int,string> roles,
            Func<TrackedProcess,bool> trusted, bool supported, bool previewOff, bool offline, bool congested)
        {
            Frame=frame; Roles=roles; Trusted=trusted; Supported=supported;
            PreviewOff=previewOff; Offline=offline; Congested=congested;
        }
    }

    internal interface IMemoryBackend
    {
        // 只对原为正常优先级的进程记账。还原必须比对本次设置的值。
        ChangeResult Priority(TrackedProcess p, bool reduce);
        long WorkingSet(TrackedProcess p);
        bool Trim(TrackedProcess p, MateFrame frame, out long before, out long after);
    }

    internal sealed class MemoryPolicy
    {
        internal const string Main="优先回收主程序内存", Dynamic="动态回收",
            Preview="内存优先·预览和弹窗", Gifts="内存优先·连麦和礼物",
            Play="内存优先·伴侣内的游戏玩法", Ai="内存优先·AI 模型",
            TrimUi="主动清理·预览和弹窗", TrimExtra="主动清理·连麦、礼物和玩法";
        internal static bool On(IDictionary<string,bool> options,string key)
        {
            bool value;
            return options.TryGetValue(key,out value) ? value : key==Preview || key==TrimUi || key==TrimExtra;
        }

        const long MiB=1024L*1024L;
        readonly IMemoryBackend backend;
        readonly Dictionary<int,TrackedProcess> changed=new Dictionary<int,TrackedProcess>();
        sealed class Recovery
        {
            public long Born, At, After, Saved, NextCheck;
            public int Interval=300000;
            public bool Rebounded;
        }
        readonly Dictionary<int,Recovery> cleaned=new Dictionary<int,Recovery>();
        readonly List<string> entries=new List<string>();
        long resumeAt, nextAuto;
        bool wasPlaying;
        public string Status {get;private set;}
        public string ManualReason {get;private set;}
        public string Records {get {return entries.Count==0?"本次运行还没有回收记录。":String.Join("\n",entries);}}
        public int Repeated {get;private set;}
        public long? LastSaved {get;private set;}
        public int Extended
        {
            get
            {
                int n=0;
                foreach(var prior in cleaned.Values)if(prior.Interval>300000)n++;
                return n;
            }
        }
        public string ReleaseSummary
        {
            get {return Repeated+" 次，最近释放"+(LastSaved.HasValue?
                String.Format("约 {0:0.0} MB",LastSaved.Value/(double)MiB):"量未知");}
        }
        public int Adjusted {get {return changed.Count;}}
        public MemoryPolicy(IMemoryBackend platform) {backend=platform; LastSaved=0; Status=ManualReason="优化已暂停。";}

        static string PriorityOption(string role)
        {
            switch(role)
            {
                case "main": case "mainUi": return Main;
                case "preview": case "popup": return Preview;
                case "link": case "revenue": return Gifts;
                case "game": return Play; // 指伴侣内部玩法，绝不指用户的游戏进程
                case "ai": return Ai;
                default: return null;
            }
        }

        static string RoleLabel(string role)
        {
            switch(role)
            {
                case "main":return "主程序";
                case "mainUi":return "主界面";
                case "popup":return "弹窗";
                case "preview":return "预览";
                case "link":return "连麦";
                case "revenue":return "礼物";
                case "game":return "伴侣玩法";
                default:return "辅助任务";
            }
        }

        static bool Eligible(string role,bool manual,bool offline,IDictionary<string,bool> options)
        {
            if(role=="preview" || role=="popup")return manual || On(options,TrimUi);
            if(manual)return false;
            if(role=="main" || role=="mainUi")return offline && On(options,Main);
            return (role=="link" || role=="revenue" || role=="game") && On(options,TrimExtra);
        }

        // Windows 会在内存紧张时先淘汰低优先级的页；此设置本身不清工作集。
        int UpdatePriorities(MemoryFrame input,IDictionary<string,bool> options)
        {
            int failures=0;
            foreach(int pid in new List<int>(changed.Keys))
            {
                TrackedProcess prior=changed[pid], current;
                string role;
                if(input!=null && input.Frame.Processes.TryGetValue(pid,out current) && prior.Born==current.Born &&
                   input.Roles.TryGetValue(pid,out role) && PriorityOption(role)!=null &&
                   On(options,PriorityOption(role)) && input.Trusted(current))continue;
                if(backend.Priority(prior,false)==ChangeResult.Failed)failures++;
                else changed.Remove(pid);
            }
            if(input==null)return failures;
            foreach(var item in input.Roles)
            {
                string key=PriorityOption(item.Value);
                TrackedProcess p;
                if(key==null || !On(options,key) || changed.ContainsKey(item.Key) ||
                   !input.Frame.Processes.TryGetValue(item.Key,out p) || !input.Trusted(p))continue;
                ChangeResult status=backend.Priority(p,true);
                if(status==ChangeResult.Changed)changed[p.Pid]=p;
                if(status==ChangeResult.Failed)failures++;
            }
            return failures;
        }

        public void Stop()
        {
            int pending=UpdatePriorities(null,null);
            Status=ManualReason=pending==0?"优化已暂停。":"还有 "+pending+" 个任务的内存优先级未能还原。";
        }

        // 用单调时钟计时，从第一次确认切出开始算，失焦未知时继续等待。
        string Block(MemoryFrame input,long now)
        {
            MateFrame f=input.Frame;
            // WindowTick 已统一了手动名单、伴侣采集和自动识别结果。未知前台不能推断为已退出游戏。
            if(!f.ForegroundKnown)return "正在确认前台程序，暂不清理。";
            if(f.Game)return "游戏在前台，已暂停主动清理。";
            if(now<resumeAt)return "刚切出游戏，"+((resumeAt-now+999)/1000)+" 秒后再检查。";
            if(input.Congested)return "推流数据正在排队，暂不清理。";
            if(!f.Window.Iconic)return "请先收起直播伴侣。";
            if(!input.PreviewOff)return "尚未确认主预览已关闭，暂不清理。";
            return null;
        }

        string Note(string line)
        {
            entries.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"　"+line);
            if(entries.Count>40)entries.RemoveAt(entries.Count-1);
            return line;
        }

        // 同一 PID 还应匹配进程出生时间。60 秒内回涨超过释放量的七成时，
        // 自动清理的间隔按 5、10、20、30 分钟延长，避免在热工作集上反复换页。
        void WatchRecovery(MemoryFrame input,long now)
        {
            if(cleaned.Count==0)return;
            foreach(int pid in new List<int>(cleaned.Keys))
            {
                Recovery prior=cleaned[pid];
                TrackedProcess p;
                if(!input.Frame.Processes.TryGetValue(pid,out p) || p.Born!=prior.Born)
                {
                    cleaned.Remove(pid);
                    continue;
                }
                if(prior.Rebounded || prior.Saved<MiB || now-prior.At>60000 || now<prior.NextCheck)continue;
                prior.NextCheck=now+5000;
                string role;
                if(!input.Roles.TryGetValue(pid,out role) || PriorityOption(role)==null || !input.Trusted(p))continue;
                long resident=backend.WorkingSet(p);
                if(resident<0 || resident-prior.After<prior.Saved*.7)continue;
                prior.Rebounded=true;
                prior.Interval=Math.Min(1800000,prior.Interval*2);
                Note(RoleLabel(role)+"（"+pid+"）内存回升较快，自动清理间隔延长至 "+prior.Interval/60000+" 分钟。");
            }
        }

        // 只清理一个任务。自动回收优先选择可回收工作集较大的任务，避免周期性反复换页。
        string ReleaseOne(MemoryFrame input,IDictionary<string,bool> options,long now,bool manual)
        {
            TrackedProcess choice=null;
            string role=null;
            long largest=0;
            foreach(var item in input.Roles)
            {
                TrackedProcess p;
                if(!Eligible(item.Value,manual,input.Offline,options) ||
                   !input.Frame.Processes.TryGetValue(item.Key,out p) ||
                   p.Pid==input.Frame.ForegroundPid || !input.Trusted(p))continue;
                if(p.Pid==input.Frame.Window.Process.Pid && item.Value!="main")continue;
                Recovery last;
                if(cleaned.TryGetValue(p.Pid,out last) && p.Born==last.Born &&
                    now-last.At<(manual?10000:last.Interval))continue;
                long ws=backend.WorkingSet(p);
                if(ws>largest && (manual || ws>=32*MiB)){choice=p;largest=ws;role=item.Value;}
            }
            if(choice==null)return manual?"没有可以释放的预览或弹窗，或刚刚已清理。":"暂无符合条件的工作集。";
            long before,after;
            string prefix=(manual?"手动":"自动")+" · "+RoleLabel(role)+"（"+choice.Pid+"）";
            if(!input.Trusted(choice) || !backend.Trim(choice,input.Frame,out before,out after))
                return Note(prefix+" 未通过复核或无权限，已跳过。");
            Recovery prior;
            bool repeat=cleaned.TryGetValue(choice.Pid,out prior) && prior.Born==choice.Born;
            if(repeat)Repeated++;
            LastSaved=before<0 || after<0?(long?)null:Math.Max(0,before-after);
            cleaned[choice.Pid]=new Recovery {Born=choice.Born,At=now,After=after,Saved=LastSaved??0,
                NextCheck=now+5000,Interval=repeat?prior.Interval:300000};
            nextAuto=now+60000;
            if(before<0 || after<0)return Note(prefix+" 已收缩工作集，未能读取变化量。");
            return Note(prefix+String.Format(" 工作集 {0:0.0} → {1:0.0} MB",before/(double)MiB,after/(double)MiB));
        }

        internal static bool Pressure(ulong available,ulong total)
        {
            return total>0 && available<=total && (available<1536UL*1024*1024 || available<=total/10);
        }
        public string Step(MemoryFrame input,IDictionary<string,bool> options,
            bool enabled,bool pressure,long now,bool manual)
        {
            var frame=input==null?null:input.Frame;
            if(frame!=null && frame.ForegroundKnown)
            {
                if(frame.Game)wasPlaying=true;
                else if(wasPlaying){resumeAt=now+10000;wasPlaying=false;}
            }
            if(!enabled || input==null || !input.Supported || frame==null || frame.Window==null ||
                input.Roles==null || !String.IsNullOrEmpty(frame.Error) || !input.Trusted(frame.Window.Process))
            {
                Stop();
                if(enabled && Adjusted==0)Status=ManualReason=input!=null && !input.Supported?
                    "当前版本仅支持查看。":"正在等待已核实的直播伴侣主窗口。";
                return Status;
            }
            WatchRecovery(input,now);
            int failures=UpdatePriorities(input,options);
            ManualReason=Block(input,now);
            string detail;
            if(manual)detail=ManualReason??ReleaseOne(input,options,now,true);
            else if(!On(options,Dynamic))detail="动态回收已关。"+ManualReason;
            else if(ManualReason!=null)detail=ManualReason;
            else if(!pressure)detail="可用内存充足，无需清理。";
            else if(now<nextAuto)detail="刚检查过，稍后重新评估。";
            else
            {
                nextAuto=now+60000;
                detail=ReleaseOne(input,options,now,false);
            }
            Status="已调整 "+Adjusted+" 个进程的内存优先级。"+(failures==0?"":"另有 "+failures+" 项未能调整。")+
                "\n"+detail+(input.Offline?"":" 主程序受直播保护。");
            return detail;
        }
    }

    internal sealed class WindowsMemory : IMemoryBackend
    {
        const uint Query=0x1000, SetInformation=0x0200, SetQuota=0x0100;
        const uint Normal=5, Medium=3;
        const int ProcessMemoryPriority=0;

        [StructLayout(LayoutKind.Sequential)]
        struct Physical
        {
            public uint Length,Load;
            public ulong Total,Free,Page,PageFree,Virtual,VirtualFree,Reserved;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Counters
        {
            public uint Size,Faults;
            public UIntPtr Peak,Resident,PeakPool,Pool,PeakNonPaged,NonPaged,Commit,PeakCommit;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Physical memory);
        [DllImport("kernel32.dll",SetLastError=true)] static extern SafeFileHandle OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(SafeFileHandle h,out long born,out long end,out long kernel,out long user);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(SafeFileHandle h,uint mode,StringBuilder file,ref int n);
        [DllImport("kernel32.dll")] static extern bool GetProcessInformation(SafeFileHandle h,int key,out uint value,uint size);
        [DllImport("kernel32.dll")] static extern bool SetProcessInformation(SafeFileHandle h,int key,ref uint value,uint size);
        [DllImport("kernel32.dll")] static extern bool K32GetProcessMemoryInfo(SafeFileHandle h,ref Counters data,uint size);
        [DllImport("kernel32.dll")] static extern bool K32EmptyWorkingSet(SafeFileHandle h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        public static bool Pressure(out string summary)
        {
            var memory=new Physical{Length=(uint)Marshal.SizeOf(typeof(Physical))};
            if(!GlobalMemoryStatusEx(ref memory) || memory.Total==0){summary="可用内存暂时未知。";return false;}
            summary=String.Format("可用内存 {0:0.0} / {1:0.0} GB",memory.Free/1073741824.0,memory.Total/1073741824.0);
            return MemoryPolicy.Pressure(memory.Free,memory.Total);
        }
        // 句柄绑定同一进程对象，重用 PID 的新进程不能继承先前的设置或还原操作。
        static bool Same(SafeFileHandle h,TrackedProcess p)
        {
            long born,end,kernel,user;
            int length=2048;
            var file=new StringBuilder(length);
            return !h.IsInvalid && GetProcessTimes(h,out born,out end,out kernel,out user) && p.Born==born &&
                QueryFullProcessImageNameW(h,0,file,ref length) &&
                String.Equals(file.ToString(),p.Path,StringComparison.OrdinalIgnoreCase);
        }
        public ChangeResult Priority(TrackedProcess p,bool reduce)
        {
            using(var h=OpenProcess(Query|SetInformation,false,p.Pid))
            {
                if(h.IsInvalid)return Marshal.GetLastWin32Error()==87?ChangeResult.Unchanged:ChangeResult.Failed;
                if(!Same(h,p))return ChangeResult.Unchanged;
                uint current,desired=reduce?Medium:Normal;
                if(!GetProcessInformation(h,ProcessMemoryPriority,out current,sizeof(uint)))return ChangeResult.Failed;
                if(current!=(reduce?Normal:Medium))return ChangeResult.Unchanged;
                return SetProcessInformation(h,ProcessMemoryPriority,ref desired,sizeof(uint))?
                    ChangeResult.Changed:ChangeResult.Failed;
            }
        }
        static long Read(SafeFileHandle h)
        {
            var data=new Counters{Size=(uint)Marshal.SizeOf(typeof(Counters))};
            return K32GetProcessMemoryInfo(h,ref data,data.Size)?(long)data.Resident.ToUInt64():-1;
        }
        public long WorkingSet(TrackedProcess p)
        {
            using(var h=OpenProcess(Query,false,p.Pid))return Same(h,p)?Read(h):-1;
        }
        public bool Trim(TrackedProcess p,MateFrame frame,out long before,out long after)
        {
            before=after=-1;
            using(var h=OpenProcess(Query|SetQuota,false,p.Pid))
            {
                int foreground,owner;
                if(!Same(h,p))return false;
                before=Read(h);
                if(before<=0 || GetWindowThreadProcessId(frame.Window.Handle,out owner)==0 ||
                   owner!=frame.Window.Process.Pid || !IsIconic(frame.Window.Handle) ||
                   GetWindowThreadProcessId(GetForegroundWindow(),out foreground)==0 ||
                   foreground!=frame.ForegroundPid || foreground==p.Pid || !K32EmptyWorkingSet(h))return false;
                after=Read(h);
                return true;
            }
        }
    }
}
