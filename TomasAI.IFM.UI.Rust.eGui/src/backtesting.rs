//! Isolated Backtesting control workspace. Network work stays on a bounded
//! background worker; rendering never starts a run or computes trading results.
use eframe::egui;
use serde::{Deserialize, Serialize};
use std::{
    io::{Read, Write},
    net::{SocketAddr, TcpStream},
    path::Path,
    sync::mpsc,
    time::Duration,
};
pub mod charts;
pub mod delivery;
pub mod financial_review;
pub mod observation;
pub mod results;

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(default, rename_all = "camelCase")]
pub struct RunReceipt {
    pub run_id: String,
    pub generation: i64,
    pub revision: i64,
    pub operation_id: String,
    pub stage: String,
    pub request_sha256: String,
    pub target_registry_sha256: String,
    pub evidence_sha256: String,
    pub detail: String,
    pub accepted_at_utc: String,
    pub updated_at_utc: String,
    pub is_terminal: bool,
}
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(default, rename_all = "camelCase")]
pub struct ControlStatus {
    pub mode: String,
    pub bootstrap_ready: bool,
    pub can_start: bool,
    pub can_stop: bool,
    pub unavailable_reason: Option<String>,
    pub current_run: Option<RunReceipt>,
    pub active_run: Option<RunReceipt>,
    pub worker: Option<WorkerEndpoint>,
    pub worker_discovery_error: Option<String>,
}
#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct WorkerEndpoint {
    pub run_id: String,
    pub generation: i64,
    pub base_url: String,
    pub capability_file: String,
}
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(default, rename_all = "camelCase")]
pub struct InputChoice {
    pub name: String,
    pub source_manifest_sha256: String,
    pub strategy_preset_sha256: String,
    pub first_date: String,
    pub last_date: String,
    pub effective_settings: Option<serde_json::Value>,
}
/// Authoritative current-run configuration; never taken from the editable next-run draft.
#[derive(Debug)]
pub struct ActiveRunInput<'a> {
    pub run_id: &'a str,
    pub generation: i64,
    pub choice_name: Option<&'a str>,
    pub start_date: &'a str,
    pub end_date_inclusive: &'a str,
    pub initial_capital_usd: &'a serde_json::Value,
    pub source_manifest_sha256: &'a str,
    pub strategy_preset_sha256: &'a str,
    pub effective_settings: &'a serde_json::Value,
}
#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct StartInput {
    pub operation_id: String,
    pub start_date: String,
    pub end_date_inclusive: String,
    pub initial_capital_usd: String,
    pub source_manifest_sha256: String,
    pub strategy_preset_sha256: String,
}
#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct StopInput {
    pub run_id: String,
    pub generation: i64,
    pub expected_revision: i64,
    pub operation_id: String,
}
pub enum Command {
    Start(StartInput),
    Stop(StopInput),
    MoreStrategy,
    Workflow(String, i64),
    ChartDate(String),
    Refresh,
    Shutdown,
}
pub enum Publication {
    Status(u64, ControlStatus),
    Inputs(Vec<InputChoice>),
    Outcome(String, Result<RunReceipt, String>),
    Output(String, i64, serde_json::Value),
    Readonly(String, i64, serde_json::Value),
    Charts(
        String,
        i64,
        Option<String>,
        std::sync::Arc<charts::ChartPage>,
    ),
    ChartError(String, i64, Option<String>, String),
    ProjectionError(String),
    Error(String),
}

