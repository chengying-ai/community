using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Windows;

namespace Chengying
{
    // 只持久化有界的开关编码、同一份配置所在的目录和原始文件摘要。
    // 不序列化委托、命令、任意 JSON 改写规则、账号原文或素材路径。
    internal sealed class WaitingIntent
    {
        internal const string Feature = "伴侣功能", Video = "直播画质", Scene = "采集与素材";
        internal static readonly string[] Sections = { Feature, Video, Scene };
        const string Format = "承影待保存1";
        internal readonly string Section, Folder;
        readonly byte[] values, digest;

        static InvalidDataException Invalid()
        {
            return new InvalidDataException("待保存记录不完整或不再适用，请重新选择。");
        }
        static bool Equal(string x, string y)
        {
            return String.Equals(x, y, StringComparison.OrdinalIgnoreCase);
        }
        static string DirectoryName(string section)
        {
            return section == Video ? "storage" : "WBStore";
        }
        WaitingIntent(string section, string folder, byte[] codes, byte[] hash)
        {
            Section = section;
            Folder = folder;
            values = codes;
            digest = hash;
            if (!Sections.Contains(section) || hash.Length != 32 || !codes.Any(x => x != 0) ||
                folder.Length < 4 || folder.Length > 4096 || !Char.IsLetter(folder[0]) ||
                folder[1] != ':' || folder[2] != '\\' || folder.IndexOf(':', 2) >= 0 ||
                !Equal(Path.GetFullPath(folder), folder) || !Equal(Path.GetFileName(folder), DirectoryName(section)))
                throw Invalid();
            if (section == Feature)
            {
                if (codes.Length != new MateFeatures(null).Flags.Length || codes.Any(x => x > 2)) throw Invalid();
            }
            else if (codes.Length != 6 || (section == Scene ? codes.Any(x => x > 1)
                : codes[0] > 4 || codes.Skip(1).Any(x => x > 2))) throw Invalid();
        }

        static WaitingIntent FromPlan(string section, ConfigPlan plan, byte[] values)
        {
            if (plan.Version != MateConfig.Supported || plan.Files.Count == 0) throw Invalid();
            string dir = Path.GetDirectoryName(plan.Files[0].PathName);
            var parent = Directory.GetParent(dir);
            if (parent == null) throw Invalid();
            using (var hash = SHA256.Create())
            using (var data = new MemoryStream())
            using (var w = new BinaryWriter(data))
            {
                // 将字段顺序绑定到记录格式，防止升级后把同一位解释为别的操作。
                if (section == Feature) foreach (var item in new MateFeatures(null).Flags) w.Write(item.Key);
                if (section == Scene) foreach (var item in CapturePlan.Titles) w.Write(item);
                foreach (var f in plan.Files.OrderBy(x => x.PathName, StringComparer.OrdinalIgnoreCase))
                {
                    string folder = Path.GetDirectoryName(f.PathName);
                    if (!Equal(folder, Path.Combine(parent.FullName, "WBStore")) &&
                        !Equal(folder, Path.Combine(parent.FullName, "storage"))) throw Invalid();
                    w.Write(Path.GetFileName(folder).ToLowerInvariant());
                    w.Write(Path.GetFileName(f.PathName).ToLowerInvariant());
                    w.Write(hash.ComputeHash(f.Bytes));
                }
                w.Flush();
                return new WaitingIntent(section, dir, values, hash.ComputeHash(data.ToArray()));
            }
        }
        internal static WaitingIntent Features(MateFeatures features, ConfigPlan plan)
        {
            return FromPlan(Feature, plan, features.Flags.Select(f => (byte)(!f.Choice.HasValue ? 0 : f.Choice.Value ? 2 : 1)).ToArray());
        }
        internal static WaitingIntent Quality(QualityValues before, QualityValues after, ConfigPlan plan)
        {
            return FromPlan(Video, plan, new byte[] {
                (byte)(before.Preset == after.Preset ? 0 : after.Preset[1] - '0'),
                (byte)(before.Fps == after.Fps ? 0 : after.Fps == 30 ? 1 : 2),
                (byte)(before.Rate == after.Rate ? 0 : after.Rate == "CBR" ? 1 : 2),
                (byte)(before.LookAhead == after.LookAhead ? 0 : after.LookAhead ? 2 : 1),
                (byte)(before.Details == after.Details ? 0 : after.Details ? 2 : 1),
                (byte)(before.BFrames == after.BFrames ? 0 : after.BFrames)
            });
        }
        internal static WaitingIntent Capture(CapturePlan snapshot, bool[] selected)
        {
            if (selected.Length != snapshot.Count.Length || selected.Where((s,i) => s && snapshot.Count[i] < 1).Any())
                throw Invalid();
            return FromPlan(Scene, snapshot.Config, selected.Select(s => (byte)(s ? 1 : 0)).ToArray());
        }

