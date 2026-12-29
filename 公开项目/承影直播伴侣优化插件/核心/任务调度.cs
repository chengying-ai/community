using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Chengying
{
    public sealed class TaskSchedulerEngine : IDisposable
    {
        internal const string Background = "降低后台任务优先级", Power = "主界面节能", GPU = "让游戏优先使用显卡",
            Services = "降低辅助服务优先级", Auxiliary = "降低辅助窗口优先级", Gifts = "降低礼物和玩法优先级",
            Hardware = "限制硬件检测占用", AI = "降低 AI 任务优先级", Eco = "后台节能";
        static readonly string[] Keys = { Background, Power, GPU, Services, Auxiliary, Gifts, Hardware, AI, Eco };
        static readonly HashSet<string> BackgroundThreads = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "probe thread", "JsLongTaskWatcher", "ThreadPoolBackgroundWorker", "MemoryInfra", "LoaderLockSampler",
            "PerfMonitor", "probes-thread", "CacheThread_BlockFile", "ThreadPoolSingleThreadSharedBackgroundBlocking",
            "ThreadPoolSingleThreadCOMSTASharedBackgroundBlocking"
        };
        readonly Dictionary<string,string> status = new Dictionary<string,string>();
        readonly Dictionary<string,TaskLease> leases = new Dictionary<string,TaskLease>();
        readonly ITaskControl control;
        bool disposed;
        public int AppliedCount { get { return leases.Count; } }
        public IReadOnlyDictionary<string,string> Status { get; private set; }
        public TaskSchedulerEngine() : this(new NativeTaskControl()) {}
        internal TaskSchedulerEngine(ITaskControl backend)
        {
            control = backend;
            Status = new ReadOnlyDictionary<string,string>(status);
            foreach (var key in Keys) status[key] = "未开启";
        }

        static bool On(IDictionary<string,bool> options, string key)
        {
            bool enabled;
            return options != null && options.TryGetValue(key, out enabled) && enabled;
        }
        public string Tick(MateRuntime runtime, IDictionary<string,bool> options, bool previewOffConfirmed)
        {
            if (disposed) throw new ObjectDisposedException("TaskSchedulerEngine");
            if (!Array.Exists(Keys,k => On(options,k))) return Reset();
            var frame = runtime == null ? null : runtime.LastFrame;
            if (frame == null || !runtime.CanControl || frame.Processes.Count == 0 || !String.IsNullOrEmpty(frame.Error))
            {
                string why = runtime != null && !runtime.CanControl ? "当前版本仅监测" :
                    frame != null && !String.IsNullOrEmpty(frame.Error) ? frame.Error : "等待直播伴侣启动";
                Reset();
                foreach (var key in Keys) if (On(options,key)) status[key] = why;
                return leases.Count > 0 ? why + "，部分任务待恢复" : why;
            }
            return Update(frame, runtime.Roles, options, previewOffConfirmed, runtime.IsVerified);
        }

        internal string Update(MateFrame frame, IReadOnlyDictionary<int,string> roles,
            IDictionary<string,bool> options, bool previewOffConfirmed, Func<TrackedProcess,bool> verified)
        {
            bool quiet = previewOffConfirmed && frame.Window != null && frame.Window.Iconic;
            var wanted = new Dictionary<string,TaskLease>();
            var threadOwners = new Dictionary<int,string>();
            var failed = new HashSet<string>();
            foreach (var key in Keys)
            {
                status[key] = !On(options,key) ? "未开启" :
                    (key == GPU || key == Power) && !quiet ? "等待收起伴侣并确认预览已关闭" :
                    key == Background || key == Services ? "未发现可确认的缓存或统计线程" :
                    key == Auxiliary ? "暂未确认预览或弹窗进程" :
                    key == Power || key == GPU ? "暂未确认主界面渲染进程" :
                    key == AI ? "未发现独立 AI 任务" :
                    key == Hardware ? "未发现硬件检测任务" :
                    key == Gifts ? "未发现独立礼物或玩法任务" : "未发现可节能的后台任务";
            }
            foreach (var item in roles)
            {
                TrackedProcess p;
                if (!frame.Processes.TryGetValue(item.Key, out p)) continue;
                string role = item.Value;
                bool ui = role == "preview" || role == "popup";
                bool social = role == "game" || role == "revenue";
                string processOption = ui ? Auxiliary : social ? Gifts : role == "hardware" ? Hardware : role == "ai" ? AI : null;
                string threadOption = role == "main" || role == "mainUi" ? Background :
                    role == "live" || role == "link" || social ? Services : null;
                bool cpu = processOption != null && On(options,processOption);
                bool threads = threadOption != null && On(options,threadOption);
                bool shell = role == "mainUi" && quiet;
                bool gpu = shell && On(options,GPU);
                string powerOption = shell ? Power : ui || social ? Eco : null;
                bool power = powerOption != null && On(options,powerOption);
                if (!cpu && !gpu && !power && !threads) continue;
                if (!verified(p))
                {
                    if (cpu) failed.Add(processOption);
                    if (gpu) failed.Add(GPU);
                    if (power) failed.Add(powerOption);
                    if (threads) failed.Add(threadOption);
                    continue;
                }
                if (threads) threadOwners[p.Pid] = threadOption;
                if (cpu) Add(wanted, new TaskLease(p,processOption,TaskChange.Cpu));
                if (gpu) Add(wanted, new TaskLease(p,GPU,TaskChange.Gpu));
                if (power) Add(wanted, new TaskLease(p,powerOption,TaskChange.Eco));
            }
            if (threadOwners.Count > 0)
            {
                var found = control.Threads(threadOwners);
                if (found == null) foreach (string key in threadOwners.Values) failed.Add(key);
                else foreach (var t in found)
                {
                    string option;
                    if (!threadOwners.TryGetValue(t.Owner, out option) || !BackgroundThreads.Contains(t.Name)) continue;
                    var p = frame.Processes[t.Owner];
                    if (t.Born < p.Born || t.Id <= 0) continue;
                    Add(wanted, new TaskLease(p,option,TaskChange.Thread) { Thread = t });
                }
            }
            int pending = Release(wanted);
            int count = 0;
            var hits = new Dictionary<string,int>();
            foreach (var pair in wanted)
            {
                var target = pair.Value;
                TaskLease prior;
                if (!leases.TryGetValue(pair.Key, out prior))
                {
                    var change = control.Set(target,false);
                    if (change == ChangeResult.Failed) { failed.Add(target.Option); continue; }
                    if (change != ChangeResult.Changed)
                    {
                        status[target.Option] = "任务已退出或保留当前设置";
                        continue;
                    }
                    leases.Add(pair.Key,target);
                }
                int n;
                hits.TryGetValue(target.Option,out n);
                hits[target.Option] = n + 1;
                count++;
            }
            foreach (var hit in hits) status[hit.Key] = "已调整 " + hit.Value + " 项";
            foreach (var key in failed) status[key] = hits.ContainsKey(key) ? status[key] + "，其余已跳过" : "无法核实任务或系统不支持，已跳过";
            string summary = count == 0 ? "暂无可调整任务" : "已调整 " + count + " 项任务";
            if (count == 0) foreach (var key in Keys) if (On(options,key)) { summary = status[key]; break; }
            if (pending > 0) summary += "，有 " + pending + " 项待恢复";
            return summary;
        }

        static void Add(Dictionary<string,TaskLease> list, TaskLease task) { list[task.Key] = task; }
        int Release(Dictionary<string,TaskLease> keep)
        {
            int pending = 0;
            foreach (string key in new List<string>(leases.Keys))
            {
                if (keep != null && keep.ContainsKey(key)) continue;
                TaskLease change = leases[key];
                if (control.Set(change,true) == ChangeResult.Failed)
                {
                    pending++;
                    status[change.Option] = "还原未完成，等待重试";
                }
                else leases.Remove(key);
            }
            return pending;
        }
        public string Reset()
        {
            foreach (var key in Keys) status[key] = "未开启";
            int pending = Release(null);
            return pending == 0 ? "未保留任务调度调整" : "仍有 " + pending + " 项调度待恢复";
        }
        public void Dispose()
        {
            if (disposed) return;
            Reset();
            disposed = true;
        }
    }

    internal enum TaskChange { Cpu, Gpu, Eco, Thread }
    internal sealed class NamedTaskThread
    {
        internal int Owner, Id;
        internal long Born;
        internal string Name;
    }
    internal sealed class TaskLease
    {
        internal readonly TrackedProcess Process;
        internal readonly string Option;
        internal readonly TaskChange Kind;
        internal NamedTaskThread Thread;
        internal int Original, Applied;
        internal TaskLease(TrackedProcess process, string option, TaskChange kind)
        { Process = process; Option = option; Kind = kind; }
        internal string Key { get { return Kind + ":" + Process.Pid + ":" + Process.Born +
            (Thread == null ? "" : ":" + Thread.Id + ":" + Thread.Born); } }
    }
    internal interface ITaskControl
    {
        List<NamedTaskThread> Threads(Dictionary<int,string> owners);
        ChangeResult Set(TaskLease target, bool restore);
    }

    internal sealed class NativeTaskControl : ITaskControl
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Entry { public uint Size,Usage; public int Id,Owner,Base,Delta; public uint Flags; }
        [StructLayout(LayoutKind.Sequential)]
        struct PowerState { public uint Version, ControlMask, StateMask; }
        [DllImport("kernel32.dll")] static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint pid);
        [DllImport("kernel32.dll")] static extern bool Thread32First(SafeFileHandle snapshot,ref Entry entry);
        [DllImport("kernel32.dll")] static extern bool Thread32Next(SafeFileHandle snapshot,ref Entry entry);
        [DllImport("kernel32.dll",SetLastError=true)] static extern SafeFileHandle OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll",SetLastError=true)] static extern SafeFileHandle OpenThread(uint access,bool inherit,int tid);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(SafeFileHandle p,out long start,out long exit,out long kernel,out long user);
        [DllImport("kernel32.dll")] static extern bool GetThreadTimes(SafeFileHandle t,out long start,out long exit,out long kernel,out long user);
        [DllImport("kernel32.dll")] static extern int GetProcessIdOfThread(SafeFileHandle t);
        [DllImport("kernel32.dll")] static extern int GetThreadDescription(SafeFileHandle t,out IntPtr description);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        [DllImport("kernel32.dll")] static extern int GetThreadPriority(SafeFileHandle t);
        [DllImport("kernel32.dll")] static extern bool SetThreadPriority(SafeFileHandle t,int priority);
        [DllImport("kernel32.dll")] static extern int GetPriorityClass(SafeFileHandle p);
        [DllImport("kernel32.dll")] static extern bool SetPriorityClass(SafeFileHandle p,int priority);
        [DllImport("kernel32.dll")] static extern bool GetProcessInformation(SafeFileHandle p,int kind,ref PowerState value,uint size);
        [DllImport("kernel32.dll")] static extern bool SetProcessInformation(SafeFileHandle p,int kind,ref PowerState value,uint size);
        [DllImport("gdi32.dll",ExactSpelling=true)] static extern int D3DKMTGetProcessSchedulingPriorityClass(SafeFileHandle p,out int priority);
        [DllImport("gdi32.dll",ExactSpelling=true)] static extern int D3DKMTSetProcessSchedulingPriorityClass(SafeFileHandle p,int priority);

        static string Description(SafeFileHandle h)
        {
            IntPtr name;
            if (GetThreadDescription(h,out name) < 0 || name == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(name); }
            finally { LocalFree(name); }
        }

        public List<NamedTaskThread> Threads(Dictionary<int,string> owners)
        {
            var tasks = new List<NamedTaskThread>();
            try
            {
                using (var snap = CreateToolhelp32Snapshot(4,0))
                {
                    var e = new Entry { Size = (uint)Marshal.SizeOf(typeof(Entry)) };
                    if (snap.IsInvalid || !Thread32First(snap,ref e)) return null;
                    do
                    {
                        if (!owners.ContainsKey(e.Owner)) continue;
                        using (var h = OpenThread(0x0800,false,e.Id))
                        {
                            long born,unused,k,u;
                            if (h.IsInvalid || GetProcessIdOfThread(h) != e.Owner || !GetThreadTimes(h,out born,out unused,out k,out u)) continue;
                            string name = Description(h);
                            if (!String.IsNullOrEmpty(name))
                                tasks.Add(new NamedTaskThread { Id=e.Id, Owner=e.Owner, Born=born, Name=name });
                        }
                    } while (Thread32Next(snap,ref e));
                }
            }
            catch (EntryPointNotFoundException) { return null; }
            return tasks;
        }

        internal static bool Desired(TaskLease t, int current, bool restore, out int value)
        {
            if (restore)
            {
                value = t.Original;
                return current == t.Applied;
            }
            // 只处理普通级别，保留用户或系统指定的其他级别。
            int normal = t.Kind == TaskChange.Cpu ? 0x20 : t.Kind == TaskChange.Gpu ? 2 : 0;
            value = t.Kind == TaskChange.Cpu ? 0x4000 : t.Kind == TaskChange.Gpu ? 1 : t.Kind == TaskChange.Thread ? -1 : 3;
            if (t.Kind == TaskChange.Eco ? (current & 1) != 0 : current != normal) return false;
            t.Original = current;
            t.Applied = value;
            return true;
        }

        static ChangeResult Refused()
        {
            return Marshal.GetLastWin32Error() == 87 ? ChangeResult.Unchanged : ChangeResult.Failed;
        }
        public ChangeResult Set(TaskLease t, bool restore)
        {
            try
            {
                bool thread = t.Kind == TaskChange.Thread;
                using (var p = OpenProcess(thread ? 0x1000u : t.Kind == TaskChange.Gpu ? 0x0600u : 0x1200u,false,t.Process.Pid))
                {
                    if (p.IsInvalid) return Refused();
                    long born,unused,k,u;
                    if (!GetProcessTimes(p,out born,out unused,out k,out u)) return ChangeResult.Failed;
                    if (born != t.Process.Born) return ChangeResult.Unchanged;
                    int current,value;
                    bool written;
                    if (thread)
                    {
                        using (var h = OpenThread(0x0820,false,t.Thread.Id))
                        {
                            if (h.IsInvalid) return Refused();
                            if (GetProcessIdOfThread(h) != t.Process.Pid ||
                                !GetThreadTimes(h,out born,out unused,out k,out u) || born != t.Thread.Born)
                                return ChangeResult.Unchanged;
                            if (!restore && Description(h) != t.Thread.Name) return ChangeResult.Unchanged;
                            current = GetThreadPriority(h);
                            if (current == Int32.MaxValue) return ChangeResult.Failed;
                            if (!Desired(t,current,restore,out value)) return ChangeResult.Unchanged;
                            written = SetThreadPriority(h,value);
                        }
                    }
                    else if (t.Kind == TaskChange.Cpu)
                    {
                        current = GetPriorityClass(p);
                        if (current == 0) return ChangeResult.Failed;
                        if (!Desired(t,current,restore,out value)) return ChangeResult.Unchanged;
                        written = SetPriorityClass(p,value);
                    }
                    else if (t.Kind == TaskChange.Gpu)
                    {
                        if (D3DKMTGetProcessSchedulingPriorityClass(p,out current) != 0) return ChangeResult.Failed;
                        if (!Desired(t,current,restore,out value)) return ChangeResult.Unchanged;
                        written = D3DKMTSetProcessSchedulingPriorityClass(p,value) == 0;
                    }
                    else
                    {
                        var state = new PowerState { Version=1 };
                        if (!GetProcessInformation(p,4,ref state,12)) return ChangeResult.Failed;
                        current = (int)((state.ControlMask & 1) | ((state.StateMask & 1) << 1));
                        if (!Desired(t,current,restore,out value)) return ChangeResult.Unchanged;
                        state.ControlMask = (state.ControlMask & ~1u) | ((uint)value & 1u);
                        state.StateMask = (state.StateMask & ~1u) | (((uint)value >> 1) & 1u);
                        written = SetProcessInformation(p,4,ref state,12);
                    }
                    return written ? ChangeResult.Changed : ChangeResult.Failed;
                }
            }
            catch (EntryPointNotFoundException) { return ChangeResult.Failed; }
            catch (DllNotFoundException) { return ChangeResult.Failed; }
        }
    }

    // 仅解释已核验的伴侣进程。命令行只在本地提取指定开关，不留原文。
    internal sealed class TaskRoleIndex
    {
        sealed class Observed
        {
            public long Born;
            public string Role;
            public bool? DisableAI;
            public DateTime Retry;
        }
        readonly Dictionary<int,Observed> cache = new Dictionary<int,Observed>();
        readonly Dictionary<int,string> roles = new Dictionary<int,string>();
        readonly ReadOnlyDictionary<int,string> view;
        MateFrame last;
        DateTime nextLogCheck;
        readonly Dictionary<int,long> unresolved = new Dictionary<int,long>();
        static readonly StringComparer Eq = StringComparer.OrdinalIgnoreCase;
        static readonly string UserRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "webcast_mate");
        static readonly string Models = Path.Combine(UserRoot, @"gecko_cache\resources") + Path.DirectorySeparatorChar;
        static readonly Regex ModelFile = new Regex(
            @"\A[0-9a-f]{32}\\(?:mate_ai\\[0-9]{1,24}\\res\\mate-ai|mate_ai_llm_(?:cpu|vulkan)\\[0-9]{1,24}\\res\\mate-ai-llm)\.exe\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        internal bool? AiRequested { get; private set; }
        internal TaskRoleIndex() { view = new ReadOnlyDictionary<int,string>(roles); }
        internal static bool IsModelPath(string path)
        {
            return !String.IsNullOrEmpty(path) && path.StartsWith(Models, StringComparison.OrdinalIgnoreCase)
                && ModelFile.IsMatch(path.Substring(Models.Length));
        }

        internal IReadOnlyDictionary<int,string> Resolve(MateRuntime runtime)
        {
            var frame = runtime.LastFrame;
            if (ReferenceEquals(last, frame)) return view;
            last = frame;
            roles.Clear();
            AiRequested = null;
            if (!runtime.CanControl || frame == null || frame.Processes.Count == 0)
            {
                cache.Clear();
                return view;
            }
            var dead = new List<int>();
            foreach (var p in cache)
            {
                TrackedProcess current;
                if (!frame.Processes.TryGetValue(p.Key, out current) || current.Born != p.Value.Born) dead.Add(p.Key);
            }
            foreach (int pid in dead) cache.Remove(pid);
            var needsArgs = new List<int>();
            var now = DateTime.UtcNow;
            foreach (var p in frame.Processes.Values)
            {
                Observed seen;
                if (cache.TryGetValue(p.Pid, out seen) && now < seen.Retry) continue;
                seen = cache[p.Pid] = new Observed { Born = p.Born, Retry = now.AddSeconds(20) };
                if (!runtime.IsVerified(p)) continue;
                if (Eq.Equals(Path.GetFileName(p.Path), "直播伴侣.exe")) needsArgs.Add(p.Pid);
                else
                {
                    seen.Role = FixedRole(p);
                    seen.Retry = DateTime.MaxValue;
                }
            }
            for (int start = 0; start < needsArgs.Count; start += 32)
                QueryArguments(runtime, needsArgs.GetRange(start, Math.Min(32, needsArgs.Count - start)));

            unresolved.Clear();
            foreach (var pair in cache)
            {
                var p = frame.Processes[pair.Key];
                var seen = pair.Value;
                if (frame.Window != null && frame.Window.Process.Pid == p.Pid && runtime.IsVerified(p))
                {
                    roles[p.Pid] = "main";
                    AiRequested = seen.DisableAI;
                }
                else if (seen.Role == "renderer") unresolved[p.Pid] = p.Born;
                else if (!String.IsNullOrEmpty(seen.Role)) roles[p.Pid] = seen.Role;
            }
            // 只用同一启动会话的内存统计标签补齐窗口角色；绝不以渲染器序号猜测用途。
            if (frame.Window != null && unresolved.Count != 0 && now >= nextLogCheck)
            {
                nextLogCheck = now.AddSeconds(12);
                var windowMap = ReadWindowNames(frame.Window.Process, now);
                foreach (var pair in windowMap)
                {
                    if (!unresolved.ContainsKey(pair.Key) || pair.Value == null) continue;
                    cache[pair.Key].Role = roles[pair.Key] = pair.Value;
                }
            }
            return view;
        }

        internal static string FixedRole(TrackedProcess p)
        {
            if (p.Auxiliary) return "hardware";
            string file = Path.GetFileName(p.Path);
            if (Eq.Equals(file,"MediaSDK_Server.exe")) return "media";
            if (Eq.Equals(file,"RemoteAudioHost.exe")) return "audio";
            if (Eq.Equals(file,"mate-ai-llm.exe") || Eq.Equals(file,"mate-ai.exe") || Eq.Equals(file,"asr.exe")) return "ai";
            return null;
        }

        void QueryArguments(MateRuntime runtime, List<int> processes)
        {
            try
            {
                string query = "SELECT ProcessId,CommandLine FROM Win32_Process WHERE ProcessId=" +
                    String.Join(" OR ProcessId=", processes);
                using (var search = new ManagementObjectSearcher(@"root\CIMV2", query))
                {
                    search.Options.Timeout = TimeSpan.FromSeconds(2);
                    search.Options.Rewindable = false;
                    using (var results = search.Get())
                    foreach (ManagementBaseObject row in results)
                    using (row)
                    {
                        int pid = Convert.ToInt32(row["ProcessId"], CultureInfo.InvariantCulture);
                        string value = row["CommandLine"] as string;
                        if (!processes.Contains(pid) || String.IsNullOrWhiteSpace(value) || value.Length > 32768 ||
                            !runtime.IsVerified(last.Processes[pid])) continue;
                        bool disable;
                        string role = ParseCommand(value, out disable);
                        var seen = cache[pid];
                        seen.DisableAI = disable;
                        seen.Role = role;
                        seen.Retry = DateTime.MaxValue;
                    }
                }
            }
            catch (ManagementException) { }
            catch (UnauthorizedAccessException) { }
            catch (COMException) { }
            catch (InvalidOperationException) { }
            catch (TimeoutException) { }
        }

        [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern IntPtr CommandLineToArgvW(string command, out int count);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        internal static string ParseCommand(string command, out bool disableAI)
        {
            disableAI = false;
            int n;
            var argv = CommandLineToArgvW(command, out n);
            if (argv == IntPtr.Zero) return null;
            string type = null, subtype = null, container = null;
            try
            {
                for (int i = 1; i < n; i++)
                {
                    string token = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size));
                    if (token == "disableMateAi") disableAI = true;
                    if (token == "--") break;
                    if (token.StartsWith("--type=", StringComparison.Ordinal))
                    { if (type != null) return null; type = token.Substring(7); }
                    if (token.StartsWith("--utility-sub-type=", StringComparison.Ordinal))
                    { if (subtype != null) return null; subtype = token.Substring("--utility-sub-type=".Length); }
                    if (token.StartsWith("--matex-container-name=", StringComparison.Ordinal))
                    { if (container != null) return null; container = token.Substring("--matex-container-name=".Length); }
                }
            }
            finally { LocalFree(argv); }
            if (type == "renderer" && subtype == null && container == null) return "renderer";
            if (type == "gpu-process") return "gpu";
            if (type != "utility") return null;
            if (subtype == "audio.mojom.AudioService") return "audio";
            if (subtype == "network.mojom.NetworkService") return "network";
            if (subtype != "node.mojom.NodeService" || String.IsNullOrEmpty(container)) return null;
            if (container.StartsWith("matex-",StringComparison.Ordinal)) container = container.Substring(6);
            switch (container)
            {
                case "game": case "game-component": case "mini-game": case "gamecp": return "game";
                case "revenue": case "revenue-kmp": case "gift-email": case "gift-hall": return "revenue";
                case "live": case "v-live": return "live";
                case "link": case "gamelink": case "video-link-room": case "revenue-link": return "link";
                default: return null;
            }
        }

        // 当前构建在 biz-logs 中按 name#pid 记录这两类统计。只读取时间、进程号和四种窗口名。
        static readonly Regex Checkpoint = new Regex(
            @"^\[(?<time>20\d\d-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3})(?:\.\d+)?\]\s+\[INFO\]\s+<main>\s+\[MemoryLeakDetector\] \[(?:Checkpoint|Regression) Round\]",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);
        static readonly Regex WindowKey = new Regex(@"['""](?<role>main|home|index|preview|popup)#(?<pid>[0-9]{1,10})['""]\s*:");
        Dictionary<int,string> ReadWindowNames(TrackedProcess owner, DateTime now)
        {
            var result = new Dictionary<int,string>();
            try
            {
                string directory = Path.Combine(UserRoot,"biz-logs");
                if (!Directory.Exists(directory) || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return result;
                var start = DateTime.FromFileTimeUtc(owner.Born).ToLocalTime();
                string file = null;
                foreach (var path in Directory.EnumerateFiles(directory, "20*.log"))
                {
                    DateTime stamp;
                    if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyy-MM-dd-HH-mm-ss",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp) ||
                        stamp < start.AddSeconds(-1) || stamp > start.AddMinutes(2)) continue;
                    if (file != null) return result;
                    file = path;
                }
                if (file == null || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) return result;
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int size = (int)Math.Min(stream.Length, 196608);
                    stream.Seek(-size, SeekOrigin.End);
                    byte[] data = new byte[size];
                    int bytes = stream.Read(data, 0, size);
                    ExtractWindows(Encoding.UTF8.GetString(data, 0, bytes), now, unresolved, result);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return result;
        }

        internal static void ExtractWindows(string text, DateTime utc, Dictionary<int,long> pids, Dictionary<int,string> result)
        {
            foreach (Match checkpoint in Checkpoint.Matches(text))
            {
                DateTime stamp;
                if (!DateTime.TryParseExact(checkpoint.Groups["time"].Value,"yyyy-MM-dd'T'HH:mm:ss.fff",
                    CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal,out stamp) ||
                    stamp > utc || (utc - stamp).TotalMinutes > 15) continue;
                int start = checkpoint.Index + checkpoint.Length;
                int end = text.IndexOf("\n[20",start,StringComparison.Ordinal);
                if (end < 0) end = text.Length;
                if (end - start > 32768) continue;
                foreach (Match key in WindowKey.Matches(text.Substring(start,end-start)))
                {
                    int pid;
                    long born;
                    if (!Int32.TryParse(key.Groups["pid"].Value,out pid) ||
                        !pids.TryGetValue(pid,out born) || born > stamp.ToFileTimeUtc()) continue;
                    string role = key.Groups["role"].Value;
                    if (role == "main") continue;  // 主进程由可信主窗口确定
                    if (role == "home" || role == "index") role = "mainUi";
                    string other;
                    result[pid] = result.TryGetValue(pid,out other) && other != role ? null : role;
                }
            }
        }
    }
}