/// Capability is never formatted, embedded in a URL, or returned in errors.
#[derive(Clone)]
pub struct ControlClient {
    address: SocketAddr,
    token: String,
    run_fence: Option<(String, i64)>,
}
impl ControlClient {
    pub fn new(base_url: &str, token: String) -> Result<Self, String> {
        let authority = base_url
            .strip_prefix("http://")
            .ok_or("Backtesting requires a loopback HTTP endpoint.")?;
        let authority = authority.strip_suffix('/').unwrap_or(authority);
        // Kestrel publishes localhost for the real child endpoint. Resolve only
        // that exact name to a fixed loopback address; never perform DNS here.
        let address: SocketAddr = if let Some((_, port)) = authority
            .rsplit_once(':')
            .filter(|(host, _)| host.eq_ignore_ascii_case("localhost"))
        {
            if port.is_empty() || !port.bytes().all(|byte| byte.is_ascii_digit()) {
                return Err("Invalid Backtesting loopback endpoint.".into());
            }
            let port = port
                .parse::<u16>()
                .ok()
                .filter(|port| *port != 0)
                .ok_or("Invalid Backtesting loopback endpoint.")?;
            SocketAddr::from(([127, 0, 0, 1], port))
        } else {
            authority
                .parse()
                .map_err(|_| "Invalid Backtesting loopback endpoint.")?
        };
        if !address.ip().is_loopback()
            || address.port() == 0
            || token.len() != 64
            || !token
                .bytes()
                .all(|c| c.is_ascii_digit() || (b'a'..=b'f').contains(&c))
        {
            return Err("Invalid Backtesting loopback capability.".into());
        }
        Ok(Self {
            address,
            token,
            run_fence: None,
        })
    }
    pub fn for_run(endpoint: &WorkerEndpoint) -> Result<Self, String> {
        if uuid::Uuid::parse_str(&endpoint.run_id).is_err()
            || endpoint.generation <= 0
            || !Path::new(&endpoint.capability_file).is_absolute()
        {
            return Err("Invalid current-run observer identity.".into());
        }
        if std::fs::metadata(&endpoint.capability_file)
            .map_err(|_| "Run observer capability is unavailable.")?
            .len()
            > 128
        {
            return Err("Invalid run observer capability file.".into());
        }
        let token = std::fs::read_to_string(&endpoint.capability_file)
            .map_err(|_| "Cannot read the current run observer capability.")?;
        let mut client = Self::new(&endpoint.base_url, token.trim().into())?;
        client.run_fence = Some((endpoint.run_id.clone(), endpoint.generation));
        Ok(client)
    }
    /// Narrows the controller capability to one run's GET-only charts and Results.
    pub fn for_retained(&self, id: &str, generation: i64) -> Result<Self, String> {
        if uuid::Uuid::parse_str(id).is_err() || generation <= 0 {
            return Err("Invalid retained chart identity.".into());
        }
        let mut scoped = self.clone();
        scoped.run_fence = Some((id.into(), generation));
        Ok(scoped)
    }
    pub fn from_environment() -> Result<Self, String> {
        let endpoint = std::env::var("IFM_BACKTEST_CONTROL_URL")
            .map_err(|_| "Launch the Backtesting profile to connect its isolated controller.")?;
        let path = std::env::var("IFM_BACKTEST_CONTROL_TOKEN_FILE")
            .map_err(|_| "Backtesting control capability file is missing.")?;
        if !Path::new(&path).is_absolute() {
            return Err("Backtesting capability path must be absolute.".into());
        }
        if std::fs::metadata(&path)
            .map_err(|_| "Cannot inspect the private Backtesting control capability.")?
            .len()
            > 128
        {
            return Err("Invalid Backtesting control capability file.".into());
        }
        let token = std::fs::read_to_string(path)
            .map_err(|_| "Cannot read the private Backtesting control capability.")?;
        Self::new(&endpoint, token.trim().into())
    }
    pub fn request(
        &self,
        method: &str,
        route: &str,
        body: Option<&serde_json::Value>,
    ) -> Result<serde_json::Value, String> {
        if !matches!(method, "GET" | "POST")
            || !route.starts_with("/api/backtesting/")
            || route.contains(['\r', '\n'])
        {
            return Err("Invalid Backtesting control request.".into());
        }
        let path = route.split('?').next().unwrap_or(route);
        let retained = self.run_fence.as_ref().is_some_and(|(id, _)| {
            path == format!("/api/backtesting/runs/{id}/charts") || results::route_allowed(id, path)
        });
        let readable = retained
            || path == "/api/backtesting/run/publications"
            || path == "/api/backtesting/run/charts"
            || path
                .strip_prefix("/api/backtesting/run/workflows/")
                .is_some_and(|id| uuid::Uuid::parse_str(id).is_ok());
        if self.run_fence.is_some() && (method != "GET" || !readable) {
            return Err("The run observer capability cannot submit commands.".into());
        }
        let payload = body
            .map(serde_json::to_vec)
            .transpose()
            .map_err(|_| "Invalid Backtesting input.")?
            .unwrap_or_default();
        let mut stream = TcpStream::connect_timeout(&self.address, Duration::from_secs(2))
            .map_err(
                |_| "Backtesting controller is unavailable; no Development fallback was attempted.",
            )?;
        stream
            .set_read_timeout(Some(Duration::from_secs(if method == "POST" {
                125
            } else {
                5
            })))
            .map_err(|_| "Cannot set control deadline.")?;
        stream
            .set_write_timeout(Some(Duration::from_secs(5)))
            .map_err(|_| "Cannot set control deadline.")?;
        let fence = self
            .run_fence
            .as_ref()
            .map(|(run, generation)| {
                format!(
                    "X-IFM-Backtesting-Run: {run}\r\nX-IFM-Backtesting-Generation: {generation}\r\n"
                )
            })
            .unwrap_or_default();
        let header = format!(
            "{method} {route} HTTP/1.1\r\nHost: {}\r\nAuthorization: Bearer {}\r\n{fence}Content-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n",
            self.address,
            self.token,
            payload.len()
        );
        stream
            .write_all(header.as_bytes())
            .and_then(|_| stream.write_all(&payload))
            .map_err(
                |_| "Backtesting request delivery is uncertain; retain the same operation ID.",
            )?;
        let mut response = Vec::new();
        stream.take(2*1024*1024+1).read_to_end(&mut response).map_err(|_|"Backtesting response is unavailable; reconcile the same operation ID before retrying.")?;
        decode_response(&response)
    }
}
pub fn decode_response(response: &[u8]) -> Result<serde_json::Value, String> {
    if response.len() > 2 * 1024 * 1024 {
        return Err("Backtesting response exceeds the bounded control limit.".into());
    }
    let split = response
        .windows(4)
        .position(|v| v == b"\r\n\r\n")
        .ok_or("Invalid control response framing.")?;
    let header =
        std::str::from_utf8(&response[..split]).map_err(|_| "Invalid control response header.")?;
    let code = header
        .lines()
        .next()
        .and_then(|v| v.split_whitespace().nth(1))
        .and_then(|v| v.parse::<u16>().ok())
        .ok_or("Invalid control response status.")?;
    let raw = &response[split + 4..];
    let mut decoded = Vec::new();
    let body = if header
        .lines()
        .any(|h| h.eq_ignore_ascii_case("transfer-encoding: chunked"))
    {
        let mut rest = raw;
        loop {
            let line = rest
                .windows(2)
                .position(|v| v == b"\r\n")
                .ok_or("Incomplete control response chunk.")?;
            let size = usize::from_str_radix(
                std::str::from_utf8(&rest[..line])
                    .map_err(|_| "Invalid control chunk size.")?
                    .split(';')
                    .next()
                    .unwrap(),
                16,
            )
            .map_err(|_| "Invalid control chunk size.")?;
            rest = &rest[line + 2..];
            if size == 0 {
                break;
            }
            if size > rest.len().saturating_sub(2) || rest.get(size..size + 2) != Some(b"\r\n") {
                return Err("Incomplete control response body.".into());
            }
            decoded.extend_from_slice(&rest[..size]);
            rest = &rest[size + 2..];
        }
        decoded.as_slice()
    } else {
        raw
    };
    let value: serde_json::Value =
        serde_json::from_slice(body).map_err(|_| "Invalid control response JSON.")?;
    if !(200..300).contains(&code) {
        let reason = value
            .get("reason")
            .or_else(|| value.get("code"))
            .and_then(|v| v.as_str())
            .unwrap_or("Backtesting controller rejected the request.");
        return Err(format!("HTTP {code}: {reason}"));
    }
    Ok(value)
}
fn operation_id() -> String {
    uuid::Uuid::new_v4().to_string()
}
pub fn run_control_worker(
    client: ControlClient,
    commands: mpsc::Receiver<Command>,
    publications: mpsc::SyncSender<Publication>,
    repaint: impl Fn(),
) {
    let mut publications = delivery::NonblockingPublications::new(publications);
    let mut cadence = delivery::PollCadence::new(std::time::Instant::now());
    let mut sequence = 0;
    let mut load_inputs = true;
    let mut last_output = None;
    let mut cache = observation::ObservationCache::default();
    let mut more = false;
    let mut selected: Option<(String, i64)> = None;
    let mut observer_identity = None;
    let mut chart_cursor: Option<String> = None;
    let mut chart_date: Option<String> = None;
    let mut chart_cache = charts::ChartCache::default();
    loop {
        let pending_display = publications.pending_count() != 0;
        if publications.flush().is_err() {
            break;
        }
        if pending_display {
            repaint();
        }
        // Display delivery must progress between network polls. Otherwise a
        // fast status response can repeatedly occupy the sole slot while its
        // replacement starves queued charts/diagnostics indefinitely.
        let mut wait = cadence.remaining(std::time::Instant::now());
        if publications.pending_count() != 0 {
            wait = wait.min(delivery::DISPLAY_FLUSH_INTERVAL);
        }
        let command = commands.recv_timeout(wait);
        match command {
            Ok(Command::Shutdown) | Err(mpsc::RecvTimeoutError::Disconnected) => break,
            Ok(Command::Start(input)) => {
                let operation = input.operation_id.clone();
                let outcome = start_body(&input)
                    .and_then(|v| client.request("POST", "/api/backtesting/start", Some(&v)))
                    .and_then(|v| {
                        serde_json::from_value(v).map_err(|_| "Invalid start receipt.".into())
                    });
                if publications
                    .send(Publication::Outcome(operation, outcome))
                    .is_err()
                {
                    break;
                }
            }
            Ok(Command::Stop(input)) => {
                let operation = input.operation_id.clone();
                let outcome = serde_json::to_value(input)
                    .map_err(|_| "Invalid stop input.".into())
                    .and_then(|v| client.request("POST", "/api/backtesting/stop", Some(&v)))
                    .and_then(|v| {
                        serde_json::from_value(v).map_err(|_| "Invalid stop receipt.".into())
                    });
                if publications
                    .send(Publication::Outcome(operation, outcome))
                    .is_err()
                {
                    break;
                }
            }
            Ok(Command::Refresh) => load_inputs = true,
            Ok(Command::MoreStrategy) => more = true,
            Ok(Command::Workflow(id, revision)) => {
                cache.select(&id);
                selected = Some((id, revision));
            }
            Ok(Command::ChartDate(date)) => {
                chart_date = (!date.is_empty()).then_some(date);
                chart_cursor = None;
                chart_cache = Default::default();
            }
            Err(mpsc::RecvTimeoutError::Timeout) => {}
        }
        repaint();
        if !cadence.take(std::time::Instant::now()) {
            continue;
        }
        sequence += 1;
        match client
            .request("GET", "/api/backtesting/status", None)
            .and_then(|v| {
                serde_json::from_value::<ControlStatus>(v)
                    .map_err(|_| "Invalid controller status.".into())
            }) {
            Ok(status) => {
                if status.mode != "Backtesting" {
                    let _ = publications.send(Publication::Error(
                        "Controller did not identify the Backtesting environment.".into(),
                    ));
                    repaint();
                    continue;
                }
                if status.bootstrap_ready && load_inputs {
                    match client
                        .request("GET", "/api/backtesting/inputs", None)
                        .and_then(|v| {
                            serde_json::from_value(v).map_err(|_| "Invalid input catalog.".into())
                        }) {
                        Ok(inputs) => {
                            if publications.send(Publication::Inputs(inputs)).is_err() {
                                break;
                            }
                            load_inputs = false;
                        }
                        Err(error) => {
                            let _ = publications.send(Publication::Error(error));
                        }
                    }
                }
                let output = status.current_run.clone();
                let retained = output.as_ref().filter(|run| run.is_terminal).cloned();
                let observer = status.worker.clone();
                if publications
                    .send(Publication::Status(sequence, status))
                    .is_err()
                {
                    break;
                }
                if let Some(run) = output {
                    let key = (run.run_id.clone(), run.generation, run.revision);
                    if last_output.as_ref() != Some(&key) {
                        match client.request(
                            "GET",
                            &format!("/api/backtesting/runs/{}/output", run.run_id),
                            None,
                        ) {
                            Ok(value) => {
                                if publications
                                    .send(Publication::Output(run.run_id, run.generation, value))
                                    .is_err()
                                {
                                    break;
                                }
                                last_output = Some(key);
                            }
                            Err(error) => {
                                let _ = publications.send(Publication::ProjectionError(error));
                            }
                        }
                    }
                }
                if let Some(endpoint) = observer {
                    let identity = (endpoint.run_id.clone(), endpoint.generation);
                    if observer_identity.as_ref() != Some(&identity) {
                        selected = None;
                        more = false;
                        chart_cursor = None;
                        chart_date = None;
                        observer_identity = Some(identity.clone());
                    }
                    cache.bind(&endpoint.run_id, endpoint.generation);
                    chart_cache.bind(&endpoint.run_id, endpoint.generation);
                    let outcome = ControlClient::for_run(&endpoint).and_then(|observer| {
                        if let Some((id, revision)) = &selected {
                            let detail = observer.request(
                                "GET",
                                &format!("/api/backtesting/run/workflows/{id}"),
                                None,
                            )?;
                            cache.details(id, *revision, detail)?;
                        }
                        let append = more && cache.cursor.is_some();
                        let route = if append {
                            observation::cursor_route(cache.cursor.as_ref().unwrap())?
                        } else {
                            "/api/backtesting/run/publications".into()
                        };
                        more = false;
                        cache.merge(observer.request("GET", &route, None)?, append)
                    });
                    let value = match outcome {
                        Ok(value) => Publication::Readonly(
                            endpoint.run_id.clone(),
                            endpoint.generation,
                            value,
                        ),
                        Err(error) => Publication::ProjectionError(error),
                    };
                    if publications.send(value).is_err() {
                        break;
                    }
                    let result = ControlClient::for_run(&endpoint).and_then(|observer| {
                        observer.request(
                            "GET",
                            &charts::route(chart_cursor.as_deref(), chart_date.as_deref())?,
                            None,
                        )
                    });
                    if publish_charts(
                        result,
                        endpoint.run_id,
                        endpoint.generation,
                        chart_date.as_deref(),
                        &mut chart_cache,
                        &mut chart_cursor,
                        &mut publications,
                    )
                    .is_err()
                    {
                        break;
                    }
                } else if let Some(run) = retained {
                    let identity = (run.run_id.clone(), run.generation);
                    if observer_identity.as_ref() != Some(&identity) {
                        chart_cursor = None;
                        chart_date = None;
                        observer_identity = Some(identity);
                    }
                    chart_cache.bind(&run.run_id, run.generation);
                    let result =
                        client
                            .for_retained(&run.run_id, run.generation)
                            .and_then(|observer| {
                                observer.request(
                                    "GET",
                                    &charts::retained_route(
                                        &run.run_id,
                                        chart_cursor.as_deref(),
                                        chart_date.as_deref(),
                                    )?,
                                    None,
                                )
                            });
                    if publish_charts(
                        result,
                        run.run_id,
                        run.generation,
                        chart_date.as_deref(),
                        &mut chart_cache,
                        &mut chart_cursor,
                        &mut publications,
                    )
                    .is_err()
                    {
                        break;
                    }
                }
            }
            Err(error) => {
                if publications.send(Publication::Error(error)).is_err() {
                    break;
                }
            }
        }
        repaint();
    }
}
fn publish_charts(
    result: Result<serde_json::Value, String>,
    id: String,
    generation: i64,
    date: Option<&str>,
    cache: &mut charts::ChartCache,
    cursor: &mut Option<String>,
    publications: &mut delivery::NonblockingPublications,
) -> Result<(), ()> {
    match result {
        Ok(value) => match cache.merge(value) {
            Ok(()) => {
                *cursor = cache.cursor().map(str::to_owned);
                match &cache.page {
                    Some(value) => publications.send(Publication::Charts(
                        id,
                        generation,
                        date.map(str::to_owned),
                        value.clone(),
                    )),
                    None => publications.send(Publication::ChartError(
                        id,
                        generation,
                        date.map(str::to_owned),
                        "Bounded chart display snapshot is unavailable.".into(),
                    )),
                }
            }
            Err(error) => publications.send(Publication::ChartError(
                id,
                generation,
                date.map(str::to_owned),
                error,
            )),
        },
        Err(error) => {
            if error == "HTTP 409: BACKTEST.CHARTS.CURSOR_FENCED" {
                *cursor = None;
            }
            publications.send(Publication::ChartError(
                id,
                generation,
                date.map(str::to_owned),
                error,
            ))
        }
    }
}

