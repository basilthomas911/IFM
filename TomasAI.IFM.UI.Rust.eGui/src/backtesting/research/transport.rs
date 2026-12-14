//! Local Research runner ownership; no HTTP, broker capability or Application paths.
use super::{DayChart, FinalResult, Snapshot};
use serde_json::Value;
use sha2::{Digest, Sha256};
use std::{
    fs,
    io::Read,
    path::Path,
    process::{Child, Command, Stdio},
    sync::{Arc, Mutex, mpsc},
    time::{Duration, Instant},
};
pub const MAX_SNAPSHOT_BYTES: usize = 16 * 1024 * 1024;
#[derive(Clone)]
pub struct Start {
    pub request_id: String,
    pub configuration: String,
    pub first: String,
    pub last: String,
    pub capital: String,
    pub no_charts: bool,
}
#[derive(Clone)]
pub struct Update {
    pub request_id: String,
    pub configuration: Option<Arc<Value>>,
    pub charts_enabled: Option<bool>,
    pub snapshot: Option<Arc<Snapshot>>,
    pub final_result: Option<Arc<FinalResult>>,
    pub final_result_sha256: Option<String>,
    pub error: Option<String>,
    pub failure_recorded: bool,
    pub exited: bool,
    pub exit_code: Option<i32>,
    pub selected_day: Option<String>,
    pub day_chart: Option<Arc<DayChart>>,
    pub day_error: Option<String>,
    pub exports: std::collections::BTreeMap<String, std::path::PathBuf>,
}
pub struct Worker {
    commands: mpsc::SyncSender<()>,
    latest: Arc<Mutex<Option<Update>>>,
    thread: Option<std::thread::JoinHandle<()>>,
    requested_day: Arc<Mutex<Option<String>>>,
    closed: Arc<std::sync::atomic::AtomicBool>,
    output: Arc<Mutex<Option<std::path::PathBuf>>>,
    read_only: bool,
}
impl Worker {
    pub fn start(start: Start, repaint: eframe::egui::Context) -> Result<Self, String> {
        let runner = std::env::var("IFM_RESEARCH_RUNNER")
            .map_err(|_| "Research runner is not configured by the Backtesting launcher.")?;
        let root = std::env::var("IFM_RESEARCH_ROOT")
            .map_err(|_| "Dedicated Research output root is not configured.")?;
        if !Path::new(&runner).is_absolute() || !Path::new(&runner).is_file() {
            return Err("A qualified absolute Research runner executable is required.".into());
        }
        validate_root(Path::new(&root))?;
        let prepared = configuration(&start)?;
        let (commands, receive) = mpsc::sync_channel(1);
        let latest = Arc::new(Mutex::new(None));
        let publish = latest.clone();
        let requested_day = Arc::new(Mutex::new(None));
        let day = requested_day.clone();
        let closed = Arc::new(std::sync::atomic::AtomicBool::new(false));
        let closing = closed.clone();
        let output = Arc::new(Mutex::new(None));
        let location = output.clone();
        let thread = std::thread::Builder::new()
            .name("research-local-observer".into())
            .spawn(move || {
                let result = run(
                    start.clone(),
                    prepared,
                    Path::new(&runner),
                    Path::new(&root),
                    receive,
                    &publish,
                    &repaint,
                    &day,
                    &closing,
                    &location,
                );
                if let Err(error) = result {
                    if let Ok(mut slot) = publish.lock() {
                        *slot = Some(Update {
                            request_id: start.request_id,
                            configuration: None,
                            charts_enabled: Some(!start.no_charts),
                            snapshot: None,
                            final_result: None,
                            final_result_sha256: None,
                            selected_day: None,
                            day_chart: None,
                            day_error: None,
                            exports: Default::default(),
                            failure_recorded: false,
                            error: Some(error),
                            exited: true,
                            exit_code: None,
                        });
                    }
                    repaint.request_repaint();
                }
            })
            .map_err(|_| "Cannot start the bounded Research observer.")?;
        Ok(Self {
            commands,
            latest,
            thread: Some(thread),
            requested_day,
            closed,
            output,
            read_only: false,
        })
    }
    /// Observe an explicitly selected Research output without adopting its process or writing any file.
    pub fn observe(
        directory: &str,
        repaint: eframe::egui::Context,
    ) -> Result<(Self, String), String> {
        let output = Path::new(directory);
        if !output.is_absolute() || !output.is_dir() {
            return Err("Select an absolute existing Research output directory.".into());
        }
        let bytes = read_bounded(
            &output.join("configuration.json"),
            1024 * 1024,
            "Cannot read Research run configuration.",
        )?;
        let configuration = decode_configuration(&bytes)?;
        let sha = format!("{:x}", Sha256::digest(&bytes));
        let identity = read_identity(&output.join("identity.json"), &sha)?;
        let request = uuid::Uuid::new_v4().to_string();
        let request_id = request.clone();
        let output = output.to_path_buf();
        let (commands, receive) = mpsc::sync_channel(1);
        let latest = Arc::new(Mutex::new(None));
        let publish = latest.clone();
        let requested_day = Arc::new(Mutex::new(None));
        let day = requested_day.clone();
        let closed = Arc::new(std::sync::atomic::AtomicBool::new(false));
        let closing = closed.clone();
        let location = Arc::new(Mutex::new(Some(output.clone())));
        let thread = std::thread::Builder::new()
            .name("research-readonly-observer".into())
            .spawn(move || {
                let configuration = Arc::new(configuration);
                let first = configuration["startDate"].as_str().unwrap_or_default();
                let last = configuration["endDateInclusive"]
                    .as_str()
                    .unwrap_or_default();
                let mut seen_sequence = -1;
                let mut cached_final: Option<(Arc<FinalResult>, String)> = None;
                while !closing.load(std::sync::atomic::Ordering::Acquire) {
                    let mut update = Update {
                        request_id: request_id.clone(),
                        configuration: Some(configuration.clone()),
                        charts_enabled: None,
                        snapshot: None,
                        final_result: None,
                        final_result_sha256: None,
                        error: None,
                        failure_recorded: false,
                        exited: false,
                        exit_code: None,
                        selected_day: None,
                        day_chart: None,
                        day_error: None,
                        exports: Default::default(),
                    };
                    match read_snapshot(&output.join("snapshot.json"), &sha, first, last) {
                        Ok(snapshot)
                            if snapshot.identity == identity
                                && snapshot.sequence >= seen_sequence =>
                        {
                            seen_sequence = snapshot.sequence;
                            if matches!(
                                snapshot.status.as_str(),
                                "Completed" | "Stopped" | "Failed"
                            ) {
                                for name in ["result.json", "trades.csv", "metrics.csv"] {
                                    let path = output.join(name);
                                    if path.is_file() {
                                        update.exports.insert(name.into(), path);
                                    }
                                }
                                if let Some((result, hash)) = &cached_final {
                                    update.final_result = Some(result.clone());
                                    update.final_result_sha256 = Some(hash.clone());
                                } else {
                                    match read_final_result(&output, &snapshot) {
                                        Ok((result, hash)) => {
                                            let result = Arc::new(result);
                                            cached_final = Some((result.clone(), hash.clone()));
                                            update.final_result = Some(result);
                                            update.final_result_sha256 = Some(hash);
                                        }
                                        Err(error) => update.error = Some(error),
                                    }
                                }
                            }
                            update.snapshot = Some(Arc::new(snapshot));
                            selected_day_update(&mut update, &output, &day, first, last);
                        }
                        Ok(_) => update.error = Some(
                            "Research run identity or sequence differs from this selected output."
                                .into(),
                        ),
                        Err(error) => update.error = Some(error),
                    }
                    apply_failure_evidence(&mut update, &output, &identity);
                    if let Ok(mut slot) = publish.lock() {
                        *slot = Some(update);
                    }
                    repaint.request_repaint();
                    let _ = receive.recv_timeout(Duration::from_secs(1));
                }
            })
            .map_err(|_| "Cannot start read-only Research observer.")?;
        Ok((
            Self {
                commands,
                latest,
                thread: Some(thread),
                requested_day,
                closed,
                output: location,
                read_only: true,
            },
            request,
        ))
    }
    pub fn take(&self) -> Option<Update> {
        self.latest.try_lock().ok()?.take()
    }
    pub fn output_directory(&self) -> Option<std::path::PathBuf> {
        self.output.lock().ok()?.clone()
    }
    pub fn select_day(&self, day: Option<String>) {
        if let Ok(mut selected) = self.requested_day.lock() {
            *selected = day;
        }
    }
    pub fn stop(&self) -> Result<(), String> {
        if self.read_only {
            return Err("Read-only Research observation cannot stop the external runner.".into());
        }
        match self.commands.try_send(()) {
            Ok(()) | Err(mpsc::TrySendError::Full(_)) => Ok(()),
            Err(_) => Err("Research runner observer is no longer active.".into()),
        }
    }
}
/// The root comes only from explicit launcher configuration, never from a result snapshot.
pub fn validate_root(root: &Path) -> Result<(), String> {
    if !root.is_absolute()
        || root
            .file_name()
            .is_none_or(|name| name.to_string_lossy().to_ascii_lowercase() != "research")
        || root
            .components()
            .any(|part| matches!(part, std::path::Component::ParentDir))
    {
        return Err("A dedicated absolute Research directory is required.".into());
    }
    for ancestor in root.ancestors() {
        if let Ok(meta) = fs::symlink_metadata(ancestor) {
            if meta.file_type().is_symlink() {
                return Err("Research output cannot traverse a symbolic link.".into());
            }
        }
    }
    Ok(())
}
/// Preserve every base-manifest field except the three explicit next-run selections.
pub fn configuration(start: &Start) -> Result<Value, String> {
    let mut value = load_configuration(&start.configuration)?;
    let date = |text: &str| {
        chrono::NaiveDate::parse_from_str(text, "%Y-%m-%d")
            .map_err(|_| "Select a valid Research date range.")
    };
    let first = date(&start.first)?;
    let last = date(&start.last)?;
    if first > last {
        return Err("Research end must not precede start.".into());
    }
    let capital: Value = serde_json::from_str(&start.capital)
        .map_err(|_| "Enter explicit Research capital as a positive USD number.")?;
    if !capital.is_number()
        || capital.to_string().starts_with('-')
        || capital
            .as_f64()
            .is_none_or(|number| !number.is_finite() || number <= 0.)
    {
        return Err("Enter explicit positive Research capital.".into());
    }
    value["startDate"] = start.first.clone().into();
    value["endDateInclusive"] = start.last.clone().into();
    value["initialCapitalUsd"] = capital;
    Ok(value)
}
pub fn load_configuration(path: &str) -> Result<Value, String> {
    if !Path::new(path).is_absolute() {
        return Err("Select an absolute local Research configuration.".into());
    }
    let bytes = read_bounded(
        Path::new(path),
        1024 * 1024,
        "Cannot read Research configuration.",
    )?;
    decode_configuration(&bytes)
}
fn decode_configuration(bytes: &[u8]) -> Result<Value, String> {
    let value: Value =
        serde_json::from_slice(bytes).map_err(|_| "Invalid Research configuration JSON.")?;
    if value["version"].as_i64() != Some(1)
        || !value.is_object()
        || value["files"]
            .as_array()
            .is_none_or(|files| files.is_empty())
    {
        return Err("Version 1 Research file configuration required; Application configurations are not Research inputs.".into());
    }
    Ok(value)
}

