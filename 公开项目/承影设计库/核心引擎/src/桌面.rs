#![windows_subsystem = "windows"]
// 仅在 UI 线程持有 WebView2 COM 对象。窗口不提供文件系统或通用命令桥。
use anyhow::{Context, Result, ensure};
use std::{cell::{Cell,RefCell},fs,path::{Path,PathBuf},sync::mpsc,time::Duration};
use std::os::windows::process::CommandExt;
use windows::{
    core::{w,BOOL,Interface,HSTRING,PCWSTR,PWSTR},
    Win32::{
        Foundation::*,
        Graphics::{Gdi::*,Dwm::*},
        System::{Com::*,LibraryLoader::GetModuleHandleW,Threading::CreateMutexW},
        UI::{HiDpi::*,Shell::{SetCurrentProcessExplicitAppUserModelID,ShellExecuteW},WindowsAndMessaging::*},
    },
};
use webview2_com::{Microsoft::Web::WebView2::Win32::*, *};
const CLASS:PCWSTR=w!("Chengying.Design.Library.NativeWindow");
const NAME:PCWSTR=w!("承影设计库");
const THEME:u32=WM_APP+6;
const BRING:u32=WM_APP+7;
const STATE:&str="桌面数据/窗口位置.json";
thread_local! {
    static WEB:RefCell<Option<ICoreWebView2Controller>>=const{RefCell::new(None)};
    static DARK:Cell<bool>=const{Cell::new(false)};
    static HIDDEN:Cell<bool>=const{Cell::new(false)};
}
fn controller()->Option<ICoreWebView2Controller>{WEB.with(|cell|cell.borrow().clone())}
fn log(s:impl AsRef<str>){
    let _=fs::write("桌面数据/启动状态.txt",s.as_ref());
}
fn run_sync(flag:&str)->Result<()>{
    let status=std::process::Command::new("python.exe").creation_flags(0x08000000)
        .args(["-I","-B","-X","utf8","维护工具/同步.py",flag]).status()?;
    ensure!(status.success(),"同步工具返回 {status}");
    Ok(())
}
fn initialize_root()->Result<PathBuf>{
    let exe=std::env::current_exe()?;
    let root=exe.ancestors().skip(1).find(|p|p.join("素材索引/当前.txt").is_file()&&p.join("前端界面/dist/index.html").is_file())
        .context("未找到素材索引或前端文件，请从设计库目录启动。")?.to_owned();
    std::env::set_current_dir(&root)?;
    fs::create_dir_all("桌面数据")?;
    Ok(root)
}
unsafe fn gap(hwnd:HWND)->i32 {
    if IsZoomed(hwnd).as_bool(){0}else{((GetDpiForWindow(hwnd).max(96)*4)/96) as i32}
}
unsafe fn fit(hwnd:HWND){
    if let Some(view)=controller(){
        let hidden=IsIconic(hwnd).as_bool();
        if HIDDEN.replace(hidden)!=hidden {
            if hidden{let _=view.SetIsVisible(false);}
            if let Ok(api)=view.CoreWebView2().and_then(|v|v.cast::<ICoreWebView2_19>()){
                let _=api.SetMemoryUsageTargetLevel(if hidden{COREWEBVIEW2_MEMORY_USAGE_TARGET_LEVEL_LOW}else{COREWEBVIEW2_MEMORY_USAGE_TARGET_LEVEL_NORMAL});
            }
        }
        if hidden{return}
        let mut rect=RECT::default();
        if GetClientRect(hwnd,&mut rect).is_ok(){
            rect.top=gap(hwnd);
            let _=view.SetBounds(rect);
            let _=view.SetIsVisible(true);
            if let Ok(web)=view.CoreWebView2(){
                let _=web.PostWebMessageAsString(if IsZoomed(hwnd).as_bool(){w!("maximized")}else{w!("normal")});
            }
        }
    }
}
unsafe fn foreground(hwnd:HWND){
    if IsIconic(hwnd).as_bool(){let _=ShowWindow(hwnd,SW_RESTORE);}
    let _=SetForegroundWindow(hwnd);
}
unsafe fn save_bounds(hwnd:HWND){
    let mut wp=WINDOWPLACEMENT{length:std::mem::size_of::<WINDOWPLACEMENT>() as u32,..Default::default()};
    if GetWindowPlacement(hwnd,&mut wp).is_ok(){
        let r=wp.rcNormalPosition;
        let max=IsZoomed(hwnd).as_bool()||wp.flags.0&WPF_RESTORETOMAXIMIZED.0!=0;
        let cfg=serde_json::json!({"left":r.left,"top":r.top,"width":r.right-r.left,"height":r.bottom-r.top,"maximized":max});
        let temp=Path::new(STATE).with_extension("写入中");
        if fs::write(&temp,cfg.to_string()).is_ok(){let _=fs::rename(temp,STATE);}
    }
}
unsafe extern "system" fn procedure(hwnd:HWND,msg:u32,wp:WPARAM,lp:LPARAM)->LRESULT{
    match msg {
        WM_NCCALCSIZE if wp.0!=0=>{
            // 使用系统侧边/底边尺寸与阴影；仅移除标题栏，最大化时避开任务栏。
            let n=lp.0 as *mut NCCALCSIZE_PARAMS;
            let top=(*n).rgrc[0].top;
            let left=(*n).rgrc[0].left;
            let _=DefWindowProcW(hwnd,msg,wp,lp);
            (*n).rgrc[0].top=top+if IsZoomed(hwnd).as_bool(){(*n).rgrc[0].left-left}else{0};
            return LRESULT(0)
        },
        WM_NCHITTEST=>{
            let mut point=POINT{x:lp.0 as i16 as i32,y:(lp.0>>16) as i16 as i32};
            let _=ScreenToClient(hwnd,&mut point);
            if !IsZoomed(hwnd).as_bool()&&point.y<gap(hwnd){
                let mut rc=RECT::default();let _=GetClientRect(hwnd,&mut rc);
                return LRESULT(if point.x<9{HTTOPLEFT}else if point.x>=rc.right-9{HTTOPRIGHT}else{HTTOP} as isize)
            }
        },
        WM_GETMINMAXINFO=>{
            let m=&mut *(lp.0 as *mut MINMAXINFO);
            let dpi=GetDpiForWindow(hwnd).max(96) as i32;
            m.ptMinTrackSize=POINT{x:760*dpi/96,y:480*dpi/96};
            return LRESULT(0)
        },
        WM_DPICHANGED=>{
            let r=*(lp.0 as *const RECT);
            let _=SetWindowPos(hwnd,None,r.left,r.top,r.right-r.left,r.bottom-r.top,SWP_NOZORDER|SWP_NOACTIVATE);
            fit(hwnd);return LRESULT(0)
        },
        WM_MOVE=>{if let Some(c)=controller(){let _=c.NotifyParentWindowPositionChanged();}},
        WM_SIZE=>{fit(hwnd);return LRESULT(0)},
        WM_SETFOCUS=>{if let Some(c)=controller(){let _=c.MoveFocus(COREWEBVIEW2_MOVE_FOCUS_REASON_PROGRAMMATIC);}},
        WM_ERASEBKGND=>return LRESULT(1),
        WM_PAINT=>{
            let mut ps=PAINTSTRUCT::default();
            let dc=BeginPaint(hwnd,&mut ps);
            let brush=CreateSolidBrush(COLORREF(if DARK.get(){0x111111}else{0xfafafa}));
            FillRect(dc,&ps.rcPaint,brush);
            let _=DeleteObject(brush.into());
            let _=EndPaint(hwnd,&ps);
            return LRESULT(0)
        },
        THEME=>{
            DARK.set(wp.0==1);
            let value=wp.0 as i32;
            let _=DwmSetWindowAttribute(hwnd,DWMWA_USE_IMMERSIVE_DARK_MODE,&value as *const _ as _,4);
            let _=InvalidateRect(Some(hwnd),None,false);
            return LRESULT(0)
        },
        BRING=>{foreground(hwnd);return LRESULT(0)},
        WM_TIMER if wp.0==1=>{
            let _=KillTimer(Some(hwnd),1);
            if !IsWindowVisible(hwnd).as_bool(){
                log("前端启动超时，请检查前端界面/dist 的文件是否完整。");
                let _=MessageBoxW(None,w!("设计库界面未能加载。请检查前端界面目录和本机 WebView2 运行时。"),NAME,MB_OK|MB_ICONERROR);
                let _=PostMessageW(Some(hwnd),WM_CLOSE,WPARAM(0),LPARAM(0));
            }
            return LRESULT(0)
        },
        WM_CLOSE=>{
            save_bounds(hwnd);
            if let Some(c)=WEB.with(|w|w.borrow_mut().take()){let _=c.Close();}
            let _=DestroyWindow(hwnd);return LRESULT(0)
        },
        WM_DESTROY=>{PostQuitMessage(0);return LRESULT(0)},
        _=>{}
    }
    DefWindowProcW(hwnd,msg,wp,lp)
}

