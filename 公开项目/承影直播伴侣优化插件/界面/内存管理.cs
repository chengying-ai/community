using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        readonly MemoryPolicy memoryPolicy=new MemoryPolicy(new WindowsMemory());
        readonly Stopwatch memoryClock=Stopwatch.StartNew();
        TextBlock memoryState,memoryJournal,releaseSummary,extendedSummary,recoveryState;
        Button manualRelease;
        bool manualRequested;
        string memorySummary="", manualResult;

        void MemoryStop()
        {
            memoryPolicy.Stop();
            RefreshMemory();
        }

        void MemoryTick()
        {
            if(testing)return;
            var r=runtime;
            var signals=last==null?null:last.Live;
            bool supported=r!=null && r.CanControl && r.Build==MateConfig.Supported;
            bool enabled=active && !OnlyAi;
            bool check=enabled && supported;
            MemoryFrame input=r==null || last==null ? null : new MemoryFrame(
                r.LastFrame,check && last.Running ? r.Roles : null,r.IsVerified,supported,
                signals!=null && signals.PreviewKnown && signals.PreviewClosed,
                signals!=null && signals.BroadcastKnown && !signals.IsLive,
                guard.PressureProtection || (signals!=null && signals.Congested));
            bool pressure=(current==8 || current==21 || (check && MemoryPolicy.On(options,MemoryPolicy.Dynamic))) &&
                WindowsMemory.Pressure(out memorySummary);
            string result=memoryPolicy.Step(input,options,enabled,pressure,memoryClock.ElapsedMilliseconds,manualRequested);
            if(manualRequested)manualResult=result;
            RefreshMemory();
        }

        void RefreshMemory()
        {
            if(current==21 && memoryJournal!=null)
            {
                recoveryState.Text=OnlyAi?"仅管理 AI，已暂停内存优化。":!active?"优化已暂停。":
                    MemoryPolicy.On(options,MemoryPolicy.Dynamic)?"已开启。"+memoryPolicy.Status:"已关闭。";
                releaseSummary.Text=memoryPolicy.ReleaseSummary;
                extendedSummary.Text=memoryPolicy.Extended+" 个程序的内存回升较快，已降低自动清理频率。";
                memoryJournal.Text=memoryPolicy.Records;
                return;
            }
            if(current!=8 || memoryState==null)return;
            memoryState.Text=(String.IsNullOrEmpty(memorySummary)?"":memorySummary+"\n")+memoryPolicy.Status;
            manualRelease.IsEnabled=active && !OnlyAi && memoryPolicy.ManualReason==null;
            manualRelease.ToolTip=memoryPolicy.ManualReason??"只清理一个已核实的预览或弹窗进程。";
        }

        void ManualRelease()
        {
            if(testing || !active || OnlyAi)return;
            if(!Confirm("只尝试回收一个预览或弹窗的常驻内存。下次打开时可能要稍等。现在释放吗？"))return;
            // 对话框可能持续很久。确认之后重新采样，并用手动操作替代本轮自动清理。
            manualResult=null;
            manualRequested=true;
            try { Sample(); }
            finally { manualRequested=false; }
            if(manualResult!=null)Info(manualResult);
        }

        CheckBox MemoryToggle(string key)
        {
            return Switch(key,MemoryPolicy.On(options,key),value=>{
                options[key]=value;
                SaveOptions();
                if(!testing)Sample();
            });
        }

        void MemoryPage()
        {
            Heading("内存管理","内存紧张时，让 Windows 优先回收不常用的内容。更改会自动保存。");
            Row("动态回收","可用内存不足 1.5 GB 或不超过总量的 10% 时，尝试清理下方选中的任务。",
                MemoryToggle(MemoryPolicy.Dynamic),6,true);
            memoryState=Label("",14,false,muted);
            memoryState.LineHeight=23;
            body.Children.Add(memoryState);
            manualRelease=Btn("手动释放",ManualRelease,true);
            Actions(Btn("回收记录",()=>OpenChild(21)),Btn("伴侣进程",()=>OpenChild(13)),manualRelease);
            body.Children.Add(Label("内存不足时优先回收",17,true));
            Help("开启优化后，Windows 会先考虑这些任务。暂停优化会恢复之前的内存优先级。");
            Row("预览和弹窗","不包括伴侣主界面。",MemoryToggle(MemoryPolicy.Preview));
            Row("连麦和礼物","只处理可单独识别的互动任务。",MemoryToggle(MemoryPolicy.Gifts));
            Row("伴侣内的游戏玩法","不会调整你正在玩的游戏。",MemoryToggle(MemoryPolicy.Play));
            Row("AI 模型","仅对独立运行的伴侣 AI 进程生效。",MemoryToggle(MemoryPolicy.Ai));
            var title=Label("主动清理",17,true);
            title.Margin=new Thickness(0,22,0,0);
            body.Children.Add(title);
            Help("收起伴侣并确认预览已关闭后才能清理。游戏中、切出后 10 秒内，以及推流数据积压时都会暂停。");
            Row("预览和弹窗","手动释放也只会处理其中一个任务。",MemoryToggle(MemoryPolicy.TrimUi));
            Row("连麦、礼物和玩法","仅参与动态回收。再次使用时可能稍慢。",MemoryToggle(MemoryPolicy.TrimExtra));
            Help("主程序的回收开关在「主程序优化」中。不能确认已下播时，不主动清理主程序。回收记录只反映当时的常驻内存变化。");
            RefreshMemory();
        }

        TextBlock MemoryDetail(string title)
        {
            var caption=Label(title,16,true);
            caption.Margin=new Thickness(0,16,0,4);
            body.Children.Add(caption);
            var text=Label("",14,false,muted);
            text.LineHeight=23;
            body.Children.Add(text);
            return text;
        }

        void MemoryRecordsPage()
        {
            Heading("回收记录","只记录本次运行中的变化。最近释放量按清理前后常驻内存的差值估算，之后可能回升。");
            recoveryState=MemoryDetail("动态回收");
            releaseSummary=MemoryDetail("再次清理");
            extendedSummary=MemoryDetail("延长间隔");
            MemoryDetail("主程序和主界面").Text="只有内存不足、预览已关、已确认未开播时才会清理。游戏中和切出后 10 秒内暂停。";
            memoryJournal=MemoryDetail("最近 40 条");
            RefreshMemory();
        }
    }
}
