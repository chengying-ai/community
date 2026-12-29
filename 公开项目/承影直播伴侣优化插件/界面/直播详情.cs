using System;
using System.Windows;
using System.Windows.Controls;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        TextBlock liveBanner, liveHint, liveVideo, liveAudio, livePreview, liveAi, liveGame, liveFaults;
        TextBlock streamSpeed, streamBacklog, streamDelay, streamShield, streamOther, streamFaults;

        TextBlock LiveValue(string title)
        {
            var value = Label("等待数据", 15, true);
            value.TextAlignment = TextAlignment.Right;
            value.MaxWidth = 302;
            Row(title, null, value);
            return value;
        }
        void LiveBanner()
        {
            var panel = new StackPanel();
            liveBanner = Label("", 18, true);
            liveHint = Label("", 14, false, muted);
            liveHint.Margin = new Thickness(0, 7, 0, 0);
            panel.Children.Add(liveBanner);
            panel.Children.Add(liveHint);
            body.Children.Add(new Border { Background=B("#ECEAE5"), CornerRadius=new CornerRadius(10),
                Padding=new Thickness(16,14,16,14), Margin=new Thickness(0,0,0,6), Child=panel });
        }
        void LivePage()
        {
            Heading("直播详情", "开播后自动更新画面、声音与推流状态。");
            LiveBanner();
            string settings = QualitySummary();
            if (quality == null) Row("已保存的画面", settings, Btn("查看画质", () => OpenChild(11)));
            else
            {
                LiveValue("已保存的画面").Text = quality.Resolution+"　"+quality.Original.Fps+" 帧　"+quality.Bitrate+" kbps";
                LiveValue("编码方式").Text = quality.Codec+"　"+(quality.Original.Preset??"").ToUpperInvariant();
            }
            livePreview = LiveValue("主预览");
            liveVideo = LiveValue("视频编码码率");
            liveAudio = LiveValue("直播声音");
            liveAi = LiveValue("伴侣 AI");
            liveGame = LiveValue("游戏识别");
            liveFaults = LiveValue("编码和声音异常");
            Actions(Btn("推流状态", () => OpenChild(17), true), Btn("直播保障", () => OpenChild(9)));
            RefreshLive(last);
        }
        void StreamPage()
        {
            Heading("推流状态", "只统计当前伴侣的推流连接。");
            LiveBanner();
            streamSpeed = LiveValue("推流速度");
            streamBacklog = LiveValue("发送积压");
            streamDelay = LiveValue("往返延迟");
            streamShield = LiveValue("网络波动保护");
            streamOther = LiveValue("其他上传");
            streamFaults = LiveValue("本次记录");
            Actions(Btn("直播保障", () => OpenChild(9)), Btn("直播详情", () => OpenChild(15)));
            Help("只显示已核实的读数。其他上传为估算值，包含网络协议开销。");
            RefreshLive(last);
        }
        static string StreamSpeedText(double? value)
        {
            return value.HasValue ? value.Value.ToString("0.00")+" Mbps" : "等待数据";
        }
        void RefreshLive(RuntimeSnapshot snapshot)
        {
            if ((current != 15 && current != 17) || liveBanner == null) return;
            bool running = snapshot != null && snapshot.Running;
            LiveStatus s = running && snapshot.Live != null ? snapshot.Live : new LiveStatus();
            string state = running && snapshot.Live == null ? "等待状态确认" : s.BroadcastText;
            if (current == 15)
            {
                liveBanner.Text = state;
                if (s.IsLive)
                {
                    TimeSpan elapsedLive = DateTime.UtcNow - s.StartedUtc;
                    if (s.StartedUtc != DateTime.MinValue && elapsedLive >= TimeSpan.Zero)
                        liveBanner.Text += "　"+((int)elapsedLive.TotalHours).ToString("00")+elapsedLive.ToString(@"\:mm\:ss");
                }
                liveHint.Text = s.IsLive || s.Reconnecting ? s.StreamText : "收到本次开播和推流记录后显示实时数据。";
                livePreview.Text = s.PreviewText;
                liveVideo.Text = s.EncoderKbps.HasValue ? s.EncoderKbps+" kbps" : "等待编码记录";
                liveAudio.Text = !s.IsLive ? "等待开播" : s.AudioKbps.HasValue ? s.AudioKbps+" kbps" :
                    s.AudioSeen ? "已检测到音轨" : "等待音轨记录";
                liveAi.Text = AiSummary();
                liveGame.Text = GameSummary();
                liveFaults.Text = !s.IsLive && !s.Reconnecting ? "等待开播" :
                    "编码 "+s.EncoderErrors+" 条　声音 "+s.AudioErrors+" 条";
            }
            else
            {
                liveBanner.Text = s.IsLive || s.Reconnecting ? s.StreamText : state;
                liveHint.Text = "推流优先　"+guard.Status[LiveGuard.Send];
                streamSpeed.Text = StreamSpeedText(s.SpeedMbps);
                streamBacklog.Text = s.BacklogMs.HasValue ? "最近 "+s.BacklogMs+" 毫秒" : "暂无可靠数据";
                if (s.MaxBacklogMs.HasValue) streamBacklog.Text += "　最长 "+s.MaxBacklogMs+" 毫秒";
                streamDelay.Text = s.DelayMs.HasValue ? s.DelayMs.Value.ToString("0")+" 毫秒" : "等待数据";
                streamShield.Text = guard.Status[LiveGuard.Shield];
                streamOther.Text = s.HostMbps.HasValue ?
                    (s.OtherMbps.HasValue ? "约 "+StreamSpeedText(s.OtherMbps)+"　" : "")+"本机合计 "+StreamSpeedText(s.HostMbps) : "等待数据";
                streamFaults.Text = !s.IsLive && !s.Reconnecting ? "等待开播" :
                    "丢帧 "+s.DroppedFrames+" 帧　重连计划 "+s.Retries+" 次\n发送失败 "+s.SendFailures+" 次　码率调整 "+s.BitrateChanges+" 次";
            }
        }
    }
}