unsafe fn window()->Result<(HWND,bool)>{
    let instance=HINSTANCE(GetModuleHandleW(None)?.0);
    let icon=|sz|->Result<HICON>{
        Ok(HICON(LoadImageW(Some(instance),PCWSTR(1usize as _),IMAGE_ICON,sz,sz,LR_SHARED)?.0))
    };
    let wc=WNDCLASSEXW{
        cbSize:std::mem::size_of::<WNDCLASSEXW>() as _,
        style:CS_DBLCLKS,lpfnWndProc:Some(procedure),hInstance:instance,
        hCursor:LoadCursorW(None,IDC_ARROW)?,hIcon:icon(48)?,hIconSm:icon(20)?,
        lpszClassName:CLASS,..Default::default()
    };
    ensure!(RegisterClassExW(&wc)!=0,"注册窗口失败");
    let mut area=RECT::default();
    SystemParametersInfoW(SPI_GETWORKAREA,0,Some(&mut area as *mut _ as _),SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS(0))?;
    let dpi=GetDpiForSystem() as i32;
    let w=(area.right-area.left-30).min(1510*dpi/96);
    let h=(area.bottom-area.top-30).min(960*dpi/96);
    let mut pos=(area.left+(area.right-area.left-w)/2,area.top+(area.bottom-area.top-h)/2,w,h);
    let mut max=false;
    if let Ok(data)=fs::read(STATE){
        if let Ok(cfg)=serde_json::from_slice::<serde_json::Value>(&data){
            let size=|k:&str|cfg[k].as_i64().unwrap_or(0).clamp(-32000,32000) as i32;
            let (x,y,cx,cy)=(size("left"),size("top"),size("width"),size("height"));
            let r=RECT{left:x+50,top:y+8,right:x+cx-50,bottom:y+40};
            if cx>=740&&cy>=450&&!MonitorFromRect(&r,MONITOR_DEFAULTTONULL).is_invalid(){
                pos=(x,y,cx,cy);
                max=cfg["maximized"].as_bool().unwrap_or(false);
            }
        }
    }
    let hwnd=CreateWindowExW(WS_EX_APPWINDOW,CLASS,NAME,WS_OVERLAPPEDWINDOW|WS_CLIPCHILDREN,
       pos.0,pos.1,pos.2,pos.3,None,None,Some(instance),None)?;
    let _=SetWindowPos(hwnd,None,0,0,0,0,SWP_FRAMECHANGED|SWP_NOSIZE|SWP_NOMOVE|SWP_NOZORDER|SWP_NOACTIVATE);
    Ok((hwnd,max))
}

