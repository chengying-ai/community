use super::*;
use rayon::prelude::*;
use std::io::{BufRead,BufReader};
use tree_sitter::Parser;

#[derive(Deserialize,Serialize,Default)]
#[serde(default)]
struct Row {
    repo:String, key:String, label:String, title:String, description:String,
    category:String, tags:Vec<String>, entry:String, files:Vec<String>, dependencies:Vec<String>,
    preview:String, reason:String, html:String, css:String, sheet:String, runtime:String, script:String,
    id:String, hash:String, syntax:String, family:String, excerpt:String, commit:String, group:String,
    evidence:String,
}
type Old=HashMap<String,(String,String)>;
type Groups=BTreeMap<String,Vec<Row>>;

fn syntax(path:&str,code:&[u8])->Option<String>{
    if code.len()>512*1024{return None}
    let lang=match path.rsplit('.').next()?{
        "ts"=>tree_sitter_typescript::LANGUAGE_TYPESCRIPT,
        "tsx"=>tree_sitter_typescript::LANGUAGE_TSX,
        "js"|"mjs"|"jsx"=>tree_sitter_javascript::LANGUAGE,
        "html"|"htm"|"svg"=>tree_sitter_html::LANGUAGE,
        "css"=>tree_sitter_css::LANGUAGE,
        _=>return None,
    };
    let mut parser=Parser::new();
    parser.set_language(&lang.into()).ok()?;
    let tree=parser.parse(code,None)?;
    if tree.root_node().has_error(){return None}
    let mut cursor=tree.walk();
    let mut h=blake3::Hasher::new();
    loop{
        let node=cursor.node();
        if !node.kind().contains("comment"){
            h.update(node.kind().as_bytes()).update(&[0]);
            if cursor.goto_first_child(){continue}
            h.update(&code[node.byte_range()]).update(&[255]);
        }
        while !cursor.goto_next_sibling(){
            if !cursor.goto_parent(){return Some(h.finalize().to_hex().to_string())}
            h.update(&[254]);
        }
    }
}
fn scan(tx:&Connection,meta:&V,blobs:&mut HashMap<String,String>,old:&Old, prior:&HashMap<String,String>)->Result<Vec<Row>>{
    let repo=field(meta,"repo");
    let rev=field(meta,"commit");
    let root=original(repo,rev)?;
    let record=read_json(root.parent().unwrap().parent().unwrap().join("记录").join(format!("{rev}.json")))?;
    let entries=record["included"].as_array().context("缺少原始记录")?;
    ensure!(entries.len() as u64==meta["files"].as_u64().unwrap_or(0),"{} 文件数量不符",repo);
    let new:Vec<_>=entries.par_iter().filter(|r|!blobs.contains_key(r[1].as_str().unwrap())).map(|r|{
        let path=root.join(r[0].as_str().unwrap());
        let b=fs::read(&path).with_context(||path.display().to_string())?;
        ensure!(b.len() as u64==r[2].as_u64().unwrap(),"文件长度不符 {}",path.display());
        Ok((r[1].as_str().unwrap().to_owned(),blake3::hash(&b).to_hex().to_string()))
    }).collect::<Result<_>>()?;
    let newly=new.len();
    blobs.extend(new);
    let mut ins=tx.prepare_cached("INSERT INTO files VALUES(?,?,?,?,?)")?;
    let mut files=HashMap::new();
    for row in entries{
        let (name,oid)=(row[0].as_str().unwrap(),row[1].as_str().unwrap());
        let hash=&blobs[oid];
        ins.execute(params![repo,name,oid,hash,row[2].as_u64().unwrap()])?;
        files.insert(name,hash.as_str());
    }
    let key=field(meta,"manifest");
    ensure!(valid_hex(key,64),"清单路径无效");
    let manifest=fs::File::open(format!("素材索引/清单/{key}.jsonl"))?;
    let mut rows=BufReader::new(manifest).lines().map(|l|Ok(serde_json::from_str::<Row>(&l?)?)).collect::<Result<Vec<_>>>()?;
    ensure!(!rows.is_empty(),"空清单");
    let mut occurrences=HashMap::new();
    for r in &rows{*occurrences.entry((&r.key,&r.label)).or_insert(0usize)+=1;}
    let duplicates:BTreeSet<_>=occurrences.into_iter().filter(|(_,n)|*n>1).map(|((k,l),_)|(k.clone(),l.clone())).collect();
    rows.par_iter_mut().try_for_each(|r|->Result<()>{
        ensure!(repo==r.repo && !r.key.is_empty() && r.files.first()==Some(&r.entry),"异常条目 {repo} {}",r.entry);
        r.commit=rev.to_owned();
        r.group=field(&meta["license"],"group").to_owned();
        let mut resources=vec![];
        for name in &r.files{
            let val=files.get(name.as_str()).context("来源缺文件")?;
            resources.push(*val);
        }
        resources[1..].sort();
        let ext=r.entry.rsplit('.').next().unwrap_or("");
        r.hash=blake3::hash(&serde_json::to_vec(&(ext,&resources,&r.dependencies))?).to_hex().to_string();
        let mut suffix=format!("{}\0{}\0{}",repo,r.key,r.label);
        if duplicates.contains(&(r.key.clone(),r.label.clone())) {suffix.push_str(&r.entry)}
        r.id=short(&suffix);
        r.family=short(&format!("{}\0{}",repo,r.key));
        if let Some((id,family))=prior.get(&suffix).and_then(|p|p.split_once('/')){
            r.id=id.to_string();
            r.family=family.to_string();
        }else if let Some(family)=prior.get(&format!("{}\0{}",repo,r.key)){
            r.family=family.clone();
        }
        r.evidence="同源注册项与适配器逻辑键".into();
        if let Some((sig,excerpt))=old.get(&r.hash){
            r.syntax=sig.clone();r.excerpt=excerpt.clone();
        }else{
            let bytes=fs::read(root.join(&r.entry))?;
            r.syntax=syntax(&r.entry,&bytes).unwrap_or_default();
            r.excerpt=String::from_utf8_lossy(&bytes).lines().filter(|l|!l.trim().is_empty()).take(12).collect::<Vec<_>>().join("\n").chars().take(540).collect();
        }
        Ok(())
    })?;
    // 单一、无歧义的改名继承旧 ID。新增同内容副本不得冒用旧 ID。
    let mut counts=HashMap::new();
    let known:BTreeSet<_>=rows.iter().map(|r|r.id.clone()).collect();
    for r in &rows{*counts.entry(r.hash.clone()).or_insert(0)+=1;}
    for r in &mut rows{
        if counts[&r.hash]!=1{continue}
        if let Some(pair)=prior.get(&format!("{repo}/{}",r.hash)){
            if let Some((id,fam))=pair.split_once('/'){
                if !known.contains(id) && !prior.contains_key(&r.id) {
                    r.id=id.to_string();r.family=fam.to_string();
                }
            }
        }
    }
    println!("{repo} · {} 个实现 · 新哈希 {newly}",rows.len());
    Ok(rows)
}
fn group(rows:Vec<Row>,rules:&V)->Result<Groups>{
    let split:BTreeSet<_>=rules["拆出"].as_array().context("缺少拆出")?.iter().filter_map(V::as_str).collect();
    let mut families=Groups::new();
    for mut r in rows{
        let fam=if split.contains(r.id.as_str()){r.evidence="人工拆出".into();r.id.clone()}else{r.family.clone()};
        families.entry(fam).or_default().push(r);
    }
    let mut exact=HashMap::new();
    let mut out=Groups::new();
    for (id,mut rr) in families{
        let signature=rr.iter().map(|r|r.hash.clone()).collect::<BTreeSet<_>>();
        let target=if split.contains(id.as_str()){id.clone()}else{exact.entry(signature).or_insert_with(||id.clone()).clone()};
        if id!=target{for r in &mut rr{r.evidence="完整实现集合、文件内容与依赖 BLAKE3 相同".into();}}
        out.entry(target).or_default().extend(rr);
    }
    for pair in rules["合并"].as_array().context("缺少合并")?{
        let target=pair[0].as_str().context("缺目标")?;
        let from=pair[1].as_str().context("缺来源")?;
        if pair.get(2).and_then(V::as_str)==Some("实现子集"){
            let Some(a)=out.get(target) else{continue};
            let Some(b)=out.get(from) else{continue};
            if !b.iter().all(|v|a.iter().any(|t|v.hash==t.hash)){continue}
        }
        ensure!(target!=from && out.contains_key(target),"合并目标不存在 {target}");
        let mut rows=out.remove(from).context("合并来源不存在")?;
        for r in &mut rows {r.evidence=format!("人工归并 {from} → {target}");}
        out.get_mut(target).unwrap().extend(rows);
    }
    Ok(out)
}