#[derive(Default)]
pub struct Workspace {
    pub visible: bool,
    pub status: ControlStatus,
    pub choices: Vec<InputChoice>,
    pub selected: usize,
    pub start_date: String,
    pub end_date: String,
    pub initial_capital: String,
    pub error: String,
    pub pending: Option<String>,
    pub last_sequence: u64,
    pub output: bool,
    pub retry_start: Option<StartInput>,
    pub retry_stop: Option<StopInput>,
    pub result: Option<serde_json::Value>,
    pub readonly: Option<serde_json::Value>,
    pub readonly_sequence: u64,
    pub start_predecessor: Option<(String, i64)>,
    pub projection_error: String,
    pub transport_error: bool,
    pub charts: charts::ChartCache,
    pub chart_error: String,
    pub results: results::ResultsWorkspace,
    pub results_tab: bool,
}
impl Workspace {
    /// Controller lifecycle text for the isolated mode. No managed Development
    /// bridge exists here; a missing run worker is an ordinary explicit state.
    pub fn shell_status(&self) -> String {
        if self.transport_error {
            return format!("Backtesting controller unavailable: {}", self.error);
        }
        if self.status.mode != "Backtesting" {
            return if self.error.is_empty() {
                "Connecting to Backtesting controller...".into()
            } else {
                format!("Backtesting configuration unavailable: {}", self.error)
            };
        }
        if let Some(run) = &self.status.current_run {
            return if self.status.worker.is_none() && !run.is_terminal {
                format!("Backtesting {} — waiting for this run's worker", run.stage)
            } else {
                format!("Backtesting {}", run.stage)
            };
        }
        if self.status.bootstrap_ready {
            "Backtesting ready — no run started".into()
        } else {
            "Backtesting bootstrap is preparing...".into()
        }
    }
    pub fn active(&self) -> bool {
        self.status
            .active_run
            .as_ref()
            .or(self.status.current_run.as_ref())
            .is_some_and(|r| !r.is_terminal)
            || self.retry_start.is_some()
    }
    /// Only the controller's exact active run/generation can describe the running inputs.
    /// The separate next-run fields intentionally survive an externally started run unchanged.
    pub fn active_run_input(&self) -> Option<ActiveRunInput<'_>> {
        let run = self
            .status
            .active_run
            .as_ref()
            .or(self.status.current_run.as_ref())
            .filter(|run| !run.is_terminal)?;
        let result = self.result.as_ref()?;
        if result["run"]["runId"].as_str() != Some(run.run_id.as_str())
            || result["run"]["generation"].as_i64() != Some(run.generation)
        {
            return None;
        }
        let input = &result["effectiveInput"];
        let source = input["sourceManifestSha256"].as_str()?;
        let preset = input["strategyPresetSha256"].as_str()?;
        let hash =
            |value: &str| value.len() == 64 && value.bytes().all(|byte| byte.is_ascii_hexdigit());
        if !hash(source) || !hash(preset) || !input["initialCapitalUsd"].is_number() {
            return None;
        }
        let first = input["startDate"].as_str()?;
        let last = input["endDateInclusive"].as_str()?;
        let start = chrono::NaiveDate::parse_from_str(first, "%Y-%m-%d").ok()?;
        let end = chrono::NaiveDate::parse_from_str(last, "%Y-%m-%d").ok()?;
        if start > end {
            return None;
        }
        let choice = self.choices.iter().find(|choice| {
            choice.source_manifest_sha256 == source && choice.strategy_preset_sha256 == preset
        });
        Some(ActiveRunInput {
            run_id: &run.run_id,
            generation: run.generation,
            choice_name: choice.map(|choice| choice.name.as_str()),
            start_date: first,
            end_date_inclusive: last,
            initial_capital_usd: &input["initialCapitalUsd"],
            source_manifest_sha256: source,
            strategy_preset_sha256: preset,
            effective_settings: &result["effectiveSettings"],
        })
    }
    pub fn apply(&mut self, publication: Publication) {
        match publication {
            Publication::Status(sequence, status) => {
                if sequence <= self.last_sequence {
                    return;
                }
                self.last_sequence = sequence;
                if self.transport_error {
                    self.error.clear();
                    self.transport_error = false;
                }
                let pending_start = self
                    .retry_start
                    .as_ref()
                    .map(|input| input.operation_id.as_str())
                    .or(self.pending.as_deref());
                if status
                    .current_run
                    .as_ref()
                    .is_some_and(|run| Some(run.operation_id.as_str()) == pending_start)
                {
                    self.pending = None;
                    self.retry_start = None;
                    self.start_predecessor = None;
                    self.error.clear();
                }
                if let Some(stop) = &self.retry_stop {
                    if status.current_run.as_ref().is_some_and(|run| {
                        run.run_id == stop.run_id
                            && run.generation == stop.generation
                            && (run.is_terminal || run.stage == "Stopping")
                    }) {
                        self.pending = None;
                        self.retry_stop = None;
                        self.error.clear();
                    }
                }
                if self
                    .status
                    .current_run
                    .as_ref()
                    .map(|run| (&run.run_id, run.generation))
                    != status
                        .current_run
                        .as_ref()
                        .map(|run| (&run.run_id, run.generation))
                {
                    self.result = None;
                    self.readonly = None;
                    self.readonly_sequence = 0;
                    self.retry_stop = None;
                    self.projection_error.clear();
                    self.charts = Default::default();
                    self.chart_error.clear();
                }
                if let Some(run) = &status.current_run {
                    self.charts.bind(&run.run_id, run.generation);
                    self.results.bind(&run.run_id, run.generation);
                }
                if status.worker.is_none() {
                    self.readonly = None;
                    self.readonly_sequence = 0;
                }
                self.status = status;
                if self
                    .status
                    .current_run
                    .as_ref()
                    .is_some_and(|run| run.is_terminal)
                {
                    self.retry_stop = None;
                }
            }
            Publication::Inputs(choices) => {
                self.choices = choices;
                self.selected = self.selected.min(self.choices.len().saturating_sub(1));
                if let Some(choice) = self.choices.get(self.selected) {
                    if self.start_date.is_empty() {
                        self.start_date = choice.first_date.clone();
                    }
                    if self.end_date.is_empty() {
                        self.end_date = choice.last_date.clone();
                    }
                }
            }
            Publication::Outcome(operation, result) => {
                if self.pending.as_deref() != Some(&operation) {
                    return;
                }
                match result {
                    Ok(receipt) => {
                        let same = self.status.current_run.as_ref().is_none_or(|r| {
                            r.run_id == receipt.run_id
                                && r.generation == receipt.generation
                                && r.revision <= receipt.revision
                        }) || self
                            .retry_start
                            .as_ref()
                            .is_some_and(|input| input.operation_id == receipt.operation_id)
                            && self.status.current_run.as_ref().is_none_or(|run| {
                                run.is_terminal
                                    && self.start_predecessor.as_ref()
                                        == Some(&(run.run_id.clone(), run.generation))
                            });
                        if same {
                            self.status.current_run = Some(receipt);
                        }
                        self.pending = None;
                        self.retry_start = None;
                        self.retry_stop = None;
                        self.start_predecessor = None;
                        self.error.clear();
                        self.output = true;
                    }
                    Err(error) => {
                        self.transport_error = false;
                        if error.starts_with("HTTP 400:")
                            || error.starts_with("HTTP 422:")
                            || error.starts_with("Enter starting capital")
                        {
                            self.retry_start = None;
                            self.start_predecessor = None;
                        }
                        if error == "HTTP 409: BACKTEST.STOP.REVISION_CONFLICT" {
                            self.retry_stop = None;
                        }
                        self.error = error;
                        self.pending = None;
                    }
                }
            }
            Publication::Error(error) => {
                self.error = error;
                self.transport_error = true;
                self.status.can_start = false;
                self.status.can_stop = false;
            }
            Publication::Output(id, generation, value) => {
                if self
                    .status
                    .current_run
                    .as_ref()
                    .is_some_and(|run| run.run_id == id && run.generation == generation)
                    && value["run"]["runId"].as_str() == Some(&id)
                    && value["run"]["generation"].as_i64() == Some(generation)
                {
                    self.result = Some(value);
                    self.projection_error.clear();
                }
            }
            Publication::Readonly(id, generation, value) => {
                if self
                    .status
                    .current_run
                    .as_ref()
                    .is_some_and(|run| run.run_id == id && run.generation == generation)
                    && self.status.worker.as_ref().is_some_and(|worker| {
                        worker.run_id == id && worker.generation == generation
                    })
                    && value["runId"].as_str() == Some(&id)
                    && value["generation"].as_i64() == Some(generation)
                {
                    self.readonly = Some(value);
                    self.readonly_sequence += 1;
                    self.projection_error.clear();
                }
            }
            Publication::ProjectionError(error) => self.projection_error = error,
            Publication::Charts(id, generation, date, value) => {
                if self
                    .status
                    .current_run
                    .as_ref()
                    .is_some_and(|run| run.run_id == id && run.generation == generation)
                    && date.as_deref().unwrap_or("") == self.charts.selected_date
                {
                    match self.charts.apply_snapshot(value) {
                        Ok(()) => self.chart_error.clear(),
                        Err(error) => self.chart_error = error,
                    }
                }
            }
            Publication::ChartError(id, generation, date, error) => {
                if self
                    .status
                    .current_run
                    .as_ref()
                    .is_some_and(|run| run.run_id == id && run.generation == generation)
                    && date.as_deref().unwrap_or("") == self.charts.selected_date
                {
                    self.chart_error = error;
                }
            }
        }
    }
    pub fn draw(&mut self, ui: &mut egui::Ui) -> Option<Command> {
        let mut action = None;
        if !self.error.is_empty() {
            ui.colored_label(egui::Color32::LIGHT_RED, &self.error);
        }
        if !self.projection_error.is_empty() {
            ui.colored_label(egui::Color32::LIGHT_RED, &self.projection_error);
        }
        if !self.chart_error.is_empty() {
            ui.colored_label(egui::Color32::LIGHT_RED, &self.chart_error);
        }
        if let Some(reason) = &self.status.unavailable_reason {
            ui.label(reason);
        }
        if let Some(reason) = &self.status.worker_discovery_error {
            ui.colored_label(egui::Color32::LIGHT_RED, reason);
        }
        // Both panes remain in the existing center workspace. Resizing this
        // divider never changes the application's surrounding shell splitters.
        egui::TopBottomPanel::top("backtesting-input-pane").resizable(true)
            .default_height(270.0).min_height(160.0).show_inside(ui,|ui|{
                ui.strong("Input");
                egui::ScrollArea::vertical().id_salt("backtesting-input-scroll").show(ui,|ui|{
            ui.label("Every Start replaces prior mutable Backtesting state. Development history is preserved.");
            ui.label("ES / Daily • one contract • emulator only • local historical data");
            let locked=self.active()||self.pending.is_some();
            if self.active() {
                ui.label("Current run configuration • read-only controller evidence");
                if let Some(input)=self.active_run_input() {
                    egui::Grid::new("backtesting-active-input").spacing([20.0,8.0]).show(ui,|ui|{
                        for (label,value) in [("Run",input.run_id.to_owned()),("Generation",input.generation.to_string()),
                            ("Frozen source / strategy preset",input.choice_name.unwrap_or("Unlisted frozen input; exact hashes below").to_owned()),
                            ("First date (YYYY-MM-DD)",input.start_date.to_owned()),("Last date (YYYY-MM-DD)",input.end_date_inclusive.to_owned()),
                            ("Starting capital (USD)",input.initial_capital_usd.to_string()),
                            ("Source SHA-256",input.source_manifest_sha256.to_owned()),("Preset SHA-256",input.strategy_preset_sha256.to_owned())] {
                            ui.label(label);ui.label(value);ui.end_row();
                        }
                    });
                    egui::CollapsingHeader::new("Current run frozen settings").show(ui,|ui|{
                        if input.effective_settings.is_null(){ui.label("Not published for this run.");}
                        else{ui.monospace(serde_json::to_string_pretty(input.effective_settings).unwrap_or_default());}
                    });
                }else{ui.label("Waiting for this run's authoritative input; the next-run draft is not its configuration.");}
            }else{
                ui.label("Next run draft");
            ui.add_enabled_ui(!locked,|ui|{
                egui::Grid::new("backtesting-input").spacing([20.0,8.0]).show(ui,|ui|{
                    ui.label("Frozen source / strategy preset");
                    egui::ComboBox::from_id_salt("backtesting-preset").selected_text(self.choices.get(self.selected).map(|c|c.name.as_str()).unwrap_or("No qualified local inputs"))
                        .show_ui(ui,|ui|{for (index,choice) in self.choices.iter().enumerate(){ui.selectable_value(&mut self.selected,index,&choice.name);}});ui.end_row();
                    ui.label("First date (YYYY-MM-DD)");date_input(ui,&mut self.start_date,"backtesting-first-date",self.choices.get(self.selected).map(|choice|choice.first_date.as_str()));ui.end_row();
                    ui.label("Last date (YYYY-MM-DD)");date_input(ui,&mut self.end_date,"backtesting-last-date",self.choices.get(self.selected).map(|choice|choice.last_date.as_str()));ui.end_row();
                    ui.label("Starting capital (USD)");ui.text_edit_singleline(&mut self.initial_capital);ui.end_row();
                });
            });
            if let Some(choice)=self.choices.get(self.selected){
                ui.label(format!("Available: {} through {}",choice.first_date,choice.last_date));
                if let Some(settings)=&choice.effective_settings {egui::CollapsingHeader::new("Effective frozen settings").show(ui,|ui|{ui.monospace(serde_json::to_string_pretty(settings).unwrap_or_default());});}
            }
            }
        ui.add_space(12.0);
        ui.horizontal(|ui|{
            ui.add_space((ui.available_width()-220.0-ui.spacing().item_spacing.x).max(0.0)/2.0);
            let retry=self.retry_start.is_some();
            let dates=chrono::NaiveDate::parse_from_str(&self.start_date,"%Y-%m-%d").ok().zip(chrono::NaiveDate::parse_from_str(&self.end_date,"%Y-%m-%d").ok());
            let complete=dates.is_some_and(|(first,last)|first<=last)&&serde_json::from_str::<serde_json::Value>(&self.initial_capital).is_ok_and(|value|value.is_number());
            let can_start=self.pending.is_none()&&(retry||self.status.can_start&&!self.choices.is_empty()&&complete);
            if ui.add_enabled(can_start,egui::Button::new(if retry{"Retry same Start"}else{"Start"}).min_size(egui::vec2(110.0,24.0))).clicked(){
                let input=if let Some(prior)=&self.retry_start{prior.clone()}else{
                    let choice=&self.choices[self.selected];self.start_predecessor=self.status.current_run.as_ref().map(|run|(run.run_id.clone(),run.generation));StartInput{operation_id:operation_id(),start_date:self.start_date.clone(),end_date_inclusive:self.end_date.clone(),initial_capital_usd:self.initial_capital.clone(),source_manifest_sha256:choice.source_manifest_sha256.clone(),strategy_preset_sha256:choice.strategy_preset_sha256.clone()}
                };
                self.pending=Some(input.operation_id.clone());self.retry_start=Some(input.clone());action=Some(Command::Start(input));
            }
            if ui.add_enabled(self.pending.is_none()&&(self.status.can_stop||self.retry_stop.is_some()),egui::Button::new(if self.retry_stop.is_some(){"Retry same Stop"}else{"Stop"}).min_size(egui::vec2(110.0,24.0))).clicked(){
                let input=self.retry_stop.clone().or_else(||self.status.active_run.as_ref().map(|run|StopInput{run_id:run.run_id.clone(),generation:run.generation,expected_revision:run.revision,operation_id:operation_id()}));
                if let Some(input)=input{self.pending=Some(input.operation_id.clone());self.retry_stop=Some(input.clone());action=Some(Command::Stop(input));}
            }
        });
                });
            });
        egui::CentralPanel::default().show_inside(ui,|ui|{
            ui.strong("Output");
            ui.horizontal(|ui|{ui.selectable_value(&mut self.results_tab,false,"Charts and run");ui.selectable_value(&mut self.results_tab,true,"Results");});
            if self.results_tab {
                if let Some(run)=&self.status.current_run{ui.strong(format!("Run state: {}",run.stage));ui.label(&run.detail);ui.small("Published financial results are observations; overall run acceptance is separate.");self.results.bind(&run.run_id,run.generation);egui::ScrollArea::both().id_salt("backtesting-results-scroll").show(ui,|ui|self.results.draw(ui));}else{ui.label("No Backtesting run has been accepted.");}
                return;
            }
            egui::ScrollArea::both().id_salt("backtesting-output-scroll").show(ui,|ui|{
            if let Some(run)=&self.status.current_run {
                if let Some(review)=self.result.as_ref().and_then(|result|financial_review::terminal_review(result,&run.run_id,run.generation)){review.draw(ui,"backtesting-final-financial-review");}
                if let Some(date)=self.charts.draw(ui){self.chart_error.clear();action=Some(Command::ChartDate(date));}
                egui::Grid::new("backtesting-output").spacing([20.0,8.0]).show(ui,|ui|{
                    for (label,value) in [("State",run.stage.clone()),("Run",run.run_id.clone()),("Generation",run.generation.to_string()),("Accepted",run.accepted_at_utc.clone()),("Updated",run.updated_at_utc.clone()),("Evidence",run.evidence_sha256.clone()),("Result",run.detail.clone())]{ui.label(label);ui.label(value);ui.end_row();}
                });
                if let Some(result)=&self.result {
                    for (title,key) in [("Effective input","effectiveInput"),("Effective frozen settings","effectiveSettings"),("Feed and indicator readiness","readiness"),("Financial results","results"),("Recorded completion and financial evidence","completion")] {
                        egui::CollapsingHeader::new(title).default_open(key=="completion").show(ui,|ui|{
                            if result[key].is_null(){ui.label("Not published for this run.");}else{ui.monospace(serde_json::to_string_pretty(&result[key]).unwrap_or_default());}
                        });
                    }
                }else{ui.label("Financial results appear only after the run publishes reconciled ledger evidence.");}
                if let Some(observed)=&self.readonly {
                    egui::CollapsingHeader::new("Read-only run publications").show(ui,|ui|{
                        ui.label(observed["consistency"].as_str().unwrap_or("Observation consistency unavailable."));
                        ui.monospace(serde_json::to_string_pretty(&observed["financial"]).unwrap_or_default());
                        ui.monospace(serde_json::to_string_pretty(&observed["noCoverage"]).unwrap_or_default());
                    });
                }
            }else{ui.label("No Backtesting run has been accepted.");}

            });
        });
        action
    }
}
/// Preserve decimal input as JSON numeric text; no Rust financial arithmetic or
/// implicit capital default is introduced.
pub fn start_body(input: &StartInput) -> Result<serde_json::Value, String> {
    let capital: serde_json::Value = serde_json::from_str(&input.initial_capital_usd)
        .map_err(|_| "Enter starting capital as a USD number.")?;
    if !capital.is_number() {
        return Err("Enter starting capital as a USD number.".into());
    }
    let mut value = serde_json::to_value(input).map_err(|_| "Invalid start input.")?;
    value["initialCapitalUsd"] = capital;
    Ok(value)
}
fn date_input(ui: &mut egui::Ui, text: &mut String, salt: &str, available: Option<&str>) {
    ui.horizontal(|ui| {
        ui.add(egui::TextEdit::singleline(text).desired_width(110.0));
        let seed = chrono::NaiveDate::parse_from_str(text, "%Y-%m-%d")
            .ok()
            .or_else(|| {
                available
                    .and_then(|value| chrono::NaiveDate::parse_from_str(value, "%Y-%m-%d").ok())
            });
        if let Some(mut date) = seed {
            if ui
                .add(crate::date_picker::DatePickerButton::new(&mut date).id_salt(salt))
                .changed()
            {
                *text = date.format("%Y-%m-%d").to_string();
            }
        }
    });
}
