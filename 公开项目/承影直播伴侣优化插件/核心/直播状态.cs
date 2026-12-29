using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Chengying
{
    // 每轮生成独立快照。日志原文、账号、推流地址不进界面，不写文件。
    public sealed class LiveStatus
    {
        public bool IsLive, BroadcastKnown, PreviewKnown, PreviewClosed, Congested;
        public int MediaPid, CapturedGamePid, AiGiftCount;
        public long MediaBorn, DroppedFrames;
        public DateTime LastSignalUtc, CapturedGameUtc, AiVideoUtc, AiGiftUtc, StartedUtc;
        public int SendFailures, Retries, EncoderErrors, BitrateChanges, AudioErrors;
        public int? EncoderKbps, AudioKbps, EstimatedKbps;
        public uint? BacklogMs, MaxBacklogMs;
        public double? SpeedMbps, DelayMs, HostMbps, OtherMbps;
        public string BroadcastText = "等待直播伴侣启动", PreviewText = "待确认", StreamText = "等待推流数据";
        public bool Reconnecting, AudioSeen;
        internal string RemoteIp;
        internal int RemotePort;
    }

    // 只解析与当前 MediaSDK 进程号、进程创建时间都吻合的记录。每次启动服务重新计数。
    internal sealed class LiveSession
    {
        static readonly Regex Prefix = StreamDiagnostics.Pattern(
            @"^\uFEFF?\[(\d{1,10}):(\d{1,10}):[^\r\n]{0,24}?(\d{4}-\d\d-\d\d/\d\d:\d\d:\d\d\.\d{3})(?!\d)");
        static readonly Regex Start = StreamDiagnostics.Pattern(
            @"\[MsApi\] StartStream\[(\d{1,3})\] type: STREAM_LIVE_[A-Z0-9_]+,\s*view:\s*\d+,\s*ret:\(0x0+\)");
        static readonly Regex Stop = StreamDiagnostics.Pattern(
            @"\[MsApi\] StopStream\[0\],?\s*type: STREAM_LIVE_[A-Z0-9_]+,\s*view:\s*\d+,\s*ret:\(0x0+\)");
        static readonly Regex TcpPort = StreamDiagnostics.Pattern(
            @"\[Plugins::TcpTransfer::CreateAndConnect\] host: [^\r\n,]{1,255}, port:\s*(\d{1,5})\b");
        static readonly Regex TcpIp = StreamDiagnostics.Pattern(
            @"\[Plugins::TcpTransfer::CreateAndConnect\] Trying ip \[?([0-9A-Fa-f.:]{2,45})\]?(?=\s|,|$)");
        static readonly Regex GamePid = StreamDiagnostics.Pattern(@"\[MSGameCapture\] GetWindow ret 1, target\(.{0,640}?\bpid:\s*(\d{1,10})\b");
        static readonly Regex VideoRate = StreamDiagnostics.Pattern(@"\[MSVideoEncoder\].{0,100}?Reconfig:.*?---BITRATE---\s*cur:\s*(\d{1,6})\b");
        static readonly Regex Rate = StreamDiagnostics.Pattern(@"\bBITRATE:\s*(\d{1,6})\b");
        static readonly Regex CurrentRate = StreamDiagnostics.Pattern(@"\bcur:\s*(\d{1,6})\b");
        static readonly Regex Handshake = StreamDiagnostics.Pattern(@"\[Plugins::(?:ByteRtmpStream|RtmStream)::ConnectAndShake\] (begin|success)\b");
        readonly int pid;
        readonly DateTime born;
        DateTime lastRecord, lastSignal, start, stopped, pressure, lastCache, pendingDisplay, connected, attempt;
        DateTime gift, aiVideo, captured, videoRateTime, audioRateTime, estimatedTime;
        int gamePid, gifts, failures, retries, encoderErrors, audioErrors, changes;
        int? encoder, audio, estimated;
        long dropped;
        uint? backlog, maxBacklog;
        bool? preview, pending;
        bool waiting, audioSeen, multiple;
        string previewThread, pendingIp, address;
        int port, pendingPort;
        enum Section { None, Video, UpdatedVideo, CurrentRate, Audio, Profile }
        Section section;
        int remaining;
        DateTime sectionTime;

        internal LiveSession(int mediaPid, DateTime bornUtc)
        {
            pid = mediaPid; born = bornUtc;
        }

        static bool Recent(DateTime now, DateTime when, int seconds)
        {
            return when != DateTime.MinValue && now >= when && (now - when).TotalSeconds <= seconds;
        }

        // 编码器设置与性能报告有多行的格式。仅跟随本进程刚输出的已知标题，遇新日志头即结束。
        void Continue(string text)
        {
            if (section == Section.None || --remaining < 0 || text.Length == 0 || !Char.IsWhiteSpace(text[0]))
            { section = Section.None; return; }
            if (section == Section.Profile)
            {
                if (!waiting && start != DateTime.MinValue && sectionTime >= start &&
                    (text.Contains("(ByteRtmpStream)") || text.Contains("(RtmStream)")))
                { lastSignal = sectionTime; waiting = false; }
                return;
            }
            if (section == Section.UpdatedVideo && text.Contains("---BITRATE---")) section = Section.CurrentRate;
            if (section == Section.UpdatedVideo) return;
            var rate = (section == Section.CurrentRate ? CurrentRate : Rate).Match(text);
            int kbps;
            if (!rate.Success || !Int32.TryParse(rate.Groups[1].Value, out kbps) || kbps < 1) return;
            if (section == Section.Audio)
            {
                if (kbps < 2048) { audio = kbps; audioRateTime = sectionTime; }
            }
            else if (kbps <= 500000) { encoder = kbps; videoRateTime = sectionTime; }
            section = Section.None;
        }

        internal void Accept(string text, DateTime now)
        {
            if (text.Length == 0 || text.Length > StreamDiagnostics.LineLimit) { section = Section.None; return; }
            if (Char.IsWhiteSpace(text[0])) { Continue(text); return; }
            section = Section.None;
            var header = Prefix.Match(text);
            int source;
            DateTime time;
            if (!header.Success || !Int32.TryParse(header.Groups[1].Value, out source) || source != pid ||
                !DateTime.TryParseExact(header.Groups[3].Value, "yyyy-MM-dd/HH:mm:ss.fff",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out time)
                || time < born || time > now) return;
            if (time > lastRecord) lastRecord = time;
            sectionTime = time; remaining = 32;
            if (text.Contains("Profile Report:")) section = Section.Profile;
            else if (text.Contains("[MSVideoEncoder]") && text.Contains("Reconfig:"))
                section = text.Contains("---BITRATE---") ? Section.CurrentRate : Section.UpdatedVideo;
            else if (text.Contains("[AudioXAAC_ENC] Open Setting:")) section = Section.Audio;
            else if (text.Contains("[NVENC_") && text.Contains("_DIRECTX] Setting:")) section = Section.Video;
            if (text.Contains("[MsApi] SetDisplay "))
            {
                var req = StreamDiagnostics.Display.Match(text);
                if (req.Success)
                {
                    pending = null;
                    if (req.Groups[1].Value == "0")
                    {
                        preview = null; pending = req.Groups[2].Value == "0";
                        pendingDisplay = time; previewThread = header.Groups[2].Value;
                    }
                }
                else
                {
                    var result = StreamDiagnostics.Result.Match(text);
                    if (pending.HasValue && result.Success && result.Groups[1].Value == "0" &&
                        header.Groups[2].Value == previewThread && Recent(time, pendingDisplay, 4))
                        preview = pending;
                    pending = null;
                }
                return;
            }
            if (text.Contains("[MSGameCapture]"))
            {
                if (text.Contains("[MSGameCapture] Stop") || text.Contains("[MSGameCapture] Select("))
                { gamePid = 0; captured = DateTime.MinValue; }
                var match = GamePid.Match(text);
                int id;
                if (match.Success && Int32.TryParse(match.Groups[1].Value, out id) && id > 0)
                { gamePid = id; captured = time; }
                return;
            }
            if (text.Contains("[giftIntent] llm output")) { gift = time; gifts++; }
            if (text.Contains("mediasdk-mate-ai-stream"))
            {
                if (text.Contains("Stop") || text.Contains("Failed") || text.Contains("Disconnected"))
                    aiVideo = DateTime.MinValue;
                else if (text.Contains("StartStream[") && text.Contains("ret:(0x0)") ||
                         text.Contains("Profile Report:") && text.Contains("OnSchedule")) aiVideo = time;
                return;
            }
            if (text.Contains("[MsApi] StopStream[0]") && Stop.IsMatch(text))
            {
                start = DateTime.MinValue; stopped = time; lastSignal = DateTime.MinValue;
                encoder = audio = null; videoRateTime = audioRateTime = DateTime.MinValue;
                waiting = multiple = false; Disconnect(); ResetTotals(); return;
            }
            if (text.Contains("[MsApi] StartStream["))
            {
                Match m = Start.Match(text);
                if (!m.Success) return;
                if (m.Groups[1].Value != "0") { multiple = true; return; }
                if (!Recent(time, connected, 15) || start != DateTime.MinValue)
                {
                    connected = DateTime.MinValue; address = null; port = 0;
                }
                ResetTotals();
                start = time; stopped = DateTime.MinValue;
                lastSignal = connected == DateTime.MinValue ? DateTime.MinValue : time;
                waiting = false;
                if (!Recent(time, videoRateTime, 12)) encoder = null;
                if (!Recent(time, audioRateTime, 12)) audio = null;
                return;
            }
            if (text.Contains("ConnectAndShake]"))
            {
                var shake = Handshake.Match(text);
                if (shake.Success)
                {
                    if (shake.Groups[1].Value == "begin") { Disconnect(); attempt = time; }
                    else
                    {
                        connected = time;
                        if (Recent(time, attempt, 30) && pendingIp != null && pendingPort > 0)
                        { address = pendingIp; port = pendingPort; }
                        else { address = null; port = 0; }
                        pendingIp = null; pendingPort = 0; attempt = DateTime.MinValue;
                        if (start != DateTime.MinValue && time >= start) { lastSignal = time; waiting = false; }
                    }
                }
                return;
            }
            if (text.Contains("[Plugins::TcpTransfer::CreateAndConnect]") && Recent(time, attempt, 30))
            {
                Match host = TcpPort.Match(text), ip = TcpIp.Match(text);
                int number;
                if (host.Success)
                {
                    pendingIp = null;
                    pendingPort = Int32.TryParse(host.Groups[1].Value, out number) && number <= 65535 ? number : 0;
                }
                if (ip.Success && pendingPort > 0)
                {
                    IPAddress endpoint;
                    pendingIp = IPAddress.TryParse(ip.Groups[1].Value, out endpoint) &&
                        !IPAddress.IsLoopback(endpoint) && !endpoint.Equals(IPAddress.Any) &&
                        !endpoint.Equals(IPAddress.IPv6Any) ? endpoint.ToString() : null;
                }
                return;
            }
            if (text.Contains("[MSVideoEncoder]") || text.Contains("[NVENC_") || text.Contains("[AudioXAAC_ENC]"))
            {
                var rate = text.Contains("[MSVideoEncoder]") ? VideoRate.Match(text) : Rate.Match(text);
                int kbps;
                if (rate.Success && Int32.TryParse(rate.Groups[1].Value, out kbps) && kbps > 0 && kbps <= 500000)
                {
                    if (text.Contains("[AudioXAAC_ENC] Open Setting:") && kbps < 2048) { audio = kbps; audioRateTime = time; }
                    else if (text.Contains("[MSVideoEncoder]") || text.Contains("_DIRECTX] Setting:"))
                    { encoder = kbps; videoRateTime = time; }
                }
            }
            if (start == DateTime.MinValue || time < start) return;
            bool retry = text.Contains("TransferStream::Reconnect]") && StreamDiagnostics.Retry.IsMatch(text);
            if (retry || text.Contains("StreamDisconnected") && !text.Contains("RTC"))
            {
                if (retry) retries++;
                pressure = time; waiting = true; Disconnect(); return;
            }
            if (!waiting && text.Contains("Profile Report:") && (text.Contains("(ByteRtmpStream)") || text.Contains("(RtmStream)")))
            { lastSignal = time; waiting = false; }
            if (text.Contains("[MSStreamSession][PCMStreamOfAudioTrack[0]] Start(begin,") ||
                text.Contains("[AudioXAAC_ENC] Open Setting:")) audioSeen = true;
            if (text.Contains("Audio timestamp exceeds threshold") || text.Contains("AudioUnderrun")) audioErrors++;
            if (text.Contains("encoder overload") || text.Contains("_ENC]") && StreamDiagnostics.Codec.IsMatch(text)) encoderErrors++;
            if (text.Contains("SendRtmpPacket") && StreamDiagnostics.PacketError.IsMatch(text))
            { failures++; pressure = time; }
            if (text.Contains("NetBitrateAdjustEvent"))
            {
                var m = StreamDiagnostics.Adjustment.Match(text);
                int value;
                if (m.Success)
                {
                    changes++;
                    if (Int32.TryParse(m.Groups[1].Value, out value) && value > 0 && value <= 500000)
                    { estimated = value; estimatedTime = time; }
                }
            }
            if (text.Contains("SendCache::CheckDropVideoFrame]"))
            {
                var m = StreamDiagnostics.Dropped.Match(text);
                uint count;
                if (!m.Success || !UInt32.TryParse(m.Groups[1].Value, out count) || count == 0) return;
                dropped += count; pressure = time;
                uint ms;
                var delay = StreamDiagnostics.Duration.Match(text, m.Index + m.Length);
                if (delay.Success && UInt32.TryParse(delay.Groups[1].Value, out ms))
                {
                    backlog = ms; lastCache = time;
                    if (!maxBacklog.HasValue || ms > maxBacklog.Value) maxBacklog = ms;
                }
            }
        }
        void Disconnect()
        {
            address = pendingIp = null; port = pendingPort = 0;
            attempt = connected = lastSignal = DateTime.MinValue;
        }
        void ResetTotals()
        {
            changes = failures = retries = encoderErrors = audioErrors = 0; dropped = 0;
            pressure = lastCache = estimatedTime = DateTime.MinValue;
            estimated = null; backlog = maxBacklog = null; audioSeen = false;
        }
        internal LiveStatus Snapshot(DateTime now)
        {
            bool active = Recent(now, lastSignal, 45) && start != DateTime.MinValue && !waiting;
            bool ended = stopped != DateTime.MinValue && Recent(now, lastRecord, 45);
            bool known = preview.HasValue && Recent(now, lastRecord, 45);
            bool retry = waiting && Recent(now, pressure, 45);
            return new LiveStatus {
                MediaPid = pid, MediaBorn = born.ToFileTimeUtc(),
                IsLive = active, BroadcastKnown = active || ended, PreviewKnown = known,
                PreviewClosed = known && preview.Value, Congested = active && Recent(now, pressure, 30),
                BroadcastText = active ? "直播中" : ended ? "直播已结束" : retry ? "推流中断" :
                    start != DateTime.MinValue ? "等待推流确认" : "尚未确认开播",
                StreamText = retry ? "正在等待重新连接" : !active ? "等待推流数据" :
                    Recent(now, pressure, 30) ? "近期发送不畅" : "已确认推流",
                PreviewText = !known ? "待确认" : preview.Value ? "已关闭" : "已开启",
                LastSignalUtc = lastSignal, StartedUtc = start, Reconnecting = retry,
                RemoteIp = active && !multiple ? address : null, RemotePort = active && !multiple ? port : 0,
                CapturedGamePid = Recent(now, lastRecord, 45) ? gamePid : 0, CapturedGameUtc = captured,
                AiVideoUtc = aiVideo, AiGiftUtc = gift, AiGiftCount = gifts,
                EncoderKbps = active && !multiple ? encoder : null, AudioKbps = active ? audio : null,
                EstimatedKbps = active && Recent(now, estimatedTime, 30) ? estimated : null,
                BacklogMs = active && Recent(now, lastCache, 30) ? backlog : null,
                MaxBacklogMs = maxBacklog, SendFailures = failures, DroppedFrames = dropped, Retries = retries,
                BitrateChanges = changes, AudioSeen = audioSeen || audio.HasValue, AudioErrors = audioErrors,
                EncoderErrors = encoderErrors
            };
        }
    }

    internal sealed class LiveMonitor
    {
        const int Limit = 2 * 1024 * 1024;
        static readonly Regex Name = StreamDiagnostics.Pattern(
            @"\A13_6_2(?:_638791055)?-(\d{4}-\d\d-\d\d-\d\d-\d\d-\d\d)\.txt\z");
        LiveSession session;
        readonly StreamMeter meter = new StreamMeter();
        long offset, serviceStart, stamped;
        int servicePid;
        string logPath, directory;
        DateTime searchAfter, lastWrite, readingBirth;
        int readingPid;

        void ClearLog()
        {
            session = null; logPath = null; offset = 0; searchAfter = lastWrite = DateTime.MinValue;
            meter.Poll(null);
        }

        // frame 由已核实安装目录、签名和会话的进程树构造。进程同名、单独提供日志均不能触发直播保障。
        internal LiveStatus Poll(MateFrame frame, string launcherPath, bool verified)
        {
            try
            {
                if (!verified || frame == null || frame.Processes.Count == 0 ||
                    !String.IsNullOrEmpty(frame.Error) || String.IsNullOrEmpty(launcherPath))
                    return Unknown("等待直播伴侣启动");
                string root = Path.Combine(Path.GetDirectoryName(launcherPath), "13.6.2.638791055");
                string main = Path.Combine(root, "直播伴侣.exe");
                string sdk = Path.Combine(root, @"resources\app\app.content\node_modules\@byted\mediasdk-client\lib\MediaSDK_Server.exe");
                TrackedProcess media = null;
                long first = Int64.MaxValue;
                foreach (var p in frame.Processes.Values)
                {
                    if (String.Equals(p.Path, main, StringComparison.OrdinalIgnoreCase)) first = Math.Min(first, p.Born);
                    if (!String.Equals(p.Path, sdk, StringComparison.OrdinalIgnoreCase)) continue;
                    if (media != null) return Unknown("有多个媒体服务，暂不判断");
                    media = p;
                }
                if (media == null || media.Pid < 1 || media.Born < first || first < 1) return Unknown("等待伴侣媒体服务");
                long stamp = File.GetLastWriteTimeUtc(sdk).Ticks;
                if (servicePid != media.Pid || serviceStart != media.Born || stamp != stamped)
                {
                    ClearLog();
                    if (!String.Equals(MateTrust.Publisher(sdk), "Douyin Vision Co., Ltd.", StringComparison.OrdinalIgnoreCase))
                        return Unknown("媒体服务签名未确认");
                    servicePid = media.Pid; serviceStart = media.Born; stamped = stamp;
                    directory = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                }
                DateTime now = DateTime.UtcNow;
                if (now >= searchAfter)
                {
                    string selected = Find(directory, DateTime.FromFileTimeUtc(first), now);
                    if (!String.Equals(logPath, selected, StringComparison.OrdinalIgnoreCase))
                    { ClearLog(); logPath = selected; }
                    searchAfter = now.AddSeconds(8);
                }
                if (logPath == null) return new LiveStatus { BroadcastText = "等待本次直播记录" };
                LiveStatus status = Read(logPath, servicePid, DateTime.FromFileTimeUtc(serviceStart), now);
                meter.Poll(status);
                return status;
            }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException || e is ArgumentException ||
                    e is NotSupportedException || e is System.Security.SecurityException ||
                    e is RegexMatchTimeoutException || e is System.Security.Cryptography.CryptographicException)) throw;
                ClearLog();
                return new LiveStatus { BroadcastText = "暂时无法读取直播状态" };
            }
        }
        LiveStatus Unknown(string text)
        {
            ClearLog(); servicePid = 0; serviceStart = 0;
            return new LiveStatus { BroadcastText = text };
        }
        static bool Link(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        internal static string Find(string home, DateTime began, DateTime now)
        {
            if (String.IsNullOrEmpty(home) || home.StartsWith(@"\\",StringComparison.Ordinal) ||
                new DriveInfo(Path.GetPathRoot(home)).DriveType == DriveType.Network) return null;
            string file = null;
            foreach (string folder in new[]{"webcast_mate","直播伴侣","抖音直播伴侣"})
            {
                string parent = Path.Combine(home,folder), logs = Path.Combine(parent,"logs");
                if (!Directory.Exists(logs) || Link(parent) || Link(logs)) continue;
                foreach (string item in Directory.EnumerateFiles(logs, "13_6_2*.txt", SearchOption.TopDirectoryOnly))
                {
                    Match m = Name.Match(Path.GetFileName(item));
                    DateTime time;
                    if (!m.Success || !DateTime.TryParseExact(m.Groups[1].Value,"yyyy-MM-dd-HH-mm-ss",
                        CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal,out time)
                        || time.AddSeconds(1) < began || time > now || Link(item)) continue;
                    if (file != null) return null;
                    file = item;
                }
            }
            return file;
        }
        // 只读最后 2 MiB，随后只取新增的完整行。文件回退、覆盖或服务重启时丢弃旧状态。
        internal LiveStatus Read(string file, int pid, DateTime born, DateTime now)
        {
            if (Link(file)) throw new IOException();
            using (var stream = new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            {
                long end = stream.Length;
                DateTime write = File.GetLastWriteTimeUtc(file);
                bool midLine = false;
                if (session == null || readingPid != pid || readingBirth != born || offset > end || end - offset > Limit ||
                    end == offset && lastWrite != write)
                {
                    readingPid = pid;
                    readingBirth = born;
                    session = new LiveSession(pid, born);
                    offset = Math.Max(0,end - Limit);
                    midLine = offset != 0;
                }
                if (offset < end)
                {
                    stream.Position = offset;
                    byte[] data = new byte[(int)(end-offset)];
                    int used = 0;
                    while (used < data.Length)
                    {
                        int n = stream.Read(data,used,data.Length-used);
                        if (n == 0) throw new IOException();
                        used += n;
                    }
                    int from = 0;
                    for (int i=0;i<used;i++)
                    {
                        if(data[i]!='\n')continue;
                        int count=i-from;
                        if (!midLine && count > 0 && count <= StreamDiagnostics.LineLimit)
                            session.Accept(Encoding.UTF8.GetString(data,from,count),now);
                        else session.Accept("",now);
                        midLine=false;
                        from=i+1;
                    }
                    offset+=from;
                }
                lastWrite = write;
            }
            return session.Snapshot(now);
        }
    }
}
namespace Chengying
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Net;
    using System.Net.Sockets;
    using System.Runtime.InteropServices;
    using Microsoft.Win32.SafeHandles;

    // 仅读 Windows 已有的 TCP 统计。未启用 EStats 时保留空值，不修改连接设置。
    internal sealed class StreamMeter
    {
        [StructLayout(LayoutKind.Sequential)]
        struct TcpRow
        {
            public int State, LocalAddress, LocalPort, RemoteAddress, RemotePort;
        }

        [DllImport("kernel32.dll", SetLastError=true)]
        static extern SafeFileHandle OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        static extern bool GetProcessTimes(SafeFileHandle p, out long born, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll")]
        static extern uint WaitForSingleObject(SafeFileHandle p, uint timeout);
        [DllImport("iphlpapi.dll")]
        static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int type, uint reserved);
        [DllImport("iphlpapi.dll")]
        static extern uint GetPerTcpConnectionEStats(ref TcpRow row, int type, out byte enabled, uint rwVersion, uint rwSize,
            IntPtr ros, uint rosVersion, uint rosSize, [Out] byte[] rod, uint rodVersion, uint rodSize);
        [DllImport("iphlpapi.dll")]
        static extern uint GetIfTable2(out IntPtr table);
        [DllImport("iphlpapi.dll")]
        static extern void FreeMibTable(IntPtr table);

        long born, bound, previousTime;
        int pid, sourcePort;
        ulong? previousSent;
        Dictionary<long,ulong> previousNics;

        // x64 MIB_TCPTABLE_OWNER_MODULE。只提取唯一已连接的行，连接创建时间比对进程启动时间。
        static bool SelectRow(IntPtr table, int bytes, LiveStatus s, int address, int port, out TcpRow row, out long stamp)
        {
            const int start = 8, stride = 160;
            row = new TcpRow();
            stamp = 0;
            if (bytes < start) return false;
            int count = Marshal.ReadInt32(table);
            if (count < 0 || count > (bytes - start) / stride) return false;
            for (int i = 0; i < count; i++)
            {
                IntPtr p = IntPtr.Add(table, start + i * stride);
                if (Marshal.ReadInt32(p,20) != s.MediaPid || Marshal.ReadInt32(p) != 5 ||
                    Marshal.ReadInt32(p,12) != address || (Marshal.ReadInt32(p,16) & 65535) != port) continue;
                if (stamp != 0) return false;
                stamp = Marshal.ReadInt64(p,24);
                if (stamp < s.MediaBorn) return false;
                row = (TcpRow)Marshal.PtrToStructure(p, typeof(TcpRow));
            }
            return stamp != 0 && (row.LocalPort & 65535) != 0;
        }

        static bool Find(LiveStatus s, int address, int port, out TcpRow row, out long stamp)
        {
            row = new TcpRow();
            stamp = 0;
            int size = 0;
            uint result = GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 7, 0);
            for (int i = 0; i < 2 && result == 122 && size >= 8 && size <= 16 * 1024 * 1024; i++)
            {
                int capacity = size;
                IntPtr memory = Marshal.AllocHGlobal(capacity);
                try
                {
                    result = GetExtendedTcpTable(memory, ref size, false, 2, 7, 0);
                    if (result == 0 && size <= capacity)
                        return SelectRow(memory, size, s, address, port, out row, out stamp);
                }
                finally { Marshal.FreeHGlobal(memory); }
            }
            return false;
        }

        // MIB_IF_TABLE2 / MIB_IF_ROW2。只累计运行中的硬件网卡，避免把隧道和过滤器再算一次。
        static Dictionary<long,ulong> PhysicalAdapters()
        {
            IntPtr table;
            if (GetIfTable2(out table) != 0 || table == IntPtr.Zero) return null;
            try
            {
                int n = Marshal.ReadInt32(table);
                if (n < 1 || n > 8192) return null;
                var values = new Dictionary<long,ulong>();
                for (int i = 0; i < n; i++)
                {
                    IntPtr p = IntPtr.Add(table, 8 + 1352 * i);
                    if ((Marshal.ReadByte(p,1152) & 3) != 1 || Marshal.ReadInt32(p,1156) != 1) continue;
                    values[Marshal.ReadInt64(p)] = unchecked((ulong)Marshal.ReadInt64(p,1280));
                }
                return values.Count == 0 ? null : values;
            }
            finally { FreeMibTable(table); }
        }

        static double? HostRate(Dictionary<long,ulong> a, Dictionary<long,ulong> b, double seconds)
        {
            if (a == null || b == null || b.Count == 0 || a.Count != b.Count) return null;
            double bytes = 0;
            foreach (var item in b)
            {
                ulong before;
                if (!a.TryGetValue(item.Key, out before) || item.Value < before) return null;
                bytes += item.Value - before;
            }
            return bytes * 8 / 1000000 / seconds;
        }

        void Sample(LiveStatus s, long stamp, int port, long ticks, ulong? sent, double? rtt, Dictionary<long,ulong> nics)
        {
            s.DelayMs = rtt;
            double dt = (ticks - previousTime) / (double)Stopwatch.Frequency;
            if (previousTime != 0 && pid == s.MediaPid && born == s.MediaBorn && bound == stamp &&
                sourcePort == port && dt > 0 && dt <= 15)
            {
                if (dt < 0.25) return;
                if (sent.HasValue && previousSent.HasValue && sent.Value >= previousSent.Value)
                    s.SpeedMbps = (sent.Value - previousSent.Value) * 8.0 / 1000000 / dt;
                s.HostMbps = HostRate(previousNics, nics, dt);
                // 近似剩余流量，含协议开销。本机和推流读数不一致时不推算。
                if (s.HostMbps >= s.SpeedMbps) s.OtherMbps = s.HostMbps - s.SpeedMbps;
            }
            pid = s.MediaPid;
            born = s.MediaBorn;
            bound = stamp;
            sourcePort = port;
            previousSent = sent;
            previousNics = nics;
            previousTime = ticks;
        }

        bool Read(LiveStatus s)
        {
            IPAddress ip;
            if (IntPtr.Size != 8 || !s.IsLive || s.MediaPid <= 0 || s.MediaBorn <= 0 ||
                s.RemotePort < 1 || s.RemotePort > 65535 || !IPAddress.TryParse(s.RemoteIp, out ip) ||
                ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any)) return false;
            int address = BitConverter.ToInt32(ip.GetAddressBytes(), 0);
            int port = unchecked((ushort)IPAddress.HostToNetworkOrder((short)s.RemotePort));
            using (var h = OpenProcess(0x101000, false, s.MediaPid))
            {
                long birth, end, kernel, user, stamp, checkStamp;
                TcpRow row, check;
                if (h.IsInvalid || !GetProcessTimes(h, out birth, out end, out kernel, out user) || birth != s.MediaBorn ||
                    WaitForSingleObject(h, 0) != 258 || !Find(s, address, port, out row, out stamp)) return false;
                byte enabled;
                ulong? sent = null;
                double? rtt = null;
                // TCP_ESTATS_DATA_ROD_v0.DataBytesOut 和 TCP_ESTATS_PATH_ROD_v0.SmoothedRtt。
                var data = new byte[96];
                var path = new byte[160];
                if (GetPerTcpConnectionEStats(ref row, 1, out enabled, 0, 1, IntPtr.Zero, 0, 0, data, 0, 96) == 0 && enabled == 1)
                    sent = BitConverter.ToUInt64(data, 0);
                if (GetPerTcpConnectionEStats(ref row, 3, out enabled, 0, 1, IntPtr.Zero, 0, 0, path, 0, 160) == 0 &&
                    enabled == 1 && BitConverter.ToUInt32(path,128) > 0)
                {
                    uint ms = BitConverter.ToUInt32(path,108);
                    if (ms != UInt32.MaxValue) rtt = ms;
                }
                var nics = PhysicalAdapters();
                long ticks = Stopwatch.GetTimestamp();
                if (!Find(s, address, port, out check, out checkStamp) || checkStamp != stamp ||
                    row.LocalAddress != check.LocalAddress || row.LocalPort != check.LocalPort ||
                    WaitForSingleObject(h, 0) != 258) return false;
                Sample(s, stamp, row.LocalPort, ticks, sent, rtt, nics);
                return true;
            }
        }

        internal void Poll(LiveStatus s)
        {
            bool ok = false;
            try
            {
                if (s == null) return;
                s.SpeedMbps = s.DelayMs = s.HostMbps = s.OtherMbps = null;
                ok = Read(s);
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (System.Security.SecurityException) { }
            finally
            {
                if (!ok) { previousTime = 0; previousSent = null; previousNics = null; }
            }
        }
    }
}
