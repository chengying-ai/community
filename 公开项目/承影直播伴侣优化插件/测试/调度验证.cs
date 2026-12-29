using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Chengying.Tests
{
    public static class SchedulingTests
    {
        static void Check(bool value, string reason)
        {
            if (!value) throw new InvalidOperationException("调度验证失败：" + reason);
        }
        sealed class Stub : ITaskControl
        {
            public readonly Dictionary<string,int> Values = new Dictionary<string,int>();
            public int Writes, Undos;
            public bool Block;
            public List<NamedTaskThread> Threads(Dictionary<int,string> owners)
            {
                var threads = new List<NamedTaskThread>();
                foreach (int owner in owners.Keys)
                {
                    foreach (string name in new[]{"CacheThread_BlockFile", "Audio", "VideoEncode", "NetworkService", "CacheThread_BlockFile_extra"})
                        threads.Add(new NamedTaskThread { Owner=owner, Id=threads.Count+1, Name=name, Born=500 });
                }
                return threads;
            }
            public ChangeResult Set(TaskLease t, bool restore)
            {
                if (Block) return ChangeResult.Failed;
                Check(t.Process.Pid < 10 && (t.Thread == null || t.Thread.Name == "CacheThread_BlockFile"),
                    "调整了受保护的线程或进程");
                int current, value;
                if (!Values.TryGetValue(t.Key,out current))
                    current = t.Kind == TaskChange.Cpu ? 32 : t.Kind == TaskChange.Gpu ? 2 : 0;
                if (!NativeTaskControl.Desired(t,current,restore,out value)) return ChangeResult.Unchanged;
                Values[t.Key] = value;
                if (restore) Undos++; else Writes++;
                return ChangeResult.Changed;
            }
        }
        public static void Run(string tempRoot)
        {
            bool ai;
            const string node = "mate.exe --type=utility --utility-sub-type=node.mojom.NodeService --matex-container-name=";
            Check(TaskRoleIndex.ParseCommand(node+"matex-revenue-kmp",out ai) == "revenue", "礼物识别");
            Check(TaskRoleIndex.ParseCommand(node+"matex-game",out ai) == "game", "玩法识别");
            Check(TaskRoleIndex.ParseCommand(node+"gamelink",out ai) == "link", "连麦分类");
            Check(TaskRoleIndex.ParseCommand(node+"game_extra",out ai) == null, "不明确的容器");
            Check(TaskRoleIndex.ParseCommand(node+"live --type=renderer",out ai) == null, "歧义命令行");
            Check(TaskRoleIndex.ParseCommand("mate.exe --type=utility --utility-sub-type=audio.mojom.AudioService --matex-container-name=game",out ai) == "audio","声音隔离");
            Check(TaskRoleIndex.ParseCommand("mate.exe --type=renderer --renderer-client-id=4",out ai) == "renderer", "不能用序号推断主界面");
            TaskRoleIndex.ParseCommand("mate.exe \"disableMateAi\"",out ai);
            Check(ai,"独立 AI 开关");
            TaskRoleIndex.ParseCommand("mate.exe xtdisableMateAi --url=disableMateAi",out ai);
            Check(!ai,"内嵌文本不能当作 AI 选项");
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"webcast_mate\gecko_cache\resources\1234567890abcdef1234567890abcdef\mate_ai_llm_cpu\9012345678\res");
            Check(TaskRoleIndex.IsModelPath(Path.Combine(dir,"mate-ai-llm.exe")) &&
                !TaskRoleIndex.IsModelPath(Path.Combine(dir,"asr.exe")), "独立模型路径");
            var utc = new DateTime(2025,11,1,5,0,0,DateTimeKind.Utc);
            var line = "[" + utc.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff",CultureInfo.InvariantCulture) +
                ".009] [INFO] <main> [MemoryLeakDetector] [Regression Round] { 'preview#29': {}, 'popup#30': {}, 'index#12': {} }";
            var names = new Dictionary<int,string>();
            var ids = new Dictionary<int,long>{{29,utc.AddSeconds(-2).ToFileTimeUtc()},{30,utc.AddSeconds(2).ToFileTimeUtc()},{12,1}};
            TaskRoleIndex.ExtractWindows(line+"\n[2025] [INFO] arbitrary 'popup#29': {}",utc,ids,names);
            Check(names.Count == 2 && names[29] == "preview" && names[12] == "mainUi","仅接受当前 PID 创建后的角色");
            names.Clear();
            TaskRoleIndex.ExtractWindows(line,utc.AddMinutes(17),ids,names);
            Check(names.Count == 0, "过期日志不可使用");
            var frame = new MateFrame();
            string[] order = {"main","mainUi","preview","popup","live","link","game","revenue","hardware","ai",
                "media","audio","network","gpu","renderer","unknown","ai"};
            var roles = new Dictionary<int,string>();
            for (int i=0; i<order.Length; i++)
            {
                frame.Processes[i] = new TrackedProcess { Pid=i,Born=100+i };
                roles[i] = order[i];
            }
            frame.Window = new MateWindow { Process=frame.Processes[0], Iconic=false };
            var fake = new Stub();
            using (var engine = new TaskSchedulerEngine(fake))
            {
                var options = new Dictionary<string,bool>();
                foreach (string key in engine.Status.Keys) options.Add(key,true);
                Check(options.Count == 9,"选项数量");
                Func<TrackedProcess,bool> verified = p => p.Pid != 16;
                engine.Update(frame,roles,options,true,verified);
                Check(engine.AppliedCount == 16 && engine.Status[TaskSchedulerEngine.GPU].Contains("等待"),"未收起时禁止降低主界面负载");
                frame.Window.Iconic=true;
                engine.Update(frame,roles,options,false,verified);
                Check(fake.Writes == 16,"预览未确认关闭");
                engine.Update(frame,roles,options,true,verified);
                Check(fake.Writes == 18 && engine.AppliedCount == 18,"九项调度计数");
                frame.Window.Iconic=false;
                engine.Update(frame,roles,options,true,verified);
                Check(fake.Undos == 2,"展开后恢复图形和节能");
                options[TaskSchedulerEngine.Gifts] = false;
                engine.Update(frame,roles,options,true,verified);
                Check(fake.Undos == 4,"单项恢复");
                fake.Block=true;
                engine.Reset();
                Check(engine.AppliedCount==14,"失败应保留以便重试");
                fake.Block=false;
                engine.Reset();
                Check(engine.AppliedCount==0 && fake.Undos==18,"全量恢复");
                options.Clear();
                engine.Update(frame,roles,options,true,verified);
                Check(fake.Writes==18,"未勾选时不得写入");
            }
            int value;
            var lease = new TaskLease(frame.Processes[2],"辅助",TaskChange.Cpu);
            Check(!NativeTaskControl.Desired(lease,0x80,false,out value),"保留外部高优先级");
            Check(NativeTaskControl.Desired(lease,32,false,out value) && value==0x4000,"普通降为低于普通");
            Check(!NativeTaskControl.Desired(lease,0x40,true,out value),"外部更改不覆盖");
            Check(NativeTaskControl.Desired(lease,0x4000,true,out value) && value==32,"原始值恢复");
        }
    }
}
