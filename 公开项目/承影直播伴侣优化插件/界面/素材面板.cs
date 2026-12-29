using System;
using System.Collections.Generic;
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
        string movie, result, widthText="640", heightText="360", fpsText="30";
        string mediaError, mediaNotice;
        bool mute, still=true, images, resultIsStill;
        CancellationTokenSource mediaCancellation;
        readonly List<string> layers=new List<string>();

        void CancelMedia()
        {
            if(mediaCancellation!=null && !mediaCancellation.IsCancellationRequested)
                mediaCancellation.Cancel();
        }

        void ResetMedia()
        {
            // 正在处理时保留操作上下文。返回页面仍可取消同一个任务。
            if(working)return;
            movie=result=mediaError=mediaNotice=null;
            widthText="640";heightText="360";fpsText="30";
            mute=images=resultIsStill=false;still=true;
            layers.Clear();
        }
        TextBox Input(string text,string label,Action<string> save)
        {
            var t=new TextBox{Text=text,MaxLength=4,Width=88,Padding=new Thickness(8,8,5,8),BorderBrush=rule,
                VerticalContentAlignment=VerticalAlignment.Center};
            System.Windows.Automation.AutomationProperties.SetName(t,label);
            t.TextChanged+=(s,e)=>save(t.Text);
            return t;
        }
        void MediaPage()
        {
            Heading("素材工坊","生成独立文件，不替换原素材。相同文件名会自动编号。");
            if(working)
            {
                bool stopping=mediaCancellation!=null && mediaCancellation.IsCancellationRequested;
                var cancel=Btn(stopping?"正在取消":"取消处理",()=>{CancelMedia();Navigate(3);});
                cancel.IsEnabled=!stopping;
                Row(stopping?"正在停止本次任务":"正在生成并核验副本",
                    stopping?"等待工具退出并清理本次临时文件。":"可切换到其他页面，返回后可查看结果。",cancel,5,true);
            }
            if(!String.IsNullOrEmpty(mediaNotice))Help(mediaNotice);
            if(!String.IsNullOrEmpty(mediaError))Row("上次处理未完成",mediaError);
            if(result!=null)
            {
                Row("最近生成",result,Btn("打开目录",()=>OpenFolder(result)),5,true);
                if(resultIsStill)Help("静帧 PNG 请作为图片添加到直播伴侣，不能直接替换场景里的视频。");
            }
            if(working)return;
            Actions(Btn("循环视频",()=>{images=false;Navigate(3);},!images),Btn("静态合图",()=>{images=true;Navigate(3);},images));
            if(images)
            {
                Row("静态图层","按从底到顶的顺序添加相同尺寸的 PNG、JPG 或 BMP。",Btn("添加图层",()=>{
                    var dialog=new OpenFileDialog{Multiselect=true,Filter="静态图片|*.png;*.jpg;*.jpeg;*.bmp",Title="添加图层"};
                    if(dialog.ShowDialog(this)!=true)return;
                    layers.AddRange(dialog.FileNames);Navigate(3);
                }),5,true);
                for(int j=0;j<layers.Count;j++)
                {
                    int index=j;
                    var controls=new StackPanel {Orientation=Orientation.Horizontal};
                    var up=Btn("上移",()=>{string v=layers[index];layers.RemoveAt(index);layers.Insert(index-1,v);Navigate(3);});
                    up.IsEnabled=index>0;controls.Children.Add(up);
                    controls.Children.Add(Btn("移除",()=>{layers.RemoveAt(index);Navigate(3);}));
                    Row((j+1)+"　"+Path.GetFileName(layers[j]),j==0?"底层":j==layers.Count-1?"顶层":"",controls);
                }
                Actions(Btn("生成透明合图",()=>{
                    if(layers.Count<2){Info("请先添加至少两张图片。");return;}
                    var output=Folder("选择合图保存目录");
                    if(output==null)return;
                    var list=layers.ToArray();StartMedia(token=>MediaWorkshop.Merge(list,output,token));
                },true),Btn("清空图层",()=>{layers.Clear();Navigate(3);}));
                return;
            }
            var problem=MediaWorkshop.CheckTools();
            Row(movie==null?"选择装饰视频":Path.GetFileName(movie),"处理时长不超过 90 秒的本地视频。",Btn("选择视频",()=>{
                var p=Pick("选择循环装饰视频","视频|*.mp4;*.mov;*.mkv;*.webm;*.avi;*.flv");
                if(p!=null){movie=p;Navigate(3);}
            }),5,true);
            var sizes=new WrapPanel{Margin=new Thickness(0,8,0,7)};
            foreach(var c in new FrameworkElement[]{Label("最大宽度　",14),Input(widthText,"最大宽度",s=>widthText=s),
                Label("　高度　",14),Input(heightText,"最大高度",s=>heightText=s),
                Label("　帧率上限　",14),Input(fpsText,"帧率上限",s=>fpsText=s)}) sizes.Children.Add(c);
            body.Children.Add(sizes);
            Row("移除音轨","默认保留声音。仅在不需要声音时开启。",Switch("移除音轨",mute,b=>mute=b));
            Row("全程静止转为 PNG","仅处理无声或已选择移除音轨的视频。PNG 需作为图片添加，要替换场景视频请关闭此项。",Switch("判静",still,b=>still=b));
            Actions(Btn("生成轻量副本",Generate,true),Btn("选择工具目录",()=>{
                var path=Folder("选择 FFmpeg 或 ffprobe 所在目录");
                if(path==null)return;
                if(!File.Exists(Path.Combine(path,"ffmpeg.exe"))&&!File.Exists(Path.Combine(path,"ffprobe.exe")))
                    throw new InvalidOperationException("所选目录中没有找到 ffmpeg.exe 或 ffprobe.exe。");
                MediaWorkshop.SetToolDirectory(path);toolDir=path;SavePrefs();Navigate(3);
            }));
            Help(problem.Length>0?problem:"已找到 FFmpeg 和 ffprobe。根据素材实际显示尺寸设置上限，将等比缩小。");
        }
        void Generate()
        {
            if(movie==null){Info("请先选择视频。");return;}
            int w,h,fps;
            if(!int.TryParse(widthText,out w)||!int.TryParse(heightText,out h)||!int.TryParse(fpsText,out fps)||
                w<2||w>8192||h<2||h>8192||fps<1||fps>60)
                {Info("宽高请填写 2 至 8192 的整数，帧率为 1 至 60。");return;}
            var problem=MediaWorkshop.CheckTools();
            if(problem.Length>0){Info(problem);return;}
            var p=Folder("选择轻量副本保存目录");
            if(p==null)return;
            string input=movie;
            bool removeAudio=mute,convertStill=still;
            StartMedia(token=>MediaWorkshop.Optimize(input,p,w,h,fps,removeAudio,convertStill,token));
        }
        async void StartMedia(Func<CancellationToken,string> operation)
        {
            try { await Make(operation); }
            catch(Exception ex)
            {
                mediaError=ex.Message;
                if(current==3) Info(mediaError);
            }
        }
        async Task Make(Func<CancellationToken,string> operation)
        {
            if(working)return;
            var cancellation=new CancellationTokenSource();
            mediaCancellation=cancellation;
            working=true;
            bool video=!images;
            try
            {
                Navigate(3);
                string generated=await Task.Run(()=>operation(cancellation.Token),cancellation.Token);
                result=generated;
                resultIsStill=video && String.Equals(Path.GetExtension(result),".png",StringComparison.OrdinalIgnoreCase);
                mediaError=mediaNotice=null;
            }
            catch(OperationCanceledException)
            {
                mediaNotice="本次操作已取消。";
            }
            catch(Exception ex)
            {
                mediaNotice=null;
                mediaError=ex.Message;
            }
            finally
            {
                mediaCancellation=null;
                cancellation.Dispose();
                working=false;
                try { if(current==3)Navigate(3); }
                finally { MediaFinished(); }
            }
        }
    }
}