        static byte[] Entropy(string section)
        {
            if (!Sections.Contains(section)) throw Invalid();
            return Encoding.UTF8.GetBytes(Format + ":" + section);
        }
        internal byte[] Protect()
        {
            using (var data = new MemoryStream())
            using (var w = new BinaryWriter(data))
            {
                w.Write(Format);
                w.Write(MateConfig.Supported);
                w.Write(Folder);
                w.Write((byte)values.Length);
                w.Write(values);
                w.Write(digest);
                w.Flush();
                return ProtectedData.Protect(data.ToArray(), Entropy(Section), DataProtectionScope.CurrentUser);
            }
        }
        internal static WaitingIntent Decode(string section, byte[] cipher)
        {
            if (cipher == null || cipher.Length == 0 || cipher.Length > 32768) throw Invalid();
            try
            {
                var decoded = ProtectedData.Unprotect(cipher, Entropy(section), DataProtectionScope.CurrentUser);
                using (var r = new BinaryReader(new MemoryStream(decoded), new UTF8Encoding(false, true)))
                {
                    if (r.ReadString() != Format || r.ReadString() != MateConfig.Supported) throw Invalid();
                    string folder = r.ReadString();
                    var codes = r.ReadBytes(r.ReadByte());
                    var hash = r.ReadBytes(32);
                    if (r.BaseStream.Position != r.BaseStream.Length) throw Invalid();
                    return new WaitingIntent(section, folder, codes, hash);
                }
            }
            catch (CryptographicException) { throw Invalid(); }
            catch (EndOfStreamException) { throw Invalid(); }
        }
        internal static string Record(string folder, string section)
        {
            if (!Sections.Contains(section)) throw Invalid();
            return Path.Combine(folder, "待保存_" + section + ".cywait");
        }
        internal void Store(string folder)
        {
            string file = Record(folder, Section);
            var dir = Directory.CreateDirectory(folder);
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0 ||
                File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw Invalid();
            var bytes = Protect();
            string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool owned = false;
            try
            {
                using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    owned = true;
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(file)) File.Replace(tmp, file, null);
                else File.Move(tmp, file);
                owned = false;
            }
            finally { if (owned) File.Delete(tmp); }
        }

