using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Chengying
{
    internal sealed partial class ControlDesk
    {
        Dictionary<string,bool> guardDraft;
        CheckBox shieldSwitch;
        TextBlock guardMessage,guardReport;
        Button guardSave;

        void UpdateGuardPage()
        {
            if(current!=9 || guardMessage==null || guardDraft==null)return;
            shieldSwitch.IsEnabled=guardDraft[LiveGuard.Send];
            guardSave.IsEnabled=LiveGuard.Keys.Any(k=>guardDraft[k]!=Enabled(k));
            int n=LiveGuard.Keys.Count(k=>Enabled(k));
            guardMessage.Text=guardSave.IsEnabled?"选择还没有生效，点「应用」保存。":
                n==0?"暂无开启的保障。":OnlyAi?"当前只管理 AI，直播保障暂停。":
                !active?"已选 "+n+" 项。开启优化后，在开播时生效。":guard.Summary;
            guardReport.Text=n==0 || !active || OnlyAi?"":String.Join("\n",LiveGuard.Keys.Where(Enabled)
                .Select(k=>k+"　"+guard.Status[k]));
        }

        CheckBox GuardToggle(string key)
        {
            return Switch(key,guardDraft[key],on=>{
                guardDraft[key]=on;
                if(key==LiveGuard.Send && !on)
                {
                    guardDraft[LiveGuard.Shield]=false;
                    shieldSwitch.IsChecked=false;
                }
                UpdateGuardPage();
            });
        }

        void SaveGuard()
        {
            if(!guardDraft[LiveGuard.Send])guardDraft[LiveGuard.Shield]=false;
            var before=new Dictionary<string,bool>(options);
            foreach(var key in LiveGuard.Keys)options[key]=guardDraft[key];
            try{SaveOptions();}
            catch
            {
                foreach(var key in LiveGuard.Keys)
                    if(before.ContainsKey(key))options[key]=before[key];else options.Remove(key);
                throw;
            }
            if(!testing)Sample();
            UpdateGuardPage();
            Info("已保存。只在确认开播时生效，下播后自动还原。");
        }

        void GuardPage()
        {
            Heading("直播保障","只在开播时生效。可以分开选，点「一键优化」不会改动这里。");
            if(guardDraft==null)
                guardDraft=LiveGuard.Keys.ToDictionary(k=>k,k=>Enabled(k));
            guardMessage=Label("",15,true);
            guardReport=Label("",13,false,muted);
            guardReport.LineHeight=22;
            body.Children.Add(guardMessage);
            Row(LiveGuard.Send,"网络忙时，让直播数据先发出去。游戏延迟可能升高。",GuardToggle(LiveGuard.Send));
            shieldSwitch=GuardToggle(LiveGuard.Shield);
            Row(LiveGuard.Shield,"先打开推流优先。直播数据发不出去时，优先处理积压，暂缓清内存。",shieldSwitch);
            Row(LiveGuard.Audio,"电脑忙时，先处理麦克风和游戏声音，减少断音。",GuardToggle(LiveGuard.Audio));
            Row(LiveGuard.Picture,"优先处理直播画面。切到游戏时暂停，避免和游戏抢显卡。",GuardToggle(LiveGuard.Picture));
            guardSave=Btn("应用",SaveGuard,true);
            Actions(guardSave,Btn("推流状态",()=>OpenChild(17)),Btn("直播详情",()=>OpenChild(15)),Btn("撤销更改",()=>{
                guardDraft=null;Navigate(9);
            }));
            body.Children.Add(guardReport);
            Help("只给确认的直播连接临时标记网络优先级，需要管理员权限。无法标记时仍会尝试优先处理发送任务，不会增加带宽。");
            UpdateGuardPage();
        }
    }
}
