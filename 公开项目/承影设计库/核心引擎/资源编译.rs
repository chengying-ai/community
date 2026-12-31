use std::{env,path::PathBuf,process::Command,fs};
fn main(){
    println!("cargo:rerun-if-changed=../桌面图标/承影设计库.ico");
    println!("cargo:rerun-if-changed=窗口资源.rc");
    if env::var("CARGO_CFG_TARGET_OS").as_deref()!=Ok("windows"){return}
    let out=PathBuf::from(env::var_os("OUT_DIR").unwrap());
    fs::copy("../桌面图标/承影设计库.ico",out.join("window.ico")).unwrap();
    fs::copy("窗口资源.rc",out.join("window.rc")).unwrap();
    let status=Command::new("rc.exe").current_dir(&out).args(["/nologo","/c65001","/fo","window.res","window.rc"]).status().expect("需要 Windows SDK rc.exe");
    assert!(status.success(),"窗口资源编译失败");
    println!("cargo:rustc-link-arg-bin=design-library-desktop={}",out.join("window.res").display());
}
