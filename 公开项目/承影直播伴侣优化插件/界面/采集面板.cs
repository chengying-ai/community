using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        CapturePlan capturePlan;
        readonly bool[] capturePicks = new bool[6];
        string captureMessage, capturePath, captureBackup, captureLauncher, captureManual;
        bool captureLoaded, captureWaiting;
        CancellationTokenSource captureWork;
        bool CaptureBusy { get { return captureWork != null; } }

        void CancelCapture()
        {
            if (captureWork != null) captureWork.Cancel();
        }

        void ResetCapture()
        {
            CancelCapture();
            capturePlan = null;
            captureLoaded = false;
            captureMessage = capturePath = captureManual = null;
            Array.Clear(capturePicks, 0, capturePicks.Length);
        }

        void ReadCapture(string manual)
        {
            if (CaptureBusy || captureWaiting) return;
            captureLoaded = true;
            capturePlan = null;
            captureMessage = null;
            Array.Clear(capturePicks, 0, capturePicks.Length);
            if (testing) return;
            try
            {
                captureManual = manual;
                capturePath = manual ?? MateFolder(@"WBStore\sourceStore.json");
                captureLauncher = launcher;
                if (String.IsNullOrEmpty(capturePath))
                    captureMessage = "未定位到唯一场景。请在 WBStore 目录选择 sourceStore.json。";
                else capturePlan = CapturePlan.Read(capturePath, captureLauncher);
            }
            catch (Exception error) { captureMessage = error.Message; }
        }

        void CaptureFeedback(string message)
        {
            captureMessage = message;
            if (current != 10) return;
            Navigate(10);
            if (!String.IsNullOrEmpty(message)) Info(message);
        }

        bool CaptureAvailable(int i)
        {
            return !CaptureBusy && !captureWaiting && capturePlan != null && capturePlan.Count[i] > 0 &&
                capturePlan.Config.Version == MateConfig.Supported;
        }
        static readonly string[] CaptureOn = { "停用", "跟随直播", "跳过", "合成图片", "轻量副本", "停用" };
        static readonly string[] CaptureOff = { "保留", "原设置", "保留", "原素材", "原视频", "保留" };
        static readonly string[] CaptureTips = {
            "移除隐藏项和相邻的相同采集", "只限采集，不限制游戏帧率", "只跳过已静音视频的音轨",
            "文字和描边可能略有差异", "按显示尺寸缩小，静止视频转图片", "仅移除隐藏项，保留可见内容"
        };

        void CaptureOption(int index)
        {
            var line = new DockPanel { Margin = new Thickness(2, 6, 0, 6) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            bool available = CaptureAvailable(index);
            int count = capturePlan == null ? 0 : capturePlan.Count[index];
            string description = CaptureTips[index];
            if (count > 0)
            {
                description = count + " 项　" + description;
                if (index == CapturePlan.Rate) description = "跟随 " + capturePlan.Fps + " 帧，不限制游戏帧率";
            }
            foreach (bool choose in new[] { true, false })
            {
                string title = choose ? CaptureOn[index] : CaptureOff[index];
                var b = Btn(title, () => {
                    if (!CaptureAvailable(index)) return;
                    capturePicks[index] = choose;
                    CaptureFeedback(null);
                }, capturePicks[index] == choose && count > 0);
                b.Margin = new Thickness(4, 0, 0, 0);
                b.Padding = new Thickness(7, 4, 7, 4);
                b.MinWidth = 70;
                b.IsEnabled = available;
                System.Windows.Automation.AutomationProperties.SetName(b, CapturePlan.Titles[index] + " " + title);
                buttons.Children.Add(b);
            }
            if (count == 0 && capturePlan != null)
            {
                buttons.Children.Clear();
                string reason = index == CapturePlan.Video && capturePlan.ToolError != "" ? "需 FFmpeg" : "无可调项";
                buttons.Children.Add(Label(reason, 14, false, muted));
            }
            DockPanel.SetDock(buttons, Dock.Right);
            line.Children.Add(buttons);
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
            label.Children.Add(Label(CapturePlan.Titles[index], 15, true));
            label.Children.Add(Label(description, 13, false, muted));
            line.Children.Add(label);
            body.Children.Add(new Border { Child = line, BorderBrush = rule, BorderThickness = new Thickness(0, 0, 0, 1) });
        }

        void CapturePage()
        {
            if (!captureLoaded) ReadCapture(null);
            var top = new DockPanel { Margin = new Thickness(0, 14, 0, 5) };
            var slim = Btn("精简素材", () => {
                foreach (int i in new[] { CapturePlan.Clean, CapturePlan.Silence, CapturePlan.Static, CapturePlan.Video })
                    capturePicks[i] = CaptureAvailable(i);
                CaptureFeedback("已选当前场景可精简的项目。点击「应用」查看改动。");
            });
            slim.IsEnabled = new[] { 0, 2, 3, 4 }.Any(CaptureAvailable);
            DockPanel.SetDock(slim, Dock.Right);
            top.Children.Add(slim);
            top.Children.Add(Label("采集与素材", 25, true));
            body.Children.Add(top);
            string detail = capturePlan == null ? "识别当前场景后可调整。" :
                "原素材保留，应用前自动备份。" + capturePlan.Notice;
            Row(capturePlan == null ? "当前场景" : "当前场景　" + capturePlan.SceneName, detail, null, 5, true);
            if (!String.IsNullOrEmpty(captureMessage)) Help(captureMessage);
            if (CaptureBusy)
            {
                var cancel = Btn("取消处理", () => { CancelCapture(); Info("正在安全停止，若已开始保存将先完成本次写入。"); });
                cancel.IsEnabled = !captureWork.IsCancellationRequested;
                Actions(cancel);
                return;
            }
            for (int i = 0; i < capturePicks.Length; i++) CaptureOption(i);
            var refresh = Btn("重新识别", () => { ReadCapture(captureManual); Navigate(10); });
            var restore = Btn("还原伴侣设置", RestoreCapture);
            var apply = Btn("应用", ApplyCapture, true);
            apply.IsEnabled = !captureWaiting && capturePicks.Where((x, i) => x && CaptureAvailable(i)).Any();
            refresh.IsEnabled = restore.IsEnabled = !captureWaiting;
            Actions(refresh, restore, apply);
            var pick = Btn("选择场景文件", () => {
                string p = Pick("请选择伴侣的 WBStore 配置", "伴侣场景|sourceStore.json");
                if (p != null) { ReadCapture(p); Navigate(10); }
            });
            pick.IsEnabled = !captureWaiting;
            Actions(Btn("检查场景副本", () => OpenChild(2)), Btn("打开素材工坊", () => OpenChild(3)), pick);
            if (captureBackup != null && File.Exists(captureBackup))
                Row("上次场景备份", Path.GetFileName(captureBackup), Btn("查看备份", () => OpenFolder(captureBackup)));
            if (capturePlan != null && capturePlan.ToolError != "") Help(capturePlan.ToolError);
            if (capturePlan != null) Help(capturePlan.SourcePath);
        }

        void RestoreCapture()
        {
            if (CaptureBusy || captureWaiting) return;
            if (String.IsNullOrEmpty(captureBackup) || !File.Exists(captureBackup))
            {
                Root(4);
                Info("请选择场景配置旁的承影备份文件。");
                return;
            }
            var targets = MateConfig.RestorePaths(captureBackup, launcher);
            if (targets.Length != 1 || !String.Equals(targets[0], capturePath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("该备份属于另一份配置，请从还原页核对备份。");
            if (!Confirm("还原上次调整前的场景？生成的副本会保留。\n\n" + targets[0])) return;
            MateConfig.Restore(captureBackup, launcher);
            if (lastBackup == captureBackup) lastBackup = null;
            if (backup == captureBackup) backup = null;
            captureBackup = null;
            ReadCapture(captureManual);
            CaptureFeedback("已还原上次调整前的场景。");
        }

        void ApplyCapture()
        {
            if (testing || captureWaiting || CaptureBusy || capturePlan == null || !capturePicks.Any(x => x)) return;
            var selection = (bool[])capturePicks.Clone();
            var chosen = Enumerable.Range(0, selection.Length).Where(i => selection[i] && CaptureAvailable(i)).ToArray();
            if (chosen.Length == 0) return;
            if (launcher != captureLauncher) throw new InvalidOperationException("伴侣版本或路径已变化，请重新识别。");
            string summary = String.Join("\n", chosen.Select(i => CapturePlan.Titles[i] + "　" + CaptureOn[i] +
                "（" + capturePlan.Count[i] + " 项）"));
            string warnings = "";
            if (selection[0] || selection[5]) warnings += "\n使用隐藏项前请核对热键和声音。";
            if (selection[3]) warnings += "\n字体、描边与颜色可能略有变化。";
            if (selection[4]) warnings += "\n循环视频副本最高 30 帧。";
            if (!Confirm("将备份并调整「" + capturePlan.SceneName + "」。\n\n" + summary + "\n" + warnings +
                "\n原素材保留。请在再次开播前预览画面和声音。\n" +
                (MateBusy() ? "完全退出伴侣后再保存。" : "保存后重新启动伴侣生效。") + "\n\n" + capturePath)) return;
            var snapshot = capturePlan;
            snapshot.RememberSources(selection);
            if (!MateBusy()) { StartCapture(snapshot, selection); return; }
            captureWaiting = true;
            try
            {
                Defer("采集与素材", () => {
                    captureWaiting = false;
                    if (snapshot != capturePlan || launcher != captureLauncher)
                    { CaptureFeedback("当前场景或伴侣已切换，请重新识别。"); return; }
                    StartCapture(snapshot, selection);
                }, () => { captureWaiting = false; CaptureFeedback("已取消等待，未改动场景。"); },
                    WaitingIntent.Capture(snapshot, selection));
                if (captureWaiting) CaptureFeedback("等待伴侣完全退出。");
            }
            catch { captureWaiting = false; throw; }
        }

        async void StartCapture(CapturePlan snapshot, bool[] selection)
        {
            if (CaptureBusy) return;
            var job = new CancellationTokenSource();
            captureWork = job;
            bool committed = false;
            try
            {
                CaptureFeedback("正在检查文件，制作所选副本。");
                Action<string> progress = value => Dispatcher.BeginInvoke(new Action(() => {
                    if (captureWork == job && current == 10) Info(value);
                }));
                captureBackup = await Task.Run(() => snapshot.Apply(selection, job.Token, progress), job.Token);
                lastBackup = backup = captureBackup;
                committed = true;
                captureMessage = "已备份并保存。下次启动伴侣后生效。";
                if (snapshot.Skipped.Count > 0) captureMessage += "未转换 " + snapshot.Skipped.Count + " 项。" + snapshot.Skipped[0];
                if (report != null && String.Equals(report.Input, snapshot.SourcePath, StringComparison.OrdinalIgnoreCase)) ResetScene();
            }
            catch (OperationCanceledException) { captureMessage = "已取消，未改动场景。"; }
            catch (Exception error) { captureMessage = "未能完成调整。" + error.Message; }
            finally
            {
                job.Dispose();
                captureWork = null;
                string message = captureMessage;
                try
                {
                    if (committed) ReadCapture(captureManual);
                    Safe(() => CaptureFeedback(message));
                    if (current != 10) Info("采集与素材　" + message);
                }
                finally { MediaFinished(); }
            }
        }
    }
}