fn read_snapshot(
    path: &Path,
    configuration_sha: &str,
    first: &str,
    last: &str,
) -> Result<Snapshot, String> {
    let metadata = fs::metadata(path).map_err(|_| "Research snapshot is not published yet.")?;
    if metadata.len() > MAX_SNAPSHOT_BYTES as u64 {
        return Err("Research snapshot exceeds bounded display size.".into());
    }
    let snapshot = Snapshot::decode(&read_bounded(
        path,
        MAX_SNAPSHOT_BYTES,
        "Cannot read Research snapshot.",
    )?)?;
    if snapshot.identity.configuration_sha256 != configuration_sha
        || snapshot.requested_start != first
        || snapshot.requested_end != last
    {
        return Err("Research snapshot configuration does not match this requested run.".into());
    }
    Ok(snapshot)
}
fn run(
    start: Start,
    prepared: Value,
    runner: &Path,
    root: &Path,
    receive: mpsc::Receiver<()>,
    latest: &Arc<Mutex<Option<Update>>>,
    repaint: &eframe::egui::Context,
    requested_day: &Arc<Mutex<Option<String>>>,
    closed: &Arc<std::sync::atomic::AtomicBool>,
    location: &Arc<Mutex<Option<std::path::PathBuf>>>,
) -> Result<(), String> {
    let value = prepared;
    validate_root(root)?;
    fs::create_dir_all(root).map_err(|_| "Cannot prepare dedicated Research output root.")?;
    let request = uuid::Uuid::parse_str(&start.request_id)
        .map_err(|_| "Invalid Research request identity.")?;
    let directory = root.join(request.to_string());
    fs::create_dir(&directory)
        .map_err(|_| "Research requests require a new immutable output directory.")?;
    let config = directory.join("configuration.json");
    let bytes = serde_json::to_vec(&value).map_err(|_| "Cannot freeze Research configuration.")?;
    fs::write(&config, &bytes).map_err(|_| "Cannot persist Research configuration.")?;
    let sha = format!("{:x}", Sha256::digest(&bytes));
    let published_configuration = Arc::new(value);
    let output = directory.join("output");
    if let Ok(mut current) = location.lock() {
        *current = Some(output.clone());
    }
    let mut command = Command::new(runner);
    command
        .arg("--configuration")
        .arg(&config)
        .arg("--output")
        .arg(&output);
    if start.no_charts {
        command.arg("--no-charts");
    }
    // The Research runner has no inherited provider credentials or application endpoints.
    let environment = sanitized_environment(std::env::vars_os());
    command
        .env_clear()
        .envs(environment)
        .stdin(Stdio::null())
        .stdout(Stdio::from(
            fs::File::create(directory.join("stdout.log"))
                .map_err(|_| "Cannot prepare Research output log.")?,
        ))
        .stderr(Stdio::from(
            fs::File::create(directory.join("stderr.log"))
                .map_err(|_| "Cannot prepare Research error log.")?,
        ));
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        command.creation_flags(0x08000000);
    }
    let mut child: Child = command
        .spawn()
        .map_err(|_| "Cannot start the configured Research runner.")?;
    let mut identity: Option<super::Identity> = None;
    let mut sequence = -1;
    let mut stop = false;
    let mut stop_requested = false;
    loop {
        let started = Instant::now();
        let exit_status = match child.try_wait() {
            Ok(status) => status,
            Err(_) => {
                if let Ok(mut slot) = latest.lock() {
                    *slot = Some(Update {
                        request_id: start.request_id.clone(),
                        configuration: Some(published_configuration.clone()),
                        charts_enabled: Some(!start.no_charts),
                        snapshot: None,
                        final_result: None,
                        final_result_sha256: None,
                        failure_recorded: false,
                        error: Some(
                            "Cannot prove Research runner exit; owned process handle is retained."
                                .into(),
                        ),
                        exited: false,
                        exit_code: None,
                        selected_day: None,
                        day_chart: None,
                        day_error: None,
                        exports: Default::default(),
                    });
                }
                repaint.request_repaint();
                std::thread::sleep(Duration::from_secs(1));
                continue;
            }
        };
        let exited = exit_status.is_some();
        let exit_code = exit_status.and_then(|status| status.code());
        if !stop_requested {
            stop_requested = matches!(
                receive.try_recv(),
                Ok(()) | Err(mpsc::TryRecvError::Disconnected)
            );
        }
        let mut stop_error = None;
        if stop_requested && !stop && !exited && output.join("run.lock").is_file() {
            match fs::OpenOptions::new().write(true).create_new(true).open(output.join("stop.request")) {
                Ok(_)=>stop=true,
                Err(error) if error.kind()==std::io::ErrorKind::AlreadyExists=>stop=true,
                Err(_)=>stop_error=Some("Cannot persist the owned Research stop request; runner ownership is retained and the request will retry.".into()),
            }
        }
        let mut update = Update {
            request_id: start.request_id.clone(),
            configuration: Some(published_configuration.clone()),
            charts_enabled: Some(!start.no_charts),
            snapshot: None,
            final_result: None,
            final_result_sha256: None,
            error: stop_error,
            failure_recorded: false,
            exited,
            exit_code,
            selected_day: None,
            day_chart: None,
            day_error: None,
            exports: Default::default(),
        };
        if identity.is_none() {
            match read_identity(&output.join("identity.json"), &sha) {
                Ok(expected) => identity = Some(expected),
                Err(error) => {
                    if output.join("snapshot.json").exists() || exited {
                        update.error = Some(error);
                    }
                }
            }
        }
        match read_snapshot(
            &output.join("snapshot.json"),
            &sha,
            &start.first,
            &start.last,
        ) {
            Ok(snapshot) => {
                if identity.as_ref() != Some(&snapshot.identity) {
                    update.error =
                        Some("Research snapshot run/generation/source identity changed.".into());
                } else if snapshot.sequence >= sequence {
                    sequence = snapshot.sequence;
                    update.snapshot = Some(Arc::new(snapshot));
                }
            }
            Err(error) => {
                if output.join("snapshot.json").exists() || exited {
                    update.error = Some(error);
                }
            }
        }
        if exited {
            for name in ["result.json", "trades.csv", "metrics.csv"] {
                let path = output.join(name);
                if path.is_file() {
                    update.exports.insert(name.into(), path);
                }
            }
            if let Some(snapshot) = &update.snapshot {
                let path = output.join("result.json");
                let deadline = Instant::now() + Duration::from_secs(3);
                while !path.exists() && Instant::now() < deadline {
                    std::thread::sleep(Duration::from_millis(250));
                }
                let final_read = (|| {
                    if fs::metadata(&path).map_err(|_|"Final Research result is unavailable; only the observed snapshot is retained.")?.len()>MAX_SNAPSHOT_BYTES as u64{return Err("Final Research result exceeds bounded review size; full journal remains on disk.".into());}
                    let bytes = read_bounded(
                        &path,
                        MAX_SNAPSHOT_BYTES,
                        "Cannot read retained final Research report.",
                    )?;
                    let result = FinalResult::decode(&bytes, snapshot)?;
                    Ok((result, format!("{:x}", Sha256::digest(&bytes))))
                })();
                match final_read {
                    Ok((result, hash)) => {
                        update.final_result = Some(Arc::new(result));
                        update.final_result_sha256 = Some(hash);
                    }
                    Err(error) => update.error = Some(error),
                }
            }
        }
        if let Some(identity) = &identity {
            apply_failure_evidence(&mut update, &output, identity);
        }
        selected_day_update(
            &mut update,
            &output,
            requested_day,
            &start.first,
            &start.last,
        );
        let terminal_update = exited.then(|| update.clone());
        if update.snapshot.is_some() || update.error.is_some() || exited {
            if let Ok(mut slot) = latest.lock() {
                *slot = Some(update);
            }
            repaint.request_repaint();
        }
        if let Some(mut terminal) = terminal_update {
            while !closed.load(std::sync::atomic::Ordering::Acquire) {
                let old_day = terminal.selected_day.clone();
                let had_chart = terminal.day_chart.is_some();
                selected_day_update(
                    &mut terminal,
                    &output,
                    requested_day,
                    &start.first,
                    &start.last,
                );
                if old_day != terminal.selected_day || !had_chart && terminal.day_chart.is_some() {
                    if let Ok(mut slot) = latest.lock() {
                        *slot = Some(terminal.clone());
                    }
                    repaint.request_repaint();
                }
                let _ = receive.recv_timeout(Duration::from_secs(1));
            }
            return Ok(());
        }
        // File sampling is paced by physical time, never by replay clock or paint frequency.
        let remaining = Duration::from_secs(1).saturating_sub(started.elapsed());
        std::thread::sleep(remaining);
    }
}

