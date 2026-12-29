using System;
using System.Collections.Generic;
using System.IO;

namespace Chengying.Tests
{
    // 只使用模拟任务和连接记录，不查询真实网络，更不会写入 QoS。
    internal static class GuardTests
    {
        static void Check(bool valid,string message){if(!valid) throw new InvalidDataException("直播保障："+message);}
        sealed class Slot {internal int Priority;}
        sealed class MockLease:IGuardLease
        {
            internal readonly Slot slot;
            internal bool Released;
            int before;
            public string Group {get;private set;}
            public int Target {get;private set;}
            public bool Gpu {get;private set;}
            public string Key {get;private set;}
            internal MockLease(Slot s,string key,int value)
            {slot=s;Group=LiveGuard.Send;Key=key;Target=value;Gpu=false;}
            public bool Take(){before=slot.Priority;if(before!=0)return false;slot.Priority=Target;return true;}
            public bool StillMatches(){return slot.Priority==Target;}
            public bool Restore(){if(StillMatches())slot.Priority=before;return true;}
            public void Dispose(){Released=true;}
        }

        internal static void Run(string folder)
        {
            DateTime now=DateTime.UtcNow;
            var p=new TrackedProcess{Pid=201,Born=now.AddSeconds(-60).ToFileTimeUtc(),
                Path=@"C:\合成安装目录\MediaSDK_Server.exe"};
            Check(LiveGuard.CanManage(p,p.Pid,p.Born,now.AddSeconds(-5),now),"近期有效信号");
            Check(!LiveGuard.CanManage(p,p.Pid,p.Born,now.AddSeconds(-46),now),"过期信号");
            Check(!LiveGuard.CanManage(p,p.Pid,p.Born,now.AddSeconds(2),now),"时间超前");
            Check(!LiveGuard.CanManage(p,p.Pid,p.Born+1,now,now),"同名进程重启");
            Check(!LiveGuard.CanManage(p,p.Pid+1,p.Born,now,now),"非本次会话");
            Check(LiveGuard.Purpose("cdn_sender")==LiveGuard.Send,"未识别推流发送任务");
            Check(LiveGuard.Purpose("MS Video Capture")==LiveGuard.Picture,"未识别视频采集");
            Check(LiveGuard.Purpose("MS Audio Capture")==LiveGuard.Audio,"未识别音频采集");
            Check(LiveGuard.Purpose("ThreadPoolBackgroundWorker")==null && LiveGuard.Purpose("audio-metrics")==null,"无关线程被选中");
            var link=new QueuePolicy.Link{Pid=201,SourceIp="192.0.2.1",SourcePort=40002,TargetIp="203.0.113.18",TargetPort=1935};
            var list=new List<QueuePolicy.Link>{link};
            Check(QueuePolicy.Match(p,link.TargetIp,link.TargetPort,list)==link,"未识别独占连接");
            Check(QueuePolicy.Match(p,"203.0.113.19",link.TargetPort,list)==null,"误选其他地址");
            Check(QueuePolicy.Match(p,link.TargetIp,444,list)==null,"误选其他端口");
            Check(QueuePolicy.Match(p,null,link.TargetPort,list)==null,"缺少目标地址误选");
            list.Add(new QueuePolicy.Link{Pid=10,SourcePort=40002});
            Check(QueuePolicy.Match(p,link.TargetIp,link.TargetPort,list)==null,"源端口不独占");
            list[1]=new QueuePolicy.Link{Pid=201,SourcePort=40003,TargetIp=link.TargetIp,TargetPort=1935};
            Check(QueuePolicy.Match(p,link.TargetIp,link.TargetPort,list)==null,"存在多条候选");
            Check(!QueuePolicy.CleanAddress("127.0.0.1") && !QueuePolicy.CleanAddress("host.local") &&
                !QueuePolicy.CleanAddress("::1") && !QueuePolicy.CleanAddress("192.0.2.1/24"),"非法远端");
            var task=new Slot();
            using(var g=new LiveGuard())
            {
                var lease=new MockLease(task,"直播A",1);
                g.Reconcile(new[]{lease});
                Check(task.Priority==1 && g.AppliedCount==1,"调度未生效");
                var second=new MockLease(task,"直播A",1);
                g.Reconcile(new[]{second});
                Check(second.Released && !lease.Released,"重复设置");
                g.Reconcile(new[]{new MockLease(task,"直播A",2)});
                Check(task.Priority==2 && lease.Released,"暂时处理发送积压");
                g.Reconcile(new[]{new MockLease(task,"直播A",1)});
                Check(task.Priority==1,"恢复常规发送优先级");
                g.Reset();
                Check(task.Priority==0 && g.AppliedCount==0,"停播未还原");
                g.Reconcile(new[]{new MockLease(task,"直播A",1)});
                task.Priority=3;
                g.Reset();
                Check(task.Priority==3,"不应覆盖外部调度");
                task.Priority=0;
                g.Reconcile(new[]{new MockLease(task,"直播A",1)});
                g.Tick(null,new Dictionary<string,bool>{{LiveGuard.Audio,true}},null,false);
                Check(task.Priority==0 && g.Summary=="等待开播","失去直播信号未复原");
                g.Reconcile(new[]{new MockLease(task,"直播B",1)});
            }
            Check(task.Priority==0,"退出未还原");
#if WITH_UI
            var desk=new ControlDesk(true);
            try { desk.CheckGuardUi(); }
            finally { desk.Close(); }
#endif
        }
    }
}
#if WITH_UI
namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        internal void CheckGuardUi()
        {
            if(!testing)throw new InvalidOperationException("只允许离屏测试。");
            Navigate(9);
            if(shieldSwitch.IsEnabled || guardSave.IsEnabled)
                throw new InvalidOperationException("默认不应有待保存的保障，推流关闭后波动保护也应禁用。");
            var send=GuardToggle(LiveGuard.Send);
            send.IsChecked=true;
            send.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.CheckBox.ClickEvent));
            if(!shieldSwitch.IsEnabled || !guardSave.IsEnabled || Enabled(LiveGuard.Send))
                throw new InvalidOperationException("选择应联动显示，但应用之前不能改已保存设置。");
            shieldSwitch.IsChecked=true;
            shieldSwitch.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.CheckBox.ClickEvent));
            SaveGuard();
            if(!Enabled(LiveGuard.Send)||!Enabled(LiveGuard.Shield)||guardSave.IsEnabled)
                throw new InvalidOperationException("应用后保障状态不正确。");
            send.IsChecked=false;
            send.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.CheckBox.ClickEvent));
            if(shieldSwitch.IsEnabled || shieldSwitch.IsChecked==true || guardDraft[LiveGuard.Shield])
                throw new InvalidOperationException("关闭推流优先后波动保护必须同时停用。");
            SaveGuard();
            if(Enabled(LiveGuard.Send)||Enabled(LiveGuard.Shield))
                throw new InvalidOperationException("关闭保障后未恢复。");
        }
    }
}
#endif
