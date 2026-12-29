using System;
using System.Collections.Generic;

namespace Chengying.Tests
{
    public static class MemoryTests
    {
        sealed class Simulated : IMemoryBackend
        {
            public readonly Dictionary<int,long> Priors=new Dictionary<int,long>();
            public int Last,Trims,Restores;
            public bool DenyReset;
            public ChangeResult Priority(TrackedProcess p,bool reduce)
            {
                if(reduce)Priors.Add(p.Pid,p.Born);
                else
                {
                    if(DenyReset)return ChangeResult.Failed;
                    Ensure(Priors[p.Pid]==p.Born,"还原了同号的新进程");
                    Priors.Remove(p.Pid);
                    Restores++;
                }
                return ChangeResult.Changed;
            }
            public long WorkingSet(TrackedProcess p) {return p.PrivateBytes;}
            public bool Trim(TrackedProcess p,MateFrame frame,out long before,out long after)
            {
                Last=p.Pid; Trims++; before=p.PrivateBytes; after=before/2;
                return true;
            }
        }
        static void Ensure(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException("内存管理验证失败，"+message);
        }
        public static void Run(string folder)
        {
            var ops=new Simulated();
            var policy=new MemoryPolicy(ops);
            var roles=new Dictionary<int,string>();
            var f=new MateFrame {ForegroundKnown=true,ForegroundPid=390};
            string[] kinds={"main","mainUi","preview","popup","link","revenue","game","ai","media","audio","network","gpu","unknown","live","ai"};
            for(int i=0;i<kinds.Length;i++)
            {
                int id=i+1;
                roles.Add(id,kinds[i]);
                f.Processes.Add(id,new TrackedProcess{Pid=id,Born=100+id,PrivateBytes=(i>=7?900:300-10*i)*1048576L});
            }
            f.Window=new MateWindow {Process=f.Processes[1],Iconic=true};
            bool supported=true,off=true,idle=true,congested=false;
            Func<MemoryFrame> sample=()=>new MemoryFrame(f,roles,p=>p.Pid!=15,supported,off,idle,congested);
            var prefs=new Dictionary<string,bool>();
            foreach(var key in new[]{MemoryPolicy.Main,MemoryPolicy.Dynamic,MemoryPolicy.Ai,MemoryPolicy.Play,MemoryPolicy.Gifts})prefs.Add(key,true);
            Action<long,bool,bool> tick=(now,pressure,manual)=>policy.Step(sample(),prefs,true,pressure,now,manual);
            Ensure(!MemoryPolicy.Pressure(0,0) && MemoryPolicy.Pressure(1024UL<<20,4096UL<<20)
                && MemoryPolicy.Pressure(3UL<<30,32UL<<30) && !MemoryPolicy.Pressure(4UL<<30,32UL<<30),"内存压力阈值");
            supported=false;tick(0,true,true);
            Ensure(ops.Priors.Count==0 && ops.Trims==0,"未适配版本必须跳过");
            supported=true;tick(100,false,false);
            Ensure(ops.Priors.Count==8 && ops.Trims==0,"内存充足时只调整可确认角色的优先级");
            for(int id=1;id<=8;id++)Ensure(ops.Priors.ContainsKey(id),"角色过滤错误");
            // 未手动指定游戏时使用 WindowTick 的自动识别结果。
            f.Game=true;tick(1000,true,false);tick(2000,true,true);
            f.Game=false;f.ForegroundKnown=false;tick(18000,true,true);
            f.ForegroundKnown=true;tick(20000,true,true);tick(29999,true,false);
            Ensure(ops.Trims==0,"游戏及切出保护");
            off=false;tick(30000,true,true);off=true;
            f.Window.Iconic=false;tick(31000,true,false);f.Window.Iconic=true;
            congested=true;tick(32000,true,true);congested=false;
            Ensure(ops.Trims==0,"前台窗口、预览和发送积压保护");
            idle=false;tick(33000,true,false);
            Ensure(ops.Trims==1 && ops.Last==3,"直播和未知状态必须保护主程序");
            tick(92999,true,false);
            Ensure(ops.Trims==1,"一分钟内重复清理");
            idle=true;tick(93000,true,false);
            Ensure(ops.Trims==2 && ops.Last==1,"已下播后按需回收主程序");
            tick(100000,false,true);
            Ensure(ops.Trims==3 && ops.Last==3 && policy.Records.Contains("手动") &&
                   policy.Records.Contains("自动") && policy.Records.Contains("工作集"),"手动只能释放预览或弹窗");
            Ensure(policy.Repeated==1 && policy.LastSaved==140L*1048576,"再次清理次数和最近释放量");
            prefs[MemoryPolicy.Dynamic]=false;tick(200000,true,false);
            Ensure(ops.Trims==3,"动态回收开关");
            prefs[MemoryPolicy.Dynamic]=true;tick(201000,true,false);
            Ensure(ops.Trims==4 && ops.Last==2,"重复清理同一个进程");
            f.Processes[3]=new TrackedProcess{Pid=3,Born=208};
            roles[3]="audio";
            tick(202000,false,false);
            Ensure(!ops.Priors.ContainsKey(3)&&ops.Restores==1,"进程号复用时移除旧账");
            prefs[MemoryPolicy.Main]=false;
            tick(203000,false,false);
            Ensure(ops.Priors.Count==5 && !ops.Priors.ContainsKey(1),"关闭主程序内存选项");
            ops.DenyReset=true;policy.Stop();
            Ensure(policy.Adjusted==5 && policy.Status.Contains("未能还原"),"还原失败必须保留记录");
            ops.DenyReset=false;policy.Stop();
            Ensure(policy.Adjusted==0 && ops.Priors.Count==0,"恢复全部调度");
            policy.Step(sample(),prefs,false,true,300000,true);
            Ensure(ops.Trims==4 && policy.Adjusted==0,"暂停时不调整目标");

            ops=new Simulated();
            policy=new MemoryPolicy(ops);
            roles.Clear();roles[1]="main";
            prefs[MemoryPolicy.Main]=true;
            idle=false;tick(0,true,false);
            idle=true;f.Game=true;tick(60000,true,false);
            f.Game=false;tick(61000,true,false);
            congested=true;tick(72000,true,false);
            Ensure(ops.Trims==0,"主程序被直播、游戏、切出或积压保护时不能清理");
            congested=false;tick(73000,true,false);
            Ensure(ops.Trims==1 && ops.Last==1 && policy.Repeated==0,"自动识别模式未恢复正常清理");
            tick(80000,false,false);
            Ensure(policy.Extended==1 && policy.Records.Contains("延长至 10 分钟"),"回升过快未延长间隔");
            tick(373000,true,false);
            Ensure(ops.Trims==1,"已延长间隔的进程被提前清理");
            tick(673000,true,false);
            tick(680000,false,false);
            Ensure(ops.Trims==2 && policy.Repeated==1 && policy.Extended==1 &&
                   policy.Records.Contains("延长至 20 分钟"),"自适应延长频次或计数不正确");
            f.Processes[1]=new TrackedProcess{Pid=1,Born=400,PrivateBytes=100L*1048576};
            f.Window.Process=f.Processes[1];
            tick(734000,true,false);
            Ensure(ops.Trims==3 && policy.Repeated==1 && policy.Extended==0,"同号的新进程不应沿用旧间隔");
            policy.Stop();
        }
    }
}