unsafe fn create_view(hwnd:HWND,folder:&Path)->Result<(ICoreWebView2Environment,ICoreWebView2Controller)>{
    let (tx,rx)=mpsc::channel();
    let dir=HSTRING::from(folder.as_os_str());
    CreateCoreWebView2EnvironmentCompletedHandler::wait_for_async_operation(
        Box::new(move|handler|CreateCoreWebView2EnvironmentWithOptions(PCWSTR::null(),&dir,None,&handler).map_err(webview2_com::Error::WindowsError)),
        Box::new(move|result,env|{
            result?;
            let _=tx.send(env);
            Ok(())
        })
    ).context("WebView2 初始化失败")?;
    let env=rx.recv()?.context("未取得 WebView2 环境")?;
    let creator=env.clone();
    let (tx,rx)=mpsc::channel();
    CreateCoreWebView2ControllerCompletedHandler::wait_for_async_operation(
        Box::new(move|handler|creator.CreateCoreWebView2Controller(hwnd,&handler).map_err(webview2_com::Error::WindowsError)),
        Box::new(move|result,c|{result?;let _=tx.send(c);Ok(())})
    )?;
    Ok((env,rx.recv()?.context("未取得窗口控制器")?))
}
fn trusted(url:&str,origin:&str)->bool{
    url.split(['?','#']).next().is_some_and(|s|s==origin)
}
fn local_request(url:&str,origin:&str)->bool{
    if let Some(relative)=url.strip_prefix(origin){
        let p=relative.split(['?','#']).next().unwrap_or("");
        return p.is_empty()||["assets/","api/","cover/","preview/"].iter().any(|k|p.starts_with(k));
    }
    url.starts_with("data:image/") || url.starts_with("data:audio/wav;") || url.starts_with("data:video/webm;") || url=="about:blank"
}
unsafe fn tell_history(web:&ICoreWebView2){
    let mut back=BOOL::default();
    let mut forward=BOOL::default();
    let _=web.CanGoBack(&mut back);
    let _=web.CanGoForward(&mut forward);
    let _=web.PostWebMessageAsString(&HSTRING::from(format!("nav:{}{}",back.as_bool() as u8,forward.as_bool() as u8)));
}
unsafe fn connect(hwnd:HWND,env:ICoreWebView2Environment,c:ICoreWebView2Controller,origin:String,max:bool)->Result<()>{
    let web=c.CoreWebView2()?;
    let settings=web.Settings()?;
    settings.SetAreDevToolsEnabled(false)?;
    settings.SetAreHostObjectsAllowed(false)?;
    settings.SetAreDefaultScriptDialogsEnabled(false)?;
    settings.SetIsStatusBarEnabled(false)?;
    settings.SetAreDefaultContextMenusEnabled(false)?;
    settings.SetIsZoomControlEnabled(false)?;
    settings.cast::<ICoreWebView2Settings3>()?.SetAreBrowserAcceleratorKeysEnabled(false)?;
    let passwords=settings.cast::<ICoreWebView2Settings4>()?;
    passwords.SetIsGeneralAutofillEnabled(false)?;
    passwords.SetIsPasswordAutosaveEnabled(false)?;
    settings.cast::<ICoreWebView2Settings9>()?.SetIsNonClientRegionSupportEnabled(true)?;
    c.cast::<ICoreWebView2Controller4>()?.SetAllowExternalDrop(false)?;
    let mut token=0;
    let home=origin.clone();
    web.add_NavigationStarting(&NavigationStartingEventHandler::create(Box::new(move|_,args|{
        if let Some(args)=args{
            let mut p=PWSTR::null();args.Uri(&mut p)?;
            if !trusted(&take_pwstr(p),&home){args.SetCancel(true)?;}
        }
        Ok(())
    })),&mut token)?;
    let prefix=format!("{origin}preview/");
    web.add_FrameNavigationStarting(&NavigationStartingEventHandler::create(Box::new(move|_,args|{
        if let Some(args)=args{
            let mut p=PWSTR::null();args.Uri(&mut p)?;
            let url=take_pwstr(p);
            if url!="about:blank" && !url.starts_with(&prefix){args.SetCancel(true)?;}
        }Ok(())
    })),&mut token)?;
    let home=origin.clone();
    web.AddWebResourceRequestedFilter(w!("*"),COREWEBVIEW2_WEB_RESOURCE_CONTEXT_ALL)?;
    web.add_WebResourceRequested(&WebResourceRequestedEventHandler::create(Box::new(move|_,args|{
        if let Some(args)=args{
            let request=args.Request()?;
            let mut p=PWSTR::null();request.Uri(&mut p)?;
            let url=take_pwstr(p);
            if !local_request(&url,&home){
                let no=env.CreateWebResourceResponse(None,403,w!("Forbidden"),w!("Cache-Control: no-store"))?;
                args.SetResponse(&no)?;
            }
        }Ok(())
    })),&mut token)?;
    web.add_PermissionRequested(&PermissionRequestedEventHandler::create(Box::new(|_,args|{
        if let Some(args)=args{args.SetState(COREWEBVIEW2_PERMISSION_STATE_DENY)?;}
        Ok(())
    })),&mut token)?;
    web.cast::<ICoreWebView2_4>()?.add_DownloadStarting(&DownloadStartingEventHandler::create(Box::new(|_,args|{
        if let Some(args)=args{args.SetCancel(true)?;}
        Ok(())
    })),&mut token)?;
    web.add_NewWindowRequested(&NewWindowRequestedEventHandler::create(Box::new(|_,args|{
        if let Some(args)=args{
            args.SetHandled(true)?;
            let mut p=PWSTR::null();args.Uri(&mut p)?;
            let url=take_pwstr(p);
            let mut click=BOOL::default();args.IsUserInitiated(&mut click)?;
            if click.as_bool() && url.starts_with("https://github.com/") && !url.contains(['\n','\r','"']){
                let _=ShellExecuteW(None,w!("open"),&HSTRING::from(&url),None,None,SW_SHOWNORMAL);
            }
        }Ok(())
    })),&mut token)?;
    let home=origin.clone();
    web.add_HistoryChanged(&HistoryChangedEventHandler::create(Box::new(|sender,_|{
        if let Some(w)=sender{tell_history(&w);}
        Ok(())
    })),&mut token)?;
    web.add_WebMessageReceived(&WebMessageReceivedEventHandler::create(Box::new(move|sender,args|{
        if let Some(args)=args{
            let mut p=PWSTR::null();args.Source(&mut p)?;
            if !trusted(&take_pwstr(p),&home){return Ok(())}
            let mut p=PWSTR::null();
            if args.TryGetWebMessageAsString(&mut p).is_err(){return Ok(())}
            let action=take_pwstr(p);
            match action.as_str(){
                "minimize"=>PostMessageW(Some(hwnd),WM_SYSCOMMAND,WPARAM(SC_MINIMIZE as usize),LPARAM(0))?,
                "maximize"=>PostMessageW(Some(hwnd),WM_SYSCOMMAND,WPARAM(if IsZoomed(hwnd).as_bool(){SC_RESTORE}else{SC_MAXIMIZE} as usize),LPARAM(0))?,
                "close"=>PostMessageW(Some(hwnd),WM_CLOSE,WPARAM(0),LPARAM(0))?,
                "dark"|"light"=>PostMessageW(Some(hwnd),THEME,WPARAM((action=="dark") as usize),LPARAM(0))?,
                "back"|"forward"=>if let Some(w)=sender{
                    if action=="back"{let _=w.GoBack();}else{let _=w.GoForward();}
                },
                "ready"=>{
                    let _=KillTimer(Some(hwnd),1);
                    if !IsWindowVisible(hwnd).as_bool(){
                        let _=ShowWindow(hwnd,if max{SW_MAXIMIZE}else{SW_SHOW});foreground(hwnd);
                    }
                    fit(hwnd);
                    if let Some(w)=sender{tell_history(&w);}
                },
                _=>{}
            }
        }Ok(())
    })),&mut token)?;
    WEB.with(|w|*w.borrow_mut()=Some(c));
    fit(hwnd);
    SetTimer(Some(hwnd),1,15_000,None);
    web.Navigate(&HSTRING::from(format!("{origin}?desktop=1")))?;
    Ok(())
}
unsafe fn start()->Result<()>{
    let root=initialize_root()?;
    let _=SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    let _=SetCurrentProcessExplicitAppUserModelID(w!("Chengying.DesignLibrary"));
    let mutex=CreateMutexW(None,false,w!("Local\\Chengying.DesignLibrary.1"))?;
    if GetLastError()==ERROR_ALREADY_EXISTS{
        for _ in 0..35 {
            if let Ok(hwnd)=FindWindowW(CLASS,None){
                let _=PostMessageW(Some(hwnd),BRING,WPARAM(0),LPARAM(0));
                foreground(hwnd);
                break;
            }
            std::thread::sleep(Duration::from_millis(40));
        }
        let _=CloseHandle(mutex);return Ok(())
    }
    if Path::new("素材索引/同步事务.json").exists(){run_sync("--recover")?;}
    let rt=tokio::runtime::Builder::new_multi_thread().worker_threads(2).enable_all().build()?;
    let port=rt.block_on(design_library::desktop_service(18766))?;
    let origin=format!("http://127.0.0.1:{port}/");
    CoInitializeEx(None,COINIT_APARTMENTTHREADED).ok()?;
    let (hwnd,max)=window()?;
    let (env,c)=create_view(hwnd,&root.join("桌面数据/窗口环境"))?;
    connect(hwnd,env,c,origin.clone(),max)?;
    log(format!("承影设计库 1.4 · Rust / WebView2\n{origin}"));
    std::thread::spawn(||loop{
        if let Err(e)=run_sync("--due"){let _=fs::write("桌面数据/同步提示.txt",e.to_string());}
        std::thread::sleep(Duration::from_secs(3600));
    });
    let mut msg=MSG::default();
    while GetMessageW(&mut msg,None,0,0).0>0{
        let _=TranslateMessage(&msg);DispatchMessageW(&msg);
    }
    let _=CloseHandle(mutex);
    CoUninitialize();
    rt.shutdown_timeout(Duration::from_millis(350));
    Ok(())
}
fn main(){
    if let Err(e)=unsafe{start()}{
        let detail=format!("承影设计库暂时无法启动。\n{e:#}");
        log(&detail);
        unsafe{let _=MessageBoxW(None,&HSTRING::from(detail),NAME,MB_OK|MB_ICONERROR);}
    }
}
