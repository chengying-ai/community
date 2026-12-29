using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace Chengying
{
    public sealed class RuntimeSnapshot
    {
        public bool Running { get; internal set; }
        public bool HasWindow { get; internal set; }
        public bool Minimized { get; internal set; }
        public bool GameForeground { get; internal set; }
        public int ProcessCount { get; internal set; }
        public int LoweredCount { get; internal set; }
        public double? CpuPercent { get; internal set; }
        public double PrivateMb { get; internal set; }
        public double? Gpu3DPercent { get; internal set; }
        public double? GpuEncodePercent { get; internal set; }
        public string Status { get; internal set; }
        public LiveStatus Live { get; internal set; }
    }

    // 单线程使用。只跟踪本次会话做过的变更，不写注册表、不申请管理员权限。
    public sealed class MateRuntime : IDisposable
    {
        public string Version { get; private set; }
        public string Build { get; private set; }
        public string LauncherPath { get; private set; }
        public bool AutoMinimize { get; set; }
        public bool RestoreOnExit { get; set; }
        public bool LowerHelpers { get; set; }
        public string GameExe { get; set; }
        public bool CanControl { get; private set; }
        internal MateFrame LastFrame { get; private set; }
        internal bool WindowOwned { get { return owned != null; } }
        readonly TaskRoleIndex roleIndex = new TaskRoleIndex();
        readonly LiveMonitor liveMonitor = new LiveMonitor();
        public IReadOnlyDictionary<int,string> Roles { get { return roleIndex.Resolve(this); } }
        public bool? AiRequested { get { roleIndex.Resolve(this); return roleIndex.AiRequested; } }
        internal bool IsVerified(TrackedProcess p)
        {
            var windows = host as WindowsMateHost;
            TrackedProcess current;
            return !disposed && CanControl && windows != null && p != null && LastFrame != null &&
                LastFrame.Processes.TryGetValue(p.Pid, out current) && current.Born == p.Born &&
                String.Equals(current.Path, p.Path, StringComparison.OrdinalIgnoreCase) && windows.Verify(p);
        }

        internal bool TryAutoShow(MateWindow expected, bool hide)
        {
            CheckActive();
            if (!CanControl || LastFrame == null || expected == null || LastFrame.Window == null ||
                !expected.Matches(LastFrame.Window) || (hide && LastFrame.Window.Iconic) ||
                (!hide && (owned == null || !owned.Matches(expected))) || !host.Show(expected, hide))
                return false;
            owned = hide ? expected : null;
            automatic = false;
            return true;
        }

        readonly IMateHost host;
        readonly List<TrackedProcess> lowered = new List<TrackedProcess>();
        Dictionary<int,TrackedProcess> previous;
        readonly HashSet<int> stable = new HashSet<int>();
        long last;
        MateWindow owned;
        bool automatic, suppressed, disposed, lastGameForeground;
        string lastGame;

        public MateRuntime(string launcherPath)
        {
            if (String.IsNullOrWhiteSpace(launcherPath)) throw new ArgumentException("请选择直播伴侣启动器。");
            LauncherPath = Path.GetFullPath(launcherPath);
            var windows = new WindowsMateHost(LauncherPath);
            host = windows;
            Version = windows.Version;
            Build = windows.Build;
            CanControl = Version == "13.6.2";
            RestoreOnExit = true;
        }

        // 模拟测试从这个入口注入完整的进程、窗口和时钟，避免操作桌面。
        internal MateRuntime(IMateHost simulated, bool canControl)
        {
            host = simulated;
            CanControl = canControl;
            RestoreOnExit = true;
        }

        internal static string GameName(string value)
        {
            string name = (value ?? "").Trim().Trim('"');
            if (name.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return "";
            try { name = Path.GetFileName(name); }
            catch (ArgumentException) { return ""; }
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 4);
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                name == "直播伴侣" || name == "直播伴侣 Launcher") return "";
            return name + ".exe";
        }

        public RuntimeSnapshot Tick() { return Tick(true); }

        // 托盘模式仍执行窗口和辅助任务策略，切回桌面后重新建立采样基线。
        public RuntimeSnapshot Tick(bool collectMetrics)
        {
            CheckActive();
            string game = GameName(GameExe);
            MateFrame frame = host.Read(game, collectMetrics);
            LastFrame = frame;
            if (!String.Equals(game, lastGame, StringComparison.OrdinalIgnoreCase))
            {
                lastGame = game;
                lastGameForeground = false;
                suppressed = false;
            }
            if (frame.ForegroundKnown) lastGameForeground = frame.Game;
            var s = new RuntimeSnapshot {
                Running = frame.Processes.Count != 0, ProcessCount = frame.Processes.Count,
                HasWindow = frame.Window != null, Minimized = frame.Window != null && frame.Window.Iconic,
                GameForeground = lastGameForeground, Status = frame.Error
            };
            if (CanControl && s.Running && !String.IsNullOrEmpty(LauncherPath))
                s.Live = frame.Live = liveMonitor.Poll(frame, LauncherPath, CanControl);
            if (collectMetrics && s.Running)
            {
                long cpu = 0;
                stable.Clear();
                foreach (var p in frame.Processes.Values)
                {
                    s.PrivateMb += p.PrivateBytes < 0 ? Double.NaN : p.PrivateBytes / 1048576.0;
                    TrackedProcess old;
                    if (previous == null || !previous.TryGetValue(p.Pid, out old) ||
                        old.Born != p.Born || p.Cpu < old.Cpu) continue;
                    cpu += p.Cpu - old.Cpu;
                    stable.Add(p.Pid);
                }
                if (stable.Count != 0 && frame.Time > last)
                    s.CpuPercent = Math.Min(100, cpu * 100.0 / (frame.Time - last) / Environment.ProcessorCount);
                last = frame.Time;
                previous = frame.Processes;
                host.SampleGpu(stable, s);
            }
            else
            {
                if (!collectMetrics) s.PrivateMb = Double.NaN;
                if (previous != null) host.ResetGpu();
                previous = null;
            }

            int failures = ReleasePriorities(!LowerHelpers || !CanControl || !s.Running ? null : frame);
            bool helperFound = false;
            if (CanControl && LowerHelpers)
            {
                foreach (var p in frame.Processes.Values)
                {
                    if (!p.Auxiliary) continue;
                    helperFound = true;
                    if (lowered.Exists(q => q.Pid == p.Pid && q.Born == p.Born)) continue;
                    var result = host.ChangePriority(p, true);
                    if (result == ChangeResult.Changed) lowered.Add(p);
                    if (result == ChangeResult.Failed) failures++;
                }
            }
            s.LoweredCount = lowered.Count;

            // 全屏切换时系统可能暂时没有前台窗口。未知状态不能视作用户切出了游戏。
            bool watching = CanControl && AutoMinimize && game.Length != 0;
            bool shouldMinimize = watching && frame.ForegroundKnown && frame.Game;
            bool shouldRestore = !watching || (RestoreOnExit && frame.ForegroundKnown && !frame.Game);
            if (!watching || (frame.ForegroundKnown && !frame.Game)) suppressed = false;
            var w = frame.Window;
            if (owned != null && w != null && owned.Matches(w) && !w.Iconic)
            {
                // 用户自己展开，或系统没有接受上一次请求。本次游戏期间不再强行收起。
                suppressed = watching && (!frame.ForegroundKnown || frame.Game);
                owned = null;
            }
            if (owned != null && (!s.Running && String.IsNullOrEmpty(frame.Error) ||
                w != null && !owned.Matches(w))) owned = null;
            if (shouldRestore && automatic && owned != null && w != null)
            {
                if (host.Show(owned, false)) { owned = null; s.Status = "已请求还原直播伴侣。"; }
                else s.Status = "还原窗口未成功，可手动还原。";
            }
            else if (shouldMinimize && !suppressed && owned == null && w != null && !w.Iconic)
            {
                if (host.Show(w, true)) { owned = w; automatic = true; s.Status = "已请求收起直播伴侣。"; }
                else { suppressed = true; s.Status = "未能收起窗口，请检查程序权限。"; }
            }
            if (String.IsNullOrEmpty(s.Status))
                s.Status = !CanControl ? "当前版本仅监测" : !s.Running ? "等待直播伴侣启动" :
                    !s.HasWindow ? "已识别进程，未确认主窗口" :
                    AutoMinimize && !watching ? "未指定游戏，无法自动收起" :
                    watching && !frame.ForegroundKnown ? "前台程序待确认，保持窗口状态" :
                    shouldMinimize && suppressed && !s.Minimized ? "本次暂不自动收起" :
                    watching && !frame.Game && !s.Minimized ? "等待目标游戏切到前台" :
                    s.Minimized ? "伴侣窗口已收起" : "伴侣窗口已展开";
            if (failures != 0) s.Status += " · 部分辅助任务调度失败";
            else if (CanControl && LowerHelpers && s.Running && s.LoweredCount == 0)
                s.Status += helperFound ? " · 辅助任务无需调整" : " · 暂无可调度的检测或统计任务";
            return s;
        }

        public string Minimize() { return Toggle(true); }
        public string Restore() { return Toggle(false); }
        public string ToggleWindow() { return Toggle(null); }

        string Toggle(bool? request)
        {
            CheckActive();
            if (!CanControl) return "当前版本仅支持监测。";
            var frame = host.Read(GameName(GameExe), false);
            var w = frame.Window;
            if (w == null) return String.IsNullOrEmpty(frame.Error) ? "未找到可确认的直播伴侣主窗口。" : frame.Error;
            bool minimize = request ?? !w.Iconic;
            if (w.Iconic == minimize)
            {
                if (minimize && owned != null && owned.Matches(w)) automatic = false;
                if (!minimize) { suppressed = frame.Game; owned = null; }
                return minimize ? "伴侣窗口已经收起。" : "伴侣窗口已经展开。";
            }
            if (!host.Show(w, minimize)) return "窗口操作未成功，请检查程序权限。";
            owned = minimize ? w : null;
            automatic = false;
            suppressed = !minimize && frame.Game;
            return minimize ? "已请求收起直播伴侣。" : "已请求还原直播伴侣。";
        }

        internal static string TrimBlock(MateFrame frame)
        {
            if (!String.IsNullOrEmpty(frame.Error)) return frame.Error + "，已跳过。";
            if (frame.MediaPresent) return "检测到直播音视频服务，已跳过。";
            if (!frame.ForegroundKnown) return "无法确认前台程序，已跳过。";
            if (frame.Game) return "指定游戏正在前台，已跳过。";
            if (frame.Window == null) return "未确认伴侣主窗口，已跳过。";
            if (!frame.Window.Iconic) return "请先将直播伴侣最小化。";
            return null;
        }

        // 只响应手动请求。收缩工作集不会减少程序的已提交内存，再次使用时可能重新调页。
        public string TrimHelpers()
        {
            CheckActive();
            if (!CanControl) return "当前版本仅支持监测。";
            string game = GameName(GameExe);
            if (game.Length == 0) return "请先指定游戏进程，以便检查前台状态。";
            var frame = host.Read(game, false);
            string blocked = TrimBlock(frame);
            if (blocked != null) return blocked;
            int candidates = 0, changed = 0;
            foreach (var p in frame.Processes.Values)
            {
                if (!p.Auxiliary || p.Pid == frame.Window.Process.Pid) continue;
                candidates++;
                if (host.Trim(p, frame.Window, game)) changed++;
            }
            if (candidates == 0) return "当前没有符合条件的检测或统计进程。";
            if (changed == 0) return "辅助进程状态、签名或权限未通过复核，已跳过。";
            return "已对 " + changed + " 个辅助进程执行工作集收缩" +
                (changed < candidates ? "，其余已跳过" : "") + "。再次使用时可能重新载入。";
        }

        int ReleasePriorities(MateFrame keep)
        {
            int failed = 0;
            for (int i = lowered.Count - 1; i >= 0; i--)
            {
                var original = lowered[i];
                TrackedProcess current;
                if (keep != null && keep.Processes.TryGetValue(original.Pid, out current)
                    && current.Born == original.Born && current.Auxiliary) continue;
                if (host.ChangePriority(original, false) == ChangeResult.Failed) failed++;
                else lowered.RemoveAt(i);
            }
            return failed;
        }

        void CheckActive()
        {
            if (disposed) throw new ObjectDisposedException("MateRuntime");
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try
            {
                ReleasePriorities(null);
                if (owned != null) host.Show(owned, false);
            }
            finally { host.Dispose(); }
        }
    }

    internal enum ChangeResult { Unchanged, Changed, Failed }
    internal interface IMateHost : IDisposable
    {
        MateFrame Read(string game, bool collectMetrics);
        ChangeResult ChangePriority(TrackedProcess p, bool lower);
        bool Trim(TrackedProcess p, MateWindow expected, string game);
        bool Show(MateWindow window, bool minimize);
        void SampleGpu(HashSet<int> stablePids, RuntimeSnapshot snapshot);
        void ResetGpu();
    }
    internal sealed class TrackedProcess
    {
        public int Pid;
        public long Born, Cpu, PrivateBytes;
        public string Path;
        public bool Auxiliary;
    }
    internal sealed class MateWindow
    {
        public TrackedProcess Process;
        public IntPtr Handle;
        public bool Iconic;
        public bool Matches(MateWindow w)
        {
            return Handle == w.Handle && Process.Pid == w.Process.Pid && Process.Born == w.Process.Born;
        }
    }
    internal sealed class MateFrame
    {
        public readonly Dictionary<int,TrackedProcess> Processes = new Dictionary<int,TrackedProcess>();
        public long Time;
        public MateWindow Window;
        public bool Game, ForegroundKnown, MediaPresent;
        public int ForegroundPid;
        public string ForegroundExe;
        public LiveStatus Live;
        public string Error;
    }

    internal static class MateTrust
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct FileInfoData
        {
            public uint Size;
            [MarshalAs(UnmanagedType.LPWStr)] public string Name;
            public IntPtr Handle, KnownSubject;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct VerifyData
        {
            public uint Size;
            public IntPtr Callback, Client;
            public uint Ui, Revocation, Choice;
            public IntPtr File;
            public uint Action;
            public IntPtr State, Url;
            public uint Flags, Context;
            public IntPtr SignatureSettings;
        }
        [DllImport("wintrust.dll", ExactSpelling=true)]
        static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref VerifyData data);

        public static string Publisher(string path)
        {
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var file = new FileInfoData { Size = (uint)Marshal.SizeOf(typeof(FileInfoData)), Name = path };
            var p = Marshal.AllocHGlobal((int)file.Size);
            try
            {
                Marshal.StructureToPtr(file, p, false);
                // WinVerifyTrust 验证本地 Authenticode 签名，禁用联网查询和系统弹窗。
                var data = new VerifyData { Size = (uint)Marshal.SizeOf(typeof(VerifyData)),
                    Ui = 2, Choice = 1, File = p, Flags = 0x1000 };
                if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0) return null;
                using (var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
                    return cert.GetNameInfo(X509NameType.SimpleName, false);
            }
            catch (System.Security.Cryptography.CryptographicException) { return null; }
            finally
            {
                Marshal.DestroyStructure(p, typeof(FileInfoData));
                Marshal.FreeHGlobal(p);
            }
        }
    }

    internal sealed class MateGpu : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Value { public uint Status; public double Number; }
        [StructLayout(LayoutKind.Sequential)]
        struct Item { public IntPtr Name; public Value Value; }
        [DllImport("pdh.dll")] static extern uint PdhOpenQueryW(IntPtr source, UIntPtr tag, out IntPtr query);
        [DllImport("pdh.dll", CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query, string path, UIntPtr tag, out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
        IntPtr query, counter;
        bool unavailable, started;
        const uint MoreData = 0x800007D2;
        static readonly Regex NamePattern = new Regex(
            @"\Apid_([0-9]+)_(luid_0x[0-9a-f]+_0x[0-9a-f]+_phys_[0-9]+_eng_[0-9]+_engtype_(3D|VideoEncode))(?:#[0-9]+)?\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // 先合计同一物理引擎上的多个伴侣进程，再取每类引擎的峰值，避免多显卡简单相加。
        internal sealed class Totals
        {
            readonly HashSet<int> pids;
            readonly HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<string,double> sums = new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
            public double? ThreeD, Encode;
            public Totals(HashSet<int> stablePids) { pids = stablePids; }
            public void Add(string name, double number)
            {
                if (String.IsNullOrEmpty(name) || Double.IsNaN(number) || Double.IsInfinity(number) || number < 0) return;
                if (name.Length <= 4) return;
                int split = name.IndexOf('_', 4), pid;
                if (split <= 4 || !Int32.TryParse(name.Substring(4, split - 4), out pid) || !pids.Contains(pid)) return;
                var m = NamePattern.Match(name);
                if (!m.Success) return;
                string engine = m.Groups[2].Value;
                if (!seen.Add(pid + "_" + engine)) return;
                double total;
                sums.TryGetValue(engine, out total);
                sums[engine] = total = Math.Min(100, total + number);
                if (m.Groups[3].Value.Equals("3D", StringComparison.OrdinalIgnoreCase))
                    ThreeD = Math.Max(ThreeD ?? 0, total);
                else Encode = Math.Max(Encode ?? 0, total);
            }
        }

        public void Sample(HashSet<int> pids, RuntimeSnapshot s)
        {
            if (unavailable) return;
            try
            {
                if (query == IntPtr.Zero && (PdhOpenQueryW(IntPtr.Zero, UIntPtr.Zero, out query) != 0 ||
                    PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", UIntPtr.Zero, out counter) != 0))
                { unavailable = true; Dispose(); return; }
                if (PdhCollectQueryData(query) != 0) { started = false; return; }
                if (!started || pids.Count == 0) { started = true; return; }
                uint count, size = 0;
                int stride = Marshal.SizeOf(typeof(Item));
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    size = 0;
                    if (PdhGetFormattedCounterArrayW(counter, 0x200, ref size, out count, IntPtr.Zero) != MoreData ||
                        size == 0 || size > 16 * 1024 * 1024) return;
                    int capacity = (int)size;
                    var buffer = Marshal.AllocHGlobal(capacity);
                    try
                    {
                        uint status = PdhGetFormattedCounterArrayW(counter, 0x200, ref size, out count, buffer);
                        if (status == MoreData) continue;
                        if (status != 0 || count > capacity / stride) return;
                        var totals = new Totals(pids);
                        for (int i = 0; i < count; i++)
                        {
                            var item = (Item)Marshal.PtrToStructure(IntPtr.Add(buffer, i * stride), typeof(Item));
                            if (item.Value.Status <= 1)
                                totals.Add(Marshal.PtrToStringUni(item.Name), item.Value.Number);
                        }
                        s.Gpu3DPercent = totals.ThreeD;
                        s.GpuEncodePercent = totals.Encode;
                        return;
                    }
                    finally { Marshal.FreeHGlobal(buffer); }
                }
            }
            catch (DllNotFoundException) { unavailable = true; }
            catch (EntryPointNotFoundException) { unavailable = true; Dispose(); }
        }
        public void Dispose()
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
            query = counter = IntPtr.Zero;
            started = false;
        }
    }

    internal sealed class WindowsMateHost : IMateHost
    {
        const string MainName = "直播伴侣.exe";
        const string App = @"resources\app\app.content\";
        const string Modules = App + @"node_modules\@byted\";
        const string Media = Modules + @"mediasdk-client\lib\";
        static readonly StringComparer Eq = StringComparer.OrdinalIgnoreCase;
        // 限定相对路径。禁止按通用进程名或包含某段文字的命令行调度。
        static readonly HashSet<string> Auxiliary = new HashSet<string>(Eq) {
            App + "processinfo.exe", Media + "GPU_Detect.exe", Media + "RemoteSystemStatisticHost.exe",
            Modules + @"electron-systeminfo\exe\bin\x64\systeminfo.exe",
            Modules + @"electron-systeminfo\exe\bin\ia32\systeminfo.exe",
            Modules + @"electron-systeminfo\exe\bin\arm64\systeminfo.exe"
        };
        public string Version { get; private set; }
        public string Build { get; private set; }
        readonly string folder, main, publisher;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly MateGpu gpu = new MateGpu();
        readonly Dictionary<string,long> trusted = new Dictionary<string,long>(Eq);
        struct Relation { public int Pid, Parent; }
        // 复用紧凑的 PID 关系表，避免每轮为全机进程复制名字、构造字典和子列表。
        readonly List<Relation> links = new List<Relation>(512);
        readonly List<int> matches = new List<int>();
        static readonly int EntrySize = Marshal.SizeOf(typeof(Entry));
        static readonly int PidOffset = Marshal.OffsetOf(typeof(Entry), "Id").ToInt32();
        static readonly int ParentOffset = Marshal.OffsetOf(typeof(Entry), "Parent").ToInt32();
        static readonly int NameOffset = Marshal.OffsetOf(typeof(Entry), "Image").ToInt32();

        public WindowsMateHost(string launcher)
        {
            if (!File.Exists(launcher) || !Eq.Equals(Path.GetFileName(launcher), "直播伴侣 Launcher.exe"))
                throw new ArgumentException("请选择安装目录下的直播伴侣 Launcher.exe。");
            string root = Path.GetDirectoryName(launcher);
            string config = Path.Combine(root, "launcher_config.json");
            if (!File.Exists(config) || new FileInfo(config).Length > 65536)
                throw new InvalidDataException("无法识别直播伴侣安装目录。");
            var settings = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(config));
            object current;
            if (settings == null || !settings.TryGetValue("cur_path", out current) ||
                !Regex.IsMatch(current as string ?? "", @"\A[0-9]+(?:\.[0-9]+){2,4}\z"))
                throw new InvalidDataException("启动器没有有效的当前版本目录。");
            Build = (string)current;
            folder = Path.Combine(root, Build) + Path.DirectorySeparatorChar;
            main = Path.Combine(folder, MainName);
            if (!File.Exists(main)) throw new FileNotFoundException("当前版本的直播伴侣主程序不存在。");
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(main);
            Version = info.FileVersion;
            if (String.IsNullOrEmpty(Version) || info.ProductName != "直播伴侣" ||
                !(Eq.Equals((string)current, Version) || ((string)current).StartsWith(Version + ".", StringComparison.Ordinal)))
                throw new InvalidDataException("直播伴侣主程序版本与启动器记录不符。");
            publisher = MateTrust.Publisher(launcher);
            if (!Eq.Equals(publisher, "Douyin Vision Co., Ltd.") || !IsTrusted(main))
                throw new InvalidDataException("无法核实直播伴侣发行者签名。");
        }

        bool IsTrusted(string path)
        {
            try
            {
                long stamp = File.GetLastWriteTimeUtc(path).Ticks, saved;
                if (trusted.TryGetValue(path, out saved) && stamp == saved) return true;
                if (!Eq.Equals(publisher, MateTrust.Publisher(path))) return false;
                trusted[path] = stamp;
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        internal bool Verify(TrackedProcess p)
        {
            if (String.IsNullOrEmpty(p.Path) || (!p.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                && !TaskRoleIndex.IsModelPath(p.Path))) return false;
            using (var h = OpenProcess(0x1000, false, p.Pid))
                return SameProcess(h, p) && IsTrusted(p.Path);
        }

        // 双重校验：本次登录会话内的主程序绝对路径，以及属于它的同版本子进程树。
        public MateFrame Read(string game, bool collectMetrics)
        {
            var frame = new MateFrame { Time = clock.Elapsed.Ticks };
            int foreground;
            GetWindowThreadProcessId(GetForegroundWindow(), out foreground);
            matches.Clear();
            links.Clear();
            using (var snap = CreateToolhelp32Snapshot(2, 0))
            {
                IntPtr entry = Marshal.AllocHGlobal(EntrySize);
                try
                {
                    Marshal.WriteInt32(entry, EntrySize);
                    if (snap.IsInvalid || !Process32FirstW(snap, entry))
                    {
                        frame.Error = "暂时无法读取进程列表";
                        return frame;
                    }
                    IntPtr image = IntPtr.Add(entry, NameOffset);
                    do
                    {
                        int pid = Marshal.ReadInt32(entry, PidOffset);
                        links.Add(new Relation { Pid = pid, Parent = Marshal.ReadInt32(entry, ParentOffset) });
                        char first = (char)Marshal.ReadInt16(image);
                        if (pid != foreground && first != '直' && first != 'M' && first != 'm') continue;
                        string name = Marshal.PtrToStringUni(image);
                        if (Eq.Equals(name, MainName)) matches.Add(pid);
                        // 只要发现媒体服务就拒绝手动回收，哪怕服务归属尚未核实。
                        if (Eq.Equals(name, "MediaSDK_Server.exe")) frame.MediaPresent = true;
                        if (foreground > 0 && pid == foreground && !String.IsNullOrWhiteSpace(name))
                        {
                            frame.ForegroundKnown = true;
                            frame.ForegroundPid = pid;
                            frame.ForegroundExe = name;
                            frame.Game = Eq.Equals(name, game);
                        }
                    } while (Process32NextW(snap, entry));
                    if (Marshal.GetLastWin32Error() != 18) // ERROR_NO_MORE_FILES
                    {
                        frame.Error = "未能完整读取进程列表";
                        return frame;
                    }
                }
                finally { Marshal.FreeHGlobal(entry); }
            }
            if (matches.Count == 0) return frame;
            uint session;
            if (!ProcessIdToSessionId(GetCurrentProcessId(), out session))
            {
                frame.Error = "暂时无法核实当前桌面会话";
                return frame;
            }
            foreach (int pid in matches)
            {
                uint id;
                if (!ProcessIdToSessionId(pid, out id) || id != session) continue;
                var root = Inspect(pid, true, collectMetrics);
                if (root != null) frame.Processes.Add(pid, root);
            }
            if (frame.Processes.Count == 0)
            {
                frame.Error = "未能核实同名进程的安装路径、签名或会话";
                return frame;
            }
            // 进程快照不保证父进程排在子进程之前。只对已确认的分支查询进程句柄。
            bool added;
            do
            {
                added = false;
                for (int i = 0; i < links.Count; i++)
                {
                    var pair = links[i];
                    TrackedProcess parent;
                    if (!frame.Processes.TryGetValue(pair.Parent, out parent) || frame.Processes.ContainsKey(pair.Pid)) continue;
                    links[i] = new Relation();
                    var child = Inspect(pair.Pid, false, collectMetrics);
                    if (child == null || child.Born < parent.Born) continue;
                    frame.Processes.Add(pair.Pid, child);
                    added = true;
                }
            } while (added);
            bool duplicate = false;
            EnumWindows(delegate(IntPtr handle, IntPtr unused) {
                int pid;
                GetWindowThreadProcessId(handle, out pid);
                TrackedProcess owner;
                if (!frame.Processes.TryGetValue(pid, out owner) || !Eq.Equals(owner.Path, main) || !IsHome(handle)) return true;
                if (frame.Window != null) { duplicate = true; return false; }
                frame.Window = new MateWindow { Process = owner, Handle = handle, Iconic = IsIconic(handle) };
                return true;
            }, IntPtr.Zero);
            if (duplicate) { frame.Window = null; frame.Error = "发现多个候选主窗口，已暂停窗口操作"; }
            int current;
            if (GetWindowThreadProcessId(GetForegroundWindow(), out current) == 0 || current != foreground)
            {
                frame.ForegroundKnown = frame.Game = false;
                frame.ForegroundPid = 0;
                frame.ForegroundExe = null;
            }
            return frame;
        }

        TrackedProcess Inspect(int pid, bool root, bool collectMetrics)
        {
            using (var h = OpenProcess(0x1000, false, pid))
            {
                if (h.IsInvalid) return null;
                string path = ImagePath(h);
                if (path == null) return null;
                bool packaged = path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
                if (root ? !Eq.Equals(path, main) : !packaged && !TaskRoleIndex.IsModelPath(path)) return null;
                if ((root || !packaged) && !IsTrusted(path)) return null;
                long born, exit, kernel, user;
                if (!IsRunning(h) || !GetProcessTimes(h, out born, out exit, out kernel, out user)) return null;
                var process = new TrackedProcess { Pid = pid, Born = born, Path = path, Cpu = kernel + user,
                    PrivateBytes = -1, Auxiliary = !root && packaged && Auxiliary.Contains(path.Substring(folder.Length)) };
                if (collectMetrics)
                {
                    var mem = new Memory { Size = (uint)Marshal.SizeOf(typeof(Memory)) };
                    if (K32GetProcessMemoryInfo(h, ref mem, mem.Size)) process.PrivateBytes = (long)mem.PrivateUsage.ToUInt64();
                }
                return process;
            }
        }

        static string ImagePath(SafeFileHandle h)
        {
            int size = 2048;
            var result = new StringBuilder(size);
            return QueryFullProcessImageNameW(h, 0, result, ref size) ? result.ToString() : null;
        }
        static bool SameProcess(SafeFileHandle h, TrackedProcess p)
        {
            long born, exit, kernel, user;
            return !h.IsInvalid && IsRunning(h) && GetProcessTimes(h, out born, out exit, out kernel, out user) &&
                born == p.Born && Eq.Equals(ImagePath(h), p.Path);
        }
        static bool IsRunning(SafeFileHandle h)
        {
            // GetProcessTimes 的退出时间在进程存活时未定义。
            uint code;
            return GetExitCodeProcess(h, out code) && code == 259;
        }

        public ChangeResult ChangePriority(TrackedProcess p, bool lower)
        {
            if (!p.Auxiliary || !p.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ||
                !Auxiliary.Contains(p.Path.Substring(folder.Length))) return ChangeResult.Unchanged;
            using (var h = OpenProcess(0x1000 | 0x0200, false, p.Pid))
            {
                if (h.IsInvalid) return Marshal.GetLastWin32Error() == 87 ? ChangeResult.Unchanged : ChangeResult.Failed;
                if (!SameProcess(h, p)) return ChangeResult.Unchanged;
                // 只接受原本为普通优先级的辅助任务。恢复前检查是否被其他程序改过。
                const uint normal = 0x20, belowNormal = 0x4000;
                if (lower && !IsTrusted(p.Path)) return ChangeResult.Failed;
                if (GetPriorityClass(h) != (lower ? normal : belowNormal)) return ChangeResult.Unchanged;
                return SetPriorityClass(h, lower ? belowNormal : normal) ? ChangeResult.Changed : ChangeResult.Failed;
            }
        }

        public bool Trim(TrackedProcess p, MateWindow expected, string game)
        {
            if (!p.Auxiliary || String.IsNullOrEmpty(game) || !p.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ||
                !Auxiliary.Contains(p.Path.Substring(folder.Length)) || !IsTrusted(p.Path)) return false;
            // PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_QUOTA。保留同一进程对象，
            // 再次读取进程树与前台状态，避免使用过期 PID 或对已脱离伴侣的任务生效。
            using (var h = OpenProcess(0x1000 | 0x0100, false, p.Pid))
            {
                if (!SameProcess(h, p)) return false;
                var frame = Read(game, false);
                TrackedProcess fresh;
                int foreground;
                return MateRuntime.TrimBlock(frame) == null && expected.Matches(frame.Window) &&
                    frame.Processes.TryGetValue(p.Pid, out fresh) && fresh.Auxiliary &&
                    fresh.Born == p.Born && Eq.Equals(fresh.Path, p.Path) && SameProcess(h, p) &&
                    GetWindowThreadProcessId(GetForegroundWindow(), out foreground) != 0 && frame.ForegroundPid == foreground &&
                    IsIconic(expected.Handle) && K32EmptyWorkingSet(h);
            }
        }

        static bool IsHome(IntPtr window)
        {
            if (!IsWindowVisible(window) || GetWindow(window, 4) != IntPtr.Zero) return false;
            var title = new StringBuilder(256);
            GetWindowTextW(window, title, title.Capacity);
            return title.ToString() == "直播伴侣" || title.ToString() == "抖音直播伴侣";
        }
        public bool Show(MateWindow w, bool minimize)
        {
            int owner;
            using (var h = OpenProcess(0x1000, false, w.Process.Pid))
            {
                if (!SameProcess(h, w.Process) || !Eq.Equals(main, w.Process.Path) || !IsTrusted(main) ||
                    !IsHome(w.Handle) || GetWindowThreadProcessId(w.Handle, out owner) == 0 ||
                    owner != w.Process.Pid) return false;
                // 还原可能紧跟异步收起请求，窗口未及变为最小化时仍需按顺序投递还原。
                if (minimize && IsIconic(w.Handle)) return true;
                // SW_SHOWMINNOACTIVE / SW_SHOWNOACTIVATE 均不夺取前台游戏焦点。
                return ShowWindowAsync(w.Handle, minimize ? 7 : 4);
            }
        }
        public void SampleGpu(HashSet<int> stablePids, RuntimeSnapshot s)
        {
            gpu.Sample(stablePids, s);
        }
        public void ResetGpu() { gpu.Dispose(); }
        public void Dispose() { gpu.Dispose(); }

        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct Entry
        {
            public uint Size, Usage;
            public int Id;
            public UIntPtr Heap;
            public uint Module, Threads;
            public int Parent, Priority;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string Image;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Memory
        {
            public uint Size, Faults;
            public UIntPtr Peak, WorkingSet, PeakPool, Pool, PeakNonPaged, NonPaged, Commit, PeakCommit, PrivateUsage;
        }
        delegate bool EnumProc(IntPtr hwnd, IntPtr param);
        [DllImport("kernel32.dll")] static extern int GetCurrentProcessId();
        [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(int pid, out uint session);
        [DllImport("kernel32.dll")] static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern bool Process32FirstW(SafeFileHandle h, IntPtr e);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool Process32NextW(SafeFileHandle h, IntPtr e);
        [DllImport("kernel32.dll", SetLastError=true)] static extern SafeFileHandle OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(SafeFileHandle h, uint flags, StringBuilder path, ref int size);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(SafeFileHandle h, out long start, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(SafeFileHandle h, out uint code);
        [DllImport("kernel32.dll")] static extern bool K32GetProcessMemoryInfo(SafeFileHandle h, ref Memory data, uint bytes);
        [DllImport("kernel32.dll")] static extern bool K32EmptyWorkingSet(SafeFileHandle h);
        [DllImport("kernel32.dll")] static extern uint GetPriorityClass(SafeFileHandle h);
        [DllImport("kernel32.dll")] static extern bool SetPriorityClass(SafeFileHandle h, uint priority);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr context);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowTextW(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    }
}
