using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Chengying
{
    // 仅检查用户选定的明文日志。统计的是日志片段中的记录，可能包含多场或多路直播。
    public static class StreamDiagnostics
    {
        const int TailLimit = 2 * 1024 * 1024;
        internal const int LineLimit = 16384;

        // 只接受带组件名的标志。例如声卡重新连接也会出现 Reconnecting。
        internal static readonly Regex Display = Pattern(@"\[MsApi\]\s+SetDisplay index:\s*(\d{1,5})\s*,\s*show:\s*([01])\b");
        internal static readonly Regex Result = Pattern(@"\[MsApi\]\s+SetDisplay res:\s*(-?[0-9]{1,10})\b");
        internal static readonly Regex Dropped = Pattern(@"\[Plugins::SendCache::CheckDropVideoFrame\]\s+Dropped\s+([0-9]{1,10})\s+frames\b");
        internal static readonly Regex Duration = Pattern(@"\bcached duration\s+([0-9]{1,10})\s*ms\b");
        internal static readonly Regex Retry = Pattern(@"\[Plugins::TransferStream::Reconnect\][^\r\n]{0,300}\bwill connect\s+[0-9]{1,10}\s*ms later\b");
        internal static readonly Regex PacketError = Pattern(@"\[TransferStream\] SendRtmpPacket Failed:\s*0x[0-9a-fA-F]{1,8}\b");
        internal static readonly Regex Adjustment = Pattern(@"\bNetBitrateAdjustEvent direction -?[0-9]{1,10},\s*estBitrate (-?[0-9]{1,10})\b");
        internal static readonly Regex Codec = Pattern(@"\[(?:NV_ENC|VPL_ENC|AMF_ENC)\]\s+Failed to Encode\b|\[NV_ENC\]\s+Encode Serious Timeout\b");

        internal static Regex Pattern(string expression)
        {
            return new Regex(expression, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
        }

        // 构造固定格式的摘要，不拼接日志正文、文件名、网络地址或异常详情。
        public static string Analyze(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) throw new ArgumentException("请选择一份媒体服务日志。");
            try
            {
                string file = Path.GetFullPath(path);
                if (file.StartsWith(@"\\", StringComparison.Ordinal) || file.IndexOf(':', 2) >= 0 ||
                    new DriveInfo(Path.GetPathRoot(file)).DriveType == DriveType.Network ||
                    (File.GetAttributes(file) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    throw new IOException();

                bool truncated;
                string content = ReadTail(file, out truncated);
                if (content.IndexOf('\0') >= 0)
                    return "未识别到明文日志，请选择 UTF-8 或带字节序标记的 UTF-16 文本。";
                var stats = new WindowStats();
                using (var reader = new StringReader(content))
                {
                    // 从文件中段读取时丢弃首行，避免把截断的消息当成完整记录。
                    if (truncated) reader.ReadLine();
                    string line;
                    while ((line = reader.ReadLine()) != null) stats.Add(line);
                }
                return stats.Summarize(truncated);
            }
            catch (RegexMatchTimeoutException) { throw new InvalidDataException("日志格式异常，分析已停止。"); }
            catch (Exception e)
            {
                if (e is ArgumentException || e is IOException || e is UnauthorizedAccessException ||
                    e is System.Security.SecurityException || e is NotSupportedException)
                    throw new IOException("无法读取这份日志，请选择本机可读的普通文本文件。");
                throw;
            }
        }

        static string ReadTail(string file, out bool truncated)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (!stream.CanSeek) throw new IOException();
                long length = stream.Length;
                int first = stream.ReadByte(), second = stream.ReadByte();
                bool little = first == 0xFF && second == 0xFE, big = first == 0xFE && second == 0xFF;
                Encoding encoding = little ? Encoding.Unicode : big ? Encoding.BigEndianUnicode : Encoding.UTF8;
                long start = Math.Max(0, length - TailLimit);
                if ((little || big) && start % 2 == 1) start++;
                truncated = start != 0;
                stream.Position = start;
                byte[] bytes = new byte[(int)(length - start)];
                int read = 0, count;
                while (read < bytes.Length && (count = stream.Read(bytes, read, bytes.Length - read)) > 0)
                    read += count;
                if (read != bytes.Length) throw new IOException();
                return encoding.GetString(bytes);
            }
        }

        sealed class WindowStats
        {
            string preview;
            int? result;
            bool expectingMain;
            int skipped, drops, retries, sendErrors, encErrors, adjustments;
            long frames;
            uint? longest;

            public void Add(string line)
            {
                if (line.Length > LineLimit) { skipped++; expectingMain = false; return; }
                if (line.IndexOf("[MsApi] SetDisplay", StringComparison.Ordinal) >= 0)
                {
                    Match request = Display.Match(line);
                    if (request.Success)
                    {
                        expectingMain = request.Groups[1].Value == "0";
                        if (expectingMain)
                        {
                            preview = request.Groups[2].Value == "0" ? "关闭" : "开启";
                            result = null;
                        }
                    }
                    else
                    {
                        Match response = Result.Match(line);
                        int code;
                        if (expectingMain && response.Success && Int32.TryParse(response.Groups[1].Value,
                            NumberStyles.Integer, CultureInfo.InvariantCulture, out code)) result = code;
                        expectingMain = false;
                    }
                }
                else if (line.IndexOf("[MsApi] StartStream[", StringComparison.Ordinal) >= 0 ||
                         line.IndexOf("[MsApi] StopStream[", StringComparison.Ordinal) >= 0)
                    expectingMain = false;

                Match drop = Dropped.Match(line);
                uint count;
                if (drop.Success && UInt32.TryParse(drop.Groups[1].Value, out count) && count > 0)
                {
                    frames += count;
                    drops++;
                    Match cache = Duration.Match(line, drop.Index + drop.Length);
                    uint ms;
                    if (cache.Success && UInt32.TryParse(cache.Groups[1].Value, out ms) &&
                        (!longest.HasValue || ms > longest.Value)) longest = ms;
                }
                if (Retry.IsMatch(line)) retries++;
                if (PacketError.IsMatch(line)) sendErrors++;
                if (Codec.IsMatch(line)) encErrors++;
                if (Adjustment.IsMatch(line)) adjustments++;
            }

            public string Summarize(bool truncated)
            {
                var output = new StringBuilder();
                output.Append(truncated ? "仅分析末尾 2 MiB" : "已分析所选文件");
                if (skipped > 0) output.AppendFormat("，略过 {0} 条超长记录", skipped);
                output.AppendLine("。以下为历史记录，可能跨场次。");
                if (preview == null && (drops + retries + sendErrors + encErrors + adjustments) == 0)
                    return output.Append("未找到可识别的预览或推流事件，无法判断运行情况。").ToString();
                if (preview != null)
                {
                    output.Append("主预览最后请求").Append(preview);
                    if (result.HasValue) output.AppendFormat("（后续返回值 {0}）", result.Value);
                    output.AppendLine("，当前状态未知。");
                }
                if (drops > 0)
                {
                    output.AppendFormat("发送缓存丢帧 {0} 条，共 {1} 帧", drops, frames);
                    if (longest.HasValue) output.AppendFormat("，丢帧时最长积压 {0} 毫秒", longest.Value);
                    output.AppendLine("。");
                }
                if (sendErrors > 0) output.AppendFormat("推流数据发送失败 {0} 条。", sendErrors).AppendLine();
                if (retries > 0) output.AppendFormat("计划重连 {0} 条。", retries).AppendLine();
                if (adjustments > 0) output.AppendFormat("码率调整 {0} 条。", adjustments).AppendLine();
                if (encErrors > 0) output.AppendFormat("视频编码失败或超时 {0} 条。", encErrors).AppendLine();
                return output.ToString().TrimEnd();
            }
        }
    }
}
