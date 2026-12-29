using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        const int ScenePageSize = 24;
        CancellationTokenSource sceneCheck;
        CheckedSceneMedia checkedSceneMedia;
        string sceneNotice, sceneExport;
        int sceneOffset;

        void ClearSceneMarks()
        {
            remove.Clear();
            checkedSceneMedia = null;
            replace = null;
            replacement = null;
        }

        void ResetScene()
        {
            var pending = sceneCheck;
            sceneCheck = null;
            if (pending != null) pending.Cancel();
            ClearSceneMarks();
            report = null;
            sceneName = sceneExport = sceneNotice = null;
            sceneOffset = 0;
        }

        void RefreshScene(string message)
        {
            sceneNotice = message;
            if (current != 2) return;
            Navigate(2);
            if (!String.IsNullOrEmpty(message)) Info(message);
        }

        // 报告和副本检查在后台执行。返回、取消或重选后，旧结果不能再写入当前页面。
        async void CheckScene(string message, Func<CancellationToken, Action> work)
        {
            if (sceneCheck != null) return;
            var task = new CancellationTokenSource();
            sceneCheck = task;
            try
            {
                RefreshScene(message);
                Action apply = await Task.Run(() => work(task.Token), task.Token);
                if (sceneCheck == task && !task.IsCancellationRequested) apply();
            }
            catch (Exception ex)
            {
                if (sceneCheck == task)
                    sceneNotice = task.IsCancellationRequested ? "已取消检查。" :
                        (report == null ? "场景检查失败。" : "替换未生效，原选择已保留。") + ex.Message;
            }
            finally
            {
                task.Dispose();
                if (sceneCheck == task)
                {
                    sceneCheck = null;
                    Safe(() => RefreshScene(sceneNotice));
                }
            }
        }

        void PickScene()
        {
            string path = Pick("选择 WBStore 中的 sourceStore.json 或场景副本", JsonFilter);
            if (path == null) return;
            if ((remove.Count > 0 || replace != null) && !Confirm("检查新文件会清空当前未保存的标记，是否继续？")) return;
            ResetScene();
            CheckScene("正在检查 " + path, token => {
                var next = SceneInspector.Inspect(path);
                token.ThrowIfCancellationRequested();
                return () => {
                    report = next;
                    sceneName = Path.GetFileName(path);
                    sceneNotice = next.Findings.Count == 0 ? "没有找到可列出的素材，请核对场景文件和版本。" : null;
                };
            });
        }

        void PickSceneMedia(SceneFinding item)
        {
            if (item == replace)
            {
                replace = null;
                replacement = null;
                checkedSceneMedia = null;
                RefreshScene("已取消替换。");
                return;
            }
            string path = Pick(item.IsImage ? "选择 PNG 图片副本" : "选择 MP4 或 MOV 视频副本",
                item.IsImage ? "PNG 图片|*.png" : "视频副本|*.mp4;*.mov");
            if (path == null) return;
            if (replace != null && !Confirm("每份副本只能替换一项。是否取消原来的替换并改为当前素材？\n\n" + replace.Label)) return;
            CheckScene("正在核对副本 " + Path.GetFileName(path), token => {
                var next = SceneInspector.CheckReplacement(item, path, token);
                return () => {
                    checkedSceneMedia = next;
                    replace = item;
                    replacement = next.Path;
                    remove.Remove(item);
                    sceneNotice = "已选替换文件。请核对画面比例、透明效果和声音，保存后仍需预览。";
                };
            });
        }

        void ScenePage()
        {
            Heading("场景检查", "检查隐藏素材、重复采集和静音循环视频。只生成离线 JSON 副本，不改直播伴侣。");
            bool busy = sceneCheck != null;
            Button select = busy ? Btn("取消检查", () => {
                var pending = sceneCheck;
                sceneCheck = null;
                if (pending != null) pending.Cancel();
                RefreshScene(report == null ? "已取消检查。" : "已取消核对，保留原有标记。");
            }) : Btn(report == null ? "选择场景" : "重新选择", PickScene, report == null);
            Row(report == null ? "选择场景文件" : sceneName, report == null ?
                "请选择 WBStore 目录中的 sourceStore.json 或它的副本。" : report.Input, select, 5, true);
            if (!String.IsNullOrEmpty(sceneNotice)) Help(sceneNotice);
            if (report == null)
            {
                if (busy) return;
                Row("检查素材用途", "隐藏的视频可能仍有声音。只识别当前文件里的引用，请另行核对快捷键和双屏布局。");
                Row("替换轻量副本", "图片可换成 PNG，静音循环视频可换成 MP4 或 MOV。每份场景副本可替换一项。");
                Row("另存新文件", "仅供离线检查，未验证直播伴侣能否直接导入。");
                Actions(Btn("打开素材工坊", () => OpenChild(3)));
                return;
            }
            if (sceneExport != null)
                Row("最近保存的副本", sceneExport, Btn("打开目录", () => OpenFolder(sceneExport)), 5, true);
            Help(report.Summary + " 只能检查当前文件里的引用。");
            if (report.Findings.Any(f => f.CanReplace && !f.IsImage))
                Help("替换视频时请在素材工坊关闭静帧转换。视频不能直接替换成 PNG。");
            string changes = "已标记移除 " + remove.Count + " 项，替换 " + (replace == null ? 0 : 1) + " 项。";
            if (replace != null) changes += "\n" + replace.Label + "\n" + replacement;
            Help(changes);
            var save = Btn("另存场景副本", SaveScene, true);
            save.IsEnabled = !busy && (remove.Count != 0 || replace != null);
            var clear = Btn("清除标记", () => { ClearSceneMarks(); RefreshScene("已清除标记。"); });
            clear.IsEnabled = save.IsEnabled;
            var media = Btn("打开素材工坊", () => OpenChild(3));
            media.IsEnabled = !busy;
            Actions(save, clear, media);
            if (report.Findings.Count > ScenePageSize)
            {
                var prev = Btn("上一页", () => { sceneOffset -= ScenePageSize; Navigate(2); });
                var next = Btn("下一页", () => { sceneOffset += ScenePageSize; Navigate(2); });
                prev.IsEnabled = !busy && sceneOffset > 0;
                next.IsEnabled = !busy && sceneOffset + ScenePageSize < report.Findings.Count;
                Help("第 " + (sceneOffset + 1) + " 至 " + Math.Min(report.Findings.Count, sceneOffset + ScenePageSize) + " 项");
                Actions(prev, next);
            }
            foreach (var finding in report.Findings.Skip(sceneOffset).Take(ScenePageSize))
            {
                var options = new StackPanel { IsEnabled = !busy };
                if (finding.CanRemove) options.Children.Add(Btn(remove.Contains(finding) ? "取消移除" : "标记移除", () => {
                    if (replace == finding && !Confirm("此项已选择替换。改为移除吗？")) return;
                    if (!remove.Add(finding)) remove.Remove(finding);
                    if (replace == finding) { replace = null; replacement = null; checkedSceneMedia = null; }
                    RefreshScene(null);
                }));
                if (finding.CanReplace)
                {
                    var button = Btn(replace == finding ? "取消替换" : finding.IsImage ? "选 PNG 副本" : "选视频副本",
                        () => PickSceneMedia(finding));
                    if (finding.CanRemove) button.Margin = new Thickness(0, 5, 0, 0);
                    options.Children.Add(button);
                }
                string desc = remove.Contains(finding) ? "将在副本中移除" :
                    replace == finding ? "将替换为 " + Path.GetFileName(replacement) :
                    options.Children.Count == 0 ? "仅供查看，保持原样。" : "保留原素材";
                if (finding.CanReplace) desc += "\n原素材 " + finding.MediaPath;
                Row(finding.Label, desc, options);
            }
        }

        void SaveScene()
        {
            if (report == null || sceneCheck != null || (remove.Count == 0 && replace == null)) return;
            var dialog = new SaveFileDialog {
                Title = "保存到新文件，不覆盖已有文件", FileName = "承影场景副本-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json",
                Filter = JsonFilter, DefaultExt = ".json", OverwritePrompt = false
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                string summary = SceneInspector.SaveCheckedCopy(report, dialog.FileName, remove, checkedSceneMedia);
                sceneExport = dialog.FileName;
                ClearSceneMarks();
                RefreshScene(summary + "未验证伴侣直接导入。");
            }
            catch (ChangedSceneException ex)
            {
                ResetScene();
                RefreshScene(ex.Message);
            }
            catch (ChangedMediaException ex)
            {
                replace = null;
                replacement = null;
                checkedSceneMedia = null;
                RefreshScene(ex.Message);
            }
            catch (Exception ex)
            {
                RefreshScene("副本保存失败，标记已保留。" + ex.Message);
            }
        }
    }
}
