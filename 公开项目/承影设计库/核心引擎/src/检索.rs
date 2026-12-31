use super::*;
use rusqlite::params_from_iter;

#[derive(Debug,Default,Deserialize)]
#[serde(default)]
pub struct Filters{
    q:String,category:String,tag:String,group:String,repo:String,preview:String,section:String,ids:String,
    page:usize,limit:usize,
}
fn sections()->Result<V>{
    let p=Path::new("素材索引/浏览分类.json");
    if p.exists(){read_json(p)}else{Ok(json!({}))}
}
pub fn stats(db:&Connection)->Result<V>{
    let mut stats:V=serde_json::from_str(&db.query_row("SELECT v FROM metadata WHERE k='summary'",[],|r|r.get::<_,String>(0))?)?;
    for (k,sql) in [
        ("categories","SELECT category,COUNT(*) n FROM items GROUP BY category ORDER BY n DESC"),
        ("groups","SELECT policy,COUNT(DISTINCT asset) n FROM variants GROUP BY policy ORDER BY n DESC"),
        ("repos","SELECT repo,COUNT(DISTINCT asset) n FROM variants GROUP BY repo ORDER BY n DESC"),
        ("previews","SELECT json_extract(card,'$.preview') AS kind,COUNT(*) n FROM items GROUP BY kind ORDER BY n DESC"),
        ("tags","SELECT tag,COUNT(*) n FROM tags GROUP BY tag ORDER BY n DESC,tag LIMIT 150")
    ]{
        let mut stmt=db.prepare(sql)?;
        stats[k]=V::Array(stmt.query_map([],|r|Ok(json!({"name":r.get::<_,String>(0)?,"count":r.get::<_,usize>(1)?})))?.collect::<rusqlite::Result<Vec<_>>>()?);
    }
    let source_only=stats["previews"].as_array().and_then(|a|a.iter().find(|v|v["name"]=="源码")).and_then(|o|o["count"].as_u64()).unwrap_or(0);
    stats["previewable"]=json!(stats["total"].as_u64().unwrap_or(0).saturating_sub(source_only));
    let sections=sections()?.to_string();
    let mut stmt=db.prepare("WITH special AS (SELECT j.value kind,count(*) n FROM json_each(?) j JOIN items i ON i.id=j.key GROUP BY j.value) SELECT * FROM special UNION ALL SELECT '组件',(SELECT COUNT(*) FROM items)-COALESCE(SUM(n),0) FROM special")?;
    stats["sections"]=V::Array(stmt.query_map([sections],|r|Ok(json!({"name":r.get::<_,String>(0)?,"count":r.get::<_,usize>(1)?})))?.collect::<rusqlite::Result<Vec<_>>>()?);
    Ok(stats)
}

