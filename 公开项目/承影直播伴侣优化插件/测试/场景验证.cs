using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

#if WITH_UI
namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        // 只触发标记按钮，避免显示文件选择器与真实窗口。
        static System.Windows.Controls.Button SceneButton(System.Windows.DependencyObject parent, string title)
        {
            var button = parent as System.Windows.Controls.Button;
            if (button != null && title.Equals(button.Content)) return button;
            foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(parent).OfType<System.Windows.DependencyObject>())
            {
                var found = SceneButton(child, title);
                if (found != null) return found;
            }
            return null;
        }

        internal void TestCapturePanel(CapturePlan sample)
        {
            captureLoaded = true;
            capturePlan = sample;
            capturePath = sample.SourcePath;
            Navigate(10);
            Action<string> press = title => SceneButton(body, title).RaiseEvent(
                new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (SceneButton(body, "应用").IsEnabled) throw new Exception("未选择时不应允许修改场景。");
            press("精简素材");
            if (!capturePicks.SequenceEqual(new[] { true, false, true, true, false, false }) ||
                !SceneButton(body, "应用").IsEnabled) throw new Exception("精简素材选择超出当前场景。");
            press("跟随直播");
            if (!capturePicks[1]) throw new Exception("未选择游戏采集。");
            press("原设置");
            if (capturePicks[1]) throw new Exception("未取消采集帧率修改。");
            press("打开素材工坊");
            Back();
            if (current != 10 || !capturePicks[3]) throw new Exception("从素材工坊回到采集页时选择丢失。");
            ResetCapture();
        }

        internal void TestScenePanel(SceneReport sample)
        {
            report = sample;
            sceneName = Path.GetFileName(sample.Input);
            Navigate(2);
            if (SceneButton(body, "另存场景副本").IsEnabled) throw new Exception("未标记时不应允许保存。");
            Action<string> press = title => SceneButton(body, title).RaiseEvent(
                new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            press("标记移除");
            if (remove.Count != 1 || !SceneButton(body, "另存场景副本").IsEnabled) throw new Exception("未启用场景保存。");
            press("打开素材工坊");
            if (current != 3) throw new Exception("未能从场景检查进入素材工坊。");
            Back();
            if (current != 2 || report != sample || remove.Count != 1) throw new Exception("从素材工坊返回后场景标记丢失。");
            press("取消移除");
            if (remove.Count != 0 || SceneButton(body, "另存场景副本").IsEnabled) throw new Exception("取消后标记未清空。");
            press("标记移除");
            ResetScene();
            Navigate(2);
            if (report != null || remove.Count > 0 || SceneButton(body, "另存场景副本") != null)
                throw new Exception("退出场景检查后仍显示先前结果。");
        }
    }
}
#endif

namespace Chengying.Tests
{
    public static class SceneTests
    {
        static void Check(bool ok, string hint)
        {
            if (!ok) throw new InvalidDataException("场景验证失败。" + hint);
        }

        static void Reject(Action task, string hint)
        {
            try { task(); }
            catch (InvalidDataException) { return; }
            catch (IOException) { return; }
            catch (InvalidOperationException) { return; }
            throw new Exception("没有拒绝" + hint);
        }

