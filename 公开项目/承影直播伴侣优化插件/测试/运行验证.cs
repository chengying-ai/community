using System;
using System.Collections.Generic;

namespace Chengying.Tests
{
    // 没有真实窗口和进程。模拟主窗口易主、进程号复用，以及用户在游戏中主动展开。
    public static class RuntimeTests
    {
        sealed class Simulation : IMateHost
        {
            public readonly MateFrame Frame = new MateFrame();
            public readonly TrackedProcess Main = new TrackedProcess { Pid = 10, Born = 100, PrivateBytes = 1048576 };
            public readonly TrackedProcess Helper = new TrackedProcess { Pid = 20, Born = 107, Auxiliary = true };
            public int Minimizes, Restores, Lowers, Resets, Trims, Reads, MetricReads, GpuSamples, GpuResets;
            public bool Disposed, Block;
            public Simulation()
            {
                Frame.Processes.Add(Main.Pid, Main);
                Frame.Processes.Add(Helper.Pid, Helper);
                Frame.Window = new MateWindow { Process = Main, Handle = new IntPtr(1234) };
                Frame.ForegroundKnown = true;
            }
            public MateFrame Read(string game, bool collectMetrics)
            {
                Frame.Time += TimeSpan.TicksPerSecond;
                Reads++;
                if (collectMetrics) MetricReads++;
                var sample = new MateFrame { Game = Frame.Game && game == "game.exe", Time = Frame.Time, Window = Frame.Window,
                    ForegroundKnown = Frame.ForegroundKnown, MediaPresent = Frame.MediaPresent, Error = Frame.Error };
                foreach (var p in Frame.Processes.Values)
                    sample.Processes.Add(p.Pid, new TrackedProcess { Pid = p.Pid, Born = p.Born, Cpu = p.Cpu,
                        PrivateBytes = p.PrivateBytes, Auxiliary = p.Auxiliary });
                return sample;
            }
            public bool Show(MateWindow w, bool minimize)
            {
                Ensure(w.Matches(Frame.Window), "主窗口已变更");
                if (Block) return false;
                if (minimize) Minimizes++;
                else Restores++;
                w.Iconic = minimize;
                return true;
            }
            public ChangeResult ChangePriority(TrackedProcess p, bool lower)
            {
                Ensure(p.Pid == Helper.Pid && p.Auxiliary, "错误调整主任务");
                if (p.Born != Helper.Born) return ChangeResult.Unchanged;
                if (Block) return ChangeResult.Failed;
                if (lower) Lowers++;
                else Resets++;
                return ChangeResult.Changed;
            }
            public bool Trim(TrackedProcess p, MateWindow expected, string game)
            {
                Ensure(p.Pid == Helper.Pid && p.Auxiliary && expected.Matches(Frame.Window) && game == "game.exe",
                    "对非辅助任务发出回收请求");
                Trims++;
                return !Block;
            }
            public void SampleGpu(HashSet<int> pids, RuntimeSnapshot snapshot) { GpuSamples++; }
            public void ResetGpu() { GpuResets++; }
            public void Dispose() { Disposed = true; }
        }

        static void Ensure(bool condition, string issue)
        {
            if (!condition) throw new InvalidOperationException("运行验证失败：" + issue);
        }

