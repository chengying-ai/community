using System;
using System.Windows;
using System.Windows.Controls;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        TextBlock aiVideo, aiSpeech, aiProcesses, aiNotes, aiGiftCount;
        Button aiStart;
        DateTime aiLaunchUtc;
        readonly GiftReadings aiGiftLog=new GiftReadings();

        bool IsAiLimited()
        {
            bool value;
            return options.TryGetValue(MateRecognition.Preference,out value) && value;
        }

        void SetAiLimit(bool value)
        {
            bool previous=IsAiLimited();
            if(value==previous)return;
            if(value && (runtime==null || !MateRecognition.Available(runtime.Build)))
                throw new InvalidOperationException("请先连接支持限制 AI 的直播伴侣版本。");
            options[MateRecognition.Preference]=value;
            try { SaveOptions(); }
            catch { options[MateRecognition.Preference]=previous;throw; }
        }

        // 只有点击「启动伴侣」才运行程序。改偏好不退出、不重启正在工作的伴侣。
        void LaunchMate()
        {
            if(testing){Info("演示不会启动直播伴侣。");return;}
            if(runtime==null){OpenChild(5);Info("先选择直播伴侣启动器。");return;}
            if(pending.Count>0){Info("还有设置等待保存。请等保存完成，或先取消等待。");return;}
            if(CaptureBusy){Info("正在处理场景素材，请等处理完成后再启动伴侣。");return;}
            if(last!=null && last.Running){Info("伴侣已打开。如需重新启动，请先从系统托盘退出伴侣。");return;}
            if(LaunchPending()){Info("已经发出启动请求，请稍等。");return;}
            if(MateBusy()){Info("直播伴侣或音视频服务还在运行。请等程序完全退出后再启动。");return;}
            bool limited=IsAiLimited();
            MateRecognition.Start(runtime,limited);
            aiLaunchUtc=DateTime.UtcNow;
            Info(limited?"已请求限制本机识别。伴侣打开后，可在「AI 状态」里确认。":"已请求启动直播伴侣。");
            RefreshAi();
        }
        bool LaunchPending()
        {
            var interval=DateTime.UtcNow-aiLaunchUtc;
            return interval>=TimeSpan.Zero && interval<TimeSpan.FromSeconds(8);
        }
        MateRecognition.Reading AiReading()
        {
            bool running=runtime!=null && last!=null && last.Running;
            var live=running?last.Live:null;
            var now=DateTime.UtcNow;
            aiGiftLog.Poll(running?runtime:null,current==16 && !testing && IsVisible,now);
            DateTime gift=aiGiftLog.LastUtc;
            if(live!=null && live.AiGiftUtc>gift)gift=live.AiGiftUtc;
            return MateRecognition.Describe(runtime!=null,runtime!=null && MateRecognition.Available(runtime.Build),
                running,IsAiLimited(),running?runtime.AiRequested:null,running?runtime.Roles:null,
                live==null?DateTime.MinValue:live.AiVideoUtc,
                gift,now);
        }
        string AiSummary() {return AiReading().Summary;}

        TextBlock AiLine(string title,string subtitle)
        {
            var label=Label("",14,true);
            label.MaxWidth=145;
            Row(title,subtitle,label);
            return label;
        }
        void AiPage()
        {
            Heading("AI 状态","看看伴侣有没有在这台电脑上分析画面或识别语音礼物。");
            var toggle=Switch(MateRecognition.Preference,IsAiLimited(),value=>{
                try{SetAiLimit(value);}
                finally{Navigate(16);}
                Info(value?"已保存。请从插件重新启动伴侣。":"已取消限制，下次启动恢复伴侣自己的设置。");
            });
            toggle.IsEnabled=IsAiLimited() || runtime!=null && MateRecognition.Available(runtime.Build);
            Row("限制伴侣 AI","减少本机画面分析。语音礼物识别是否停用，还要看开播后的记录。",toggle,5,true);
            aiNotes=Label("",14,false,muted);
            aiNotes.LineHeight=23;
            aiNotes.Margin=new Thickness(0,6,0,8);
            body.Children.Add(aiNotes);
            aiVideo=AiLine("画面识别","最近一分钟是否有分析画面的记录。");
            aiProcesses=AiLine("独立 AI 程序","只统计已确认由直播伴侣启动的程序。");
            aiSpeech=AiLine("语音礼物识别","最近一分钟是否有根据说话内容识别礼物的记录。");
            aiGiftCount=Label("",13,false,muted);
            aiGiftCount.Margin=new Thickness(0,7,0,0);
            body.Children.Add(aiGiftCount);
            aiStart=Btn("启动伴侣",LaunchMate,true);
            Actions(aiStart);
            Help("更改后请先从系统托盘退出直播伴侣，再点此处的「启动伴侣」。从其他入口启动可能不会带上限制。");
            RefreshAi();
        }

        void RefreshAi()
        {
            if(current!=16||aiNotes==null||aiStart==null)return;
            var reading=AiReading();
            bool running=last!=null && last.Running;
            aiNotes.Text=reading.Instruction;
            aiVideo.Text=reading.Video;
            aiSpeech.Text=reading.Voice;
            aiProcesses.Text=reading.Workers;
            int gifts=aiGiftLog.Count>0?aiGiftLog.Count:running && last.Live!=null ? last.Live.AiGiftCount : 0;
            aiGiftCount.Text=gifts>0?"当前日志片段记录了 "+gifts+" 次语音礼物识别。":"";
            aiGiftCount.Visibility=gifts>0?Visibility.Visible:Visibility.Collapsed;
            aiStart.IsEnabled=!running && !LaunchPending() &&
                (!IsAiLimited() || runtime==null || MateRecognition.Available(runtime.Build));
            aiStart.Content=runtime==null?"连接伴侣":running?"伴侣已打开":LaunchPending()?"正在启动":"启动伴侣";
        }
    }
}