        public static void Run(string tempRoot)
        {
            CaptureTests.Run(tempRoot);
            string dir = Directory.CreateDirectory(Path.Combine(tempRoot, "场景样本-" + Guid.NewGuid().ToString("N"))).FullName;
            string path = Path.Combine(dir, "场景.json"), output = Path.Combine(dir, "副本.json");
            string other = Path.Combine(dir, "其他.json"), png = Path.Combine(dir, "轻量.png");
            using (var frame = new Bitmap(8, 8)) frame.Save(png, ImageFormat.Png);
            const string original = @"{""sourceStore"":{
              ""scenes"":[{""id"":""s1"",""name"":""主场景""}],""sceneSource"":{""s1"":{
                ""order"":[""img1"",""txt2"",""cap3"",""cap4"",""cap5"",""bg6"",""music7"",""hot8"",""pic9"",""end0""],
                ""groupOrder"":[""img1"",""txt2"",""cap3"",""cap4"",""cap5"",""bg6"",""music7"",""hot8"",""pic9"",""end0""],
                ""data"":{
                  ""img1"":{""type"":""image"",""visible"":false,""payload"":{}},
                  ""txt2"":{""type"":""text"",""visible"":false,""payload"":{}},
                  ""cap3"":{""type"":""game"",""name"":""游戏"",""payload"":{""windowInfos"":[{""handle"":123,""class"":""窗"",""executable"":""模拟.exe""}]}},
                  ""cap4"":{""type"":""game"",""name"":""复制"",""payload"":{""windowInfos"":[{""handle"":123,""class"":""窗"",""executable"":""模拟.exe""}]}},
                  ""cap5"":{""type"":""game"",""name"":""裁剪"",""payload"":{""windowInfos"":[{""handle"":123,""class"":""窗"",""executable"":""模拟.exe""}]},""transform"":{""x"":42}},
                  ""bg6"":{""type"":""media"",""payload"":{""file"":""C:\\素材\\循环.mp4"",""loop"":true,""audio"":{""setting"":{""volume"":0}}}},
                  ""music7"":{""type"":""media"",""visible"":false,""payload"":{""loop"":true,""audio"":{""setting"":{""volume"":1}}}},
                  ""hot8"":{""type"":""image"",""visible"":false,""payload"":{}},
                  ""pic9"":{""type"":""image"",""payload"":{""file"":""C:\\素材\\原始.png""}},
                  ""end0"":{""type"":""image"",""visible"":false,""payload"":{}}
                }
              }}}, ""hotkeyStore"":{""show"":""hot8""}, ""untouched"": [12345678901234567890123, 12.30e-6, ""\u6587""] }";
            File.WriteAllText(path, original, new UTF8Encoding(true));
            var report = SceneInspector.Inspect(path);
#if WITH_UI
            var desk = new ControlDesk(true);
            try { desk.TestScenePanel(report); }
            finally { desk.Close(); }
#endif
            var remove = report.Findings.Where(x => x.CanRemove).ToArray();
            Check(remove.Select(x => x.Id).SequenceEqual(new[] { "img1", "txt2", "cap4", "end0" }),
                "移除列表不正确，检查快捷键、布局或声音保护。");
            var pic = report.Findings.Single(x => x.Id == "pic9");
            var loop = report.Findings.Single(x => x.Id == "bg6");
            Check(loop.CanReplace && !loop.IsImage && pic.IsImage && loop.Label.Contains("静音循环") && !loop.CanRemove,
                "静音循环或替换类型识别错误。");
            string broken = Path.Combine(dir, "伪装图片.png");
            byte[] headerOnly = new byte[50];
            Array.Copy(File.ReadAllBytes(png), headerOnly, 8);
            File.WriteAllBytes(broken, headerOnly);
            Reject(() => SceneInspector.CheckReplacement(pic, broken, CancellationToken.None), "只有文件头的图片");
            var checkedPng = SceneInspector.CheckReplacement(pic, png, CancellationToken.None);
            File.SetLastWriteTimeUtc(png, checkedPng.Modified.AddSeconds(10));
            Reject(() => SceneInspector.SaveCheckedCopy(report, output, null, checkedPng), "核对后被修改的图片");
            bool cancelled = false;
            try { SceneInspector.CheckReplacement(pic, png, new CancellationToken(true)); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "替换核对未响应取消。");
            Reject(() => SceneInspector.SaveCopy(report, output, null, loop, png), "跨类型替换");
            Reject(() => SceneInspector.SaveCopy(report, output, new[] { pic }, null, null), "受保护项");
            Reject(() => SceneInspector.SaveCopy(SceneInspector.Inspect(path), output, remove, null, null), "跨报告修改");
            Check(!File.Exists(output), "拒绝后产生了文件。");
            SceneInspector.SaveCopy(report, output, remove, pic, png);
            string saved = File.ReadAllText(output);
            var scene = JsonPart.Parse(saved)["sourceStore"]["sceneSource"]["s1"];
            foreach (string field in new[] { "data", "order", "groupOrder" })
                Check(scene[field].Children.Select(i => i.Name ?? i.Value)
                    .SequenceEqual(new[] { "cap3", "cap5", "bg6", "music7", "hot8", "pic9" }), "索引不同步。");
            Check(scene["data"]["pic9"]["payload"]["file"].Value == png, "替换路径错误。");
            Check(saved.EndsWith(original.Substring(original.IndexOf("\"untouched\"", StringComparison.Ordinal))),
                "未知字段或大数字改变。");
            Check(File.ReadAllBytes(output).Take(3).SequenceEqual(Encoding.UTF8.GetPreamble()), "BOM 丢失。");
            Reject(() => SceneInspector.SaveCopy(report, output, remove, null, null), "覆盖上次副本");
            Reject(() => SceneInspector.SaveCopy(report, path, remove, null, null), "覆盖原件");
            Check(File.ReadAllText(path) == original, "原文被更改。");
            // data 字典仍是连续两项，画布顺序表中两者中间却多了一张图片，不能自动去重。
            string stacked = original.Replace("\"cap3\",\"cap4\",\"cap5\",\"bg6\",\"music7\",\"hot8\",\"pic9\"",
                "\"cap3\",\"pic9\",\"cap4\",\"cap5\",\"bg6\",\"music7\",\"hot8\"");
            File.WriteAllText(other, stacked);
            Check(!SceneInspector.Inspect(other).Findings.Single(x => x.Id == "cap4").CanRemove, "跨层重复项误删。");
            File.WriteAllText(other, original.Replace("\"type\":\"game\"", "\"type\":\"game\",\"transparent\":true"));
            Check(!SceneInspector.Inspect(other).Findings.Single(x => x.Id == "cap4").CanRemove, "透明叠加误删。");
            File.AppendAllText(path, " ");
            string stale = Path.Combine(dir, "过期副本.json");
            Reject(() => SceneInspector.SaveCopy(report, stale, remove, null, null), "检查后被修改的场景");
            Check(!File.Exists(stale), "过期场景产生了副本。");
            const string dual = @"{""sceneSource"":{""s1"":{""order"":[""a"",""b""],""data"":{""a"":{""type"":""text"",""visible"":false,""payload"":{}},""b"":{""type"":""camera""}},""data2"":{""c"":{""type"":""image"",""visible"":false,""payload"":{}}}}}}";
            File.WriteAllText(other, dual);
            var two = SceneInspector.Inspect(other);
            Check(two.Findings.Count == 2 && two.Findings.All(i => !i.CanRemove && !i.CanReplace), "双屏误删。");
            File.WriteAllText(other, original.Replace("\"img1\",\"txt2\",\"cap3\",\"cap4\",\"cap5\",\"bg6\",\"music7\",\"hot8\",\"pic9\",\"end0\"",
                "{\"childrenSourceOrder\":[\"img1\"]}"));
            Check(SceneInspector.Inspect(other).Findings.All(i => !i.CanRemove && !i.CanReplace), "分组场景误改。");
            foreach (string invalid in new[] { "{\"x\":1,\"\\u0078\":2}", "[1,]", "{}[]", "\"\\q\"", "00", "1.",
                "[\"a\tb\"]", new string('[', 100) + new string(']', 100) })
                Reject(() => JsonPart.Parse(invalid), "不安全的 JSON 文档");
            const string marker = "多言语\"\\\n☀\U0001F4A0";
            Check(JsonPart.Parse(JsonPart.Quote(marker)).Value == marker, "字符串转义错误。");
        }
    }
}
