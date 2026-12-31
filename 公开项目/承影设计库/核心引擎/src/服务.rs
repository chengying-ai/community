use super::*;
use axum::{Router, Json, routing::get, extract::{Path as Param,Query,Request},
    http::{StatusCode,header,HeaderValue},middleware::{self,Next},response::{Response,IntoResponse}};
use std::sync::OnceLock;
use std::sync::RwLock;
use std::time::SystemTime;
static PORT:OnceLock<u16>=OnceLock::new();

fn error(e:anyhow::Error)->Response{
    if e.downcast_ref::<rusqlite::Error>().is_none(){eprintln!("本地请求未完成 · {e}");}
    (StatusCode::NOT_FOUND,Json(json!({"error":"未找到符合条件的本地记录"}))).into_response()
}
async fn read(f:impl FnOnce(&Connection)->Result<Response>+Send+'static)->Response{
    tokio::task::spawn_blocking(move||open_db().and_then(|db|f(&db)).unwrap_or_else(error)).await.unwrap_or_else(|_|StatusCode::INTERNAL_SERVER_ERROR.into_response())
}
async fn stats()->Response{read(|db|Ok(Json(query::stats(db)?).into_response())).await}
async fn search(Query(f):Query<query::Filters>)->Response{read(move|db|Ok(Json(query::search(db,f)?).into_response())).await}
async fn item(Param(id):Param<String>)->Response{read(move|db|Ok(Json(query::item(db,&id)?).into_response())).await}
async fn source(Param(id):Param<String>,Query(q):Query<HashMap<String,String>>)->Response{
    read(move|db|Ok(query::source(db,&id,q.get("file").map(String::as_str).unwrap_or(""))?.into_response())).await
}
fn static_file(name:&str)->Result<Response>{
    let kind=match name.rsplit('.').next().unwrap_or(""){
        "html"=>"text/html; charset=utf-8","js"=>"text/javascript; charset=utf-8",
        "css"=>"text/css; charset=utf-8","svg"=>"image/svg+xml","woff2"=>"font/woff2",
        _=>anyhow::bail!("非公开资源")};
    let path=child(Path::new("前端界面/dist"),name)?;
    Ok(([(header::CONTENT_TYPE,kind)],fs::read(path)?).into_response())
}
async fn index()->Response{static_file("index.html").unwrap_or_else(error)}
async fn assets(Param(file):Param<String>)->Response{
    if file.contains(['/', '\\']){return StatusCode::NOT_FOUND.into_response()}
    static_file(&format!("assets/{file}")).unwrap_or_else(error)
}
fn resource(doc:&V,name:&str)->Result<String>{
    let key=field(doc,name);
    if key.is_empty(){return Ok(String::new())}
    ensure!(valid_hex(key,64),"预览资源无效");
    let text=fs::read_to_string(child(Path::new("预览缓存/资源"),key)?)?;
    if let Some(h)=doc.get("digests"){
        ensure!(field(h,key)==blake3::hash(text.as_bytes()).to_hex().as_str(),"缓存资源已变化");
    }
    Ok(text)
}
fn markup(db:&Connection,id:&str,params:&HashMap<String,String>)->Result<Response>{
    let text:String=db.query_row("SELECT payload FROM render WHERE id=?",[id],|r|r.get(0))?;
    let doc:V=serde_json::from_str(&text)?;
    let html=field(&doc,"html");
    let css=field(&doc,"css");
    let sheet=resource(&doc,"sheet")?;
    let js=resource(&doc,"script")?;
    let shared=resource(&doc,"runtime")?;
    let speed=params.get("speed").and_then(|s|s.parse::<f64>().ok()).filter(|v|v.is_finite()).unwrap_or(1.0).clamp(0.25,3.0);
    let color=params.get("color").filter(|s|s.strip_prefix('#').is_some_and(|v|valid_hex(v,6))).map(String::as_str).unwrap_or("");
    let tone=if color.is_empty(){"#24272d"}else{color};
    ensure!(!css.to_ascii_lowercase().contains("</style")&&!sheet.to_ascii_lowercase().contains("</style"),"样式不完整");
    let mut policy="default-src 'none'; base-uri 'none'; frame-ancestors 'self'; connect-src 'none'; form-action 'none'; style-src 'unsafe-inline'; img-src data:; object-src 'none'; worker-src 'none'; frame-src 'none'; ".to_string();
    let mut scripts=String::new();
    if matches!(id,"171e1d287bef85d9298571ea"|"a37d0c9db1c735249770ed60"){
        policy.push_str("media-src data:; ");
    }
    if js.is_empty(){
        policy.push_str("sandbox; script-src 'none'");
    }else{
        let mut nonce=[0u8;20];
        getrandom::fill(&mut nonce).map_err(|_|anyhow::anyhow!("随机数不可用"))?;
        let nonce=blake3::hash(&nonce).to_hex();
        policy.push_str(&format!("sandbox allow-scripts; script-src 'nonce-{nonce}'"));
        ensure!(!js.to_ascii_lowercase().contains("</script")&&!shared.to_ascii_lowercase().contains("</script"),"脚本不完整");
        scripts=format!("<script nonce=\"{nonce}\">window.__speed={speed};window.__color=\"{color}\";\n{shared}\n;\n{js}\n</script>");
    }
    let css=if (speed-1.0).abs()>0.0001 && js.is_empty(){retime(css,speed)}else{css.to_string()};
    let doc=format!(r#"<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><meta name="referrer" content="no-referrer"><meta name="viewport" content="width=device-width,initial-scale=1"><style>
html,body{{width:100%;height:100%;margin:0}}body{{display:grid;place-items:center;overflow:hidden;color:{tone};font-family:system-ui,"Microsoft Yahei",sans-serif;accent-color:{tone}}}:root{{--accent:{tone};--speed:{speed}}}
{sheet}
{css}
</style></head><body>{html}{scripts}</body></html>"#);
    let mut res=([(header::CONTENT_TYPE,"text/html; charset=utf-8")],doc).into_response();
    res.headers_mut().insert(header::CONTENT_SECURITY_POLICY,HeaderValue::from_str(&policy)?);
    Ok(res)
}
// 只替换 CSS 动画或过渡声明里的 <time>，避免改动尺寸和颜色值。
fn retime(css:&str,speed:f64)->String{
    let mut text=String::new();
    for decl in css.split_inclusive([';','{','}']){
        let prop=decl.trim_start().trim_start_matches("-webkit-");
        if !(prop.starts_with("animation")||prop.starts_with("transition")){text.push_str(decl);continue}
        let mut rem=decl;
        while let Some(i)=rem.find(|c:char|c.is_ascii_digit()||c=='.'){
            text.push_str(&rem[..i]);rem=&rem[i..];
            let j=rem.find(|c:char|!c.is_ascii_digit()&&c!='.').unwrap_or(rem.len());
            let (num,rest)=rem.split_at(j);
            if let (true,Ok(n))=(rest.starts_with('s')||rest.starts_with("ms"),num.parse::<f64>()){
                text.push_str(&format!("{:.5}",n/speed));
            }else{text.push_str(num)}
            rem=rest;
        }
        text.push_str(rem);
    }
    text
}
async fn preview(Param(id):Param<String>,Query(q):Query<HashMap<String,String>>)->Response{
    read(move|db|markup(db,&id,&q)).await
}
type CoverIndex=(SystemTime,HashMap<String,String>);
static COVERS:OnceLock<RwLock<CoverIndex>>=OnceLock::new();
async fn cover(Param(id):Param<String>)->Response{
    read(move|db|{
        ensure!(valid_hex(&id,24),"非法封面标识");
        let index=Path::new("预览缓存/封面/版本.json");
        let edited=index.metadata()?.modified()?;
        let cache=COVERS.get_or_init(||RwLock::new((SystemTime::UNIX_EPOCH,HashMap::new())));
        if cache.read().unwrap().0!=edited {
            let mut lock=cache.write().unwrap();
            if lock.0!=edited{*lock=(edited,serde_json::from_slice(&fs::read(index)?)?);}
        }
        let hash:String=db.query_row("SELECT hash FROM variants WHERE id=? AND preview<>'源码'",[&id],|r|r.get(0))?;
        ensure!(cache.read().unwrap().1.get(&id)==Some(&hash),"封面版本待更新");
        let bytes=fs::read(child(Path::new("预览缓存/封面"),&format!("{id}.webp"))?)?;
        ensure!(bytes.starts_with(b"RIFF") && bytes.get(8..12)==Some(b"WEBP"),"封面格式不符");
        Ok(([(header::CONTENT_TYPE,"image/webp")],bytes).into_response())
    }).await
}
async fn guard(req:Request,next:Next)->Response{
    let is_cover=req.uri().path().starts_with("/cover/");
    let port=PORT.get().unwrap();
    let host=req.headers().get("host").and_then(|v|v.to_str().ok()).unwrap_or("");
    if host!=format!("127.0.0.1:{port}")&&host!=format!("localhost:{port}"){return StatusCode::FORBIDDEN.into_response()}
    if let Some(origin)=req.headers().get("origin"){
        if origin!=format!("http://{host}").as_str(){return StatusCode::FORBIDDEN.into_response()}
    }
    if req.headers().get("sec-fetch-site").is_some_and(|v|v=="cross-site"){return StatusCode::FORBIDDEN.into_response()}
    let mut res=next.run(req).await;
    let res_status=res.status().is_success();
    let h=res.headers_mut();
    h.insert(header::X_CONTENT_TYPE_OPTIONS,HeaderValue::from_static("nosniff"));
    h.insert(header::REFERRER_POLICY,HeaderValue::from_static("no-referrer"));
    h.insert(header::CACHE_CONTROL,if is_cover&&res_status{HeaderValue::from_static("private, max-age=3600")}else{HeaderValue::from_static("no-store")});
    h.insert("cross-origin-resource-policy",HeaderValue::from_static("same-origin"));
    h.insert("permissions-policy",HeaderValue::from_static("camera=(), microphone=(), geolocation=(), clipboard-read=(), clipboard-write=(), payment=(), display-capture=(), usb=(), serial=(), hid=()"));
    if !h.contains_key(header::CONTENT_SECURITY_POLICY){
        h.insert("permissions-policy",HeaderValue::from_static("camera=(), microphone=(), geolocation=(), clipboard-read=(), clipboard-write=(self), payment=(), display-capture=(), usb=(), serial=(), hid=()"));
        h.insert(header::CONTENT_SECURITY_POLICY,HeaderValue::from_static("default-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'; img-src 'self' data:; style-src 'self' 'unsafe-inline'"));
    }
    res
}
pub async fn run(port:u16)->Result<()>{
    let _=open_db()?;
    let listener=tokio::net::TcpListener::bind(("127.0.0.1",port)).await.context("本地端口占用，请指定其他端口")?;
    serve(listener,false).await
}
pub async fn serve(listener:tokio::net::TcpListener,desktop:bool)->Result<()>{
    let addr=listener.local_addr()?;
    ensure!(addr.ip().is_loopback(),"仅支持本机服务");
    let port=addr.port();
    PORT.set(port).map_err(|_|anyhow::anyhow!("当前进程已有服务"))?;
    let app=Router::new().route("/",get(index)).route("/assets/{file}",get(assets))
        .route("/api/updates",get(update::updates).post(update::change))
        .route("/api/stats",get(stats)).route("/api/search",get(search)).route("/api/item/{id}",get(item))
        .route("/api/source/{id}",get(source)).route("/preview/{id}",get(preview)).route("/cover/{id}",get(cover)).layer(middleware::from_fn(guard));
    if desktop{
        axum::serve(listener,app).await?;
    }else{
        println!("承影设计库 · http://127.0.0.1:{port} · Ctrl+C 停止");
        axum::serve(listener,app).with_graceful_shutdown(async{let _=tokio::signal::ctrl_c().await;}).await?;
    }
    Ok(())
}