impl Drop for Worker {
    fn drop(&mut self) {
        self.closed
            .store(true, std::sync::atomic::Ordering::Release);
        let _ = self.commands.try_send(());
        if let Some(thread) = self.thread.take() {
            let _ = thread.join();
        }
    }
}

/// Research receives OS runtime essentials, never provider capabilities or application connections.
pub fn sanitized_environment(
    values: impl IntoIterator<Item = (std::ffi::OsString, std::ffi::OsString)>,
) -> Vec<(std::ffi::OsString, std::ffi::OsString)> {
    values
        .into_iter()
        .filter(|(key, _)| {
            matches!(
                key.to_string_lossy().to_ascii_uppercase().as_str(),
                "PATH"
                    | "SYSTEMROOT"
                    | "WINDIR"
                    | "TEMP"
                    | "TMP"
                    | "DOTNET_ROOT"
                    | "PROCESSOR_ARCHITECTURE"
                    | "COMSPEC"
            )
        })
        .collect()
}

fn selected_day_update(
    update: &mut Update,
    output: &Path,
    requested: &Arc<Mutex<Option<String>>>,
    first: &str,
    last: &str,
) {
    let day = requested.lock().ok().and_then(|day| day.clone());
    if update.selected_day != day {
        update.day_chart = None;
        update.day_error = None;
    }
    update.selected_day = day.clone();
    let Some(day) = day else {
        return;
    };
    if super::super::workspace_mode::application_dates(&day).is_err()
        || day.as_str() < first
        || day.as_str() > last
    {
        update.day_error = Some("Selected day is outside this scored Research range.".into());
        return;
    }
    let Some(snapshot) = &update.snapshot else {
        return;
    };
    let path = output.join(format!("chart-{day}.json"));
    let read = (|| {
        if fs::metadata(&path).map_err(|_|"Saved selected-day chart is not published yet; current range samples are not an exact day zoom.")?.len()>MAX_SNAPSHOT_BYTES as u64{return Err("Selected-day chart exceeds its bounded size.".into());}
        let bytes = read_bounded(&path, MAX_SNAPSHOT_BYTES, "Cannot read selected-day chart.")?;
        DayChart::decode(&bytes, &snapshot.identity, &day, snapshot.through_ns)
    })();
    match read {
        Ok(chart) => {
            update.day_chart = Some(Arc::new(chart));
            update.day_error = None;
        }
        Err(error) => {
            update.day_chart = None;
            update.day_error = Some(error);
        }
    }
}

