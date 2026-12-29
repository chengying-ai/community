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

        static string Line(DateTime utc, string message, int pid=303, int tid=404)
        {
            return "["+pid+":"+tid+":"+utc.ToLocalTime().ToString("yyyy-MM-dd/HH:mm:ss.fff",
                System.Globalization.CultureInfo.InvariantCulture)+":INFO] "+message;
        }

        static void Live(string root)
        {
            const string start="[MsApi] StartStream[0] type: STREAM_LIVE_RTMP, view: 0, ret:(0x0)";
            const string stop="[MsApi] StopStream[0], type: STREAM_LIVE_RTMP, view: 0, ret:(0x0)";
            const string on="[MsApi] SetDisplay index: 0 , show: 1", off="[MsApi] SetDisplay index: 0 , show: 0";
            const string done="[MsApi] SetDisplay res:0";
            const string connect="[Plugins::ByteRtmpStream::ConnectAndShake] success";
            const string profile="Profile Report: (ByteRtmpStream)";
            DateTime t=new DateTime(2026,10,15,13,35,10,DateTimeKind.Utc);
            var session=new LiveSession(303,t.AddSeconds(-1));
            session.Accept(Line(t.AddMinutes(-1),start),t);
            session.Accept(Line(t,start,40),t);
            session.Accept(Line(t,connect),t);
            session.Accept(Line(t,profile),t);
            Check(!session.Snapshot(t).IsLive, "跨进程、过期和单独网络活动不能确认开播");
            session.Accept(Line(t,off),t);
            session.Accept(Line(t,done,303,600),t);
            Check(!session.Snapshot(t).PreviewKnown, "跨线程响应");
            session.Accept(Line(t,off),t);
            session.Accept(Line(t.AddSeconds(5),done),t.AddSeconds(5));
            Check(!session.Snapshot(t.AddSeconds(5)).PreviewKnown, "超时响应");
            t=t.AddSeconds(6);
            session.Accept(Line(t,off),t);
            session.Accept(Line(t,"[MsApi] SetDisplay res:1"),t);
            Check(!session.Snapshot(t).PreviewKnown, "未成功的收起");
            session.Accept(Line(t,off),t);
            session.Accept(Line(t,done),t);
            Check(session.Snapshot(t).PreviewClosed, "已确认关闭预览");
            session.Accept(Line(t,on),t);
            Check(!session.Snapshot(t).PreviewClosed, "恢复请求即停止节能");
            session.Accept(Line(t,done),t);
            Check(session.Snapshot(t).PreviewKnown && !session.Snapshot(t).PreviewClosed, "展开确认");
            session.Accept(Line(t,"[MSGameCapture] GetWindow ret 1, target(test pid: 1234)"),t);
            Check(session.Snapshot(t).CapturedGamePid==1234, "已确认采集游戏");
            session.Accept(Line(t,"[MSGameCapture] Stop capture"),t);
            Check(session.Snapshot(t).CapturedGamePid==0, "采集停止");
            session.Accept(Line(t,"[giftIntent] llm output 模拟内容"),t);
            session.Accept(Line(t,start+" mediasdk-mate-ai-stream"),t);
            Check(session.Snapshot(t).AiGiftCount==1 && !session.Snapshot(t).IsLive, "识别流不算开播");

            session=new LiveSession(303,t.AddSeconds(-1));
            session.Accept(Line(t,start),t);
            Check(!session.Snapshot(t).IsLive, "仅请求开播");
            session.Accept(Line(t,"[Plugins::ByteRtmpStream::ConnectAndShake] begin"),t);
            session.Accept(Line(t,"[Plugins::TcpTransfer::CreateAndConnect] host: localhost.invalid, port: 443"),t);
            session.Accept(Line(t,"[Plugins::TcpTransfer::CreateAndConnect] Trying ip 192.0.2.8"),t);
            session.Accept(Line(t,connect),t);
            session.Accept(Line(t,"[MSVideoEncoder][0] Reconfig:"),t);
            session.Accept("  ---BITRATE---",t);
            session.Accept("  cur: 6800, last: 7000;",t);
            session.Accept(Line(t,"[AudioXAAC_ENC] Open Setting:"),t);
            session.Accept("    BITRATE: 192",t);
            session.Accept(Line(t,"[NV_ENC] Encode Serious Timeout"),t);
            session.Accept(Line(t,"Audio timestamp exceeds threshold"),t);
            session.Accept(Line(t,Drop+"3 frames, cached duration 1090ms."),t);
            session.Accept(Line(t,"NetBitrateAdjustEvent direction 1, estBitrate 6400"),t);
            var sample=session.Snapshot(t);
            Check(sample.IsLive && sample.RemoteIp=="192.0.2.8" && sample.RemotePort==443, "握手与端口");
            Check(sample.AudioKbps==192 && sample.EncoderKbps==6800 && sample.EstimatedKbps==6400 &&
                !sample.SpeedMbps.HasValue && !sample.DelayMs.HasValue, "编码、估算及实测分开");
            Check(sample.Congested && sample.DroppedFrames==3 && sample.BacklogMs==1090 &&
                sample.EncoderErrors==1 && sample.AudioErrors==1, "实时异常");
            Check(!session.Snapshot(t.AddSeconds(31)).Congested && !session.Snapshot(t.AddSeconds(46)).IsLive,
                "压力与推流证据分别过期");
            session.Accept(Line(t.AddSeconds(50),profile),t.AddSeconds(50));
            Check(session.Snapshot(t.AddSeconds(50)).IsLive, "新鲜报告");
            session.Accept(Line(t.AddSeconds(51),"[Plugins::TransferStream::Reconnect] will connect 600 ms later."),t.AddSeconds(51));
            session.Accept(Line(t.AddSeconds(51),profile),t.AddSeconds(51));
            Check(!session.Snapshot(t.AddSeconds(51)).IsLive && session.Snapshot(t.AddSeconds(51)).Reconnecting, "重连时撤销授权");
            session.Accept(Line(t.AddSeconds(52),stop),t.AddSeconds(52));
            session.Accept(Line(t.AddSeconds(53),profile),t.AddSeconds(53));
            sample=session.Snapshot(t.AddSeconds(53));
            Check(!sample.IsLive && sample.BroadcastKnown && sample.RemoteIp==null && sample.DroppedFrames==0, "结束清理");
            var monitor=new LiveMonitor();
            Check(!monitor.Poll(null,null,false).IsLive, "未连接时不读日志");
            string dir=Path.Combine(root,"媒体模拟"+Guid.NewGuid().ToString("N"));
            string app=Path.Combine(dir,"webcast_mate");
            string logs=Directory.CreateDirectory(Path.Combine(app,"logs")).FullName;
            string name=Path.Combine(logs,"13_6_2-"+t.ToLocalTime().ToString("yyyy-MM-dd-HH-mm-ss",System.Globalization.CultureInfo.InvariantCulture));
            string file=name+".txt", client=name+"-client.txt";
            try
            {
                File.WriteAllText(client,Line(t,start)+"\n"+Line(t,connect)+"\n");
                Check(LiveMonitor.Find(dir,t.AddSeconds(-1),t)==null,"排除客户端文件");
                File.WriteAllText(file,Line(t,start)+"\n"+Line(t,connect)+"\n"+Line(t,Drop+"8 frames, cached duration 630ms.")+"\n"+Line(t,stop));
                Check(LiveMonitor.Find(dir,t.AddSeconds(-1),t)==Path.GetFullPath(file),"识别当前服务器文件");
                Check(LiveMonitor.Find(dir,t.AddMinutes(1),t.AddMinutes(2))==null,"旧文件不能接管");
                sample=monitor.Read(file,303,t.AddSeconds(-1),t);
                Check(sample.IsLive && sample.DroppedFrames==8,"忽略半行及解析末尾");
                Check(monitor.Read(file,303,t.AddSeconds(-1),t).DroppedFrames==8,"不重复计数");
                Check(!monitor.Read(file,303,t.AddSeconds(1),t.AddSeconds(1)).IsLive,"进程号复用时旧日志无效");
                Check(monitor.Read(file,303,t.AddSeconds(-1),t).IsLive,"重新建立本次会话");
                File.AppendAllText(file,"\n");
                Check(!monitor.Read(file,303,t.AddSeconds(-1),t).IsLive,"补齐行后识别停播");
                File.WriteAllText(file,Line(t,profile)+"\n");
                Check(!monitor.Read(file,303,t.AddSeconds(-1),t).IsLive,"文件截断后重新确认");
            }
            finally
            {
                File.Delete(client);File.Delete(file);
                Directory.Delete(logs);Directory.Delete(app);Directory.Delete(dir);
            }
        }

        public static void Run(string tempRoot)
        {
            Directory.CreateDirectory(tempRoot);
            Live(Path.GetFullPath(tempRoot));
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
