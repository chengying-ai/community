using System;
using System.IO;
using System.Text;

namespace Chengying.Tests
{
    public static class SignalTests
    {
        const string Drop = "[Plugins::SendCache::CheckDropVideoFrame] Dropped ";

        static void Check(bool yes, string label)
        {
            if (!yes) throw new InvalidOperationException("推流诊断验证失败，" + label);
        }

        public static void Run(string tempRoot)
        {
            Directory.CreateDirectory(tempRoot);
            string path = Path.Combine(tempRoot, "模拟媒体日志" + Guid.NewGuid().ToString("N") + ".log");
            using (new FileStream(path, FileMode.CreateNew)) { }
            try
            {
                Check(StreamDiagnostics.Analyze(path).Contains("无法判断"), "空文件");
                string events = String.Join("\r\n", new string[] {
                    "rtmp://example.invalid/private?secret=DO_NOT_SHOW",
                    "[MsApi] SetDisplay index: 0 , show: 1",
                    "[MsApi] SetDisplay res:1",
                    "[MsApi] SetDisplay index: 0 , show: 0",
                    "[MsApi] SetDisplay res:0",
                    "[MsApi] SetDisplay index: 1 , show: 1",
                    "[MsApi] SetDisplay res:4",
                    Drop + "2 frames, remaining audioCnt 99, remaining videoCnt 6, cached duration 1200ms.",
                    Drop + "4 frames, cached duration 300ms.",
                    Drop + "4294967296 frames, cached duration 3000ms.",
                    "[MSAudioCaptureV1][123] WASAPI Device(ID) Timeout, Reconnecting",
                    "[Plugins::TransferStream::Reconnect] Skip Reconnect on status 1",
                    "[Plugins::TransferStream::Reconnect] will connect 650 ms later. current reconnect count: 1, total reconnect count: 2",
                    "[TransferStream] SendRtmpPacket Failed: 0x10",
                    "[NV_ENC] Encode Serious Timeout",
                    "[VPL_ENC] Failed to Encode",
                    "NetBitrateAdjustEvent direction 1, estBitrate 3000" });
                foreach (Encoding codec in new Encoding[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
                {
                    File.WriteAllText(path, events, codec);
                    string result;
                    using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
                        result = StreamDiagnostics.Analyze(path);
                    Check(File.ReadAllText(path, codec) == events, "只读");
                    Check(!result.Contains("DO_NOT_SHOW") && !result.Contains("example.invalid") &&
                        !result.Contains(path) && !result.Contains("模拟媒体日志"), "隐私");
                    Check(result.Contains("最后请求关闭") && result.Contains("返回值 0"), "区分主副预览");
                    Check(result.Contains("共 6 帧") && result.Contains("1200 毫秒"), "帧数和最大积压");
                    Check(result.Contains("计划重连 1 条") && result.Contains("数据发送失败 1 条"), "区分推流与声卡");
                    Check(result.Contains("视频编码失败或超时 2 条") && result.Contains("码率调整 1 条"), "编码与码率");
                }
                File.WriteAllText(path, "[MsApi] SetDisplay index: 0 , show: 1\n[MsApi] SetDisplay index: 2 , show: 0\n[MsApi] SetDisplay res:1");
                string summary = StreamDiagnostics.Analyze(path);
                Check(summary.Contains("最后请求开启") && !summary.Contains("返回值"), "副屏返回不归主屏");
                File.WriteAllText(path, "[MSAudioRender] Reconnecting Audio Name: Demo\nDropped 90 frames\n" +
                    "[TransferStream] SendRtmpPacket Failed: 0x%X\nNetBitrateAdjustEvent direction %d, estBitrate %d\n" +
                    "[Plugins::TransferStream::Reconnect] Skip Reconnect because PostTask failed\n" +
                    "[MsApi] SetDisplay index: 2 , show: 0");
                Check(StreamDiagnostics.Analyze(path).Contains("未找到"), "不误报其他模块");
                File.WriteAllText(path, Drop + "45 frames\n" + new string('A', 2 * 1024 * 1024) +
                    "\n" + Drop + "3 frames, cached duration 801ms.");
                summary = StreamDiagnostics.Analyze(path);
                Check(summary.Contains("末尾") && summary.Contains("共 3 帧"), "大文件只取尾部");
                File.WriteAllBytes(path, new byte[] { 0, 1, 2, 3, 4 });
                Check(StreamDiagnostics.Analyze(path).Contains("未识别到明文"), "二进制日志");
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
