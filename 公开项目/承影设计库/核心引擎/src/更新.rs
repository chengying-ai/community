//! 仅开放三种固定维护动作。进程内标记 覆盖子进程启动到取锁之间的空隙，
//! 跨桌面、网页、命令行和到期检查的互斥以同步工具的文件锁为准。
use super::*;
use axum::{http::{HeaderMap, StatusCode}, response::{IntoResponse, Response}, Json};
use std::{process::{Command, Stdio}, sync::Mutex};
use tokio::task::spawn_blocking;

#[derive(Deserialize)]
#[serde(tag = "action", rename_all = "lowercase", deny_unknown_fields)]
pub(super) enum Action {
    Sync,
    Rollback { snapshot: String },
    Interval { days: u8 },
}
#[derive(Default, Clone, Copy)]
struct Job {
    running: bool,
    error: Option<&'static str>,
}
static JOB: Mutex<Job> = Mutex::new(Job { running: false, error: None });

fn sync_tool() -> Command {
    #[cfg(windows)]
    let mut cmd = {
        use std::os::windows::process::CommandExt;
        let mut c = Command::new("python.exe");
        c.creation_flags(0x08000000); // 不弹出控制台
        c
    };
    #[cfg(not(windows))]
    let mut cmd = Command::new("python3");
    cmd.args(["-I", "-B", "-X", "utf8", "维护工具/同步.py"])
        .stdin(Stdio::null());
    cmd
}
fn failure(code: StatusCode, message: &str) -> Response {
    (code, Json(json!({"error":message}))).into_response()
}
fn status() -> Result<V> {
    let before = JOB.lock().unwrap().running;
    let output = sync_tool().arg("--status").output()?;
    ensure!(output.status.success(), "无法读取同步状态");
    let mut info: V = serde_json::from_slice(&output.stdout)?;
    ensure!(info["busy"].is_boolean(), "同步工具版本不匹配");
    let job = *JOB.lock().unwrap();
    if !info["busy"].as_bool().unwrap_or(false) {
        if before || job.running {
            info["busy"] = json!(true);
            info["phase"] = json!("正在处理更新请求");
        } else if let Some(reason) = job.error {
            info["error"] = json!(reason);
        }
    }
    Ok(info)
}
pub(super) async fn updates() -> Response {
    match spawn_blocking(status).await {
        Ok(Ok(info)) => Json(info).into_response(),
        _ => failure(StatusCode::SERVICE_UNAVAILABLE,
                     "无法读取更新状态，请检查 Python 3、同步设置和本地索引。"),
    }
}

fn run(action: Action) -> Response {
    let mut cmd = sync_tool();
    let settings = matches!(action, Action::Interval { .. });
    match action {
        Action::Sync => (),
        Action::Interval { days } if matches!(days, 0 | 1 | 3 | 7 | 14 | 30) => {
            cmd.arg("--interval").arg(days.to_string());
        }
        Action::Rollback { snapshot } if valid_hex(&snapshot, 24)
            && !snapshot.bytes().any(|c| c.is_ascii_uppercase()) => {
            if !db_path(&snapshot).is_file() || current().ok().as_ref() == Some(&snapshot) {
                return failure(StatusCode::BAD_REQUEST, "请选择其他有效的本地版本。");
            }
            cmd.arg("--rollback").arg(snapshot);
        }
        _ => return failure(StatusCode::BAD_REQUEST, "无效的更新参数。"),
    }
    {
        let mut job = JOB.lock().unwrap();
        if job.running {
            return failure(StatusCode::CONFLICT, "已有更新任务正在运行。");
        }
        *job = Job { running: true, error: None };
    }
    // 由脚本保存报告。即使用户关掉窗口，已经启动的事务仍然可以独立完成。
    let child = cmd.stdout(Stdio::null()).stderr(Stdio::null()).spawn();
    let Ok(mut child) = child else {
        *JOB.lock().unwrap() = Job::default();
        return failure(StatusCode::SERVICE_UNAVAILABLE, "无法启动同步工具，请检查 Python 3。");
    };
    let mut wait = move || {
        let error = match child.wait().ok().and_then(|s| s.code()) {
            Some(0) => None,
            Some(2) => Some("另一项同步正在进行，请稍后重试。"),
            _ if settings => Some("未保存更新设置，请检查同步配置。"),
            _ => Some("操作未完成，请查看最近同步结果。"),
        };
        *JOB.lock().unwrap() = Job { running: false, error };
        error
    };
    if settings {
        if let Some(message) = wait() {
            return failure(StatusCode::CONFLICT, message);
        }
        Json(json!({"ok":true})).into_response()
    } else {
        spawn_blocking(wait);
        (StatusCode::ACCEPTED, Json(json!({"ok":true}))).into_response()
    }
}

pub(super) async fn change(headers: HeaderMap, Json(action): Json<Action>) -> Response {
    // 外层 guard 已严格比对 Host 与 Origin，写入请求还要求 Origin 必须存在。
    if !headers.contains_key("origin") {
        return failure(StatusCode::FORBIDDEN, "需要从设计库页面发起操作。");
    }
    spawn_blocking(move || run(action)).await.unwrap_or_else(|_|
        failure(StatusCode::INTERNAL_SERVER_ERROR, "操作未完成。"))
}
