using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Chengying
{
    internal sealed class QualityValues
    {
        internal string Preset, Rate;
        internal int Fps, BFrames;
        internal bool LookAhead, Details;
        internal QualityValues Copy() { return (QualityValues)MemberwiseClone(); }
        internal bool Same(QualityValues v)
        {
            return Preset == v.Preset && Rate == v.Rate && Fps == v.Fps && BFrames == v.BFrames &&
                LookAhead == v.LookAhead && Details == v.Details;
        }
    }

    internal sealed class QualitySnapshot
    {
        internal ConfigPlan Files;
        internal string Resolution, Codec, Notice;
        internal int Bitrate;
        internal bool Editable, CanQueue, CanChangeB, CanChangeFps;
        internal QualityValues Original;
    }

    // 所有改动都经由配置管理的冲突核对、备份、原子替换与还原。只读当前值，
    // 不根据显卡型号猜测设置，也不强行启用平台尚未开放的 B 帧能力。
    internal static class QualityManager
    {
        internal static string Preference(string preset)
        {
            switch (preset)
            {
                case "p1": return "极速";
                case "p2": return "轻量";
                case "p3": return "均衡";
                case "p4": return "画质";
                default: return String.IsNullOrEmpty(preset) ? "未识别" : preset.ToUpperInvariant();
            }
        }

        static bool Is(JsonPart field, char kind) { return field != null && field.Kind == kind; }
        static bool Flag(JsonPart field) { return Is(field,'t') || Is(field,'f'); }
        static string Text(JsonPart field) { return Is(field,'"') ? field.Value : null; }
        static int Number(JsonPart field)
        {
            int n;
            return Is(field,'#') && Int32.TryParse(field.Value, NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : -1;
        }
        static bool Same(JsonPart a, JsonPart b)
        {
            return a == null && b == null || a != null && b != null && a.Kind == b.Kind && a.Value == b.Value;
        }

        internal static QualitySnapshot Scan(string path, string launcher)
        {
            return Scan(path, MateConfig.NewPlan(launcher));
        }

        internal static QualitySnapshot Scan(string path, ConfigPlan p)
        {
            if (!String.Equals(Path.GetFileName(path), "settings.json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择伴侣 storage 里的 settings.json。");
            var main = p.Read(path);
            p.FilePath = main.PathName;
            var s = main.Root;
            var size = s["resolution"];
            if (!Is(size,'[') || size.Children.Count != 2 || Number(size.Children[0]) <= 0 || Number(size.Children[1]) <= 0
                || Number(s["bitrate"]) <= 0 || Number(s["fps"]) <= 0 || s["sourceStore"] != null ||
                s["mateLabStore"] != null || s["messageStyleStore"] != null)
                throw new InvalidDataException("文件中没有完整的伴侣视频配置。请先在直播伴侣里保存视频设置。");
            string encoder = MateConfig.Encoder(s);
            var v = new QualityValues { Preset=Text(s["preset"]), Fps=Number(s["fps"]), Rate=Text(s["rateControl"]),
                LookAhead=Is(s["lookAhead"],'t'), Details=Is(s["psychoVisualTuning"],'t'), BFrames=Number(s["Bframes"]) };
            var result = new QualitySnapshot {
                Files=p, Original=v, Resolution=size.Children[0].Value+" × "+size.Children[1].Value, Bitrate=Number(s["bitrate"]),
                Codec=encoder=="H264_NVENC_EX" ? "H.264" : encoder=="HEVC_NVENC_EX" ? "HEVC" : encoder ?? "未识别"
            };
            if (encoder != "H264_NVENC_EX" && encoder != "HEVC_NVENC_EX")
                return Block(result,"当前编码器不支持这些 NVENC 选项。");
            if (!Is(s["isVertical"],'f') || !Is(s["useDualHorizontal"],'f') || Is(s["isGuestCanvas"],'t') ||
                !MateConfig.SameResolution(size,size))
                return Block(result,"只支持横屏单路。竖屏、双屏或副机位的设置保持原样。");
            string otherPath = Path.Combine(Path.GetDirectoryName(main.PathName), "live-atom-settings.json");
            if (!File.Exists(otherPath)) return Block(result,"缺少同目录的 live-atom-settings.json，无法核对主画面。");
            var atoms = p.Read(otherPath).Root;
            if (atoms.Children.Count == 0)
            {
                if (!Is(s["liveAtoms"],'[') || s["liveAtoms"].Children.Count != 0)
                    return Block(result,"未确认主画面与附加画布的关系。");
            }
            else
            {
                JsonPart other = MainCoder(atoms);
                if (other == null || !MateConfig.SameResolution(size,other["resolution"]) || MateConfig.Encoder(other) != encoder)
                    return Block(result,"主画面和常规设置的分辨率或编码器不一致。");
                foreach (var key in new[]{"fps","bitrate","preset","rateControl","lookAhead","psychoVisualTuning",
                    "Bframes","useBFrame","support265BFrame","use265"})
                    if (!Same(s[key],other[key])) return Block(result,"主画面和常规设置不一致，请先在伴侣中核对并保存。");
            }
            if (v.Preset == null || v.Preset.Length != 2 || v.Preset[0] != 'p' || v.Preset[1] < '1' || v.Preset[1] > '7' ||
                (v.Rate != "CBR" && v.Rate != "VBR") || !Flag(s["lookAhead"]) || !Flag(s["psychoVisualTuning"]))
                return Block(result,"发现不熟悉的预设或码率模式，请在伴侣内核对后刷新。");
            result.CanChangeFps = v.Fps == 30 || v.Fps == 60;
            result.CanChangeB = v.BFrames >= 0 && v.BFrames <= 4 && Is(s["useBFrame"],'t') &&
                (encoder != "HEVC_NVENC_EX" || Is(s["support265BFrame"],'t'));
            result.Notice = MateConfig.ReadOnlyReason(p);
            result.Editable = result.Notice == "";
            result.CanQueue = !result.Editable && p.Version == MateConfig.Supported && p.Busy();
            if (result.CanQueue) result.Notice = "可以先选好参数。完全退出伴侣后再核对和写入。";
            return result;
        }

        static QualitySnapshot Block(QualitySnapshot s, string message)
        {
            s.Notice = message + " 这里只显示已保存的画质。";
            return s;
        }

        static JsonPart MainCoder(JsonPart atom)
        {
            var video = atom["VIDEO"];
            if (!Is(video,'{') || video.Children.Count != 1 || !Is(video["0"],'{')) return null;
            var coder = video["0"]["videoCoderSetting"];
            return Is(coder,'{') ? coder : null;
        }

        internal static ConfigPlan Prepare(QualitySnapshot snapshot, QualityValues target, bool protect, bool allowQueue=false)
        {
            if (snapshot == null || !(snapshot.Editable || allowQueue && snapshot.CanQueue))
                throw new InvalidOperationException("请先刷新并确认画质可以调整。");
            var old = snapshot.Original;
            if (old.Same(target)) throw new InvalidOperationException("画质没有变化。");
            if (protect && ((old.Fps != target.Fps && target.Fps == 30) || (old.Preset != target.Preset && target.Preset == "p1")))
                throw new InvalidOperationException("选择极速或 30 帧前，请先关闭画质保护。");
            if (target.Preset != old.Preset && !new[]{"p1","p2","p3","p4"}.Contains(target.Preset)
                || (target.Rate != "CBR" && target.Rate != "VBR")
                || (target.BFrames != old.BFrames && (!snapshot.CanChangeB || target.BFrames != 1 && target.BFrames != 2))
                || (target.Fps != old.Fps && (!snapshot.CanChangeFps || target.Fps != 30 && target.Fps != 60)))
                throw new InvalidOperationException("所选档位不受当前画面或编码器支持。");
            var files = snapshot.Files;
            var plan = MateConfig.NewPlan(files.Probe,files.Busy);
            foreach (var f in files.Files)
                if (!plan.Read(f.PathName).Bytes.SequenceEqual(f.Bytes))
                    throw new IOException("画质已被修改，请刷新后重新选择。");
            var main = plan.Files[0];
            var second = plan.Files[1];
            var mirror = MainCoder(second.Root);
            Action<string,string,string,string,string> change = (key,title,before,after,json) => {
                plan.Items.Add(new ConfigChange(key,"直播画质",title,before,after,false));
                main.Edit(key,main.Root[key],json);
                if (mirror != null) second.Edit(key,mirror[key],json);
            };
            if (target.Preset != old.Preset)
                change("preset","编码偏好",Preference(old.Preset),Preference(target.Preset),JsonPart.Quote(target.Preset));
            if (target.Fps != old.Fps)
            {
                change("fps","直播帧率",old.Fps+" 帧",target.Fps+" 帧",target.Fps.ToString(CultureInfo.InvariantCulture));
                LinkCapture(plan,main.PathName,old.Fps,target.Fps);
            }
            if (target.Rate != old.Rate)
                change("rateControl","视频码率",old.Rate=="CBR"?"固定":"可变",target.Rate=="CBR"?"固定":"可变",JsonPart.Quote(target.Rate));
            if (target.LookAhead != old.LookAhead)
                change("lookAhead","预先分析",old.LookAhead?"开启":"关闭",target.LookAhead?"开启":"关闭",target.LookAhead?"true":"false");
            if (target.Details != old.Details)
                change("psychoVisualTuning","保留画面细节",old.Details?"开启":"关闭",target.Details?"开启":"关闭",target.Details?"true":"false");
            if (target.BFrames != old.BFrames)
                change("Bframes","连续 B 帧",old.BFrames+" 帧",target.BFrames+" 帧",target.BFrames.ToString(CultureInfo.InvariantCulture));
            MateConfig.FinishPlan(plan);
            if (!plan.CanWrite && !(allowQueue && plan.Version == MateConfig.Supported && plan.Busy()))
                throw new InvalidOperationException(plan.Notice);
            return plan;
        }

        static void LinkCapture(ConfigPlan plan, string settings, int previous, int target)
        {
            var dir = new DirectoryInfo(Path.GetDirectoryName(settings));
            if (dir.Parent == null || !String.Equals(dir.Name, "storage", StringComparison.OrdinalIgnoreCase)) return;
            string path = Path.Combine(dir.Parent.FullName,"WBStore","sourceStore.json");
            if (!File.Exists(path)) return;
            var source = plan.Read(path);
            var store = source.Root["sourceStore"];
            if (!Is(store,'{') || !Is(store["sceneSource"],'{') || Is(store["sceneChanging"],'t')
                || Is(store["isChangingOrientation"],'t'))
                throw new InvalidDataException("无法确认场景状态，请取消直播帧率改动后重试。");
            var current = Text(store["currentScene"]);
            var scene = store["sceneSource"][current];
            if (!Is(scene,'{') || !Is(scene["data"],'{')) return;
            int count = 0;
            foreach (var item in scene["data"].Children)
            {
                var payload = item["payload"];
                if (Text(item["type"]) != "game" || !Is(payload,'{') || !Is(payload["fpsLimit"],'t')
                    || Number(payload["fps"]) != previous || Is(item["lock"],'t') || Is(item["visible"],'f')
                    || item["id"] != null && Text(item["id"]) != item.Name
                    || item["viewIndex"] != null && Number(item["viewIndex"]) != 0
                    || payload["minigame"] != null && !Is(payload["minigame"],'f') && !Is(payload["minigame"],'n')) continue;
                source.Edit("follow",payload["fps"],target.ToString(CultureInfo.InvariantCulture));
                count++;
            }
            if (count > 0) plan.Items.Add(new ConfigChange("follow","游戏采集","当前场景 "+count+" 个同帧游戏源",
                previous+" 帧",target+" 帧",false));
        }
    }
}
