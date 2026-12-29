using System;
using System.Collections.Generic;
using System.IO;

namespace Chengying.Tests
{
    internal static class AiTests
    {
        static void Expect(bool value, string message)
        {
            if(!value)throw new InvalidDataException("伴侣识别验证失败。"+message);
        }

        internal static void Run(string tempRoot)
        {
            // 不实例化真正的启动器，不读取本机进程或日志。
            var launcher=Path.Combine(Path.GetFullPath(tempRoot),"直播伴侣 Launcher.exe");
            var restricted=MateRecognition.Prepare(launcher,MateConfig.Supported,true);
            var normal=MateRecognition.Prepare(launcher,MateConfig.Supported,false);
            Expect(!restricted.UseShellExecute && restricted.Arguments=="disableMateAi" &&
                restricted.FileName==launcher && restricted.WorkingDirectory==Path.GetDirectoryName(launcher),
                "受支持版本的限制参数必须作为单独令牌传给官方启动器。");
            Expect(normal.Arguments==String.Empty,"未选择限制时不能传额外参数。");
            bool denied=false;
            try{MateRecognition.Prepare(launcher,"0.0.0",true);}
            catch(InvalidOperationException){denied=true;}
            Expect(denied,"不能把限制请求发给未适配版本。");
            denied=false;
            try{MateRecognition.Prepare(Path.Combine(tempRoot,"未知程序.exe"),MateConfig.Supported,false);}
            catch(InvalidOperationException){denied=true;}
            Expect(denied,"不应接受陌生程序。");

            var now=new DateTime(2026,12,30,4,0,0,DateTimeKind.Utc);
            var empty=DateTime.MinValue;
            var roles=new Dictionary<int,string>{{4,"network"},{5,"audio"}};
            var waiting=MateRecognition.Describe(true,true,false,true,null,roles,now,now,now);
            Expect(waiting.Video=="等待伴侣" && waiting.Voice=="等待伴侣","旧会话记录未清除。");
            var missing=MateRecognition.Describe(true,true,true,true,null,null,empty,empty,now);
            Expect(missing.Summary=="限制待确认" && missing.Workers=="无法确认","未知状态不应当作已关闭。");
            var asked=MateRecognition.Describe(true,true,true,true,true,roles,now.AddSeconds(-61),now.AddHours(1),now);
            Expect(asked.Summary=="已带限制参数启动" && asked.Voice=="暂未确认" &&
                asked.Video=="暂未确认","过期或未来时间不能判为活动。");
            var omitted=MateRecognition.Describe(true,true,true,true,false,roles,empty,empty,now);
            Expect(omitted.Summary=="本次未带限制","命令行没有传入时不能显示已成功。");
            var reset=MateRecognition.Describe(true,true,true,false,true,roles,empty,empty,now);
            Expect(reset.Summary=="重启后恢复","撤销偏好不能假装本次启动不再受限。");
            roles.Add(6,"ai");
            var hit=MateRecognition.Describe(true,true,true,true,true,roles,now.AddSeconds(-10),now,now);
            Expect(hit.Workers=="已确认 1 个" && hit.Summary=="发现识别活动" &&
                hit.Video=="近期有画面识别" && hit.Voice=="近期有识别记录",
                "本机出现的识别活动优先于启动偏好，音频进程不计为 AI。");
            var dir=Directory.CreateDirectory(Path.Combine(tempRoot,"礼物识别样本-"+Guid.NewGuid().ToString("N"))).FullName;
            var start=now.AddMinutes(-3);
            Func<DateTime,string> log=t=>Path.Combine(dir,t.ToLocalTime().ToString("yyyy-MM-dd-HH-mm-ss",System.Globalization.CultureInfo.InvariantCulture)+".log");
            Func<DateTime,string> line=t=>"["+t.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff",System.Globalization.CultureInfo.InvariantCulture)+"] [INFO] <main> [giftIntent] llm output {}\n";
            var reader=new GiftReadings();
            File.WriteAllText(log(start),line(start.AddSeconds(-1))+line(now.AddSeconds(1))+
                line(now).Replace("<main>","<renderer>")+line(now).Replace("llm output","llm outputting")+
                line(start.AddSeconds(2))+line(now));
            reader.Read(dir,start,now);
            Expect(reader.Count==2 && reader.LastUtc==now,"送礼识别的时间范围或标记不正确。");
            File.WriteAllText(log(start.AddSeconds(1)),line(now));
            reader.Read(dir,start,now);
            Expect(reader.Count==0 && reader.LastUtc==DateTime.MinValue,"多个可能的日志不能归算到当前会话。");
        }
    }
}