pub fn search(db:&Connection,f:Filters)->Result<V>{
    let limit=if f.limit==0{24}else{f.limit.min(100)};
    let page=f.page.clamp(1,1_000_000);
    ensure!(f.q.chars().count()<=128,"关键词过长");
    let mut conditions=vec!["1".to_string()];
    let mut args=Vec::<String>::new();
    let mut from="items i".to_string();
    let mut order="i.rank,i.id";
    if !f.section.is_empty(){
        ensure!(matches!(f.section.as_str(),"组件"|"应用"|"创意"));
        if f.section=="组件"{
            conditions.push("i.id NOT IN (SELECT key FROM json_each(?))".into());
            args.push(sections()?.to_string());
        }else{
            conditions.push("i.id IN (SELECT key FROM json_each(?) WHERE value=?)".into());
            args.push(sections()?.to_string());args.push(f.section);
        }
    }
    if !f.ids.is_empty(){
        let ids:Vec<_>=f.ids.split(',').collect();
        ensure!(ids.len()<=240 && ids.iter().all(|id|valid_hex(id,24)));
        conditions.push("i.id IN (SELECT value FROM json_each(?))".into());
        args.push(serde_json::to_string(&ids)?);
    }
    let phrase=f.q.split_whitespace().filter_map(|s|{
        let word=tokens(s);
        if word.is_empty(){None}else{Some(format!("\"{word}\"*"))}
    }).collect::<Vec<_>>().join(" AND ");
    if !phrase.is_empty(){
        from.push_str(" JOIN search ON i.rowid=search.rowid");
        conditions.push("search MATCH ?".into());
        args.push(phrase);
        order="bm25(search,6,1),i.rank";
    }
    if !f.category.is_empty(){conditions.push("i.category=?".into());args.push(f.category);}
    if !f.tag.is_empty(){conditions.push("i.id IN (SELECT asset FROM tags WHERE tag=?)".into());args.push(f.tag);}
    // 预览分面按卡片的代表实现计数，避免有可视变体的素材落入“仅源码”。
    if !f.preview.is_empty(){
        conditions.push("json_extract(i.card,'$.preview')=?".into());
        args.push(f.preview.clone());
    }
    let mut variant=vec![];
    let mut values=vec![];
    for (k,v) in [("repo",f.repo),("policy",f.group),("preview",f.preview)] {
        if !v.is_empty(){variant.push(format!("{k}=?"));values.push(v);}
    }
    let clause=variant.join(" AND ");
    if !variant.is_empty(){
        conditions.push(format!("i.id IN (SELECT asset FROM variants WHERE {clause})"));
        args.extend(values.iter().cloned());
    }
    let suffix=format!("FROM {from} WHERE {}",conditions.join(" AND "));
    let total=db.query_row(&format!("SELECT COUNT(*) {suffix}"),params_from_iter(&args),|r|r.get::<_,usize>(0))?;
    let mut stmt=db.prepare(&format!("SELECT i.card {suffix} ORDER BY {order} LIMIT {limit} OFFSET {}",(page-1)*limit))?;
    let mut results=stmt.query(params_from_iter(&args))?;
    let mut items=vec![];
    while let Some(row)=results.next()?{
        let mut card:V=serde_json::from_str(&row.get::<_,String>(0)?)?;
        if !variant.is_empty(){
            let mut sel=db.prepare_cached(&format!("SELECT data FROM variants WHERE asset=? AND {clause} ORDER BY (preview='源码'),(preview='静态'),id LIMIT 1"))?;
            let data=sel.query_row(params_from_iter(std::iter::once(field(&card,"id")).chain(values.iter().map(String::as_str))),|r|r.get::<_,String>(0))?;
            let v:V=serde_json::from_str(&data)?;
            for k in ["repo","entry","preview","group"]{card[k]=v[k].clone()}
            card["variant"]=v["id"].clone();
            if v["preview"]=="源码"{card["excerpt"]=v["excerpt"].clone();}
        }
        items.push(card);
    }
    Ok(json!({"total":total,"page":page,"items":items}))
}
pub fn item(db:&Connection,id:&str)->Result<V>{
    let mut card:V=serde_json::from_str(&db.query_row("SELECT card FROM items WHERE id=?",[id],|r|r.get::<_,String>(0))?)?;
    let mut stmt=db.prepare("SELECT v.data,s.meta FROM variants v JOIN sources s ON v.repo=s.repo WHERE v.asset=? ORDER BY v.id<>?,v.repo,v.entry")?;
    let mut rows=stmt.query(params![id,field(&card,"variant")])?;
    let mut implementations=vec![];
    while let Some(row)=rows.next()?{
        let mut v:V=serde_json::from_str(&row.get::<_,String>(0)?)?;
        let meta:V=serde_json::from_str(&row.get::<_,String>(1)?)?;
        let mut license=meta["license"].clone();
        let path=field(&license,"path");
        if !path.is_empty(){
            let root=original(field(&v,"repo"),field(&v,"commit"))?;
            if let Ok(p)=child(&root,path){
                if let Ok(text)=fs::read_to_string(p){license["text"]=json!(text);}
            }
        }
        if field(&v,"repo")=="uiverse-io/galaxy"{
            if let Some((author,_))=field(&v,"entry").rsplit('/').next().unwrap_or("").rsplit_once('_'){
                license["attribution"]=json!(format!("{} · {}",author,field(&license,"attribution")));
            }
        }
        if let Some(o)=v.as_object_mut(){o.remove("excerpt");}
        v["license"]=license;
        v["resource_status"]=json!("依赖、字体及媒体授权须单独核验");
        implementations.push(v);
    }
    card["implementations"]=V::Array(implementations);
    let mut near=db.prepare("SELECT i.id,i.title,s.reason FROM similar s JOIN items i ON s.b=i.id WHERE a=? ORDER BY reason,i.id LIMIT 24")?;
    card["similar"]=V::Array(near.query_map([id],|r|Ok(json!({"id":r.get::<_,String>(0)?,"title":r.get::<_,String>(1)?,"reason":r.get::<_,String>(2)?})))?.collect::<rusqlite::Result<Vec<_>>>()?);
    Ok(card)
}
pub fn source(db:&Connection,id:&str,file:&str)->Result<String>{
    let data:V=serde_json::from_str(&db.query_row("SELECT data FROM variants WHERE id=?",[id],|r|r.get::<_,String>(0))?)?;
    let name=if file.is_empty(){field(&data,"entry")}else{file};
    ensure!(data["files"].as_array().context("无文件")?.iter().any(|x|x==name),"文件不属此实现");
    let root=original(field(&data,"repo"),field(&data,"commit"))?;
    let path=child(&root,name)?;
    let b=fs::read(path)?;
    let hash:String=db.query_row("SELECT hash FROM files WHERE repo=? AND path=?",params![field(&data,"repo"),name],|r|r.get(0))?;
    ensure!(blake3::hash(&b).to_hex().as_str()==hash,"文件已改变，拒绝返回");
    Ok(String::from_utf8_lossy(&b).into_owned())
}