        // 必须先由当前会话重新定位目录。绝不把记录里的路径直接当成写入目标。
        internal sealed class Preview
        {
            internal ConfigPlan Plan;
            internal CapturePlan Capture;
            internal bool[] Picks;
            internal string Summary;
        }
        internal Preview Rebuild(string located, ConfigPlan guard, bool protect)
        {
            if (String.IsNullOrWhiteSpace(located) || !Equal(Path.GetFullPath(located), Folder) ||
                !Directory.Exists(located) || (File.GetAttributes(located) & FileAttributes.ReparsePoint) != 0
                || guard.Version != MateConfig.Supported)
                throw new InvalidDataException("伴侣版本或配置目录不匹配，请重新选择设置。");
            var result = new Preview();
            WaitingIntent actual;
            if (Section == Feature)
            {
                var features = MateFeatures.Read(located, guard);
                // 先取消旧妆容，再开启新妆容。
                for (int code = 1; code <= 2; code++)
                    for (int i = 0; i < values.Length; i++)
                        if (values[i] == code) features.Choose(features.Flags[i], code == 2);
                result.Plan = features.Prepare();
                actual = Features(features, result.Plan);
            }
            else if (Section == Video)
            {
                var snapshot = QualityManager.Scan(Path.Combine(located, "settings.json"), guard);
                var choice = snapshot.Original.Copy();
                if (values[0] != 0) choice.Preset = "p" + values[0];
                if (values[1] != 0) choice.Fps = values[1] == 1 ? 30 : 60;
                if (values[2] != 0) choice.Rate = values[2] == 1 ? "CBR" : "VBR";
                if (values[3] != 0) choice.LookAhead = values[3] == 2;
                if (values[4] != 0) choice.Details = values[4] == 2;
                if (values[5] != 0) choice.BFrames = values[5];
                result.Plan = QualityManager.Prepare(snapshot, choice, protect, true);
                actual = Quality(snapshot.Original, choice, result.Plan);
            }
            else
            {
                var capture = CapturePlan.Read(Path.Combine(located, "sourceStore.json"), guard);
                result.Picks = values.Select(x => x == 1).ToArray();
                result.Capture = capture;
                result.Plan = capture.Config;
                actual = Capture(capture, result.Picks);
                result.Summary = "当前场景　" + capture.SceneName + "\n" +
                    String.Join("\n", Enumerable.Range(0, values.Length).Where(i => result.Picks[i])
                        .Select(i => CapturePlan.Titles[i] + "　" + capture.Count[i] + " 项")) +
                    "\n请核对当前素材、声音和快捷键。图片和视频只制作副本。";
            }
            if (!actual.digest.SequenceEqual(digest) || !actual.values.SequenceEqual(values))
                throw new InvalidDataException("待保存期间设置发生变化，请重新检查。");
            if (result.Summary == null)
                result.Summary = String.Join("\n", result.Plan.Changes.Select(i => i.Title + "　" + i.Before + " → " + i.After));
            return result;
        }
    }

    internal sealed partial class ControlDesk
    {
        void KeepWaiting(string section, WaitingIntent intent)
        {
            if (testing) return;
            if (intent == null || intent.Section != section) throw new InvalidOperationException("未提供可核对的待保存操作。");
            intent.Store(Path.GetDirectoryName(PrefFile));
        }
        void ForgetWaiting(string section)
        {
            if (testing) return;
            string dir = Path.GetDirectoryName(PrefFile);
            var file = WaitingIntent.Record(dir, section);
            if (!File.Exists(file)) return;
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("待保存目录或文件是链接，无法操作。");
            File.Delete(file);
        }
        void ResumeWaiting()
        {
            if (testing) return;
            foreach (string section in WaitingIntent.Sections)
            {
                string dir = Path.GetDirectoryName(PrefFile);
                string file = WaitingIntent.Record(dir, section);
                if (!File.Exists(file) || Waiting(section)) continue;
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("待保存目录异常。");
                    var intent = WaitingIntent.Decode(section, MateConfig.Load(file, 32768));
                    if (runtime == null) throw new InvalidOperationException("请先连接原来的直播伴侣。");
                    string folder = MateFolder(section == WaitingIntent.Video ? "storage" : "WBStore");
                    if (folder == null)
                    {
                        if (!Confirm("上次的「" + section + "」尚未保存。无法定位唯一目录，是否手动指定原来的目录？\n" +
                            intent.Folder + "\n取消将留到下次启动。")) continue;
                        folder = Folder("请选择上次使用的配置目录");
                        if (folder == null) continue;
                    }
                    var preview = intent.Rebuild(folder, MateConfig.NewPlan(launcher), QualityProtected);
                    var answer = MessageBox.Show(this, "继续上次的「" + section + "」吗？\n\n" + preview.Summary +
                        "\n\n" + folder + "\n\n是　伴侣退出 12 秒后重新核对、备份并保存\n否　放弃这次改动\n取消　下次启动再询问",
                        NameText, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
                    if (answer == MessageBoxResult.No) { ForgetWaiting(section); continue; }
                    if (answer != MessageBoxResult.Yes) continue;
                    QueueResumed(intent, preview, folder);
                }
                catch (Exception ex)
                {
                    if (MessageBox.Show(this, "无法继续上次的「" + section + "」，未写入设置。\n" + ex.Message +
                        "\n\n要清除此项待保存记录吗？", NameText, MessageBoxButton.YesNo, MessageBoxImage.Warning,
                        MessageBoxResult.No) == MessageBoxResult.Yes) ForgetWaiting(section);
                }
            }
        }

        void QueueResumed(WaitingIntent request, WaitingIntent.Preview preview, string folder)
        {
            string section = request.Section, previousLauncher = launcher;
            var scene = preview.Capture;
            if (scene != null) scene.RememberSources(preview.Picks);
            Action refresh = () =>
            {
                if (section == WaitingIntent.Scene) captureWaiting = false;
                if (current == 10 && section == WaitingIntent.Scene ||
                    current == 11 && section == WaitingIntent.Video ||
                    current == 12 && section == WaitingIntent.Feature) Navigate(current);
            };
            Defer(section, () =>
            {
                if (runtime == null || launcher != previousLauncher || MateBusy())
                    throw new InvalidOperationException("请确认原伴侣已完全退出。");
                var checkedPlan = request.Rebuild(folder, MateConfig.NewPlan(launcher), QualityProtected);
                if (!checkedPlan.Plan.CanWrite) throw new InvalidOperationException(checkedPlan.Plan.Notice);
                if (scene != null)
                {
                    captureWaiting = false;
                    StartCapture(scene, preview.Picks);
                    return;
                }
                var plan = checkedPlan.Plan;
                lastBackup = backup = MateConfig.Apply(plan, plan.Changes.Select(x => x.Id));
                if (section == WaitingIntent.Video)
                {
                    ReadQuality(plan.FilePath);
                    qualityBackup = backup;
                }
                else ResetFeatures();
                refresh();
                Info("已核对并保存「" + section + "」，重新打开伴侣后生效。");
            }, refresh, request);
            if (scene != null)
            {
                captureWaiting = captureLoaded = true;
                capturePlan = scene;
                captureManual = capturePath = scene.SourcePath;
                captureLauncher = launcher;
                Array.Copy(preview.Picks, capturePicks, capturePicks.Length);
            }
        }
    }
}
