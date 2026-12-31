use anyhow::{ensure,Context,Result};
use rusqlite::{Connection,OpenFlags,params};
use serde::{Deserialize,Serialize};
use serde_json::{Value as V,json};
use std::{collections::{HashMap,BTreeMap,BTreeSet},fs,path::{Path,PathBuf},time::Instant};

#[path="入库.rs"] mod ingest;
#[path="检索.rs"] mod query;
#[path="服务.rs"] mod server;
#[path="更新.rs"] mod update;
const RULE: &str="1.1.0-03";
const CUR:&str="素材索引/当前.txt";
fn short(v:&str)->String { blake3::hash(v.as_bytes()).to_hex()[..24].to_string() }
fn read_json(p:impl AsRef<Path>)->Result<V>{
    let data=fs::read(p.as_ref()).with_context(||p.as_ref().display().to_string())?;
    Ok(serde_json::from_slice(&data)?)
}
fn field<'a>(v:&'a V,k:&str)->&'a str {v[k].as_str().unwrap_or("")}
fn valid_hex(name:&str,n:usize)->bool {name.len()==n && name.bytes().all(|b|b.is_ascii_hexdigit())}
fn current()->Result<String>{
    let id=fs::read_to_string(CUR).context("请先执行同步设计库.cmd")?.trim().to_owned();
    ensure!(valid_hex(&id,24),"快照号无效"); Ok(id)
}
fn db_path(id:&str)->PathBuf {Path::new("素材索引/快照").join(format!("{id}.sqlite3"))}
fn open_db()->Result<Connection>{
    let db=Connection::open_with_flags(db_path(&current()?),OpenFlags::SQLITE_OPEN_READ_ONLY|OpenFlags::SQLITE_OPEN_NO_MUTEX)?;
    db.execute_batch("PRAGMA query_only=ON; PRAGMA mmap_size=134217728; PRAGMA trusted_schema=OFF;")?;
    Ok(db)
}
fn original(repo:&str,rev:&str)->Result<PathBuf>{
    ensure!(valid_hex(rev,40) && repo.split('/').count()==2 && repo.bytes().all(|b|b.is_ascii_alphanumeric()||b"-_./".contains(&b))&&!repo.contains(".."),"非法来源");
    Ok(Path::new("原始仓库").join(repo.replace('/',"__")).join("版本").join(rev))
}
fn child(root:&Path,name:&str)->Result<PathBuf>{
    ensure!(!name.contains([':', '\\'])&&name.split('/').all(|x|!matches!(x,""|"."|"..")),"非法路径");
    let parent=root.canonicalize()?;
    let file=parent.join(name).canonicalize()?;
    ensure!(file.starts_with(parent)&&file.is_file(),"非素材文件");Ok(file)
}
fn tokens(s:&str)->String{
    let mut text=String::new();
    for c in s.chars(){
        if ('\u{3400}'..='\u{9fff}').contains(&c){text.push(' ');text.push(c);text.push(' ');}
        else if c.is_alphanumeric(){text.extend(c.to_lowercase())}
        else { text.push(' '); }
    }
    text.split_whitespace().collect::<Vec<_>>().join(" ")
}
fn atomic(p:&Path,data:&[u8])->Result<()> {
    let temp=p.with_extension("写入中");
    fs::write(&temp,data)?;
    fs::File::options().write(true).open(&temp)?.sync_all()?;
    fs::rename(temp,p)?;Ok(())
}
pub fn command()->Result<()>{
    let argv:Vec<_>=std::env::args().skip(1).collect();
    let root=std::env::current_exe()?.parent().unwrap().to_owned();
    if root.join("核心引擎").is_dir() {std::env::set_current_dir(&root)?;}
    let arg=|i:usize|argv.get(i).map(String::as_str).unwrap_or_default();
    match arg(0) {
        ""=>{std::process::Command::new(root.join("承影设计库.exe")).spawn().context("无法打开承影设计库桌面窗口")?;},
        "index"=>ingest::build()?,
        "serve"=>tokio::runtime::Builder::new_multi_thread().worker_threads(4).enable_all().build()?.block_on(server::run(if arg(1).is_empty(){18765}else{arg(1).parse()?}))?,
        "search"|"查找"|"stats"|"item"|"source"=>{
            let db=open_db()?;
            let out=match arg(0) {
                "stats"=>query::stats(&db)?,
                "item"=>query::item(&db,arg(1))?,
                "source"=>{println!("{}",query::source(&db,arg(1),arg(2))?);return Ok(())},
                _=>{
                    let f=if arg(1).starts_with('{'){serde_json::from_str(arg(1))?}else{
                        let mut opts=json!({"q":arg(1)});
                        for pair in argv.iter().skip(2){
                            if let Some((k,v))=pair.strip_prefix("--").and_then(|s|s.split_once('=')){
                                opts[k]=if matches!(k,"limit"|"page"){json!(v.parse::<usize>()?)}else{json!(v)};
                            }
                        }
                        serde_json::from_value(opts)?
                    };
                    query::search(&db,f)?
                }
            };
            println!("{}",serde_json::to_string(&out)?)
        }
        _=>println!("设计库.exe serve [端口] | stats | search 关键词 [--category=图标 --group=宽松开源 --limit=10] | item 素材ID | source 变体ID [文件名] | index")
    } Ok(())
}



// 桌面程序自己持有监听套接字，避免把本机其他进程误认为本应用。
pub async fn desktop_service(port:u16)->Result<u16>{
    let _=open_db()?;
    let listener=tokio::net::TcpListener::bind(("127.0.0.1",port)).await
        .with_context(||format!("桌面窗口的回环端口 {port} 已被使用"))?;
    let actual=listener.local_addr()?.port();
    tokio::spawn(async move{
        if let Err(e)=server::serve(listener,true).await{let _=fs::write("桌面数据/启动状态.txt",format!("本地服务已停止 {e:#}"));}
    });
    Ok(actual)
}
