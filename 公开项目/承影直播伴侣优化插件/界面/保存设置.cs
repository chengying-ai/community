using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;
namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        readonly Dictionary<string,bool> options=new Dictionary<string,bool>(StringComparer.Ordinal);
        bool Enabled(string key) {bool value;return options.TryGetValue(key,out value) && value;}
        bool OnlyAi { get {return Enabled("仅管理 AI");} }
        void ReadOptions(Dictionary<string,string> saved)
        {
            string closeMode;
            closeBehavior=saved!=null && saved.TryGetValue("关闭窗口时",out closeMode)
                ? ParseBehavior(closeMode) : CloseBehavior.Ask;
            if(saved!=null)
                foreach(var pair in saved.Where(p=>p.Key.StartsWith("选项/",StringComparison.Ordinal)))
                    options[pair.Key.Substring(3)]=pair.Value=="1";
            string names=null;
            if(saved!=null)saved.TryGetValue("游戏列表",out names);
            LoadGames(names);
            if(!options.ContainsKey("切出游戏时展开伴侣"))options["切出游戏时展开伴侣"]=true;
            if(!options.ContainsKey("界面动效"))options["界面动效"]=true;
            automatic=Enabled("进入游戏时收起伴侣");
            restore=Enabled("切出游戏时展开伴侣");
            lower=Enabled("限制硬件检测占用");
        }
        void SaveOptions(){SavePrefs();}
        void SaveAll()
        {
            if(testing)return;
            var saved=new Dictionary<string,string>{{"启动器",launcher},{"游戏",game},{"工具目录",toolDir},{"游戏列表",GameListText()}};
            saved["关闭窗口时"]=closeBehavior.ToString();
            foreach(var pair in options)saved["选项/"+pair.Key]=pair.Value?"1":"0";
            string json=new JavaScriptSerializer().Serialize(saved);
            string temp=PrefFile+"."+Guid.NewGuid().ToString("N")+".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(PrefFile));
            try
            {
                File.WriteAllText(temp,json);
                if(File.Exists(PrefFile))File.Replace(temp,PrefFile,null);else File.Move(temp,PrefFile);
            }
            finally {if(File.Exists(temp)) File.Delete(temp);}
        }
        string MateFolder(string relative)
        {
            if(testing || String.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(".."))return null;
            var data=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var paths=new[]{"webcast_mate","直播伴侣","抖音直播伴侣"}.Select(d=>Path.Combine(data,d,relative))
                .Where(p=>File.Exists(p)||Directory.Exists(p)).ToArray();
            return paths.Length==1?paths[0]:null;
        }
        bool MateBusy()
        {
            if(testing)return false;
            foreach(var name in new[]{"直播伴侣","直播伴侣 Launcher","MediaSDK_Server"})
            {
                var set=Process.GetProcessesByName(name);
                foreach(var p in set)p.Dispose();
                if(set.Length>0)return true;
            }
            return false;
        }
        sealed class PendingSave
        {
            internal string Section;
            internal Action Apply,Cancel;
            internal DateTime? ExitTime;
        }
        readonly List<PendingSave> pending=new List<PendingSave>();
        readonly WrapPanel waitBar=new WrapPanel();
        readonly TextBlock waitSummary=new TextBlock{Margin=new Thickness(0,8,10,8),VerticalAlignment=VerticalAlignment.Center,FontSize=14};
        bool Waiting(string section){return pending.Any(p=>p.Section==section);}
        void Defer(string section,Action onIdle,Action cancelled,WaitingIntent intent=null)
        {
            if(Waiting(section))throw new InvalidOperationException(section+"已有待保存的修改。请先取消等待，再重新应用。");
            KeepWaiting(section,intent);
            pending.Add(new PendingSave{Section=section,Apply=onIdle,Cancel=cancelled});
            ShowWaiting();
        }
        void CancelWait(string section)
        {
            var job=pending.FirstOrDefault(p=>p.Section==section);
            if(job==null)return;
            ForgetWaiting(section);
            pending.Remove(job);
            if(job.Cancel!=null)job.Cancel();
            ShowWaiting();Info("已取消「"+section+"」的等待。");
        }
        void ShowWaiting()
        {
            waitBar.Children.Clear();
            if(pending.Count==0)return;
            waitBar.Children.Add(waitSummary);
            foreach(var job in pending)
            {
                var cancel=Btn("取消等待 · "+job.Section,()=>CancelWait(job.Section));
                cancel.Margin=new Thickness(0,0,6,4);
                waitBar.Children.Add(cancel);
            }
            waitSummary.Text="完全退出伴侣后保存";
        }
        void CheckWaiting(DateTime now,bool busy)
        {
            if(pending.Count==0 || CaptureBusy || working)return;
            foreach(var job in pending.ToArray())
            {
                if(busy)job.ExitTime=null;else if(!job.ExitTime.HasValue)job.ExitTime=now;
            }
            var next=pending[0];
            if(!next.ExitTime.HasValue){waitSummary.Text="等待伴侣退出";return;}
            var delay=12-(int)(now-next.ExitTime.Value).TotalSeconds;
            if(delay>0){waitSummary.Text=delay+" 秒后重新核对并保存";return;}
            ForgetWaiting(next.Section);
            pending.Remove(next);ShowWaiting();
            try{next.Apply();}
            catch(Exception e)
            {
                if(next.Cancel!=null)next.Cancel();
                if(!testing&&!IsVisible)OpenDesk();
                throw new InvalidOperationException("「"+next.Section+"」未保存。"+e.Message,e);
            }
        }
    }
}