fn score(r:&Row)->u8 {
    match r.preview.as_str(){"交互"|"播放" if !r.script.is_empty()=>0,"交互"|"播放"=>1,"静态"=>2,_=>3}
}
fn insert(tx:&Connection, mut groups:Groups,review:&V,visual:&V)->Result<()>{
    let mut ins=tx.prepare("INSERT INTO items VALUES(?,?,?,?,?) RETURNING rowid")?;
    let mut var=tx.prepare("INSERT INTO variants VALUES(?,?,?,?,?,?,?,?,?,?)")?;
    let mut tag=tx.prepare("INSERT OR IGNORE INTO tags VALUES(?,?)")?;
    let mut fts=tx.prepare("INSERT INTO search(rowid,title,keywords) VALUES(?,?,?)")?;
    let mut render=tx.prepare("INSERT INTO render VALUES(?,?)")?;
    let mut peers:HashMap<String,Vec<String>>=HashMap::new();
    let mut shots:HashMap<String,Vec<u64>>=HashMap::new();
    let mut trusted=HashMap::new();
    let mut hits=HashMap::new();
    let mut rank:BTreeMap<(u8,String),i64>=BTreeMap::new();
    let picks=if Path::new("素材索引/推荐顺序.json").exists(){read_json("素材索引/推荐顺序.json")?}else{json!([])};
    for (id,rr) in &mut groups{
        rr.sort_by_key(|r|(score(r),r.id.clone()));
        let r=&rr[0];
        let mut tags=vec![];
        for t in rr.iter().flat_map(|v|&v.tags){
            if !tags.contains(&t){tags.push(t);tag.execute(params![t,id])?;}
        }
        let n=rank.entry((score(r),r.repo.clone())).or_default();
        let penalty=match score(r){0=>0,1=>1,2=>6,_=>20000};
        let mut ordering=(*n+penalty)*1000+(u16::from_str_radix(&id[..3],16)?%997) as i64;
        if r.preview!="源码"{
            if let Some(pos)=picks.as_array().and_then(|list|list.iter().position(|p|p==id)){
                ordering=pos as i64-10000;
            }
        }
        *n+=1;
        let card=json!({"id":id,"title":r.title,"description":r.description,"tags":tags,"category":r.category,
            "repo":r.repo,"group":r.group,"preview":r.preview,"variants":rr.len(),"entry":r.entry,
            "variant":r.id,"excerpt":if r.preview=="源码"{r.excerpt.as_str()}else{""}});
        let rowid:i64=ins.query_row(params![id,r.title,r.category,ordering,card.to_string()],|q|q.get(0))?;
        let title=tokens(&format!("{} {}",r.title,r.key));
        let terms=tokens(&format!("{} {} {}",r.category,tags.iter().map(|s|s.as_str()).collect::<Vec<_>>().join(" "),rr.iter().map(|x|format!("{} {} {}",x.description,x.repo,x.label)).collect::<Vec<_>>().join(" ")));
        fts.execute(params![rowid,title,terms])?;
        let mut reasons=vec![];
        let word=tokens(&r.title);
        if word.len()>2{reasons.push(("标题相同",format!("t/{}/{}",r.category,word)));}
        if let Some(first)=tags.first(){
            let f=tokens(&r.key).split_whitespace().last().unwrap_or("").to_string();
            if f.len()>=4{reasons.push(("功能与关键词接近",format!("k/{}/{first}/{f}",r.category)));}
        }
        for row in rr.iter(){
            if !row.syntax.is_empty(){reasons.push(("语法树叶节点一致，须复核语义与依赖",format!("s/{}",row.syntax)));}
            let sample=&visual[&row.id];
            if field(sample,"hash")==row.hash && !shots.contains_key(id){
                let frames:Vec<u64>=sample["frames"].as_array().into_iter().flatten().filter_map(|f|u64::from_str_radix(f.as_str()?,16).ok()).filter(|x|x.count_ones()>=5&&x.count_ones()<=59).collect();
                if let Some(x)=frames.first(){
                    for i in 0..4{reasons.push(("离线画面指纹近似",format!("v/{}/{i}/{}",row.category,(x>>(16*i))&65535)));}
                    shots.insert(id.clone(),frames);
                }
            }
        }
        for (why,key) in reasons{
            let bucket=peers.entry(key).or_default();
            for other in bucket.iter().rev().take(5){
                if id==other{continue}
                if why.starts_with("离线"){
                    let (a,b)=(&shots[id],&shots[other]);
                    let len=a.len().min(b.len());
                    let diff:u32=a.iter().zip(b).map(|(x,y)|(x^y).count_ones()).sum();
                    if diff>6*len as u32{continue}
                }
                hits.insert((id.clone(),other.clone()),why);
            }
            if bucket.last()!=Some(id){bucket.push(id.clone())}
        }
        for row in rr.iter(){
            let data=json!({"id":row.id,"label":row.label,"repo":row.repo,"commit":row.commit,"entry":row.entry,
                "group":row.group,"preview":row.preview,"reason":row.reason,"files":row.files,"dependencies":row.dependencies,
                "hash":row.hash,"evidence":row.evidence,"key":row.key,"excerpt":row.excerpt,"rule":RULE});
            var.execute(params![row.id,id,row.repo,row.entry,row.hash,row.preview,row.group,row.syntax,row.family,data.to_string()])?;
            if row.preview!="源码"{
                let mut digests=BTreeMap::new();
                for key in [&row.sheet,&row.script,&row.runtime]{
                    if key.is_empty(){continue}
                    ensure!(valid_hex(key,64),"引用异常");
                    if !trusted.contains_key(key){
                        let actual=fs::read(child(Path::new("预览缓存/资源"),key)?)?;
                        trusted.insert(key.clone(),blake3::hash(&actual).to_hex().to_string());
                    }
                    digests.insert(key,trusted[key].clone());
                }
                let body=json!({"html":row.html,"css":row.css,"sheet":row.sheet,"script":row.script,"runtime":row.runtime,"digests":digests});
                render.execute(params![row.id,body.to_string()])?;
            }
        }
    }
    let ignored:BTreeSet<_>=review["忽略相似"].as_array().context("缺少忽略相似")?.iter().map(|v|(v[0].as_str().unwrap_or(""),v[1].as_str().unwrap_or(""))).collect();
    let mut sim=tx.prepare("INSERT INTO similar VALUES(?,?,?)")?;
    for ((a,b),why) in hits{
        if !ignored.contains(&(a.as_str(),b.as_str()))&&!ignored.contains(&(b.as_str(),a.as_str())){
            sim.execute(params![a,b,why])?;sim.execute(params![b,a,why])?;
        }
    }
    Ok(())
}

