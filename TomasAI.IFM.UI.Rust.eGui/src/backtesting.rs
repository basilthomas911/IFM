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
pub mod application_launcher;
pub mod charts;
pub mod delivery;
pub mod execution_grid;
pub mod financial_review;
pub mod observation;
pub mod process_identity;
pub mod research;
pub mod results;
pub mod resident;
pub mod saved_results;
pub mod editor;
pub mod workspace_mode;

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

/// Bounded original failure and protocol rejection remain separate from financial completion.
pub fn run_failure_diagnostics(run: &RunReceipt, output: &serde_json::Value) -> Vec<(String, String)> {
    if output["run"]["runId"].as_str() != Some(&run.run_id)
        || output["run"]["generation"].as_i64() != Some(run.generation)
        || output["run"]["requestSha256"].as_str() != Some(&run.request_sha256)
        || output["run"]["targetRegistrySha256"].as_str() != Some(&run.target_registry_sha256)
    { return Vec::new(); }
    fn code(value: &serde_json::Value) -> Option<&str> { value.as_str().filter(|s| !s.is_empty() && s.len() <= 128
        && s.bytes().all(|c| c.is_ascii_alphanumeric() || c == b'.' || c == b'_')) }
    let mut rows = Vec::new();
    let failure = &output["failure"];
    if !failure.is_null() {
        let scoped = failure["version"].as_i64() == Some(1)
            && failure["runId"].as_str() == Some(&run.run_id)
            && failure["generation"].as_i64() == Some(run.generation)
            && failure["requestSha256"].as_str() == Some(&run.request_sha256)
            && failure["targetRegistrySha256"].as_str() == Some(&run.target_registry_sha256);
        if let (true, Some(code), Some(detail)) = (scoped, code(&failure["code"]), failure["detail"].as_str().filter(|s| s.chars().count() <= 4096)) {
            rows.push(("Worker failure".into(), format!("{code}\n{detail}")));
        } else {
            rows.push(("Worker failure evidence".into(), "Unavailable: failure identity or bounded payload does not match this run.".into()));
        }
    }
    if let Some(value) = code(&output["failureUnavailable"]["code"]) {
        rows.push(("Worker failure evidence unavailable".into(), value.into()));
    }
    if let Some(value) = code(&output["completionUnavailable"]["code"]) {
        rows.push(("Completion evidence rejected".into(), value.into()));
    }
    rows
}

pub fn draw_run_failure_diagnostics(ui: &mut egui::Ui, run: &RunReceipt, output: &serde_json::Value) {
    for (label, value) in run_failure_diagnostics(run, output) {
        ui.colored_label(egui::Color32::LIGHT_RED, &label);
        egui::CollapsingHeader::new(format!("{label} details")).default_open(true).show(ui, |ui| { ui.label(value); });
    }
}
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(default, rename_all = "camelCase")]
pub struct ControlStatus {
    pub execution_profile: String,
    pub save_state: String,
    pub export_state: String,
    pub session_state: String,
    pub prepared_session_id: Option<String>,
    pub configuration_revision: Option<i64>,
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
    ResultAction(resident::SaveInput, resident::SaveAction),
    SavedCatalog,
    SavedLoad(saved_results::Scope),
    SavedWorkflow(saved_results::Scope,String,String),
    Editor(editor::Request),
    MoreStrategy,
    Workflow(String, i64),
    ResidentWorkflow(String, i64, String, String, i64),
    FinancialEvidence,
    ChartDate(String),
    Refresh,
    Shutdown,
}
pub enum Publication {
    Status(u64, ControlStatus),
    Inputs(Vec<InputChoice>),
    Outcome(String, Result<RunReceipt, String>),
    Output(String, i64, serde_json::Value),
    Resident(resident::Page),
    ResidentDetail(String,i64,serde_json::Value),
    FinancialEvidence(Result<serde_json::Value,String>),
    SaveOutcome(String, Result<serde_json::Value, String>),
    SavedResult(saved_results::Reply),
    EditorCatalog(Result<editor::Reply,String>),
    EditorOutcome(String,Result<editor::Reply,String>),
    Readonly(String, i64, serde_json::Value),
    Charts(
        String,
        i64,
        Option<String>,
        std::sync::Arc<charts::ChartPage>,
    ),
    ChartError(String, i64, Option<String>, String),
    ProjectionError(ProjectionFailure),
    Error(String),
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub enum ProjectionSource { ControllerOutput, LiveWorker }
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ProjectionFailureKind { ConnectionUnavailable, ReadFailure }
#[derive(Clone, Debug)]
pub struct ProjectionFailure {
    pub run_id: String, pub generation: i64, pub source: ProjectionSource,
    pub kind: ProjectionFailureKind, pub error: String,
}
impl ProjectionFailure {
    pub fn read(run_id: String, generation: i64, source: ProjectionSource, error: String) -> Self {
        Self { run_id, generation, source, kind: ProjectionFailureKind::ReadFailure, error }
    }
    fn request(run_id: String, generation: i64, source: ProjectionSource, error: ControlRequestError) -> Self {
        let kind = if matches!(error, ControlRequestError::ConnectionUnavailable { .. }) { ProjectionFailureKind::ConnectionUnavailable } else { ProjectionFailureKind::ReadFailure };
        Self { run_id, generation, source, kind, error: error.message() }
    }
}
enum ControlRequestError { Message(String), ConnectionUnavailable { worker: bool } }
impl From<&str> for ControlRequestError { fn from(value: &str) -> Self { Self::Message(value.into()) } }
impl From<String> for ControlRequestError { fn from(value: String) -> Self { Self::Message(value) } }
impl ControlRequestError {
    fn message(self) -> String { match self {
        Self::Message(error) => error,
        Self::ConnectionUnavailable { worker: true } => "Backtesting run worker endpoint is unavailable; no Development fallback was attempted.".into(),
        Self::ConnectionUnavailable { worker: false } => "Backtesting controller is unavailable; no Development fallback was attempted.".into(),
    } }
}

/// Capability is never formatted, embedded in a URL, or returned in errors.
#[derive(Clone)]
pub struct ControlClient {
    address: SocketAddr,
    token: String,
    run_fence: Option<(String, i64)>,
    stack_owner: Option<String>,
    worker_endpoint: bool,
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
            stack_owner: None,
            worker_endpoint: false,
        })
    }
    pub fn for_stack_owner(&self, owner: &str) -> Result<Self, String> {
        let owner =
            uuid::Uuid::parse_str(owner).map_err(|_| "Invalid Application ownership fence.")?;
        if owner.is_nil() {
            return Err("Application ownership fence cannot be empty.".into());
        }
        let mut client = self.clone();
        client.stack_owner = Some(owner.to_string());
        Ok(client)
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
        client.worker_endpoint = true;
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
        if std::env::var("IFM_BACKTEST_SHELL").as_deref() == Ok("1") {
            return Err(
                "Application observer requires its positively owned controller binding.".into(),
            );
        }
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
        self.request_typed(method, route, body).map_err(ControlRequestError::message)
    }
    fn request_typed(&self, method: &str, route: &str, body: Option<&serde_json::Value>) -> Result<serde_json::Value, ControlRequestError> {
        if !matches!(method, "GET" | "POST")
            || !route.starts_with("/api/backtesting/")
            || route.contains(['\r', '\n'])
        {
            return Err("Invalid Backtesting control request.".into());
        }
        let path = route.split('?').next().unwrap_or(route);
        let retained = self.run_fence.as_ref().is_some_and(|(id, _)| {
            path == format!("/api/backtesting/runs/{id}/charts") || path == format!("/api/backtesting/runs/{id}/display") || results::route_allowed(id, path)
        });
        let saved=self.run_fence.as_ref().is_some_and(|(id,generation)|saved_results::route_allowed(id,*generation,path));
        let readable = retained||saved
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
            .map_err(|_| ControlRequestError::ConnectionUnavailable { worker: self.worker_endpoint })?;
        stream
            .set_read_timeout(Some(control_read_timeout(method, path)))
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
        let owner = self
            .stack_owner
            .as_ref()
            .map(|owner| format!("X-IFM-Backtesting-Stack-Owner: {owner}\r\n"))
            .unwrap_or_default();
        let header = format!(
            "{method} {route} HTTP/1.1\r\nHost: {}\r\nAuthorization: Bearer {}\r\n{fence}{owner}Content-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n",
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
        decode_response(&response).map_err(ControlRequestError::Message)
    }
}
// Export is a cold operation: the server encodes/compresses and verifies the retained
// result before replying. Its bounded client deadline must not cancel that work.
fn control_read_timeout(method:&str,path:&str)->Duration{
    let export=method=="POST"&&path.strip_prefix("/api/backtesting/runs/").is_some_and(|tail|{
        let mut parts=tail.split('/');matches!((parts.next(),parts.next(),parts.next()),(Some(id),Some("export"|"retry-export"),None)if uuid::Uuid::parse_str(id).is_ok())
    });
    Duration::from_secs(if export{600}else if method=="POST"{125}else{5})
}