/// A later failure record overrides success presentation without rewriting retained snapshots/results.
fn apply_failure_evidence(update: &mut Update, output: &Path, identity: &super::Identity) {
    let path = output.join("failure.json");
    match fs::symlink_metadata(&path) {
        Err(error) if error.kind() == std::io::ErrorKind::NotFound => return,
        _ => {}
    }
    update.failure_recorded = true;
    let read = (|| -> Result<(), String> {
        let bytes = read_bounded(
            &path,
            64 * 1024,
            "Cannot read retained Research failure evidence.",
        )?;
        let value: Value = serde_json::from_slice(&bytes)
            .map_err(|_| "Invalid retained Research failure evidence.")?;
        let actual: super::Identity = serde_json::from_value(value["identity"].clone())
            .map_err(|_| "Invalid Research failure identity.")?;
        if actual != *identity
            || value["status"].as_str() != Some("Failed")
            || value["rows"].as_u64().is_none()
            || value["error"].as_str().is_none_or(|x| x.len() > 32768)
            || value["errorType"].as_str().is_none_or(|x| x.len() > 4096)
        {
            return Err("Research failure evidence has foreign identity or invalid bounds.".into());
        }
        Ok(())
    })();
    update.error = Some(match read {
        Ok(()) => "Research failure.json records Failed; retained result/snapshot are diagnostic and are not accepted completed output.".into(),
        Err(error) => format!("Failed review: {error} Retained output is not accepted as completed."),
    });
}