pub fn build()->Result<()>{
    let started=Instant::now();
    let sources=read_json("素材索引/导入.json")?;
    let rules=read_json("素材索引/人工复核.json")?;
    let exceptions=read_json("素材索引/预览例外.json")?;
    let path="预览缓存/视觉特征.json";
    let visual=if Path::new(path).exists(){read_json(path)?}else{json!({})};
    let picks=if Path::new("素材索引/推荐顺序.json").exists(){read_json("素材索引/推荐顺序.json")?}else{json!([])};
    let id=short(&serde_json::to_string(&(RULE,&sources,&rules,&exceptions,&visual,&picks))?);
    let dest=db_path(&id);
    fs::create_dir_all(dest.parent().unwrap())?;
    if dest.exists(){
        if current().ok().as_ref()!=Some(&id){
            let db=Connection::open_with_flags(&dest,OpenFlags::SQLITE_OPEN_READ_ONLY)?;
            ensure!(db.query_row("PRAGMA quick_check",[],|r|r.get::<_,String>(0))?=="ok");
            atomic(Path::new(CUR),id.as_bytes())?;
        }
        println!("沿用已有快照 {id}，无重建");return Ok(())
    }
    let mut blobs=HashMap::new();
    let mut old=Old::new();
    let mut prior=HashMap::new();
    if Path::new(CUR).exists(){
        let db=open_db()?;
        let mut q=db.prepare("SELECT oid,hash FROM files")?;
        for row in q.query_map([],|r|Ok((r.get::<_,String>(0)?,r.get::<_,String>(1)?)))?{
            let (oid,h)=row?;blobs.insert(oid,h);
        }
        let mut q=db.prepare("SELECT hash,syntax,json_extract(data,'$.excerpt'),repo,id,family,json_extract(data,'$.key'),json_extract(data,'$.label'),entry FROM variants")?;
        let mut rows=q.query([])?;
        while let Some(r)=rows.next()?{
            let h:String=r.get(0)?;let repo:String=r.get(3)?;let vid:String=r.get(4)?;let fam:String=r.get(5)?;
            prior.entry(format!("{repo}/{h}")).and_modify(|e:&mut String|e.clear()).or_insert(format!("{vid}/{fam}"));
            let key:String=r.get(6)?;let label:String=r.get(7)?;let entry:String=r.get(8)?;
            prior.insert(format!("{repo}\0{key}"),fam.clone());
            prior.insert(format!("{repo}\0{key}\0{label}{entry}"),format!("{vid}/{fam}"));
            prior.entry(format!("{repo}\0{key}\0{label}")).and_modify(|e:&mut String|e.clear()).or_insert(format!("{vid}/{fam}"));
            prior.insert(vid,String::new());
            old.insert(h,(r.get(1)?,r.get(2)?));
        }
    }
    let tmp=dest.with_extension("构建中");
    if tmp.exists(){fs::remove_file(&tmp)?}
    let mut db=Connection::open(&tmp)?;
    db.execute_batch(include_str!("结构.sql"))?;
    let tx=db.transaction()?;
    let mut rows=vec![];
    for src in sources.as_array().context("来源类型")?{
        tx.execute("INSERT INTO sources VALUES(?,?)",params![field(src,"repo"),src.to_string()])?;
        rows.extend(scan(&tx,src,&mut blobs,&old,&prior)?);
    }
    for r in &mut rows {
        let exception=&exceptions[&r.id];
        if field(exception,"hash")==r.hash{
            r.preview=if field(exception,"preview")=="静态" && r.preview!="源码"{"静态".into()}else{"源码".into()};
            r.reason=field(exception,"reason").to_owned();
        }
    }
    let size=rows.len();
    ensure!(size>0,"拒绝空快照");
    let grouped=group(rows,&rules)?;
    let total=grouped.len();
    insert(&tx,grouped,&rules,&visual)?;
    tx.execute("INSERT INTO search(search) VALUES('integrity-check')",[])?;
    let info=json!({"snapshot":id,"total":total,"variants":size,"updated":chrono::Utc::now().to_rfc3339(),"rule":RULE});
    tx.execute("INSERT INTO metadata VALUES('summary',?)",[info.to_string()])?;
    tx.execute("INSERT INTO metadata VALUES('review',?)",[rules.to_string()])?;
    tx.commit()?;
    ensure!(db.query_row("PRAGMA quick_check",[],|r|r.get::<_,String>(0))?=="ok");
    ensure!(db.query_row("SELECT COUNT(*) FROM pragma_foreign_key_check",[],|r|r.get::<_,u64>(0))?==0);
    drop(db);
    fs::rename(&tmp,&dest)?;
    atomic(Path::new(CUR),id.as_bytes())?;
    println!("快照 {id} · {total} 素材 · {size} 实现 · {:.2?}",started.elapsed());
    Ok(())
}