#[cfg(test)]mod control_deadline_tests{
    use super::*;
    const RUN:&str="79786b06-810f-447e-95c6-a694ddb374d4";
    #[test]fn only_explicit_file_export_has_a_finite_ten_minute_read_budget(){
        for action in ["export","retry-export"]{let path=format!("/api/backtesting/runs/{RUN}/{action}");assert_eq!(control_read_timeout("POST",&path),Duration::from_secs(600));assert_eq!(control_read_timeout("GET",&path),Duration::from_secs(5));}
    }
    #[test]fn ordinary_post_and_get_deadlines_are_unchanged(){
        for path in ["/api/backtesting/start","/api/backtesting/stop","/api/backtesting/configuration/load","/api/backtesting/configuration/save","/api/backtesting/run/save","/api/backtesting/runs/79786b06-810f-447e-95c6-a694ddb374d4/save","/api/backtesting/runs/79786b06-810f-447e-95c6-a694ddb374d4/retry-save"]{assert_eq!(control_read_timeout("POST",path),Duration::from_secs(125));assert_eq!(control_read_timeout("GET",path),Duration::from_secs(5));}
        assert_eq!(control_read_timeout("POST",&format!("/api/backtesting/runs/{RUN}/discard")),Duration::from_secs(125));
    }
    #[test]fn malformed_or_nested_export_paths_cannot_expand_other_deadlines(){
        for path in ["/api/backtesting/runs/not-a-run/export","/api/backtesting/runs//export","/api/backtesting/runs/79786b06-810f-447e-95c6-a694ddb374d4/export/extra","/api/backtesting/runs/79786b06-810f-447e-95c6-a694ddb374d4/export/"]{assert_eq!(control_read_timeout("POST",path),Duration::from_secs(125));}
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
fn editor_request(client:&ControlClient,request:&editor::Request)->Result<editor::Reply,String>{
    let result=client.request(if request.kind==editor::Kind::Catalog{"GET"}else{"POST"},request.kind.route(),request.body.as_ref())?;
    if request.kind==editor::Kind::Impact{return Ok(editor::Reply{result,catalog:None,resident_strategies:None,load_error:None});}
    let mut load_error=None;
    let resident=if request.kind==editor::Kind::RunSubset{Some(result.clone())}else if matches!(request.kind,editor::Kind::Apply|editor::Kind::Prepare){match client.request("POST","/api/backtesting/configuration/load",None){Ok(v)=>Some(v),Err(error)=>{load_error=Some(format!("Configuration saved; selected data load not confirmed: {error}"));None}}}else{client.request("GET","/api/backtesting/prepared-session",None).ok()};
    if let Some(reason)=resident.as_ref().and_then(|v|v["unavailableReason"].as_str()){load_error=Some(format!("Selected data is not runnable: {reason}"));}
    let resident_strategies=resident.as_ref().and_then(|v|v["selectedStrategies"].as_array()).map(|v|v.iter().filter_map(|s|s.as_str().map(str::to_owned)).collect());
    let catalog=if request.kind==editor::Kind::RunSubset{None}else{let decoded=(||->Result<editor::Catalog,String>{let value=if request.kind==editor::Kind::Catalog{result.clone()}else{client.request("GET",editor::Kind::Catalog.route(),None)?};if !value["profiles"].is_array(){return Err("Invalid backend editor catalogue.".into());}serde_json::from_value(value).map_err(|_|"Invalid backend editor contract.".to_owned())})();match decoded{Ok(c)=>Some(c),Err(error)=>{if request.kind==editor::Kind::Catalog{return Err(error);}let refresh=format!("Request acknowledged; editor catalogue refresh failed. Refresh saved profiles before further changes: {error}");load_error=Some(load_error.map(|prior|format!("{prior}; {refresh}")).unwrap_or(refresh));None}}};
    Ok(editor::Reply{result,catalog,resident_strategies,load_error})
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
    let mut input_configuration:Option<(Option<String>,Option<i64>)>=None;
    let mut load_editor = true;
    let mut last_output = None;
    let mut cache = observation::ObservationCache::default();
    let mut more = false;
    let mut selected: Option<(String, i64)> = None;
    let mut selected_resident:Option<(String,i64,String,String,i64)>=None;
    let mut observer_identity = None;
    let mut chart_cursor: Option<String> = None;
    let mut chart_date: Option<String> = None;
    let mut chart_cache = charts::ChartCache::default();
    let mut resident_identity = None;
    let mut resident_after = 0;
    let mut resident_financial_sequence:Option<u64> = None;
    let mut resident_cache = resident::Cache::default();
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
            Ok(Command::ResultAction(input, action)) => {
                let operation = input.operation_id.clone();
                let outcome = serde_json::to_value(&input).map_err(|_| "Invalid result action.".into())
                    .and_then(|body| client.request("POST", &format!("/api/backtesting/runs/{}/{}",input.run_id,action.suffix()),Some(&body)));
                if publications.send(Publication::SaveOutcome(operation,outcome)).is_err(){break;}
            }
            Ok(Command::SavedCatalog)=>{if publications.send(Publication::SavedResult(saved_results::Reply::Catalog(saved_results::catalog(&client)))).is_err(){break;}},
            Ok(Command::SavedLoad(scope))=>{let reply=saved_results::load(&client,scope.clone());if publications.send(Publication::SavedResult(saved_results::Reply::Loaded(scope,reply))).is_err(){break;}},
            Ok(Command::SavedWorkflow(scope,id,strategy))=>{let reply=saved_results::detail(&client,&scope,&id,&strategy);if publications.send(Publication::SavedResult(saved_results::Reply::Detail(scope,reply))).is_err(){break;}},
            Ok(Command::Editor(request)) => {let operation=request.operation_id.clone();let result=editor_request(&client,&request);if matches!(request.kind,editor::Kind::Apply|editor::Kind::Prepare|editor::Kind::Select){load_inputs=true;}if publications.send(Publication::EditorOutcome(operation,result)).is_err(){break;}}
            Ok(Command::Refresh) => {load_inputs = true;load_editor=true;},
            Ok(Command::MoreStrategy) => more = true,
            Ok(Command::ResidentWorkflow(run,generation,id,strategy,revision))=>{selected_resident=Some((run,generation,id,strategy,revision));},
            Ok(Command::FinancialEvidence)=>{let result=client.request("GET","/api/backtesting/financial-evidence",None);if publications.send(Publication::FinancialEvidence(result)).is_err(){break;}},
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
                let configuration=(status.prepared_session_id.clone(),status.configuration_revision);
                if status.execution_profile=="ResidentInMemory"&&input_configuration.as_ref()!=Some(&configuration){load_inputs=true;load_editor=true;}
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
                            input_configuration=Some(configuration);
                        }
                        Err(error) => {
                            let _ = publications.send(Publication::Error(error));
                        }
                    }
                }
                let output = status.current_run.clone();
                if status.bootstrap_ready&&status.execution_profile=="ResidentInMemory"&&load_editor&&!status.current_run.as_ref().is_some_and(|run|!run.is_terminal||matches!(status.save_state.as_str(),"NotRequested"|"Saving"|"SaveFailed")){let request=editor::Request{operation_id:operation_id(),kind:editor::Kind::Catalog,body:None};if publications.send(Publication::EditorCatalog(editor_request(&client,&request))).is_err(){break;}load_editor=false;}
                let resident_mode = status.execution_profile == "ResidentInMemory";
                let retained = output.as_ref().filter(|run| run.is_terminal).cloned();
                let observer = status.worker.clone().filter(|_| !output.as_ref().is_some_and(|run| run.is_terminal));
                if publications
                    .send(Publication::Status(sequence, status))
                    .is_err()
                {
                    break;
                }
                if let Some(run) = output {
                    if resident_mode {
                        let identity=(run.run_id.clone(),run.generation);
                        if resident_identity.as_ref()!=Some(&identity){resident_after=0;resident_financial_sequence=None;chart_cursor=None;chart_date=None;chart_cache=Default::default();resident_identity=Some(identity);resident_cache.bind(&run.run_id,run.generation);}
                        let scoped=client.for_retained(&run.run_id,run.generation);
                        let page=scoped.as_ref().map_err(Clone::clone).and_then(|reader|reader.request("GET",&resident::route(&run.run_id,resident_after)?,None))
                            .and_then(|value|serde_json::from_value::<resident::Page>(value).map_err(|_|"Invalid resident display.".into()));
                        match page.and_then(|page|{if page.rows.len()>128{return Err("Resident network page exceeds its row bound.".into());}resident_cache.merge(page)?;let mut cumulative=resident_cache.page.clone().ok_or("Resident page missing.")?;cumulative.rows=resident_cache.rows.values().cloned().collect();cumulative.snapshot=resident_cache.shared_snapshot.as_ref().and_then(|s|serde_json::to_value(s).ok());cumulative.status_rows=resident_cache.console.iter().map(|r|resident::StatusLine{id:r.id.clone(),time:r.time.clone(),phase:String::new(),message:r.message.clone()}).collect();Ok(cumulative)}) {Ok(page)=>{resident_after=resident::next_poll_cursor(&page,resident_after,&mut resident_financial_sequence,resident_cache.cursor);if page.save_state=="Discarded"{chart_cache=Default::default();chart_cache.bind(&run.run_id,run.generation);chart_cursor=None;}if publications.send(Publication::Resident(page)).is_err(){break;}},Err(error)=>{let _=publications.send(Publication::ProjectionError(ProjectionFailure::read(run.run_id.clone(),run.generation,ProjectionSource::ControllerOutput,error)));}}
                        chart_cache.bind(&run.run_id,run.generation);
                        if let Some((selected_run,selected_generation,id,strategy,_minimum))=selected_resident.take(){
                            if selected_run==run.run_id&&selected_generation==run.generation {
                                let detail=scoped.as_ref().map_err(Clone::clone).and_then(|reader|reader.request("GET",&resident::detail_route(&id,&strategy)?,None));
                                let publication=match detail{Ok(value)=>Publication::ResidentDetail(run.run_id.clone(),run.generation,value),Err(error)=>Publication::ProjectionError(ProjectionFailure::read(run.run_id.clone(),run.generation,ProjectionSource::ControllerOutput,error))};
                                if publications.send(publication).is_err(){break;}
                            }
                        }
                        // Drain a finite handful of GET-only source pages, then return
                        // to commands/status. Every original tick remains ordered.
                        let mut charts_closed=false;
                        for _ in 0..4 {
                            let plotted=scoped.as_ref().map_err(Clone::clone).and_then(|reader|reader.request("GET",&charts::retained_route(&run.run_id,chart_cursor.as_deref(),chart_date.as_deref())?,None));
                            let received=plotted.is_ok();
                            if publish_charts(plotted,run.run_id.clone(),run.generation,chart_date.as_deref(),&mut chart_cache,&mut chart_cursor,&mut publications).is_err(){charts_closed=true;break;}
                            if !received||!chart_cache.page.as_ref().is_some_and(|p|p.history.has_more){break;}
                        }
                        if charts_closed{break;}
                        repaint();continue;
                    }
                    let key = (run.run_id.clone(), run.generation, run.revision);
                    if last_output.as_ref() != Some(&key) {
                        match client.request_typed(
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
                                let _ = publications.send(Publication::ProjectionError(ProjectionFailure::request(run.run_id, run.generation, ProjectionSource::ControllerOutput, error)));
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
                    let outcome = (|| -> Result<serde_json::Value, ControlRequestError> {
                        let observer = ControlClient::for_run(&endpoint)?;
                        if let Some((id, revision)) = &selected {
                            let detail = observer.request_typed(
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
                        let route=cache.console_route(&route);
                        Ok(cache.merge(observer.request_typed("GET", &route, None)?, append)?)
                    })();
                    let value = match outcome {
                        Ok(value) => Publication::Readonly(
                            endpoint.run_id.clone(),
                            endpoint.generation,
                            value,
                        ),
                        Err(error) => Publication::ProjectionError(ProjectionFailure::request(endpoint.run_id.clone(), endpoint.generation, ProjectionSource::LiveWorker, error)),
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
    pub editor: editor::Editor,
    pub resident: resident::Cache,
    pub saved_results:saved_results::Browser,
    pub retry_result_action: Option<(resident::SaveInput,resident::SaveAction)>,
    pub queued_result_action: Option<(resident::SaveInput,resident::SaveAction)>,
    pub workspace_mode: workspace_mode::BacktestMode,
    pub research: research::Workspace,
    pub application_launch_requested: bool,
    pub application_launch_pending: bool,
    pub application_services_owned: bool,
    pub application_view_initialized: bool,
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
    pub projection_failures: std::collections::BTreeMap<ProjectionSource, ProjectionFailure>,
    pub retired_worker_warning: Option<ProjectionFailure>,
    pub transport_error: bool,
    pub charts: charts::ChartCache,
    pub chart_error: String,
    pub financial_catalog:Option<serde_json::Value>,
    pub financial_reference:usize,
    pub financial_error:String,
    pub results: results::ResultsWorkspace,
    pub results_tab: bool,
}
impl Workspace {
    pub fn display_identity(&self)->Option<(String,i64)>{self.saved_results.view.as_ref().map(|v|(v.scope.run_id.clone(),v.scope.generation)).or_else(||self.status.current_run.as_ref().map(|r|(r.run_id.clone(),r.generation)))}
    pub fn display_resident(&self)->&resident::Cache{self.saved_results.view.as_ref().map(|v|&v.resident).unwrap_or(&self.resident)}
    pub fn display_resident_mut(&mut self)->&mut resident::Cache{if let Some(view)=&mut self.saved_results.view{return &mut view.resident;}&mut self.resident}
    pub fn display_charts(&self)->&charts::ChartCache{self.saved_results.view.as_ref().map(|v|&v.charts).unwrap_or(&self.charts)}
    pub fn display_discarded(&self)->bool{self.saved_results.view.is_none()&&self.status.save_state=="Discarded"}
    pub fn shared_detail_command(&mut self,action:u32)->Option<Command>{
        if let Some(view)=&mut self.saved_results.view{let scope=view.scope.clone();return view.resident.shared_selection(action).map(|(id,strategy,_)|Command::SavedWorkflow(scope,id,strategy));}
        let run=self.status.current_run.as_ref()?;let(run,generation)=(run.run_id.clone(),run.generation);self.resident.shared_selection(action).map(|(id,strategy,revision)|Command::ResidentWorkflow(run,generation,id,strategy,revision))
    }
    /// Main update owns explicit result-action delivery; full queues retain the exact operation.
    pub fn flush_queued_result_action(&mut self,sender:Option<&mpsc::SyncSender<Command>>)->bool {
        let Some((input,kind))=&self.queued_result_action else{return false;};
        if sender.is_some_and(|sender|sender.try_send(Command::ResultAction(input.clone(),*kind)).is_ok()){self.queued_result_action=None;true}else{false}
    }
    pub fn request_result_action(&mut self,kind:resident::SaveAction)->Result<(),String>{
        if self.pending.is_some(){return Err("Another control operation is pending.".into());}
        if matches!(kind,resident::SaveAction::Export|resident::SaveAction::RetryExport)&&!resident::supports_file_export(self.resident.page.as_ref()){return Err("Optional file export is not supported for binary audit results; use database Save.".into());}
        if matches!(kind,resident::SaveAction::Export|resident::SaveAction::RetryExport)&&self.resident.page.as_ref().map(|p|p.save_state.as_str()).unwrap_or(&self.status.save_state)!="Saved"{return Err("Save this result to the database before optional file export.".into());}
        let run=self.status.current_run.as_ref().filter(|r|r.is_terminal).ok_or("A joined terminal result is required.")?;
        let input=resident::SaveInput{run_id:run.run_id.clone(),generation:run.generation,expected_revision:run.revision,operation_id:operation_id()};self.pending=Some(input.operation_id.clone());self.retry_result_action=Some((input.clone(),kind));self.queued_result_action=Some((input,kind));Ok(())
    }
    /// Controller lifecycle text for the isolated mode. No managed Development
    /// bridge exists here; a missing run worker is an ordinary explicit state.
    fn projection_caption(&mut self) {
        self.projection_error = self.projection_failures.values().map(|failure| format!("{}: {}", match failure.source { ProjectionSource::ControllerOutput => "Run output", ProjectionSource::LiveWorker => "Live run observer" }, failure.error)).collect::<Vec<_>>().join("\n");
    }
    fn retire_obsolete_worker_connection(&mut self) {
        let retire = self.projection_failures.get(&ProjectionSource::LiveWorker).is_some_and(|failure| {
            failure.kind == ProjectionFailureKind::ConnectionUnavailable && self.status.worker.is_none()
                && self.status.current_run.as_ref().is_some_and(|run| run.is_terminal && run.run_id == failure.run_id && run.generation == failure.generation)
        });
        if retire { self.retired_worker_warning = self.projection_failures.remove(&ProjectionSource::LiveWorker); }
        self.projection_caption();
    }
    pub fn shell_status(&self) -> String {
        if self.workspace_mode==workspace_mode::BacktestMode::Application {if let Some(view)=&self.saved_results.view{return format!("Viewing saved Run {} / {} — current runtime {}",view.scope.run_id,view.scope.generation,self.status.current_run.as_ref().map(|r|r.stage.as_str()).unwrap_or("idle"));}}
        if self.workspace_mode == workspace_mode::BacktestMode::Research {
            return format!(
                "Research Backtest — {}",
                if self.research.state.is_empty() {
                    "not started"
                } else {
                    &self.research.state
                }
            );
        }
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
            if self.status.execution_profile == "ResidentInMemory" {return format!("Backtesting {} — results {}",run.stage,self.status.save_state);}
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
    fn resident_run_capital(&self)->Option<&serde_json::Value>{
        let run=self.status.current_run.as_ref()?;let page=self.resident.page.as_ref()?;
        if page.run_id!=run.run_id||page.generation!=run.generation||page.financial_view_error.is_some(){return None;}
        let financial=page.financial_view.as_ref()?;
        if financial["runId"].as_str()!=Some(run.run_id.as_str())||financial["sourceEpoch"].as_str()!=Some(page.source_epoch.as_str())||financial["currency"].as_str()!=Some("USD"){return None;}
        let capital=&financial["initialCash"];capital.is_number().then_some(capital)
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
                    self.resident = Default::default();
                    self.retry_result_action = None;
                    self.queued_result_action = None;
                    self.result = None;
                    self.readonly = None;
                    self.readonly_sequence = 0;
                    self.retry_stop = None;
                    self.projection_failures.clear();
                    self.retired_worker_warning = None;
                    self.projection_caption();
                    self.charts = Default::default();
                    self.chart_error.clear();
                }
                if let Some(run) = &status.current_run {
                    self.resident.bind(&run.run_id,run.generation);
                    self.charts.bind(&run.run_id, run.generation);
                    self.results.bind(&run.run_id, run.generation);
                }
                if status.worker.is_none() || status.current_run.as_ref().is_some_and(|run| run.is_terminal) {
                    self.readonly = None;
                    self.readonly_sequence = 0;
                }
                self.status = status;
                self.retire_obsolete_worker_connection();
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
                    if self.status.execution_profile == "ResidentInMemory" {self.start_date=choice.first_date.clone();self.end_date=choice.last_date.clone();}
                    if self.start_date.is_empty() {
                        self.start_date = choice.first_date.clone();
                    }
                    if self.end_date.is_empty() {
                        self.end_date = choice.last_date.clone();
                    }
                }
            }
            Publication::EditorCatalog(reply)=>self.editor.refresh(reply),
            Publication::EditorOutcome(operation,reply)=>{if self.pending.as_deref()==Some(&operation){self.pending=None;self.editor.complete(reply);}},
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
            Publication::Resident(page) => {
                if self.status.execution_profile=="ResidentInMemory"&&self.status.current_run.as_ref().is_some_and(|r|r.run_id==page.run_id&&r.generation==page.generation){
                    let discarded=page.save_state=="Discarded";match self.resident.merge(page){Ok(())=>{if discarded{self.charts=Default::default();if let Some(r)=&self.status.current_run{self.charts.bind(&r.run_id,r.generation);}}self.projection_failures.remove(&ProjectionSource::ControllerOutput);self.projection_caption();
                        // Resident results stay in memory until an explicit Save, Retry or Discard.
                    },Err(error)=>self.error=error}
                }
            }
            Publication::ResidentDetail(id,generation,value)=>{if self.status.current_run.as_ref().is_some_and(|r|r.run_id==id&&r.generation==generation){if let Err(error)=self.resident.merge_detail(value){self.error=error;}}}
            Publication::FinancialEvidence(result)=>{match result.and_then(|value|{resident::validate_financial_catalog(&value)?;Ok(value)}){Ok(value)=>{self.financial_catalog=Some(value);self.financial_error.clear();},Err(error)=>self.financial_error=error}}
            Publication::SaveOutcome(operation,outcome) => {
                if self.pending.as_deref()!=Some(&operation){return;}self.pending=None;
                match outcome {
                    Ok(value)=>{
                        let scoped=self.status.current_run.as_ref().is_some_and(|r|value["run"]["runId"].as_str()==Some(&r.run_id)&&value["run"]["generation"].as_i64()==Some(r.generation));
                        if scoped {if let Ok(run)=serde_json::from_value::<RunReceipt>(value["run"].clone()){self.status.current_run=Some(run);}if let Some(page)=&mut self.resident.page {page.revision=value["run"]["revision"].as_i64().unwrap_or(page.revision);page.save_state=value["saveState"].as_str().unwrap_or(&page.save_state).to_owned();self.status.save_state=page.save_state.clone();page.save_error=value["saveError"].as_str().map(str::to_owned);page.export_state=value["exportState"].as_str().unwrap_or(&page.export_state).to_owned();self.status.export_state=page.export_state.clone();page.export_error=value["exportError"].as_str().map(str::to_owned);page.export_artifact=value.get("exportArtifact").filter(|v|!v.is_null()).cloned();if !value["measurements"].is_null(){page.measurements=value["measurements"].clone();}}if self.status.save_state=="Discarded"{self.resident.rows.clear();self.resident.cursor=0;self.charts=Default::default();if let Some(r)=&self.status.current_run{self.charts.bind(&r.run_id,r.generation);}}self.retry_result_action=None;self.queued_result_action=None;self.error.clear();}else{self.error="Result action response belongs to another run/generation.".into();}
                    }
                    Err(error)=>{if error.starts_with("HTTP 4"){self.retry_result_action=None;}self.error=error;}
                }
            }
            Publication::SavedResult(reply)=>match reply{
                saved_results::Reply::Catalog(result)=>{self.saved_results.loading=false;match result{Ok(items)=>{self.saved_results.items=items;self.saved_results.error.clear();},Err(error)=>self.saved_results.error=error}},
                saved_results::Reply::Loaded(scope,result)=>{if self.saved_results.requested_scope.as_ref()!=Some(&scope){return;}self.saved_results.loading=false;self.saved_results.requested_scope=None;match result{Ok(view)=>{self.saved_results.view=Some(view);self.saved_results.error.clear();},Err(error)=>self.saved_results.error=error}},
                saved_results::Reply::Detail(scope,result)=>{if let Some(view)=self.saved_results.view.as_mut().filter(|v|v.scope==scope){match result{Ok(value)=>{if let Err(error)=view.resident.merge_detail(value){self.saved_results.error=error;}},Err(error)=>self.saved_results.error=error}}}
            },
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
                    self.projection_failures.remove(&ProjectionSource::ControllerOutput);
                    self.projection_caption();
                }
            }
            Publication::Readonly(id, generation, value) => {
                if self
                    .status
                    .current_run
                    .as_ref()
                    .is_some_and(|run| run.run_id == id && run.generation == generation && !run.is_terminal)
                    && self.status.worker.as_ref().is_some_and(|worker| {
                        worker.run_id == id && worker.generation == generation
                    })
                    && value["runId"].as_str() == Some(&id)
                    && value["generation"].as_i64() == Some(generation)
                {
                    self.readonly = Some(value);
                    self.readonly_sequence += 1;
                    self.projection_failures.remove(&ProjectionSource::LiveWorker);
                    self.projection_caption();
                }
            }
            Publication::ProjectionError(failure) => {
                if self.status.current_run.as_ref().is_some_and(|run| run.run_id == failure.run_id && run.generation == failure.generation) {
                    self.projection_failures.insert(failure.source, failure);
                    self.retire_obsolete_worker_connection();
                }
            },
            Publication::Charts(id, generation, date, value) => {
                if self.status.execution_profile=="ResidentInMemory" && self.status.save_state=="Discarded" && value.retention.retained_points>0 {return;}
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
        ui.horizontal(|ui| {
            for mode in [
                workspace_mode::BacktestMode::Research,
                workspace_mode::BacktestMode::Application,
            ] {
                ui.selectable_value(&mut self.workspace_mode, mode, mode.label());
            }
        });
        ui.small("Selecting a workspace does not start, stop or redirect either run.");
        if self.workspace_mode == workspace_mode::BacktestMode::Research {
            if self.active() {
                ui.label("Application remains active in its own workspace; switching views does not stop it.");
            }
            if !self.error.is_empty() {
                ui.small(format!("Application status: {}", self.error));
            }
            self.research.draw(ui);
            return None;
        }
        if self.status.mode != "Backtesting"
            && std::env::var("IFM_BACKTEST_SHELL").as_deref() == Ok("1")
        {
            ui.label("Application Backtest uses its configured isolated saved-data profile.");
            if ui
                .add_enabled(
                    !self.application_launch_pending && !self.application_services_owned,
                    egui::Button::new("Start Application services"),
                )
                .clicked()
            {
                self.application_launch_requested = true;
                self.application_launch_pending = true;
            }
            if self.application_launch_pending {
                ui.label("Starting owned Application services; Research remains separate.");
            } else if self.application_services_owned {
                ui.label("Application launcher ownership is retained. Close the window for authenticated joined shutdown before retrying.");
            }
            if !self.error.is_empty() {
                ui.colored_label(egui::Color32::LIGHT_RED, &self.error);
            }
            return None;
        }
        if !self.application_view_initialized {
            self.results_tab = true;
            self.application_view_initialized = true;
        }
        let mut action = None;
        if self.status.execution_profile=="ResidentInMemory"{ui.horizontal(|ui|{ui.selectable_value(&mut self.editor.visible,false,"Run Results");ui.selectable_value(&mut self.editor.visible,true,"Strategy Configuration");});if self.editor.blocks_run(){ui.colored_label(egui::Color32::YELLOW,"Apply or discard the draft/selection before Run. Saved inputs remain unchanged.");}}
        if !self.error.is_empty() {
            ui.colored_label(egui::Color32::LIGHT_RED, &self.error);
        }
        if !self.projection_error.is_empty() {
            ui.colored_label(egui::Color32::LIGHT_RED, &self.projection_error);
        }
        if let Some(warning) = &self.retired_worker_warning {
            ui.small(format!("Historical worker connectivity warning for retired run {} / generation {}: {}", warning.run_id, warning.generation, warning.error));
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
            .default_height(190.0).min_height(140.0).show_inside(ui,|ui|{
                ui.strong("Input");
                egui::ScrollArea::vertical().max_height((ui.available_height()-32.0).max(40.0)).id_salt("backtesting-input-scroll").show(ui,|ui|{
            ui.label("Every Start replaces prior mutable Backtesting state. Development history is preserved.");
            ui.label(if self.status.execution_profile=="ResidentInMemory"{"ES / Daily • saved session • in-memory replay"}else{"ES / Daily • one contract • emulator only • local historical data"});
            let locked=self.active()||self.pending.is_some();
            if self.status.execution_profile=="ResidentInMemory" {
                ui.label("Saved session • explicit preparation only");
                if let Some(choice)=self.choices.get(self.selected){
                    ui.label(format!("{} • {}",choice.name,choice.first_date));
                    egui::CollapsingHeader::new("Saved input provenance").show(ui,|ui|{ui.label("Source manifest SHA-256");ui.monospace(&choice.source_manifest_sha256);ui.label("Strategy preset SHA-256");ui.monospace(&choice.strategy_preset_sha256);});
                }else{ui.label("Configuration Required — explicitly select/load prepared data.");}
                if self.status.current_run.is_some(){if let Some(capital)=self.resident_run_capital(){ui.label(format!("Current run starting capital (USD): {capital}"));}else{ui.small("Current run capital has not been published by its financial owner.");}}
                ui.small(format!("{} • saved revision {}",self.status.session_state,self.status.configuration_revision.map(|v|v.to_string()).unwrap_or_else(||"unavailable".into())));
                if !locked {ui.horizontal(|ui|{ui.label("Initial test capital (USD)");ui.text_edit_singleline(&mut self.initial_capital);});}
            }else if self.active() {
                ui.label("Current run configuration • read-only controller evidence");
                if let Some(input)=self.active_run_input() {
                    ui.label(input.choice_name.unwrap_or("Unlisted frozen source / strategy preset"));
                    ui.small(format!("CME {} • starting capital USD {} • generation {}",input.start_date,input.initial_capital_usd,input.generation));
                    egui::CollapsingHeader::new("Run input provenance and frozen settings").default_open(false).show(ui,|ui|{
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
                    });
                }else{ui.label("Waiting for this run's authoritative input; the next-run draft is not its configuration.");}
            }else{
                ui.label("Next run draft");
            ui.add_enabled_ui(!locked,|ui|{
                egui::Grid::new("backtesting-input").spacing([20.0,8.0]).show(ui,|ui|{
                    ui.label("Frozen source / strategy preset");
                    egui::ComboBox::from_id_salt("backtesting-preset").selected_text(self.choices.get(self.selected).map(|c|c.name.as_str()).unwrap_or("No qualified local inputs"))
                        .show_ui(ui,|ui|{for (index,choice) in self.choices.iter().enumerate(){ui.selectable_value(&mut self.selected,index,&choice.name);}});ui.end_row();
                    ui.label("CME trading day (YYYY-MM-DD)");date_input(ui,&mut self.start_date,"backtesting-first-date",self.choices.get(self.selected).map(|choice|choice.first_date.as_str()));ui.end_row();
                    ui.label("Starting capital (USD)");ui.text_edit_singleline(&mut self.initial_capital);ui.end_row();
                });
            });
            if let Some(choice)=self.choices.get(self.selected){
                ui.label(format!("Available: {} through {}",choice.first_date,choice.last_date));
                if let Some(settings)=&choice.effective_settings {egui::CollapsingHeader::new("Effective frozen settings").show(ui,|ui|{ui.monospace(serde_json::to_string_pretty(settings).unwrap_or_default());});}
            }
            }
                });
        ui.add_space(4.0);
        ui.horizontal(|ui|{
            ui.add_space((ui.available_width()-220.0-ui.spacing().item_spacing.x).max(0.0)/2.0);
            let retry=self.retry_start.is_some();
            let complete=workspace_mode::application_dates(&self.start_date).is_ok()&&serde_json::from_str::<serde_json::Value>(&self.initial_capital).is_ok_and(|value|value.is_number());
            let can_start=self.pending.is_none()&&!self.editor.blocks_run()&&(retry||self.status.can_start&&!self.choices.is_empty()&&complete);
            if ui.add_enabled(can_start,egui::Button::new(if retry{"Retry same Start"}else{"Start"}).min_size(egui::vec2(110.0,24.0))).clicked(){
                let input=if let Some(prior)=&self.retry_start{prior.clone()}else{
                    let choice=&self.choices[self.selected];self.start_predecessor=self.status.current_run.as_ref().map(|run|(run.run_id.clone(),run.generation));StartInput{operation_id:operation_id(),start_date:self.start_date.clone(),end_date_inclusive:self.start_date.clone(),initial_capital_usd:self.initial_capital.clone(),source_manifest_sha256:choice.source_manifest_sha256.clone(),strategy_preset_sha256:choice.strategy_preset_sha256.clone()}
                };
                self.pending=Some(input.operation_id.clone());self.retry_start=Some(input.clone());action=Some(Command::Start(input));
            }
            if ui.add_enabled(self.pending.is_none()&&(self.status.can_stop||self.retry_stop.is_some()),egui::Button::new(if self.retry_stop.is_some(){"Retry same Stop"}else{"Stop"}).min_size(egui::vec2(110.0,24.0))).clicked(){
                let input=self.retry_stop.clone().or_else(||self.status.active_run.as_ref().map(|run|StopInput{run_id:run.run_id.clone(),generation:run.generation,expected_revision:run.revision,operation_id:operation_id()}));
                if let Some(input)=input{self.pending=Some(input.operation_id.clone());self.retry_stop=Some(input.clone());action=Some(Command::Stop(input));}
            }
        });
            });
        egui::CentralPanel::default().show_inside(ui,|ui|{
            if self.status.execution_profile=="ResidentInMemory"&&self.editor.visible{let locked=self.active()||self.pending.is_some()||matches!(self.status.save_state.as_str(),"NotRequested"|"Saving"|"SaveFailed")&&self.status.current_run.is_some();let mut requested=None;egui::ScrollArea::vertical().id_salt("case-editor-workspace").show(ui,|ui|{requested=self.editor.draw(ui,locked);});if let Some(kind)=requested{match self.editor.request(kind){Ok(request)=>{self.pending=Some(request.operation_id.clone());action=Some(Command::Editor(request));},Err(error)=>self.editor.error=error}}return;}
            ui.strong("Output");
            if self.status.execution_profile=="ResidentInMemory" {
                if let Some(selected)=self.saved_results.draw(ui){match selected{saved_results::Action::Refresh=>{self.saved_results.loading=true;action=Some(Command::SavedCatalog);},saved_results::Action::Load(scope)=>{self.saved_results.loading=true;self.saved_results.requested_scope=Some(scope.clone());action=Some(Command::SavedLoad(scope));},saved_results::Action::Current=>{self.saved_results.view=None;self.saved_results.requested_scope=None;self.saved_results.loading=false;}}}
                if let Some(view)=&mut self.saved_results.view{if !view.chart_error.is_empty(){ui.colored_label(egui::Color32::YELLOW,format!("Saved charts unavailable: {}",view.chart_error));}egui::ScrollArea::vertical().id_salt("resident-saved-results").show(ui,|ui|view.resident.draw_evaluation(ui));return;}
                if let Some(run)=self.status.current_run.clone() {
                    let state=self.resident.page.as_ref().map(|p|p.save_state.clone()).unwrap_or_else(||self.status.save_state.clone());
                    let export=self.resident.page.as_ref().map(|p|p.export_state.as_str()).unwrap_or(&self.status.export_state).to_owned();
                    ui.horizontal_wrapped(|ui|{for (caption,kind,enabled) in [("Save results",resident::SaveAction::Save,state=="NotRequested"),("Retry Save",resident::SaveAction::Retry,state=="SaveFailed"),("Export file (optional)",resident::SaveAction::Export,state=="Saved"&&resident::supports_file_export(self.resident.page.as_ref())&&matches!(export.as_str(),""|"NotRequested")),("Retry Export",resident::SaveAction::RetryExport,state=="Saved"&&resident::supports_file_export(self.resident.page.as_ref())&&export=="ExportFailed"),("Discard",resident::SaveAction::Discard,matches!(state.as_str(),"SaveFailed"|"NotRequested"))]{if ui.add_enabled(run.is_terminal&&self.pending.is_none()&&enabled,egui::Button::new(caption)).clicked(){if let Err(error)=self.request_result_action(kind){self.error=error;}}}if let Some((input,kind))=&self.retry_result_action {if self.pending.is_none()&&ui.button("Retry same result action").clicked(){self.pending=Some(input.operation_id.clone());self.queued_result_action=Some((input.clone(),*kind));}}});
                }
                egui::ScrollArea::vertical().id_salt("resident-current-results").show(ui,|ui|{self.resident.draw_evaluation(ui);if ui.button("Recorded financial receipts (SP13)").clicked(){action=Some(Command::FinancialEvidence);}if !self.financial_error.is_empty(){ui.colored_label(egui::Color32::YELLOW,&self.financial_error);}if let Some(catalog)=&self.financial_catalog{resident::draw_financial_catalog(ui,catalog,&mut self.financial_reference);}});
                return;
            }
            if let (Some(run), Some(output)) = (&self.status.current_run, &self.result) {
                draw_run_failure_diagnostics(ui, run, output);
            }
            ui.horizontal(|ui|{ui.selectable_value(&mut self.results_tab,false,"Charts and system validation");ui.selectable_value(&mut self.results_tab,true,"Executed positions");});
            if self.results_tab {
                if let Some(run)=&self.status.current_run{ui.horizontal(|ui|{ui.strong(format!("Run state: {}",run.stage)).on_hover_text(format!("{}\nPublished financial results are observations; overall run acceptance is separate.",run.detail));ui.small(format!("Run {} / generation {}",run.run_id,run.generation));});if run.stage=="Failed"{ui.colored_label(egui::Color32::LIGHT_RED,&run.detail);ui.small("Published financial results are observations; overall run acceptance is separate.");}self.results.bind(&run.run_id,run.generation);egui::ScrollArea::both().id_salt("backtesting-results-scroll").show(ui,|ui|{let day=self.result.as_ref().and_then(|value|value["effectiveInput"]["startDate"].as_str()).unwrap_or(&self.start_date).to_owned();self.results.draw_application(ui,&day);});}else{ui.label("No Backtesting run has been accepted.");}
                return;
            }
            egui::ScrollArea::both().id_salt("backtesting-output-scroll").show(ui,|ui|{
            if let Some(run)=&self.status.current_run {
                if let Some(review)=self.result.as_ref().and_then(|result|financial_review::terminal_review(result,&run.run_id,run.generation)){review.draw(ui,"backtesting-final-financial-review");}
                // ES/VX charts are rendered by the existing eGui market pane.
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
    date_input_width(ui, text, salt, available, 110.0);
}
fn date_input_width(ui: &mut egui::Ui, text: &mut String, salt: &str, available: Option<&str>, width: f32) -> egui::Response {
    ui.horizontal(|ui| {
        let response = ui.add(egui::TextEdit::singleline(text).desired_width(width));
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
        response
    }).inner
}

#[cfg(test)]
mod projection_lifecycle_tests;
#[cfg(test)]
mod input_metadata_tests;