fn read_final_result(output: &Path, snapshot: &Snapshot) -> Result<(FinalResult, String), String> {
    let path = output.join("result.json");
    if fs::metadata(&path).map_err(|_|"Final report is not yet published; retained observations are not final reconciliation.")?.len()>MAX_SNAPSHOT_BYTES as u64{return Err("Final Research result exceeds bounded review size; full result remains on disk.".into());}
    let bytes = read_bounded(
        &path,
        MAX_SNAPSHOT_BYTES,
        "Cannot read final Research result.",
    )?;
    let result = FinalResult::decode(&bytes, snapshot)?;
    Ok((result, format!("{:x}", Sha256::digest(bytes))))
}

fn read_identity(path: &Path, configuration_sha: &str) -> Result<super::Identity, String> {
    let bytes = read_bounded(path, 16 * 1024, "Research identity is not published yet.")?;
    let identity: super::Identity =
        serde_json::from_slice(&bytes).map_err(|_| "Invalid Research run identity.")?;
    let hash =
        |value: &str| value.len() == 64 && value.bytes().all(|byte| byte.is_ascii_hexdigit());
    if identity.configuration_sha256 != configuration_sha
        || uuid::Uuid::parse_str(&identity.run_id).is_err()
        || identity.generation <= 0
        || !hash(&identity.source_sha256)
        || !hash(&identity.engine_sha256)
    {
        return Err("Research identity/configuration differs.".into());
    }
    Ok(identity)
}
/// One held regular-file handle, bounded before allocation, including concurrent file growth or replacement.
pub(crate) fn read_bounded(path: &Path, maximum: usize, message: &str) -> Result<Vec<u8>, String> {
    let file = fs::File::open(path).map_err(|_| message.to_owned())?;
    let metadata = file.metadata().map_err(|_| message.to_owned())?;
    if !metadata.is_file() || metadata.len() > maximum as u64 {
        return Err("File exceeds its bounded size or is not a regular file.".into());
    }
    let mut bytes = Vec::with_capacity((metadata.len() as usize).min(maximum));
    file.take(maximum as u64 + 1)
        .read_to_end(&mut bytes)
        .map_err(|_| message.to_owned())?;
    if bytes.len() > maximum {
        return Err("File grew beyond its bounded size.".into());
    }
    Ok(bytes)
}