        public static void Run(string tempRoot)
        {
            Ensure(MateRuntime.GameName(@"""C:\演示\game.exe""") == "game.exe", "指定游戏路径");
            Ensure(MateRuntime.GameName("直播伴侣.exe") == "" && MateRuntime.GameName("*") == "", "游戏名异常");
            var a = new Simulation();
            using (var runtime = new MateRuntime(a, true) { GameExe = "game", AutoMinimize = true, LowerHelpers = true })
            {
                var first = runtime.Tick();
                Ensure(!first.CpuPercent.HasValue && first.ProcessCount == 2 && first.PrivateMb == 1.0, "首轮采样");
                Ensure(first.LoweredCount == 1 && a.Lowers == 1, "辅助任务首次降级");
                a.Main.Cpu = TimeSpan.TicksPerSecond / 2;
                a.Frame.Game = true;
                var second = runtime.Tick();
                Ensure(Math.Abs(second.CpuPercent.Value - 50.0 / Environment.ProcessorCount) < .0001, "CPU 按逻辑处理器归一化");
                Ensure(a.Minimizes == 1 && a.Lowers == 1 && runtime.Tick().Minimized, "重复收起或降级");
                runtime.Restore();
                runtime.Tick();
                Ensure(a.Restores == 1 && a.Minimizes == 1, "手动展开后又自动收起");
                a.Frame.Game = false;
                runtime.Tick();
                a.Frame.Game = true;
                runtime.Tick();
                a.Frame.Game = false;
                runtime.Tick();
                Ensure(a.Minimizes == 2 && a.Restores == 2, "游戏切出还原");
                a.Frame.Window.Iconic = true;
                a.Frame.Game = true;
                runtime.Tick();
                a.Frame.Game = false;
                runtime.Tick();
                Ensure(a.Restores == 2 && a.Frame.Window.Iconic, "错误还原用户自己最小化的窗口");
                a.Frame.Window.Iconic = false;
                runtime.Minimize();
                runtime.LowerHelpers = false;
                a.Block = true;
                Ensure(runtime.Tick().LoweredCount == 1, "恢复失败应保留记录");
                a.Block = false;
                Ensure(runtime.Tick().LoweredCount == 0 && a.Resets == 1, "恢复重试");
            }
            Ensure(a.Disposed && a.Restores == 3, "退出恢复窗口");

            var b = new Simulation();
            using (var runtime = new MateRuntime(b, false) { GameExe = "game", AutoMinimize = true, LowerHelpers = true })
            {
                b.Frame.Game = true;
                runtime.Tick();
                runtime.Minimize();
                runtime.Restore();
                runtime.ToggleWindow();
                runtime.TrimHelpers();
            }
            Ensure(b.Minimizes + b.Restores + b.Lowers + b.Trims == 0, "未知版本应只读");

            var c = new Simulation();
            using (var runtime = new MateRuntime(c, true) { LowerHelpers = true })
            {
                runtime.Tick();
                runtime.Minimize();
                c.Frame.Window = new MateWindow { Handle = new IntPtr(43), Process = c.Main, Iconic = true };
                c.Helper.Born++;
                c.Helper.Cpu += TimeSpan.TicksPerSecond;
                c.Helper.Auxiliary = false;
                var s = runtime.Tick();
                Ensure(s.CpuPercent == 0 && s.LoweredCount == 0 && c.Resets == 0, "进程号复用");
            }
            Ensure(c.Restores == 0, "错误恢复新的窗口");

            var tray = new Simulation();
            using (var runtime = new MateRuntime(tray, true) { GameExe = "game", AutoMinimize = true, LowerHelpers = true })
            {
                runtime.Tick(true);
                tray.Frame.Game = true;
                var background = runtime.Tick(false);
                Ensure(!background.CpuPercent.HasValue && Double.IsNaN(background.PrivateMb) && tray.Minimizes == 1,
                    "后台不读取资源数据，仍应执行收起策略");
                tray.Frame.Game = false;
                tray.Frame.ForegroundKnown = false;
                var transition = runtime.Tick(false);
                Ensure(transition.GameForeground && transition.Status.Contains("待确认") && tray.Restores == 0,
                    "全屏切换时短暂失焦不应算作退出游戏");
                tray.Frame.ForegroundKnown = true;
                runtime.Tick(false);
                Ensure(tray.Restores == 1 && tray.MetricReads == 1 && tray.GpuSamples == 1 && tray.GpuResets == 1,
                    "后台仍应还原，停止重复采集并仅释放一次计数器");
                Ensure(!runtime.Tick().CpuPercent.HasValue && runtime.Tick().CpuPercent == 0,
                    "恢复可见需重新建立 CPU 基线");
                tray.Helper.Auxiliary = false;
                Ensure(runtime.Tick(false).Status.Contains("暂无可调度"), "未找到调度对象应明确提示");
                tray.Frame.Window = null;
                tray.Frame.Processes.Clear();
                var waiting = runtime.Tick();
                Ensure(!waiting.Running && waiting.Status.Contains("等待直播伴侣") && tray.GpuSamples == 3,
                    "未启动伴侣时不调用 GPU 计数器");
            }

            var d = new Simulation();
            using (var runtime = new MateRuntime(d, true) { GameExe = "game", AutoMinimize = true })
            {
                Ensure(runtime.RestoreOnExit, "切出恢复默认值");
                runtime.RestoreOnExit = false;
                d.Frame.Game = true;
                runtime.Tick();
                d.Frame.Game = false;
                runtime.Tick();
                Ensure(d.Frame.Window.Iconic && d.Restores == 0, "已关闭切出恢复，窗口仍应保持收起");
                runtime.Restore();
                Ensure(!d.Frame.Window.Iconic && d.Restores == 1, "保持收起期间允许手动还原");
                d.Frame.Game = true;
                runtime.Tick();
                d.Frame.Game = false;
                runtime.Tick();
                runtime.AutoMinimize = false;
                runtime.Tick();
                Ensure(!d.Frame.Window.Iconic && d.Restores == 2, "关闭自动收起仍需恢复");
                runtime.AutoMinimize = d.Frame.Game = true;
                runtime.Tick();
                d.Frame.Game = false;
                runtime.Tick();
            }
            Ensure(!d.Frame.Window.Iconic && d.Restores == 3, "未勾选切出恢复时，退出仍需恢复");

            var e = new Simulation();
            using (var runtime = new MateRuntime(e, true))
            {
                runtime.ToggleWindow();
                Ensure(e.Reads == 1 && e.Frame.Window.Iconic, "收起应使用一次实时状态读取");
                runtime.ToggleWindow();
                Ensure(e.Reads == 2 && !e.Frame.Window.Iconic, "还原应使用一次实时状态读取");
                runtime.GameExe = "game";
                e.Frame.ForegroundKnown = true;
                runtime.TrimHelpers();
                runtime.Minimize();
                runtime.GameExe = "";
                runtime.TrimHelpers();
                runtime.GameExe = "game";
                e.Frame.ForegroundKnown = false;
                runtime.TrimHelpers();
                e.Frame.ForegroundKnown = e.Frame.Game = true;
                runtime.TrimHelpers();
                e.Frame.Game = false;
                e.Frame.MediaPresent = true;
                runtime.TrimHelpers();
                e.Frame.MediaPresent = false;
                e.Frame.Error = "快照不完整";
                runtime.TrimHelpers();
                e.Frame.Error = null;
                runtime.Tick();
                Ensure(e.Trims == 0, "状态不满足或非手动请求却发生回收");
                e.Frame.Processes.Add(25, new TrackedProcess { Pid = 25, Born = 102 });
                Ensure(runtime.TrimHelpers().Contains("1 个辅助进程") && e.Trims == 1, "仅对一个已确认辅助任务发出手动请求");
                e.Block = true;
                Ensure(runtime.TrimHelpers().Contains("跳过"), "签名或权限复核失败时应明确跳过");
                e.Block = false;
                e.Helper.Auxiliary = false;
                Ensure(runtime.TrimHelpers().Contains("没有符合条件") && e.Trims == 2, "没有已确认辅助任务时跳过");
            }

            var g = new MateGpu.Totals(new HashSet<int> { 10, 20 });
            const string engine = "_luid_0x00000000_0x0000ABCD_phys_0_eng_0_engtype_3D";
            g.Add("pid_10" + engine, 21.5);
            g.Add("pid_10" + engine + "#1", 21.5);
            g.Add("pid_20" + engine, 9.5);
            g.Add("pid_100" + engine, 90);
            g.Add("pid_10" + engine.Replace("eng_0", "eng_1"), 12);
            Ensure(g.ThreeD == 31 && !g.Encode.HasValue, "引擎分组、去重和空值");
            g.Add("pid_20" + engine.Replace("3D", "VideoEncode"), 0);
            Ensure(g.Encode == 0, "有效编码零值");
        }
    }
}
