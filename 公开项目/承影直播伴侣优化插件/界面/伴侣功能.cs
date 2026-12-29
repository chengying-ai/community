using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        int featureTab;
        MateFeatures featureSet;
        string featureFolder, featureLauncher, featureError;
        const string FeatureSection = "伴侣功能";
        static readonly string[] FeatureNotes = {
            "只保留你开播时会用到的辅助功能。",
            "关闭这边的礼物动画不影响收礼。",
            "共用妆容的场景会一起改。整套妆容和局部美妆只能选一种。",
            "只调整当前场景用到的效果。共用同一套效果的场景会一起变化。",
            "排名贴纸跟随伴侣设置。中控台贴纸和小游戏只调整当前场景。"
        };

        void FeaturePage()
        {
            if (featureSet == null || featureSet.Changed == 0 || featureLauncher != launcher)
                ReadFeatures(null);
            PaintFeatures();
        }

        void ResetFeatures()
        {
            featureSet = null;
            featureFolder = featureError = featureLauncher = null;
            featureTab = 0;
        }

        void ReadFeatures(string folder)
        {
            featureLauncher = launcher;
            featureFolder = folder;
            featureError = null;
            featureSet = new MateFeatures(null);
            if (testing) return;
            try
            {
                if (String.IsNullOrEmpty(featureFolder))
                {
                    featureFolder = MateFolder("WBStore");
                    if (String.IsNullOrEmpty(featureFolder))
                    {
                        featureError = "找不到唯一的伴侣设置。请先在伴侣里保存设置，或选择当前使用的 WBStore 文件夹。";
                        return;
                    }
                }
                featureSet = MateFeatures.Read(featureFolder, MateConfig.NewPlan(runtime == null ? "" : launcher));
            }
            catch (Exception ex) { featureError = "无法读取伴侣设置。" + ex.Message; }
        }

        void ReloadFeatures(bool choose)
        {
            if (Waiting(FeatureSection)) { Info("请先取消待保存的伴侣功能。"); return; }
            if (featureSet != null && featureSet.Changed != 0 && !Confirm("重新读取会撤销未保存的选择。要继续吗？")) return;
            string folder = choose ? Folder("选择伴侣当前使用的 WBStore 文件夹") : featureFolder;
            if (choose && String.IsNullOrEmpty(folder)) return;
            ReadFeatures(folder);
            PaintFeatures();
        }

        void CommitFeatures()
        {
            if (Waiting(FeatureSection)) { Info("伴侣功能已在等待保存。"); return; }
            if (featureSet == null || featureSet.Changed == 0) { Info("还没有需要保存的改动。"); return; }
            var changes = featureSet.Prepare();
            bool wait = MateBusy();
            if (!changes.CanWrite && (!wait || changes.Version != MateConfig.Supported)) { Info(changes.Notice); return; }
            string list = String.Join("\n", changes.Changes.Select(i => i.Title + "　" + i.Before + " → " + i.After));
            string shared = changes.Changes.Any(i => i.Category == "美颜美妆" || i.Category == "滤镜特效")
                ? "\n共用同一套特效的场景也会改变。\n" : "";
            string prompt = wait ? "完全退出伴侣约 12 秒后，自动备份并保存以下改动？请保持插件运行。" : "确认备份并保存以下改动？";
            string paths = String.Join("\n", changes.Files.Where(x => x.Edits.Count > 0).Select(x => x.PathName));
            if (!Confirm(prompt + "\n\n" + list + "\n" + shared + "\n将修改\n" + paths)) return;
            string expectedLauncher = featureLauncher;
            string expectedFolder = featureFolder;
            Action apply = () =>
            {
                if (runtime == null || launcher != expectedLauncher)
                    throw new InvalidOperationException("已切换伴侣安装位置，请重新检查。");
                changes.Notice = "";
                MateConfig.FinishPlan(changes);
                if (!changes.CanWrite) throw new InvalidOperationException(changes.Notice);
                // Apply 在每次写入前核对原文及只读参照，避免等待期间切换场景、覆盖新设置。
                backup = lastBackup = MateConfig.Apply(changes, changes.Changes.Select(i => i.Id));
                if (current == 12)
                {
                    ReadFeatures(expectedFolder);
                    PaintFeatures();
                }
                else ResetFeatures();
                Info("伴侣功能已备份并保存，重新打开伴侣后生效。");
            };
            if (!wait) { apply(); return; }
            Defer(FeatureSection, apply, () =>
            {
                if (current == 12) PaintFeatures();
                Info("已取消等待，未写入伴侣功能。");
            }, WaitingIntent.Features(featureSet, changes));
            PaintFeatures();
        }

        FrameworkElement FeatureToggle(MateFeatures.Flag flag)
        {
            if (!flag.Available) return Label("未检测到", 13, false, muted);
            if (flag.Section == 1 && flag.Key != "showGiftEffect" && featureSet["showGiftEffect"].Value == false)
                return Label("礼物动画已关", 13, false, muted);
            var controls = new StackPanel {Orientation = Orientation.Horizontal};
            foreach (bool enabled in new[] { true, false })
            {
                var value = enabled;
                var b = Btn(flag.Caption(value), () =>
                {
                    featureSet.Choose(flag, value);
                    PaintFeatures();
                }, flag.Value == value);
                b.MinWidth = 51;
                b.FontSize = 14;
                b.Padding = new Thickness(9, 5, 9, 5);
                b.Margin = new Thickness(4, 0, 0, 0);
                b.IsEnabled = !featureSet.ReadOnly && !Waiting(FeatureSection);
                System.Windows.Automation.AutomationProperties.SetName(b, flag.Title + " " + flag.Caption(value) +
                    (flag.Value == value ? "，已选" : ""));
                controls.Children.Add(b);
            }
            return controls;
        }

        void FeatureLine(string title, string detail, FrameworkElement action)
        {
            var row = new DockPanel();
            action.VerticalAlignment = VerticalAlignment.Center;
            action.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(action, Dock.Right);
            row.Children.Add(action);
            var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            copy.Children.Add(Label(title, 16, true));
            var sub = Label(detail, 14, false, muted);
            sub.Margin = new Thickness(0, 3, 0, 0);
            copy.Children.Add(sub);
            row.Children.Add(copy);
            body.Children.Add(new Border { Child = row, Padding = new Thickness(3, 8, 0, 8),
                BorderBrush = rule, BorderThickness = new Thickness(0, 0, 0, 1) });
        }

        void PaintFeatures()
        {
            double offset = scroll.VerticalOffset;
            body.Children.Clear();
            configActions.Children.Clear();
            Heading("伴侣功能", FeatureNotes[featureTab]);
            var menu = new UniformGrid {Rows = 1, Columns = MateFeatures.Sections.Length, Margin = new Thickness(0, 0, 0, 6)};
            for (int i = 0; i < MateFeatures.Sections.Length; i++)
            {
                int index = i;
                var b = Btn(MateFeatures.Sections[i], () =>
                {
                    featureTab = index; PaintFeatures(); scroll.ScrollToTop();
                }, featureTab == index);
                b.Margin = new Thickness(1, 0, 1, 0);
                b.Padding = new Thickness(1, 4, 1, 4);
                b.FontSize = 14;
                menu.Children.Add(b);
            }
            body.Children.Add(menu);
            if (featureTab == 0)
            {
                var aiSwitch=Switch("限制伴侣 AI",IsAiLimited(),v=>{
                    try {SetAiLimit(v);}
                    finally {PaintFeatures();}
                    Info("已保存。完全退出伴侣后，点右上角「启动伴侣」。");
                });
                aiSwitch.IsEnabled=IsAiLimited() || runtime!=null && MateRecognition.Available(runtime.Build);
                FeatureLine("限制伴侣 AI","减少本机画面识别。这个开关自动保存，重开伴侣时生效。",aiSwitch);
            }
            if (!String.IsNullOrEmpty(featureError))
                FeatureLine("找不到可用的设置", featureError, Btn("选择目录", () => ReloadFeatures(true)));
            else if (featureSet.Plan != null && !String.IsNullOrEmpty(featureSet.Plan.Notice))
                Help(!featureSet.ReadOnly && MateBusy() ? "伴侣正在运行。可先选择，退出伴侣后自动保存。" : featureSet.Plan.Notice);
            var fields = featureSet.Flags.Where(i => i.Section == featureTab).ToList();
            foreach (var flag in fields)
            {
                string desc = flag.Help;
                if (flag.Targets.Count > 1) desc += " 共 " + flag.Targets.Count + " 项。";
                if (flag.Choice.HasValue) desc += " 待保存 · 原为" + flag.BeforeText + "。";
                else if (flag.Available && !flag.Original.HasValue) desc += " " + flag.BeforeText + "。";
                FeatureLine(flag.Title, desc, FeatureToggle(flag));
            }
            if (featureSet.Warnings.Count != 0) Help(String.Join(" ", featureSet.Warnings));
            if (featureError == null)
            {
                var select = Btn("更换目录", () => ReloadFeatures(true));
                select.ToolTip = featureFolder;
                var places = new DockPanel { Margin = new Thickness(3, 10, 0, 0) };
                DockPanel.SetDock(select, Dock.Right);
                places.Children.Add(select);
                places.Children.Add(Label(fields.Any(x => !x.Available) ? "未检测到的选项保持原样。" : "已读取当前伴侣设置。", 14, false, muted));
                body.Children.Add(places);
            }

            int pending = featureSet.Changed;
            if (Waiting(FeatureSection))
            {
                configActions.Children.Add(Btn("取消等待", () => CancelWait(FeatureSection)));
                Info("已确认待保存的设置。请完全退出伴侣，保持插件运行。");
                scroll.ScrollToVerticalOffset(offset);
                return;
            }
            var save = Btn(pending == 0 ? "应用" : "应用 " + pending + " 项", CommitFeatures, true);
            save.IsEnabled = pending > 0 && !featureSet.ReadOnly;
            var off = Btn(featureTab == 4 ? "全部隐藏" : featureTab == 0 ? "关闭辅助" : "全部关闭", () =>
            {
                featureSet.TurnOff(featureTab); PaintFeatures();
            });
            off.IsEnabled = !featureSet.ReadOnly && fields.Any(f => f.Available && f.Value != false);
            var clear = Btn("撤销选择", () =>
            {
                foreach (var f in featureSet.Flags) f.Choice = null;
                PaintFeatures();
            });
            clear.IsEnabled = pending != 0;
            var restoreFeatures = Btn("还原设置", () =>
            {
                if (featureSet.Changed != 0 && !Confirm("前往还原页会清空未保存的选择。要继续吗？")) return;
                featureSet = null;
                Root(4);
            });
            if(featureTab==0){
                var ai=Btn("AI 状态",()=>OpenChild(16));ai.Margin=new Thickness(0,8,6,1);ai.Padding=new Thickness(9,6,9,6);
                configActions.Children.Add(ai);
            }
            foreach (var b in new[] { save, off, clear, Btn("重新读取", () => ReloadFeatures(false)), restoreFeatures })
            {
                b.Padding = new Thickness(10, 6, 10, 6);
                b.Margin = new Thickness(0, 8, 7, 1);
                configActions.Children.Add(b);
            }
            Info(pending == 0 ? "保存时自动备份，重启伴侣后生效。"
                : "共 " + pending + " 项待保存。应用会合并各分类的选择。");
            scroll.ScrollToVerticalOffset(offset);
        }
    }
}