#[cfg(test)]
mod tests {
    use super::*;
    struct Temporary(std::path::PathBuf);
    impl Temporary {
        fn new() -> Self {
            let path = std::env::temp_dir()
                .join(format!("ifm-research-observer-{}", uuid::Uuid::new_v4()));
            fs::create_dir(&path).unwrap();
            Self(path)
        }
    }
    impl Drop for Temporary {
        fn drop(&mut self) {
            let _ = fs::remove_dir_all(&self.0);
        }
    }
    fn fixture() -> super::super::Snapshot {
        super::super::Snapshot::decode(include_bytes!(
            "../../../../test-support/ResearchBacktestingFixtures/snapshot-v1.json"
        ))
        .unwrap()
    }
    #[test]
    fn held_file_reads_reject_oversize_before_decode_and_leave_original_unchanged() {
        let temp = Temporary::new();
        let path = temp.0.join("large.json");
        fs::write(&path, [42; 17]).unwrap();
        assert!(read_bounded(&path, 16, "missing").is_err());
        assert_eq!(fs::read(path).unwrap(), [42; 17]);
    }
    #[test]
    fn identity_file_is_authoritative_even_for_a_foreign_snapshot_with_the_same_config() {
        let temp = Temporary::new();
        let original = fixture();
        let path = temp.0.join("identity.json");
        fs::write(&path, serde_json::to_vec(&original.identity).unwrap()).unwrap();
        let expected = read_identity(&path, &original.identity.configuration_sha256).unwrap();
        let mut foreign = original.clone();
        foreign.run_id = uuid::Uuid::new_v4().to_string();
        foreign.identity.run_id = foreign.run_id.clone();
        assert_ne!(Some(&expected), Some(&foreign.identity));
        assert_eq!(
            expected.configuration_sha256,
            foreign.identity.configuration_sha256
        );
    }
    #[test]
    fn read_only_observation_and_drop_do_not_write_stop_or_adopt_external_process() {
        let temp = Temporary::new();
        let config = serde_json::json!({"version":1,"startDate":"2026-11-04","endDateInclusive":"2026-11-04","files":[{"path":"not-opened-by-reader"}]});
        let bytes = serde_json::to_vec(&config).unwrap();
        fs::write(temp.0.join("configuration.json"), &bytes).unwrap();
        let mut snapshot = fixture();
        snapshot.identity.configuration_sha256 = format!("{:x}", Sha256::digest(&bytes));
        fs::write(
            temp.0.join("identity.json"),
            serde_json::to_vec(&snapshot.identity).unwrap(),
        )
        .unwrap();
        let original = serde_json::to_vec(&snapshot).unwrap();
        fs::write(temp.0.join("snapshot.json"), &original).unwrap();
        let (worker, _) =
            Worker::observe(temp.0.to_str().unwrap(), eframe::egui::Context::default()).unwrap();
        let deadline = Instant::now() + Duration::from_secs(3);
        let update = loop {
            if let Some(update) = worker.take() {
                break update;
            }
            assert!(Instant::now() < deadline);
            std::thread::sleep(Duration::from_millis(10));
        };
        assert!(update.snapshot.is_some());
        assert!(!update.exited);
        assert!(worker.stop().is_err());
        drop(worker);
        assert!(!temp.0.join("stop.request").exists());
        assert!(!temp.0.join("run.lock").exists());
        assert_eq!(fs::read(temp.0.join("snapshot.json")).unwrap(), original);
    }
    #[test]
    fn retained_failure_overrides_completed_snapshot_without_rewriting_originals() {
        let temp = Temporary::new();
        let config = serde_json::json!({"version":1,"startDate":"2026-11-04","endDateInclusive":"2026-11-04","files":[{"path":"not-opened"}]});
        let bytes = serde_json::to_vec(&config).unwrap();
        fs::write(temp.0.join("configuration.json"), &bytes).unwrap();
        let mut snapshot = fixture();
        snapshot.status = "Completed".into();
        snapshot.identity.configuration_sha256 = format!("{:x}", Sha256::digest(&bytes));
        fs::write(
            temp.0.join("identity.json"),
            serde_json::to_vec(&snapshot.identity).unwrap(),
        )
        .unwrap();
        let original = serde_json::to_vec(&snapshot).unwrap();
        fs::write(temp.0.join("snapshot.json"), &original).unwrap();
        // A committed report remains inspectable; the later failure must still take precedence.
        fs::write(temp.0.join("result.json"), b"retained original report").unwrap();
        let failure = serde_json::json!({"identity":snapshot.identity,"status":"Failed","rows":123,"error":"terminal snapshot write failed","errorType":"System.IO.IOException"});
        fs::write(
            temp.0.join("failure.json"),
            serde_json::to_vec(&failure).unwrap(),
        )
        .unwrap();
        let (worker, _) =
            Worker::observe(temp.0.to_str().unwrap(), eframe::egui::Context::default()).unwrap();
        let deadline = Instant::now() + Duration::from_secs(3);
        let update = loop {
            if let Some(update) = worker.take() {
                break update;
            }
            assert!(Instant::now() < deadline);
            std::thread::sleep(Duration::from_millis(10));
        };
        assert!(update.failure_recorded);
        assert!(update.error.unwrap().contains("not accepted completed"));
        assert_eq!(update.snapshot.unwrap().status, "Completed");
        assert!(update.exports.contains_key("result.json"));
        assert_eq!(fs::read(temp.0.join("snapshot.json")).unwrap(), original);
        assert_eq!(
            fs::read(temp.0.join("result.json")).unwrap(),
            b"retained original report"
        );
        drop(worker);
        assert!(!temp.0.join("stop.request").exists());
    }
    #[test]
    fn foreign_or_unbounded_failure_evidence_fails_closed_without_accepting_success() {
        let temp = Temporary::new();
        let snapshot = fixture();
        let mut update = Update {
            request_id: "test".into(),
            configuration: None,
            charts_enabled: None,
            snapshot: Some(Arc::new(snapshot.clone())),
            final_result: None,
            final_result_sha256: None,
            error: None,
            failure_recorded: false,
            exited: false,
            exit_code: None,
            selected_day: None,
            day_chart: None,
            day_error: None,
            exports: Default::default(),
        };
        apply_failure_evidence(&mut update, &temp.0, &snapshot.identity);
        assert!(!update.failure_recorded);
        let mut foreign = snapshot.identity.clone();
        foreign.run_id = uuid::Uuid::new_v4().to_string();
        fs::write(temp.0.join("failure.json"), serde_json::to_vec(&serde_json::json!({"identity":foreign,"status":"Failed","rows":0,"error":"x","errorType":"X"})).unwrap()).unwrap();
        apply_failure_evidence(&mut update, &temp.0, &snapshot.identity);
        assert!(update.failure_recorded);
        assert!(update.error.as_ref().unwrap().contains("foreign identity"));
        fs::write(temp.0.join("failure.json"), vec![b'x'; 65537]).unwrap();
        apply_failure_evidence(&mut update, &temp.0, &snapshot.identity);
        assert!(update.failure_recorded);
        assert!(update.error.unwrap().contains("bounded size"));
    }
    #[test]
    fn application_configuration_is_refused_before_any_observation_starts() {
        let temp = Temporary::new();
        fs::write(
            temp.0.join("configuration.json"),
            br#"{"version":1,"mode":"Backtesting","controlTokenPath":"not-a-research-file"}"#,
        )
        .unwrap();
        assert!(
            Worker::observe(temp.0.to_str().unwrap(), eframe::egui::Context::default()).is_err()
        );
        assert!(!temp.0.join("stop.request").exists());
    }
    #[test]
    fn research_environment_never_inherits_application_or_provider_capabilities() {
        let values = [
            ("PATH", "runtime"),
            ("TEMP", "temporary"),
            ("NATS_URL", "secret"),
            ("POSTGRES_PASSWORD", "secret"),
            ("IFM_BACKTEST_CONTROL_TOKEN_FILE", "secret"),
            ("DATABENTO_API_KEY", "secret"),
        ]
        .into_iter()
        .map(|(key, value)| (key.into(), value.into()));
        let safe = sanitized_environment(values);
        assert_eq!(safe.len(), 2);
        assert!(safe.iter().all(|(key, _)| key == "PATH" || key == "TEMP"));
    }
}
